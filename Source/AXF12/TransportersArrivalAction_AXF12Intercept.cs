using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace DMS_Legion.AXF12
{
    /// <summary>随离场动画存档的拦截任务，避免跨 tick 的全局标记串到其他飞机。</summary>
    public class TransportersArrivalAction_AXF12Intercept : TransportersArrivalAction
    {
        private Map? originMap;
        private Map? targetMap;
        private PlanetTile originTile = PlanetTile.Invalid;
        private IntVec3 originCell = IntVec3.Invalid;
        private Rot4 originRotation = Rot4.Invalid;
        private string transportShipDefName = "DMSL_AXF12_OffsetConfig";

        // 拦截在缓存中结算，不需要为抵达位置生成地图。
        public override bool GeneratesMap => false;

        public TransportersArrivalAction_AXF12Intercept()
        {
        }

        public TransportersArrivalAction_AXF12Intercept(Map originMap, IntVec3 originCell,
            Map targetMap, string transportShipDefName, Rot4? originRotation = null)
        {
            this.originMap = originMap;
            originTile = originMap.Tile;
            this.originCell = originCell;
            this.originRotation = originRotation ?? Rot4.Invalid;
            this.targetMap = targetMap;
            this.transportShipDefName = transportShipDefName;
        }

        public AXF12InterceptCacheEntry CreateEntry(List<ActiveTransporterInfo> transporters)
        {
            int remainingTicks = targetMap?.GetComponent<DMS_Legion.AerialRaid.AerialRaidComponents.AerialRaidPrePhaseComponent>()
                ?.GetRemainingTicks() ?? 0;
            bool hasRaid = AXF12LandingUtility.IsLoadedMap(targetMap)
                && DMS_Legion.AerialRaid.AerialRaidCancellationUtility.HasCancelableRaid(targetMap!);
            int delayTicks = hasRaid ? Math.Max(0, (int)Math.Ceiling((remainingTicks - 600) / 2.0)) : 600;
            return new AXF12InterceptCacheEntry
            {
                Transporters = new List<ActiveTransporterInfo>(transporters),
                OriginMap = originMap,
                OriginTile = originTile,
                OriginCell = originCell,
                OriginRotation = originRotation,
                TargetMap = targetMap,
                EndTick = Find.TickManager.TicksGame + delayTicks,
                TransportShipDefName = transportShipDefName
            };
        }

        // 若离图补丁没有接管，原版生成的飞行世界对象仍能完成同一个拦截任务。
        public override void Arrived(List<ActiveTransporterInfo> transporters, PlanetTile tile)
        {
            AXF12InterceptCache.GetOrCreate().AddEntry(CreateEntry(transporters));
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref originMap, "originMap");
            Scribe_References.Look(ref targetMap, "targetMap");
            Scribe_Values.Look(ref originTile, "originTile", PlanetTile.Invalid);
            Scribe_Values.Look(ref originCell, "originCell", IntVec3.Invalid);
            Scribe_Values.Look(ref originRotation, "originRotation", Rot4.Invalid);
            Scribe_Values.Look(ref transportShipDefName, "transportShipDefName", "DMSL_AXF12_OffsetConfig");
        }
    }
}
