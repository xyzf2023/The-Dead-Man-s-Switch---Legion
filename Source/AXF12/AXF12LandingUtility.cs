using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS_Legion.AXF12
{
    public static class AXF12LandingUtility
    {
        /// <summary>完整转移原实例；转移回调在移除之后抛异常时，将尚未被接管的内容放回来源。</summary>
        internal static bool TryTransferPreservingSource(Thing thing, ThingOwner source, ThingOwner destination)
        {
            try
            {
                return source.TryTransferToContainer(thing, destination, false);
            }
            catch (Exception ex)
            {
                if (!destination.Contains(thing)) throw;
                Log.Warning($"[DMS_Legion][AXF12] {thing.ThingID} 已完成容器交接，后续回调异常：{ex}");
                return true;
            }
            finally
            {
                if (!thing.Destroyed && !thing.Spawned && thing.holdingOwner == null
                    && !source.Contains(thing) && !destination.Contains(thing))
                {
                    if (!source.TryAdd(thing, false))
                        Log.Error($"[DMS_Legion][AXF12] 无法把 {thing.ThingID} 退回来源容器。");
                }
            }
        }

        public static bool IsLoadedMap(Map? map) =>
            map != null && Find.Maps.Contains(map) && map.Parent != null && map.Parent.Map == map;

        public static bool TryFindLandingCell(Map map, IntVec3 desired, ThingDef shuttleDef, out IntVec3 result,
            Rot4? rotation = null)
        {
            result = IntVec3.Invalid;
            if (!IsLoadedMap(map) || shuttleDef == null)
            {
                return false;
            }

            Rot4 landingRotation = rotation.HasValue && rotation.Value.IsValid
                ? rotation.Value : shuttleDef.defaultPlacingRot;
            if (!desired.IsValid || !desired.InBounds(map))
            {
                desired = map.Center;
            }

            if (CanLandAt(desired, map, shuttleDef, landingRotation))
            {
                result = desired;
                return true;
            }

            foreach (IntVec3 cell in GenRadial.RadialCellsAround(desired, 20f, true))
            {
                if (!cell.InBounds(map))
                {
                    continue;
                }

                if (CanLandAt(cell, map, shuttleDef, landingRotation))
                {
                    result = cell;
                    return true;
                }
            }

            // 原停机点附近受阻时搜索全图，绝不把未通过校验的地图中心当成落点。
            for (int z = 0; z < map.Size.z; z++)
            {
                for (int x = 0; x < map.Size.x; x++)
                {
                    var cell = new IntVec3(x, 0, z);
                    if (CanLandAt(cell, map, shuttleDef, landingRotation))
                    {
                        result = cell;
                        return true;
                    }
                }
            }
            return false;
        }

        public static AcceptanceReport ShuttleCanLandHere(LocalTargetInfo target, Map map, ThingDef? shuttleDef = null, Rot4? rot = null)
        {
            TaggedString taggedString = "CannotCallShuttle".Translate() + ": ";
            if (map == null || !target.IsValid)
            {
                return new AcceptanceReport(taggedString + "MessageTransportPodsDestinationIsInvalid".Translate().CapitalizeFirst());
            }

            shuttleDef ??= ThingDefOf.Shuttle;

            if (!rot.HasValue)
            {
                rot = shuttleDef.defaultPlacingRot;
            }

            foreach (IntVec3 item in GenAdj.OccupiedRect(target.Cell, rot.Value, shuttleDef.size))
            {
                string? reportFromCell = GetReportFromCell(item, map, interactionSpot: false, shuttleDef);
                if (reportFromCell != null)
                {
                    return new AcceptanceReport(taggedString + reportFromCell);
                }
            }

            string? reportFromCell2 = GetReportFromCell(ThingUtility.InteractionCellWhenAt(shuttleDef, target.Cell, rot.Value, map), map, interactionSpot: true, shuttleDef);
            if (reportFromCell2 != null)
            {
                return new AcceptanceReport(taggedString + reportFromCell2);
            }

            return AcceptanceReport.WasAccepted;
        }

        // 全图查找时只判定，不为每个失败候选格创建翻译文本。
        private static bool CanLandAt(IntVec3 cell, Map map, ThingDef shuttleDef, Rot4 rotation)
        {
            foreach (IntVec3 occupied in GenAdj.OccupiedRect(cell, rotation, shuttleDef.size))
            {
                if (GetReportFromCell(occupied, map, false, shuttleDef, false) != null) return false;
            }
            return GetReportFromCell(ThingUtility.InteractionCellWhenAt(shuttleDef, cell, rotation, map),
                map, true, shuttleDef, false) == null;
        }

        private static string? GetReportFromCell(IntVec3 cell, Map map, bool interactionSpot, ThingDef shuttleDef, bool report = true)
        {
            if (!cell.InBounds(map))
            {
                return report ? (string)"OutOfBounds".Translate().CapitalizeFirst() : string.Empty;
            }

            if (cell.Fogged(map))
            {
                return report ? (string)"ShuttleCannotLand_Fogged".Translate().CapitalizeFirst() : string.Empty;
            }

            if (!cell.Walkable(map))
            {
                return report ? (string)"ShuttleCannotLand_Unwalkable".Translate().CapitalizeFirst() : string.Empty;
            }

            if (!cell.GetAffordances(map).Contains(shuttleDef.terrainAffordanceNeeded))
            {
                return report ? (string)"ShuttleCannotLand_Unaffordable".Translate(shuttleDef.label).CapitalizeFirst() : string.Empty;
            }

            RoofDef roof = cell.GetRoof(map);
            if (roof != null && (roof.isNatural || roof.isThickRoof))
            {
                return report ? (string)"MessageTransportPodsDestinationIsInvalid".Translate().CapitalizeFirst() : string.Empty;
            }

            List<Thing> thingList = cell.GetThingList(map);
            for (int i = 0; i < thingList.Count; i++)
            {
                Thing thing = thingList[i];
                if (thing is IActiveTransporter || thing is Skyfaller ||
                    (thing.def.category == ThingCategory.Building && thing.def.building?.isPowerConduit != true))
                {
                    return report ? (string)"BlockedBy".Translate(thing).CapitalizeFirst() : string.Empty;
                }

                if (!interactionSpot && thing.def.category == ThingCategory.Item)
                {
                    return report ? (string)"BlockedBy".Translate(thing).CapitalizeFirst() : string.Empty;
                }

                PlantProperties plant = thing.def.plant;
                if (plant != null && plant.IsTree)
                {
                    return report ? (string)"BlockedBy".Translate(thing).CapitalizeFirst() : string.Empty;
                }
            }

            return null;
        }
    }

    /// <summary>原版 Impact 在 SpawnThings 之后会销毁未放置成功的剩余物体，AXF-12 必须先回收。</summary>
    [HarmonyPatch(typeof(Skyfaller), "SpawnThings")]
    public static class AXF12Landing_SpawnThings_Patch
    {
        public static void Prefix(Skyfaller __instance, out int __state)
        {
            __state = 0;
            if (__instance.def?.defName != "DMSL_AXF12_OffsetConfigIncoming") return;
            var shuttle = __instance.innerContainer.FirstOrDefault(t => t.def.defName == "DMSL_AXF12_OffsetConfig");
            __state = shuttle?.TryGetComp<Comp_AXF12ReconLaunch>()?.FailedReturnLandingAttempts ?? 0;
        }

        public static void Postfix(Skyfaller __instance, int __state)
        {
            if (__instance.def?.defName != "DMSL_AXF12_OffsetConfigIncoming"
                || __instance.innerContainer.Count == 0)
                return;

            Thing? shuttle = __instance.innerContainer.FirstOrDefault(t => t.def.defName == "DMSL_AXF12_OffsetConfig");
            if (shuttle == null) return;

            var contents = new ActiveTransporterInfo { sentTransporterDef = shuttle.def };
            var pending = AXF12InterceptCache.GetOrCreate().QueueLanding(
                new List<ActiveTransporterInfo> { contents }, __instance.Map, __instance.Map.Tile,
                __instance.Position, shuttle.TryGetComp<CompShuttle>()?.Props.shipDef?.defName ?? "DMSL_AXF12_OffsetConfig",
                originRotation: shuttle.Rotation);
            // 入场动画已承担过拦截伤害，重试不能再扣一次。延迟重试也避免同 tick 再入场。
            pending.EndTick = Find.TickManager.TicksGame + 600;
            pending.FailedLandingAttempts = Math.Min(AXF12InterceptCache.LandingAttemptsBeforeCaravan - 1,
                Math.Max(0, __state)) + 1;
            if (!AXF12LandingUtility.TryTransferPreservingSource(shuttle, __instance.innerContainer, contents.innerContainer))
                throw new InvalidOperationException("AXF-12 船体接管失败，阻止原版销毁内容。");
            // 船体已在目标容器，只为原版运输记录登记引用，不再进行有风险的跨容器移除。
            contents.SetShuttle(shuttle);
            foreach (Thing thing in __instance.innerContainer.ToList())
            {
                if (!AXF12LandingUtility.TryTransferPreservingSource(thing, __instance.innerContainer, contents.innerContainer))
                    throw new InvalidOperationException("AXF-12 着陆残留物接管失败，阻止原版销毁内容。");
            }
            Log.Warning($"[DMS_Legion][AXF12] {shuttle.ThingID} 入场时未能放置，已保留飞机与内容并安排重试。");
        }
    }
}
