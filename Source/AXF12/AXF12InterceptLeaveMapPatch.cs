using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace DMS_Legion.AXF12
{
    /// <summary>只接管本架飞机携带的拦截任务；先持久化接管内容，再销毁离场动画。</summary>
    [HarmonyPatch(typeof(FlyShipLeaving), "LeaveMap")]
    public static class AXF12InterceptLeaveMapPatch
    {
        private static readonly AccessTools.FieldRef<FlyShipLeaving, bool> AlreadyLeftField =
            AccessTools.FieldRefAccess<FlyShipLeaving, bool>("alreadyLeft");

        public static bool Prefix(FlyShipLeaving __instance)
        {
            if (__instance.arrivalAction is not TransportersArrivalAction_AXF12Intercept action
                || __instance.worldObjectDef?.defName != "DMSL_AXF12_OffsetConfig_Traveling"
                || AlreadyLeftField(__instance) || !__instance.createWorldObject)
            {
                return true;
            }

            Map map = __instance.Map;
            if (map == null || __instance.Contents == null)
            {
                return true;
            }

            var leaving = map.listerThings.ThingsInGroup(ThingRequestGroup.ActiveTransporter)
                .OfType<FlyShipLeaving>()
                .Where(t => (t == __instance || (__instance.groupID >= 0 && t.groupID == __instance.groupID))
                    && t.worldObjectDef == __instance.worldObjectDef
                    && t.arrivalAction is TransportersArrivalAction_AXF12Intercept
                    && !AlreadyLeftField(t) && t.createWorldObject && t.Contents != null)
                .ToList();
            var contents = new List<ActiveTransporterInfo>();
            foreach (FlyShipLeaving ship in leaving)
            {
                contents.Add(ship.Contents);
                foreach (Pawn pawn in ship.Contents.innerContainer.OfType<Pawn>().ToList())
                {
                    if (!pawn.IsWorldPawn())
                    {
                        pawn.ExitMap(false, Rot4.Invalid);
                    }
                }
            }

            AXF12InterceptCache.GetOrCreate().AddEntry(action.CreateEntry(contents));
            foreach (FlyShipLeaving ship in leaving)
            {
                AlreadyLeftField(ship) = true;
                ship.Contents = null;
                ship.Destroy(DestroyMode.Vanish);
            }

            var lord = TransporterUtility.FindLord(__instance.groupID, map);
            if (lord != null)
            {
                map.lordManager.RemoveLord(lord);
            }
            return false;
        }
    }
}
