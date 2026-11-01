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
            IntVec3 doctorSpot = TryFindDoctorDropSpot(map, combatSpot);
            bool canDropDoctor = doctorSpot.IsValid &&
                AerialTroopDropUtility.IsGoodDropSpotAllowWaterAndVacuum(doctorSpot, map, canRoofPunch: true);
            // 战斗中心不可用时仍以医护落点为中心尝试投送，避免漏掉附近可用区域。
            if (!combatSpot.IsValid && canDropDoctor)
            {
                combatSpot = doctorSpot;
                combatCenters.Add(combatSpot);
            }

            Pawn? doctor = null;
            Lord? medicalLord = null;
            ActiveTransporterInfo? pod = null;
            bool accepted = false;
            bool combatQueued = false;
            bool doctorDelivered = false;
            try
            {
                // 没有医护落点时不创建医护；不能因此阻止有落点的战斗部队。
                if (canDropDoctor)
                {
                    var doctorKind = DefDatabase<PawnKindDef>.GetNamedSilentFail("DMSL_Mech_DoctorFrame");
                    var angelHediff = DefDatabase<HediffDef>.GetNamedSilentFail("DMSL_Hediff_DigitalAngel");
                    if (doctorKind == null || angelHediff == null) return false;
                    doctor = PawnGenerator.GeneratePawn(doctorKind, faction);
                    doctor.health.AddHediff(angelHediff);
                    medicalLord = LordMaker.MakeNewLord(faction, new LordJob_ElectronicAngelDoctor(), map,
                        new List<Pawn> { doctor });
                    pod = new ActiveTransporterInfo { openDelay = 110, leaveSlag = false };
                    if (!pod.innerContainer.TryAdd(doctor)) throw new InvalidOperationException("医护框架无法装入空投仓");
                }

                if (combatSpot.IsValid)
                {
                    if (!TryQueueCombatTeams(config, combatCenters, map, faction, out var reason, out var queuedSpot))
                    {
                        Log.Warning("[DMS_Legion] 电子天使空投未受理：" + reason.Translate());
                        return false;
                    }
                    combatQueued = reason != "DMSL_AerialTroopDrop_NoLandingCells";
                    if (queuedSpot.IsValid) combatSpot = queuedSpot;
                }
                accepted = true;
                if (pod != null)
                {
                    DropPodUtility.MakeDropPodAt(doctorSpot, map, pod, faction);
                    doctorDelivered = true;
                }
            }
            catch (Exception ex)
            {
                Log.Error("[DMS_Legion] 电子天使医护空投异常：" + ex);
                if (!accepted) return false;
                // 飞机已受理后不可让事件重试；若原版尚未接管医护，则在落点附近直接安置。
                if (doctor != null && !doctor.Spawned && doctor.MapHeld != map)
                {
                    pod?.innerContainer.Remove(doctor);
                    if (!GenPlace.TryPlaceThing(doctor, doctorSpot, map, ThingPlaceMode.Near))
                    {
                        if (medicalLord != null) map.lordManager.RemoveLord(medicalLord);
                        medicalLord = null;
                        if (!Find.WorldPawns.Contains(doctor))
                            Find.WorldPawns.PassToWorld(doctor, PawnDiscardDecideMode.KeepForever);
                        Log.Error("[DMS_Legion] 医护框架无法入场，已交还世界系统。");
                    }
                }
                doctorDelivered = doctor != null && (doctor.Spawned || doctor.MapHeld == map);
            }
            finally
            {
                if (!accepted)
                {
                    if (doctor != null) pod?.innerContainer.Remove(doctor);
                    if (medicalLord != null) map.lordManager.RemoveLord(medicalLord);
                    if (doctor != null && !doctor.Destroyed && !doctor.Spawned && !Find.WorldPawns.Contains(doctor))
                        Find.WorldPawns.PassToWorld(doctor, PawnDiscardDecideMode.Discard);
                }
            }
            if (combatQueued)
            {
                if (!canDropDoctor)
                    Log.Warning("[DMS_Legion] 电子天使医护框架没有可用落点，未投送医护框架。");
                SendStandardLetter(def.letterLabel, def.letterText, def.letterDef, parms, new TargetInfo(combatSpot, map));
            }
            else if (doctorDelivered)
                Log.Warning("[DMS_Legion] 电子天使战斗部队没有可用落点，仅投送医护框架。");
            else
                Log.Warning("[DMS_Legion] 电子天使支援没有可用落点，未投送机兵。");
            return true;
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

        private static IntVec3 TryFindDoctorDropSpot(Map map, IntVec3 combatDropSpot)
        {
            // 优先靠近倒地的玩家殖民者
            var downedColonists = map.mapPawns.FreeColonistsSpawned
                .Where(p => p.Downed)
                .ToList();
            if (downedColonists.Count > 0)
            {
                Pawn center = downedColonists.RandomElement();
                if (TryFindDoctorSpotNear(center.Position, map, out IntVec3 result))
                    return result;
            }

            // 无倒地殖民者时，退化为靠近基地中心或战斗落点
            IntVec3 centerPos = map.Center;
            if (!TryFindDoctorSpotNear(centerPos, map, out IntVec3 nearBase))
                return combatDropSpot;
            return nearBase;
        }

        /// <summary>沿用原版同室优先与可达性搜索，允许可通行水域和真空地形。</summary>
        private static bool TryFindDoctorSpotNear(IntVec3 center, Map map, out IntVec3 result)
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
                => AerialTroopDropUtility.IsGoodDropSpotAllowWaterAndVacuum(cell, map, canRoofPunch: true) &&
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

