using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    /// <summary>自律资格及个人行为的统一查询入口；关系清理由安全生命周期执行。</summary>
    internal static class CommanderAutonomyUtility
    {
        internal static bool IsAutonomous(Pawn? pawn) =>
            DMSL_ModSettings.settings?.enableCommanderAutonomy == true
            && ModsConfig.BiotechActive && pawn != null && !pawn.Destroyed && !pawn.Dead
            && pawn.IsColonyMech && CompMechCommanderMarker.PawnHasMarker(pawn);

        // Overseer 是双向关系，必须用控制组确认上级，避免将下属误认为监管者。
        internal static Pawn? FindOverseer(Pawn pawn)
        {
            if (pawn.relations == null) return null;
            foreach (DirectPawnRelation relation in pawn.relations.DirectRelations)
            {
                Pawn candidate = relation.otherPawn;
                if (relation.def == PawnRelationDefOf.Overseer && candidate != pawn
                    && candidate != null && !candidate.Destroyed && !candidate.Dead
                    && CommanderAutonomyLifecycle.HasAssignment(candidate, pawn))
                    return candidate;
            }
            return null;
        }

        internal static MechanitorControlGroup? GetGroup(Pawn pawn) =>
            FindOverseer(pawn)?.mechanitor?.GetControlGroup(pawn);

        internal static MechWorkModeDef GetWorkMode(Pawn pawn) =>
            pawn.GetComp<CompMechCommanderMarker>()?.PersonalWorkMode ?? MechWorkModeDefOf.Work;

        internal static FloatRange GetRechargeThresholds(Pawn pawn) =>
            pawn.GetComp<CompMechCommanderMarker>()?.PersonalRechargeThresholds
            ?? MechanitorControlGroup.DefaultMechRechargeThresholds;
    }

    [HarmonyPatch(typeof(CompOverseerSubject), nameof(CompOverseerSubject.State), MethodType.Getter)]
    internal static class CommanderAutonomy_State
    {
        static bool Prefix(CompOverseerSubject __instance, ref OverseerSubjectState __result)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(__instance.Parent)) return true;
            __result = OverseerSubjectState.Overseen;
            return false;
        }
    }

    [HarmonyPatch(typeof(CompOverseerSubject), nameof(CompOverseerSubject.CompInspectStringExtra))]
    internal static class CommanderAutonomy_Inspect
    {
        static bool Prefix(CompOverseerSubject __instance, ref string? __result)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(__instance.Parent)) return true;
            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(MechanitorUtility), nameof(MechanitorUtility.GetOverseer))]
    internal static class CommanderAutonomy_Overseer
    {
        static bool Prefix(Pawn pawn, ref Pawn? __result)
        {
            if (!ModsConfig.BiotechActive || !CompMechCommanderMarker.PawnHasMarker(pawn)) return true;
            __result = CommanderAutonomyUtility.IsAutonomous(pawn)
                ? null : CommanderAutonomyUtility.FindOverseer(pawn);
            return false;
        }
    }

    [HarmonyPatch(typeof(MechanitorUtility), nameof(MechanitorUtility.CanDraftMech))]
    internal static class CommanderAutonomy_CanDraft
    {
        static bool Prefix(Pawn mech, ref AcceptanceReport __result)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(mech)) return true;
            __result = mech.needs?.energy?.IsLowEnergySelfShutdown == true
                ? new AcceptanceReport("IsLowEnergySelfShutdown".Translate(mech.Named("PAWN")))
                : (AcceptanceReport)true;
            return false;
        }
    }

    // 原版遗弃和强制失控通过此私有属性读取关系，绕过 GetOverseer 扩展方法。
    // 自律单位没有上级；实际旧关系统一交由生命周期清理，不能误删下属关系。
    [HarmonyPatch(typeof(CompOverseerSubject), "Overseer", MethodType.Getter)]
    internal static class CommanderAutonomy_SubjectOverseer
    {
        static bool Prefix(CompOverseerSubject __instance, ref Pawn? __result)
        {
            if (!ModsConfig.BiotechActive || !CompMechCommanderMarker.PawnHasMarker(__instance.Parent)) return true;
            __result = CommanderAutonomyUtility.IsAutonomous(__instance.Parent)
                ? null : CommanderAutonomyUtility.FindOverseer(__instance.Parent);
            return false;
        }
    }

    /// <summary>原版机械体管理表仅为有监管者的玩家机械体显示自动维修开关。</summary>
    [HarmonyPatch(typeof(PawnColumnWorker_AutoRepair), nameof(PawnColumnWorker_AutoRepair.DoCell))]
    internal static class CommanderAutonomy_AutoRepairColumn
    {
        static bool Prefix(PawnColumnWorker_AutoRepair __instance, Rect rect, Pawn pawn)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(pawn) || pawn.GetOverseer() != null)
                return true;
            CompMechRepairable? repairable = pawn.TryGetComp<CompMechRepairable>();
            if (repairable == null) return true;
            rect.xMin += (rect.width - 24f) / 2f;
            rect.yMin += (rect.height - 24f) / 2f;
            Widgets.Checkbox(rect.position, ref repairable.autoRepair, 24f,
                disabled: false, __instance.def.paintable);
            return false;
        }
    }

    /// <summary>无监管者时仍使用原版活动区选择器和 playerSettings 存档数据。</summary>
    [HarmonyPatch(typeof(PawnColumnWorker_AllowedArea), nameof(PawnColumnWorker_AllowedArea.DoCell))]
    internal static class CommanderAutonomy_AllowedAreaColumn
    {
        static bool Prefix(Rect rect, Pawn pawn)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(pawn) || pawn.GetOverseer() != null
                || pawn.playerSettings == null || !pawn.playerSettings.SupportsAllowedAreas
                || (pawn.IsMutant && !pawn.mutant.Def.respectsAllowedArea))
                return true;
            AreaAllowedGUI.DoAllowedAreaSelectors(rect, pawn);
            return false;
        }
    }

    /// <summary>仅移除没有实际监管者时的无效选择按钮，保留既有监管关系的入口。</summary>
    [HarmonyPatch(typeof(MechanitorUtility), nameof(MechanitorUtility.GetMechGizmos))]
    internal static class CommanderAutonomy_SelectOverseerGizmo
    {
        static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Pawn mech)
        {
            bool hideOverseer = CommanderAutonomyUtility.IsAutonomous(mech)
                && mech.GetOverseer() == null;
            foreach (Gizmo gizmo in __result)
            {
                if (hideOverseer && gizmo is Command_Action command
                    && command.defaultLabel == "CommandSelectOverseer".Translate())
                    continue;
                yield return gizmo;
            }
        }
    }

    [HarmonyPatch(typeof(Pawn_DraftController), nameof(Pawn_DraftController.ShowDraftGizmo), MethodType.Getter)]
    internal static class CommanderAutonomy_DraftGizmo
    {
        static void Postfix(Pawn_DraftController __instance, ref bool __result)
        {
            if (CommanderAutonomyUtility.IsAutonomous(__instance.pawn)) __result = true;
        }
    }

    [HarmonyPatch(typeof(MechanitorUtility), nameof(MechanitorUtility.GetMechWorkMode))]
    internal static class CommanderAutonomy_WorkMode
    {
        static bool Prefix(Pawn pawn, ref MechWorkModeDef __result)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(pawn)) return true;
            __result = CommanderAutonomyUtility.GetWorkMode(pawn);
            return false;
        }
    }

    // 原版思维树有直接查询关系的入口，不能只补丁 GetMechWorkMode。
    [HarmonyPatch(typeof(ThinkNode_ConditionalWorkMode), "Satisfied")]
    internal static class CommanderAutonomy_WorkModeThinkNode
    {
        static bool Prefix(ThinkNode_ConditionalWorkMode __instance, Pawn pawn, ref bool __result)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(pawn)) return true;
            __result = CommanderAutonomyUtility.GetWorkMode(pawn) == __instance.workMode;
            return false;
        }
    }

    [HarmonyPatch(typeof(ThinkNode_ConditionalWorkModeTag), "Satisfied")]
    internal static class CommanderAutonomy_WorkModeTag
    {
        static bool Prefix(ThinkNode_ConditionalWorkModeTag __instance, Pawn pawn, ref bool __result)
        {
            if (!ModsConfig.BiotechActive || !CompMechCommanderMarker.PawnHasMarker(pawn)) return true;
            MechanitorControlGroup? group = CommanderAutonomyUtility.IsAutonomous(pawn)
                ? null : CommanderAutonomyUtility.GetGroup(pawn);
            __result = group != null && group.GetTag(pawn) == __instance.tag;
            return false;
        }
    }

    [HarmonyPatch(typeof(JobGiver_WanderControlGroupTarget), "Target")]
    internal static class CommanderAutonomy_WanderTarget
    {
        static bool Prefix(Pawn pawn, ref GlobalTargetInfo __result)
        {
            if (!ModsConfig.BiotechActive || !CompMechCommanderMarker.PawnHasMarker(pawn)) return true;
            __result = CommanderAutonomyUtility.IsAutonomous(pawn)
                ? GlobalTargetInfo.Invalid
                : CommanderAutonomyUtility.GetGroup(pawn)?.Target ?? GlobalTargetInfo.Invalid;
            return false;
        }
    }

    [HarmonyPatch(typeof(JobGiver_AIDefendOverseer), "GetDefendee")]
    internal static class CommanderAutonomy_Defendee
    {
        static bool Prefix(Pawn pawn, ref Pawn? __result)
        {
            if (!ModsConfig.BiotechActive || !CompMechCommanderMarker.PawnHasMarker(pawn)) return true;
            __result = CommanderAutonomyUtility.IsAutonomous(pawn)
                ? null : CommanderAutonomyUtility.FindOverseer(pawn);
            return false;
        }
    }

    /// <summary>自律指挥官允许由任意玩家机械师拆解，复用原版确认窗口与任务。</summary>
    [HarmonyPatch(typeof(FloatMenuOptionProvider_Mechanitor),
        nameof(FloatMenuOptionProvider_Mechanitor.GetOptionsFor),
        new System.Type[] { typeof(Pawn), typeof(FloatMenuContext) })]
    internal static class CommanderAutonomy_DisassemblyMenu
    {
        static IEnumerable<FloatMenuOption> Postfix(
            IEnumerable<FloatMenuOption> __result, Pawn clickedPawn, FloatMenuContext context)
        {
            Pawn? actor = context?.FirstSelectedPawn;
            if (actor == null || actor == clickedPawn
                || actor.Faction != Faction.OfPlayer
                || !MechanitorUtility.IsMechanitor(actor)
                || !CommanderAutonomyUtility.IsAutonomous(clickedPawn))
            {
                foreach (FloatMenuOption option in __result)
                    yield return option;
                yield break;
            }

            string blockedLabel = "CannotDisassembleMech".Translate(clickedPawn.LabelCap)
                + ": " + "MustBeOverseer".Translate().CapitalizeFirst();
            bool replaced = false;
            foreach (FloatMenuOption option in __result)
            {
                // 只替换原版监管者限制，保留控制、维修和其他 MOD 的菜单项。
                if (option.Disabled && option.Label == blockedLabel)
                {
                    if (!replaced && !clickedPawn.IsFighting())
                        yield return MakeDisassembleOption(actor, clickedPawn);
                    replaced = true;
                    continue;
                }
                yield return option;
            }
        }

        private static FloatMenuOption MakeDisassembleOption(Pawn actor, Pawn target)
        {
            if (!actor.CanReach(target, PathEndMode.Touch, Danger.Deadly))
                return new FloatMenuOption("CannotDisassembleMech".Translate(target.LabelCap)
                    + ": " + "NoPath".Translate().CapitalizeFirst(), null);

            return FloatMenuUtility.DecoratePrioritizedTask(new FloatMenuOption(
                "DisassembleMech".Translate(target.LabelCap), delegate
                {
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                        "ConfirmDisassemblingMech".Translate(target.LabelCap) + ":\n"
                        + MechanitorUtility.IngredientsFromDisassembly(target.def)
                            .Select(item => item.Summary).ToLineList("  - "), delegate
                        {
                            // 确认期间可能关闭自律或改变阵营，派发前重新检查资格。
                            if (actor.Destroyed || actor.Dead || actor.jobs == null
                                || actor.Faction != Faction.OfPlayer
                                || !MechanitorUtility.IsMechanitor(actor)
                                || !CommanderAutonomyUtility.IsAutonomous(target)
                                || !target.Spawned || target.IsFighting()
                                || !actor.Spawned || actor.Map != target.Map
                                || !actor.CanReach(target, PathEndMode.Touch, Danger.Deadly))
                                return;
                            actor.jobs.TryTakeOrderedJob(
                                JobMaker.MakeJob(JobDefOf.DisassembleMech, target), JobTag.Misc);
                        }, destructive: true));
                }, MenuOptionPriority.Low, null, null, 0f, null, null,
                playSelectionSound: true, -20), actor, new LocalTargetInfo(target));
        }
    }

    /// <summary>普通工作使用个人阈值，明确充电模式始终充满。</summary>
    [HarmonyPatch(typeof(JobGiver_GetEnergy), nameof(JobGiver_GetEnergy.GetMinAutorechargeThreshold))]
    internal static class CommanderAutonomy_RechargeThreshold
    {
        static void Postfix(Pawn pawn, ref int __result)
        {
            if (CommanderAutonomyUtility.IsAutonomous(pawn))
                __result = Mathf.RoundToInt(pawn.RaceProps.maxMechEnergy
                    * (CommanderAutonomyUtility.GetWorkMode(pawn) == MechWorkModeDefOf.Recharge
                        ? 1f : CommanderAutonomyUtility.GetRechargeThresholds(pawn).min));
        }
    }

    [HarmonyPatch(typeof(JobGiver_GetEnergy), nameof(JobGiver_GetEnergy.GetMaxRechargeLimit))]
    internal static class CommanderAutonomy_RechargeLimit
    {
        static void Postfix(Pawn pawn, ref float __result)
        {
            if (CommanderAutonomyUtility.IsAutonomous(pawn))
                __result = pawn.RaceProps.maxMechEnergy
                    * (CommanderAutonomyUtility.GetWorkMode(pawn) == MechWorkModeDefOf.Recharge
                        ? 1f : CommanderAutonomyUtility.GetRechargeThresholds(pawn).max);
        }
    }

    // DMS 思维树在工作模式之前也会尝试充电，休眠时必须让此分支让行。
    [HarmonyPatch(typeof(JobGiver_GetEnergy), "ShouldAutoRecharge")]
    internal static class CommanderAutonomy_ShutdownRecharge
    {
        static bool Prefix(Pawn pawn, ref bool __result)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(pawn)
                || CommanderAutonomyUtility.GetWorkMode(pawn) != MechWorkModeDefOf.SelfShutdown)
                return true;
            __result = false;
            return false;
        }
    }
}
