using System.Collections.Generic;
using System.Linq;
using DMS_Legion.GroundSupport;
using DMS_Legion.Incidents.DigitalAngelSupport;
using DMS_Legion.Incidents.ElectronicAngel;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS_Legion.Incidents.UnknownMechSupport
{
    /// <summary>沿用未知机兵支援入口，XML 编组依次调用黑幕空投支援。</summary>
    public class IncidentWorker_UnknownMechSupport : IncidentWorker
    {
        private const int DropOffsetFromEnemies = 15;
        protected override bool CanFireNowSub(IncidentParms parms) => false;

        protected override bool TryExecuteWorker(IncidentParms parms)
        {
            if (parms.target is not Map map || !map.IsPlayerHome) return false;
            var faction = FindSupportFaction();
            if (faction == null) return false;
            DigitalAngelRelationAligner.AlignRelations(faction, sendLetters: false);
            IntVec3 spot = FindSupportDropSpot(map);
            if (!spot.IsValid)
            {
                Log.Warning("[DMS_Legion] 未知机兵支援没有可用落点，未投放机兵。");
                return true;
            }
            if (!TryQueueWaves(def, map, faction, spot, spot, out var reason,
                maxFlightsPerWave: 1, allowPartial: true))
            {
                Log.Warning("[DMS_Legion] 未知机兵空投未受理：" + reason.Translate());
                return false;
            }
            if (reason == "DMSL_AerialTroopDrop_NoLandingCells")
            {
                Log.Warning("[DMS_Legion] 未知机兵支援没有可用落点，未投放机兵。");
                return true;
            }
            SendStandardLetter(def.letterLabel, def.letterText, def.letterDef, parms, new TargetInfo(spot, map));
            return true;
        }

        internal static Faction? FindSupportFaction()
        {
            var def = DefDatabase<FactionDef>.GetNamedSilentFail("DMSL_Faction_DigitalAngel");
            return def == null ? null : Find.FactionManager.FirstFactionOfDef(def);
        }

        internal static IntVec3 FindSupportDropSpot(Map map)
        {
            IntVec3 spot = TryFindDropSpotNearEnemies(map);
            if (!spot.IsValid) spot = DropCellFinder.RandomDropSpot(map);
            // 原版随机空投点排除水域；地图缺少陆地时仍可从可通行水域或真空区域规划航线。
            if (!spot.IsValid)
                spot = CellFinderLoose.RandomCellWith(c => AerialTroopDropUtility.CanLandAt(c, map, true), map);
            if (!spot.IsValid) spot = DropCellFinder.TradeDropSpot(map);
            return spot;
        }

        internal static bool TryQueueWaves(IncidentDef incident, Map map, Faction faction,
            IntVec3 combatSpot, IntVec3 doctorSpot, out string reason, int maxFlightsPerWave = 0,
            bool allowPartial = false)
        {
            reason = "DMSL_AerialSupport_InvalidConfiguration";
            var config = incident.GetModExtension<AerialTroopSupportExtension>();
            if (config?.waves == null || config.waves.Count == 0 ||
                config.waves.Any(w => w?.supportType == null || w.count < 1 || w.count > 32) ||
                config.waves.Sum(w => (long)w.count) > 32) return false;
            RCellFinder.TryFindRandomSpotJustOutsideColony(combatSpot, map, out var fallback);
            if (!fallback.IsValid) fallback = combatSpot;
            var combat = new AerialTroopDropRequest
            {
                faction = faction, lordJob = new LordJob_DigitalAngelAssistColony(faction, fallback)
            };
            var medical = new AerialTroopDropRequest
            {
                faction = faction, lordJob = new LordJob_ElectronicAngelDoctor()
            };
            var groups = new List<AerialTroopDropGroup>();
            foreach (var wave in config.waves)
                for (int i = 0; i < wave.count; i++)
                    groups.Add(new AerialTroopDropGroup
                    {
                        center = wave.medical ? doctorSpot : combatSpot,
                        supportType = wave.supportType, request = wave.medical ? medical : combat,
                        maxFlights = maxFlightsPerWave, allowPartial = allowPartial
                    });
            var coordinator = AerialSupportCoordinator.Instance;
            return coordinator != null && coordinator.TryQueueTroopDrops(groups, map, out _, out reason, incident.defName);
        }

        private static IntVec3 TryFindDropSpotNearEnemies(Map map)
        {
            if (map?.attackTargetsCache?.TargetsHostileToColony == null)
                return IntVec3.Invalid;

            var activeThreats = map.attackTargetsCache.TargetsHostileToColony
                .Where(t => t?.Thing != null && t.Thing.Spawned && GenHostility.IsActiveThreatToPlayer(t))
                .ToList();
            if (activeThreats.Count == 0)
                return IntVec3.Invalid;

            IntVec3 enemyPos = activeThreats.RandomElement().Thing.Position;
            IntVec3 colonyCenter = map.Center;
            Vector3 toColony = (colonyCenter - enemyPos).ToVector3();
            if (toColony.sqrMagnitude < 0.01f)
                toColony = new Vector3(Rand.Range(-1f, 1f), 0f, Rand.Range(-1f, 1f));
            toColony.Normalize();
            IntVec3 offsetCenter = (enemyPos.ToVector3() + toColony * DropOffsetFromEnemies).ToIntVec3();
            if (!offsetCenter.InBounds(map))
                offsetCenter = offsetCenter.ClampInsideMap(map);

            if (!DropCellFinder.TryFindDropSpotNear(offsetCenter, map, out IntVec3 result, allowFogged: true, canRoofPunch: true, 10))
                return IntVec3.Invalid;
            return result;
        }
    }
}
