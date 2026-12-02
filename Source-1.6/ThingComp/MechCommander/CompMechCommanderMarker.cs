using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 机械师身份与带宽/控制组标记组件。挂载此组件的机械体被游戏视为机械师，
    /// 拥有 Pawn_MechanitorTracker 与 Pawn_RelationsTracker，并提供额外带宽与控制组。
    /// </summary>
    public class CompMechCommanderMarker : ThingComp
    {
        public CompProperties_MechCommanderMarker Props => (CompProperties_MechCommanderMarker)props;

        public static bool PawnHasMarker(Pawn pawn)
        {
            return pawn != null && !pawn.Destroyed && pawn.GetComp<CompMechCommanderMarker>() != null;
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (parent is Pawn p)
            {
                if (p.mechanitor != null)
                {
                    p.mechanitor.Notify_BandwidthChanged();
                    AccessTools.Method(typeof(Pawn_MechanitorTracker), "Notify_ControlGroupAmountMayChanged")
                        ?.Invoke(p.mechanitor, null);
                }
            }
        }
    }
}
