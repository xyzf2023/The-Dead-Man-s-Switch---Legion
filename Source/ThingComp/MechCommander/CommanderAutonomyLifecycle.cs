using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS_Legion
{
    internal static class CommanderAutonomyLifecycle
    {
        internal static bool HasAssignment(Pawn owner, Pawn subject)
        {
            // GetControlGroup 会过滤培育中的机械体，清理关系时必须读取原始分组登记。
            return owner.mechanitor?.controlGroups?.Any(group =>
                group.AssignedMechs.Any(assigned => assigned.pawn == subject)) == true;
        }

        internal static void ClearExternalOverseers(Pawn pawn)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(pawn) || pawn.relations == null
                || Scribe.mode != LoadSaveMode.Inactive) return;
            // 复制后修改；不得用已被过滤为 null 的 GetOverseer 查询旧上级。
            foreach (DirectPawnRelation relation in pawn.relations.DirectRelations.ToArray())
            {
                if (relation.def != PawnRelationDefOf.Overseer) continue;
                Pawn other = relation.otherPawn;
                if (other == null) continue;
                bool controlsOther = HasAssignment(pawn, other);
                bool otherControlsPawn = HasAssignment(other, pawn);
                // 与机械族机械师一致：必须有明确的外部控制组登记才清理，不猜测无方向关系。
                if (!otherControlsPawn) continue;
                // 异常互控时保留下属方向的关系，只删除外部控制组中对本体的登记。
                if (!controlsOther)
                    other.relations?.TryRemoveDirectRelation(PawnRelationDefOf.Overseer, pawn);
                other.mechanitor?.UnassignPawnFromAnyControlGroup(pawn);
                other.mechanitor?.Notify_BandwidthChanged();
            }
        }
    }

    /// <summary>生命周期只排队，安全 Update 中统一刷新；暂停也生效。</summary>
    public sealed class GameComponent_CommanderAutonomy : GameComponent
    {
        private bool? lastEnabled;
        private readonly HashSet<Pawn> pending = new HashSet<Pawn>();
        public GameComponent_CommanderAutonomy(Game game) { }

        internal static void Queue(Pawn? pawn)
        {
            if (pawn != null && !pawn.Destroyed && !pawn.Discarded)
                Current.Game?.GetComponent<GameComponent_CommanderAutonomy>()?.pending.Add(pawn);
        }

        public override void GameComponentUpdate()
        {
            if (Scribe.mode != LoadSaveMode.Inactive || LongEventHandler.AnyEventNowOrWaiting
                || Current.ProgramState != ProgramState.Playing) return;
            bool enabled = DMSL_ModSettings.settings?.enableCommanderAutonomy == true;
            bool settingsChanged = lastEnabled != enabled;
            // PawnsFinder 使用可复用临时列表，回调可能再次查询，必须先复制。
            List<Pawn>? pawns = settingsChanged ? PawnsFinder.AllMapsWorldAndTemporary_Alive.ToList() : null;
            if (pawns != null)
                foreach (Pawn pawn in pawns)
                    if (pawn.TryGetComp<CompMechCommanderMarker>() != null) pending.Add(pawn);
            foreach (Pawn pawn in pending.ToArray())
            {
                pending.Remove(pawn);
                if (pawn.Destroyed || pawn.Discarded || pawn.Dead) continue;
                try { pawn.TryGetComp<CompMechCommanderMarker>()?.RefreshAutonomy(force: true); }
                catch { pending.Add(pawn); throw; }
            }
            // 清除异常存档中只有控制组、没有关系的残留登记，避免继续占用带宽。
            if (enabled && pawns != null)
            {
                foreach (Pawn owner in pawns)
                {
                    if (owner.mechanitor?.controlGroups == null) continue;
                    bool changed = false;
                    foreach (MechanitorControlGroup group in owner.mechanitor.controlGroups)
                        foreach (AssignedMech assigned in group.AssignedMechs.ToArray())
                            if (CommanderAutonomyUtility.IsAutonomous(assigned.pawn))
                                changed |= group.TryUnassign(assigned.pawn);
                    if (changed) owner.mechanitor.Notify_BandwidthChanged();
                }
            }
            lastEnabled = enabled;
        }
    }

    [HarmonyPatch(typeof(MechanitorUtility), nameof(MechanitorUtility.CanControlMech))]
    internal static class CommanderAutonomy_PreventControl
    {
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void Postfix(Pawn mech, ref AcceptanceReport __result)
        {
            if (CommanderAutonomyUtility.IsAutonomous(mech))
                __result = "DMSL_Commander_CannotControlAutonomous".Translate().ToString();
        }
    }

    [HarmonyPatch(typeof(Pawn_RelationsTracker), nameof(Pawn_RelationsTracker.AddDirectRelation))]
    internal static class CommanderAutonomy_PreventOverseerRelation
    {
        static bool Prefix(Pawn ___pawn, PawnRelationDef def, Pawn otherPawn)
        {
            if (def != PawnRelationDefOf.Overseer) return true;
            // 原版关系创建以第一个机械师为控制者。指挥官仍可给普通下属建立关系。
            return !CommanderAutonomyUtility.IsAutonomous(otherPawn);
        }
    }

    [HarmonyPatch(typeof(MechanitorControlGroup), nameof(MechanitorControlGroup.Assign))]
    internal static class CommanderAutonomy_PreventGroupAssignment
    {
        static bool Prefix(Pawn pawn) => !CommanderAutonomyUtility.IsAutonomous(pawn);
    }

    [HarmonyPatch(typeof(Pawn_MechanitorTracker), nameof(Pawn_MechanitorTracker.AssignPawnControlGroup))]
    internal static class CommanderAutonomy_PreventTrackerAssignment
    {
        static bool Prefix(Pawn pawn) => !CommanderAutonomyUtility.IsAutonomous(pawn);
    }

    [HarmonyPatch(typeof(Designator_MechControlGroup), nameof(Designator_MechControlGroup.CanDesignateThing))]
    internal static class CommanderAutonomy_PreventDesignator
    {
        static bool Prefix(Thing t, ref AcceptanceReport __result)
        {
            if (t is not Pawn pawn || !CommanderAutonomyUtility.IsAutonomous(pawn)) return true;
            __result = "DMSL_Commander_CannotControlAutonomous".Translate().ToString();
            return false;
        }
    }

    [HarmonyPatch]
    internal static class CommanderAutonomy_Products
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Bill_ProductionMech), nameof(Bill_ProductionMech.CreateProducts));
            yield return AccessTools.Method(typeof(Bill_ResurrectMech), nameof(Bill_ResurrectMech.CreateProducts));
        }

        static void Postfix(Thing __result)
        {
            if (__result is Pawn pawn) CommanderAutonomyLifecycle.ClearExternalOverseers(pawn);
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.SetFaction))]
    internal static class CommanderAutonomy_Faction
    {
        static void Postfix(Pawn __instance)
        {
            if (__instance.TryGetComp<CompMechCommanderMarker>() != null)
                GameComponent_CommanderAutonomy.Queue(__instance);
        }
    }
}
