using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace DMS_Legion.AXF12
{
    [HarmonyPatch(typeof(TravellingTransporters), "DoArrivalAction")]
    public static class AXF12TravellingTransporters_DoArrivalAction_Patch
    {
        private static readonly AccessTools.FieldRef<TravellingTransporters, List<ActiveTransporterInfo>> TransportersField =
            AccessTools.FieldRefAccess<TravellingTransporters, List<ActiveTransporterInfo>>("transporters");
        private static readonly AccessTools.FieldRef<TravellingTransporters, bool> ArrivedField =
            AccessTools.FieldRefAccess<TravellingTransporters, bool>("arrived");

        public static bool Prefix(TravellingTransporters __instance)
        {
            if (__instance.def?.defName != "DMSL_AXF12_OffsetConfig_Traveling")
            {
                return true;
            }

            var transporters = TransportersField(__instance);
            if (transporters == null)
            {
                return true;
            }

            var action = __instance.arrivalAction;
            if (action is TransportersArrivalAction_AXF12Return || action is TransportersArrivalAction_AXF12Intercept)
            {
                // 绕过原版“捕获异常后仍 Clear 并 Destroy”的路径，接管失败时保留世界对象。
                try
                {
                    action.Arrived(transporters, __instance.destinationTile);
                    FinishTransfer(__instance, transporters);
                }
                catch (Exception ex)
                {
                    ArrivedField(__instance) = false;
                    Log.ErrorOnce($"[DMS_Legion][AXF12] 返航内容接管失败，保留飞行对象重试：{ex}", __instance.GetHashCode());
                }
                return false;
            }

            PlanetTile originTile;
            IntVec3 originCell;
            Rot4 originRotation;
            string shipDefName;
            int loiterTicks;
            var comp = __instance.GetComponent<WorldObjectComp_AXF12ReconTravel>();
            if (action is TransportersArrivalAction_AXF12Bombing bombingAction)
            {
                originTile = bombingAction.OriginTile;
                originCell = bombingAction.OriginCell;
                originRotation = bombingAction.OriginRotation;
                shipDefName = bombingAction.TransportShipDefName;
                loiterTicks = bombingAction.RequiredLoiterTicks;
            }
            else if (action is TransportersArrivalAction_AXF12Recon reconAction)
            {
                originTile = reconAction.OriginTile;
                originCell = reconAction.OriginCell;
                originRotation = reconAction.OriginRotation;
                shipDefName = reconAction.TransportShipDefName;
                loiterTicks = comp?.Props.loiterTicks ?? 1200;
            }
            else
            {
                return true;
            }

            // 返航状态必须先于侦察生成地图、关系变化和轰炸调度生效。
            if (comp != null)
            {
                comp.BeginLoiter(originTile, originCell, shipDefName, loiterTicks, originRotation);
                __instance.arrivalAction = null;
            }
            else
            {
                AXF12InterceptCache.GetOrCreate().QueueLanding(transporters, null, originTile, originCell, shipDefName,
                    originRotation: originRotation);
                FinishTransfer(__instance, transporters);
                Log.Warning("[DMS_Legion][AXF12] 飞行对象缺少返航组件，已转入安全返航队列。");
                return false;
            }

            try
            {
                action.Arrived(transporters, __instance.destinationTile);
            }
            catch (Exception ex)
            {
                Log.Error($"[DMS_Legion][AXF12] 任务执行异常，飞机仍将按计划返航：{ex}");
            }
            return false;
        }

        private static void FinishTransfer(TravellingTransporters travelling, List<ActiveTransporterInfo> transporters)
        {
            travelling.arrivalAction = null;
            transporters.Clear();
            travelling.Destroy();
        }
    }

    [HarmonyPatch(typeof(WorldObject), "Draw")]
    public static class AXF12WorldObject_Draw_Patch
    {
        public static bool Prefix(WorldObject __instance)
        {
            if (__instance is TravellingTransporters transporters &&
                transporters.def?.defName == "DMSL_AXF12_OffsetConfig_Traveling")
            {
                var comp = transporters.GetComponent<WorldObjectComp_AXF12ReconTravel>();
                if (comp != null && comp.Hidden)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
