using System;
using System.Collections.Generic;
using System.Linq;
using DMS_Legion.GroundSupport;
using DMS_Legion.Incidents.DigitalAngelSupport;
using DMS_Legion.Incidents.UnknownMechSupport;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS_Legion.Incidents.ElectronicAngel
{
    /// <summary>战斗部队由飞机投送，医疗框架以独立空投仓抵达。</summary>
    public class IncidentWorker_ElectronicAngelSupport : IncidentWorker
    {
        protected override bool CanFireNowSub(IncidentParms parms) => false;

        protected override bool TryExecuteWorker(IncidentParms parms)
        {
            if (parms.target is not Map map || !map.IsPlayerHome) return false;
            var faction = IncidentWorker_UnknownMechSupport.FindSupportFaction();
            if (faction == null) return false;
            DigitalAngelRelationAligner.AlignRelations(faction, sendLetters: false);
            var config = def.GetModExtension<AerialTroopSupportExtension>();
            if (config?.waves == null || config.waves.Count == 0 ||
                config.waves.Any(w => w?.supportType == null || w.medical || w.count < 1 || w.count > 32) ||
                config.waves.Sum(w => (long)w.count) > 32)
            {
                Log.Warning("[DMS_Legion] 电子天使战斗编组配置无效。");
                return false;
            }
            int teamCount = config.waves.Sum(w => w.count);
            List<IntVec3> combatCenters = ElectronicAngelDropPlacement.FindCenters(map, teamCount);
            IntVec3 combatSpot = combatCenters.Count > 0 ? combatCenters[0] : IntVec3.Invalid;
            var patients = map.mapPawns.FreeColonistsSpawned.Where(p => p.Downed && !p.Dead).ToList();
            var medicalDrops = new List<(Pawn patient, IntVec3 spot)>();
            var reservedMedicalCells = new HashSet<IntVec3>();
            foreach (Pawn patient in patients)
            {
                if (!TryFindDoctorSpotNear(patient.Position, map, reservedMedicalCells, out IntVec3 spot))
                {
                    Log.Warning($"[DMS_Legion] 无法在 {patient.LabelShort} 附近找到医护空投落点。");
                    continue;
                }
                reservedMedicalCells.Add(spot);
                medicalDrops.Add((patient, spot));
            }
            // 战斗中心不可用时仍以医护落点为中心尝试投送，避免漏掉附近可用区域。
            if (!combatSpot.IsValid && medicalDrops.Count > 0)
            {
                combatSpot = medicalDrops[0].spot;
                combatCenters.Add(combatSpot);
            }

            bool combatQueued = false;
            try
            {
                if (combatSpot.IsValid)
                {
                    if (!TryQueueCombatTeams(config, combatCenters, map, faction, out var reason, out var queuedSpot))
                        Log.Warning("[DMS_Legion] 电子天使空投未受理：" + reason.Translate());
                    else
                    {
                        combatQueued = reason != "DMSL_AerialTroopDrop_NoLandingCells";
                        if (queuedSpot.IsValid) combatSpot = queuedSpot;
                    }
                }
            }
            catch (Exception ex)
            {
                // 飞机可能已经交接给支援系统，不能因此重试整个事件。
                Log.Error("[DMS_Legion] 电子天使战斗部队投送异常：" + ex);
            }

            int delivered = 0;
            foreach (var (patient, spot) in medicalDrops)
            {
                if (TryDropDoctor(map, faction, patient, spot)) delivered++;
            }
            if (combatQueued)
            {
                SendStandardLetter(def.letterLabel, def.letterText, def.letterDef, parms, new TargetInfo(combatSpot, map));
            }
            else if (delivered > 0)
                Log.Warning("[DMS_Legion] 电子天使战斗部队没有可用落点，仅投送医护框架。");
            else
                Log.Warning("[DMS_Legion] 电子天使支援没有可用落点，未投送机兵。");
            return true;
        }

        private static bool TryDropDoctor(Map map, Faction faction, Pawn patient, IntVec3 spot)
        {
            Pawn? doctor = null;
            Lord? medicalLord = null;
            ActiveTransporterInfo? pod = null;
            try
            {
                var doctorKind = DefDatabase<PawnKindDef>.GetNamedSilentFail("DMSL_Mech_DoctorFrame");
                var angelHediff = DefDatabase<HediffDef>.GetNamedSilentFail("DMSL_Hediff_DigitalAngel");
                if (doctorKind == null || angelHediff == null || ThingDefOf.HemogenPack == null)
                    throw new InvalidOperationException("医护框架、健康状态或血袋定义缺失");
                doctor = PawnGenerator.GeneratePawn(doctorKind, faction);
                doctor.health.AddHediff(angelHediff);
                if (doctor.inventory == null) throw new InvalidOperationException("医护框架没有物品栏");
                AddSupply(doctor, ThingDefOf.HemogenPack, 2);
                AddSupply(doctor, ThingDefOf.MealSurvivalPack, 1);
                AddSupply(doctor, ThingDefOf.MedicineUltratech, 3);
                medicalLord = LordMaker.MakeNewLord(faction, new LordJob_ElectronicAngelDoctor(patient), map,
                    new List<Pawn> { doctor });
                pod = new ActiveTransporterInfo { openDelay = 110, leaveSlag = false };
                if (!pod.innerContainer.TryAdd(doctor)) throw new InvalidOperationException("医护框架无法装入空投仓");
                DropPodUtility.MakeDropPodAt(spot, map, pod, faction);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"[DMS_Legion] {patient.LabelShort} 的医护空投异常：{ex}");
                // 原版若已接管空投仓，不能取回 Pawn 或重复生成。
                if (doctor != null && (doctor.Spawned || doctor.MapHeld == map)) return true;
                if (doctor != null && pod?.innerContainer.Contains(doctor) == true)
                    pod.innerContainer.Remove(doctor);
                if (medicalLord != null) map.lordManager.RemoveLord(medicalLord);
                if (doctor != null && !doctor.Destroyed && !doctor.Spawned &&
                    doctor.holdingOwner == null && !Find.WorldPawns.Contains(doctor))
                    Find.WorldPawns.PassToWorld(doctor, PawnDiscardDecideMode.Discard);
                return false;
            }
        }

        private static void AddSupply(Pawn doctor, ThingDef def, int count)
        {
            Thing item = ThingMaker.MakeThing(def);
            item.stackCount = count;
            if (doctor.inventory.innerContainer.TryAdd(item, canMergeWithExistingStacks: false)) return;
            if (!item.Destroyed && item.holdingOwner == null) item.Destroy();
            throw new InvalidOperationException($"医护框架无法携带 {def.defName}");
        }

        /// <summary>每队独立索敌和驻留，同一次请求共享投放落点预留。</summary>
        private bool TryQueueCombatTeams(AerialTroopSupportExtension config, List<IntVec3> centers,
            Map map, Faction faction, out string reason, out IntVec3 queuedSpot)
        {
            reason = "DMSL_AerialTroopDrop_NoLandingCells";
            queuedSpot = IntVec3.Invalid;
            var groups = new List<AerialTroopDropGroup>();
            Vector3[] preferredDirections = AssignFlightDirections(map, centers);
            int index = 0;
            foreach (var wave in config.waves)
                for (int i = 0; i < wave.count; i++)
                {
                    if (index >= centers.Count) break;
                    IntVec3 center = centers[index];
                    Vector3 direction = preferredDirections[index++];
                    if (!center.IsValid || !center.InBounds(map)) continue;
                    groups.Add(new AerialTroopDropGroup
                    {
                        center = center,
                        supportType = wave.supportType,
                        request = new AerialTroopDropRequest
                        {
                            faction = faction,
                            lordJob = new LordJob_DigitalAngelAssistColony(faction, center)
                        },
                        maxFlights = 1,
                        allowPartial = true,
                        preferredDirection = direction
                    });
                }
            if (groups.Count == 0) return true;
            var coordinator = AerialSupportCoordinator.Instance;
            if (coordinator == null) { reason = "DMSL_AerialSupport_Unavailable"; return false; }
            var queuedCenters = new List<IntVec3>();
            if (!coordinator.TryQueueTroopDrops(groups, map, out _, out reason, def.defName, queuedCenters)) return false;
            if (queuedCenters.Count > 0) queuedSpot = queuedCenters[0];
            return true;
        }

        /// <summary>四队按中心与地图四角的距离匹配切线航向，避免敌群顺序造成方向重复。</summary>
        private static Vector3[] AssignFlightDirections(Map map, List<IntVec3> centers)
        {
            // 西北：北往西；东北：东往北；西南：西往南；东南：南往东。
            var anchors = new[] { (x: 0.18, z: 0.86), (x: 0.82, z: 0.86),
                (x: 0.18, z: 0.14), (x: 0.82, z: 0.14) };
            float width = Math.Max(1, map.Size.x - 1), height = Math.Max(1, map.Size.z - 1);
            var directions = new[] { new Vector3(-width, 0f, -height), new Vector3(-width, 0f, height),
                new Vector3(width, 0f, -height), new Vector3(width, 0f, height) };
            int count = Math.Min(centers.Count, directions.Length);
            var current = new int[count];
            var best = new int[count];
            double bestCost = double.PositiveInfinity;
            void Search(int index, int used, double cost)
            {
                if (index == count)
                {
                    if (cost < bestCost) { bestCost = cost; Array.Copy(current, best, count); }
                    return;
                }
                double x = (double)centers[index].x / Math.Max(1, map.Size.x - 1);
                double z = (double)centers[index].z / Math.Max(1, map.Size.z - 1);
                for (int i = 0; i < directions.Length; i++)
                {
                    if ((used & (1 << i)) != 0) continue;
                    double dx = x - anchors[i].x, dz = z - anchors[i].z;
                    current[index] = i;
                    Search(index + 1, used | (1 << i), cost + dx * dx + dz * dz);
                }
            }
            Search(0, 0, 0d);
            var result = new Vector3[centers.Count];
            for (int i = 0; i < result.Length; i++) result[i] = directions[i < count ? best[i] : i % directions.Length];
            return result;
        }

        /// <summary>沿用原版同室优先与可达性搜索，允许可通行水域和真空地形。</summary>
        private static bool TryFindDoctorSpotNear(IntVec3 center, Map map, HashSet<IntVec3> reservedCells, out IntVec3 result)
        {
            Room centerRoom = center.GetRoom(map);
            if (centerRoom != null && !centerRoom.PsychologicallyOutdoors)
            {
                if (TryFindCell(c => Valid(c) && c.GetRoom(map) == centerRoom, out result)) return true;
                if (TryFindCell(c => Valid(c) && c.GetRoom(map) is Room room && !room.PsychologicallyOutdoors,
                    out result)) return true;
            }
            return TryFindCell(Valid, out result);

            bool Valid(IntVec3 cell)
                => !reservedCells.Contains(cell) && AerialTroopDropUtility.CanLandAt(cell, map, canRoofPunch: true) &&
                    map.reachability.CanReach(center, cell, PathEndMode.OnCell, TraverseMode.PassDoors, Danger.Deadly);

            bool TryFindCell(Predicate<IntVec3> validator, out IntVec3 cell)
            {
                for (int radius = 5; radius <= 10; radius++)
                    if (CellFinder.TryFindRandomCellNear(center, map, radius, validator, out cell)) return true;
                cell = center;
                return false;
            }
        }
    }
}

