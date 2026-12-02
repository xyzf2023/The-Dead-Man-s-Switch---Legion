using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    public class WorkGiver_DrillingBargeDeepDrill : WorkGiver_Scanner
    {
        private const string DrillingBargeRaceDefName = "DMSL_Mech_DrillingBarge";

        public override PathEndMode PathEndMode => PathEndMode.OnCell;

        // HasJobOnCell 对所有入口统一检查可达性，原版调度器无需再检查一次。
        public override bool AllowUnreachable => true;

        public override Danger MaxPathDanger(Pawn pawn) => Danger.Deadly;

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            if (pawn == null || pawn.def?.defName != DrillingBargeRaceDefName)
                return true;
            if (DMSL_ModSettings.settings?.enableDrillingBargeDeepDrill != true)
                return true;
            Map? map = pawn.Map;
            if (map == null || map.Biome == null || !map.Biome.hasBedrock)
                return true;
            // 仅做地图级快速判断；有无可用目标由正式派工扫描决定，避免提前枚举一次。
            return !HasDrillWork(map);
        }

        public override IEnumerable<IntVec3> PotentialWorkCellsGlobal(Pawn pawn)
        {
            Map? map = pawn?.Map;
            if (map?.Biome?.hasBedrock != true || pawn?.def?.defName != DrillingBargeRaceDefName
                || DMSL_ModSettings.settings?.enableDrillingBargeDeepDrill != true)
                return Array.Empty<IntVec3>();

            var cells = DeepResourceGridTrackerComponent.GetPotentialDrillCells(map);
            return map.GetComponent<DeepResourceGridTrackerComponent>().IncludePendingWorkCells(cells);
        }

        public override bool HasJobOnCell(Pawn pawn, IntVec3 c, bool forced = false)
        {
            if (pawn == null || pawn.def?.defName != DrillingBargeRaceDefName)
                return false;
            Map? map = pawn.Map;
            if (DMSL_ModSettings.settings?.enableDrillingBargeDeepDrill != true
                || map == null || !IsValidStationForPawn(c, map, pawn))
                return false;
            if (!HasDrillWorkAt(c, map, pawn))
                return false;
            if (!pawn.CanReserve(c, 1, -1, null, forced))
                return false;
            return pawn.CanReach(c, PathEndMode.OnCell, MaxPathDanger(pawn));
        }

        internal static bool HasDrillWork(Map map) => DeepResourceGridTrackerComponent.HasAnyDeepResource(map)
            || map.GetComponent<DeepResourceGridTrackerComponent>().HasPendingPortions;

        internal static bool HasDrillWorkAt(IntVec3 center, Map map, Pawn pawn)
        {
            var tracker = map.GetComponent<DeepResourceGridTrackerComponent>();
            return tracker?.HasReadyPortionNear(center, pawn) == true
                || TryGetDeepResource(center, map, out _, out _, out _, applyExclusions: true, pendingTracker: tracker);
        }

        private static bool IsValidStationForPawn(IntVec3 center, Map map, Pawn pawn) =>
            CanDrillAt(center, map) && !center.IsForbidden(pawn) && center.InAllowedArea(pawn);

        internal static bool CanUseDeliveryCenter(IntVec3 center, Map map, Pawn pawn) =>
            IsValidStationForPawn(center, map, pawn)
            && pawn.CanReserve(center, 1, -1, null, false)
            && pawn.CanReach(center, PathEndMode.OnCell, Danger.Deadly);

        public override Job JobOnCell(Pawn pawn, IntVec3 cell, bool forced = false)
        {
            if (pawn == null)
                return null!;
            JobDef? jobDef = DefDatabase<JobDef>.GetNamed("DMSL_Job_DrillingBargeDeepDrill", false);
            if (jobDef == null)
                return null!;
            return JobMaker.MakeJob(jobDef, cell);
        }

        /// <summary>
        /// 包含中心的 21 格内是否有深矿；不计算基岩产物，也不应用驳机排除名单。
        /// </summary>
        public static bool CellHasValuableDeepResource(IntVec3 center, Map map)
        {
            return CellHasValuableDeepResource(center, map, null);
        }

        /// <summary>
        /// 包含中心的 21 格内是否有可开采深矿；对驳机应用 XML 排除名单。
        /// </summary>
        public static bool CellHasValuableDeepResource(IntVec3 center, Map map, Pawn? pawn)
        {
            return TryGetDeepResource(center, map, out _, out _, out _,
                applyExclusions: pawn?.def?.defName == DrillingBargeRaceDefName);
        }

        /// <summary>
        /// 按原版 21 格顺序读取实际深矿，不调用 GetNextResource 的基岩回退。
        /// 保留原有排除语义：第一个深矿被排除时，本次查询失败，不继续选择后面的矿物。
        /// </summary>
        public static bool TryGetDeepResource(IntVec3 center, Map map, out ThingDef resourceDef,
            out int countPresent, out IntVec3 resourceCell, bool applyExclusions = true) =>
            TryGetDeepResource(center, map, out resourceDef, out countPresent, out resourceCell, applyExclusions, null);

        internal static bool TryGetDeepResource(IntVec3 center, Map map, out ThingDef resourceDef,
            out int countPresent, out IntVec3 resourceCell, bool applyExclusions, DeepResourceGridTrackerComponent? pendingTracker)
        {
            resourceDef = null!;
            countPresent = 0;
            resourceCell = IntVec3.Invalid;
            if (map?.deepResourceGrid == null || !center.InBounds(map))
                return false;

            for (int i = 0; i < DeepDrillUtility.NumCellsToScan; i++)
            {
                IntVec3 c = center + GenRadial.RadialPattern[i];
                if (!c.InBounds(map))
                    continue;
                int count = map.deepResourceGrid.CountAt(c);
                if (count <= 0)
                    continue;
                ThingDef? def = map.deepResourceGrid.ThingDefAt(c);
                if (def == null)
                    continue;
                if (applyExclusions && CompDrillingBargeDeepResourceOverlay.IsExcludedDeepResource(def))
                    return false;
                // 现有批次交完之前，不再为同一矿格开新批次。
                if (pendingTracker?.HasPendingPortionAt(c) == true)
                    continue;

                resourceDef = def;
                countPresent = count;
                resourceCell = c;
                return true;
            }
            return false;
        }

        /// <summary>检查钻井站位的边界、通行和地形承载条件，使用缓存时也必须复核。</summary>
        internal static bool CanDrillAt(IntVec3 cell, Map map)
        {
            if (map?.Biome == null || !map.Biome.hasBedrock || !cell.InBounds(map) || !cell.Walkable(map))
                return false;
            TerrainAffordanceDef? affordance = ThingDefOf.DeepDrill?.terrainAffordanceNeeded;
            return affordance == null || cell.GetAffordances(map).Contains(affordance);
        }
    }
}
