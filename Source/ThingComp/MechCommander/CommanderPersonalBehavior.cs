using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    public partial class CompMechCommanderMarker
    {
        private MechWorkModeDef? personalWorkMode;
        private FloatRange personalRechargeThresholds = MechanitorControlGroup.DefaultMechRechargeThresholds;

        public MechWorkModeDef PersonalWorkMode => SanitizeMode(personalWorkMode);
        public FloatRange PersonalRechargeThresholds => SanitizeThresholds(personalRechargeThresholds);

        private static MechWorkModeDef SanitizeMode(MechWorkModeDef? mode) =>
            mode == MechWorkModeDefOf.Recharge || mode == MechWorkModeDefOf.SelfShutdown
                ? mode : MechWorkModeDefOf.Work;

        internal static FloatRange SanitizeThresholds(FloatRange value)
        {
            if (float.IsNaN(value.min) || float.IsNaN(value.max)
                || float.IsInfinity(value.min) || float.IsInfinity(value.max))
                return MechanitorControlGroup.DefaultMechRechargeThresholds;
            float min = Mathf.Clamp01(value.min);
            float max = Mathf.Clamp01(value.max);
            return new FloatRange(Mathf.Min(min, max), Mathf.Max(min, max));
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Defs.Look(ref personalWorkMode, "commanderPersonalWorkMode");
            Scribe_Values.Look(ref personalRechargeThresholds, "commanderPersonalRechargeThresholds",
                MechanitorControlGroup.DefaultMechRechargeThresholds);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                personalWorkMode = SanitizeMode(personalWorkMode);
                personalRechargeThresholds = SanitizeThresholds(personalRechargeThresholds);
                lastAutonomy = null;
                GameComponent_CommanderAutonomy.Queue(parent as Pawn);
            }
        }

        internal void SetPersonalWorkMode(MechWorkModeDef mode)
        {
            if (parent is not Pawn pawn || !CommanderAutonomyUtility.IsAutonomous(pawn)) return;
            mode = SanitizeMode(mode);
            if (PersonalWorkMode == mode) return;
            personalWorkMode = mode;
            NotifyPersonalBehaviorChanged();
        }

        internal void SetPersonalRechargeThresholds(FloatRange value)
        {
            if (parent is not Pawn pawn || !CommanderAutonomyUtility.IsAutonomous(pawn)) return;
            value = SanitizeThresholds(value);
            if (personalRechargeThresholds.min == value.min && personalRechargeThresholds.max == value.max)
                return;
            personalRechargeThresholds = value;
        }

        // 对齐机械族机械师：阈值仅保存，模式变化才重评估；读档不打断任务。
        internal void NotifyPersonalBehaviorChanged()
        {
            if (parent is not Pawn pawn || !pawn.Spawned || pawn.Dead
                || pawn.InMentalState || pawn.Drafted || pawn.jobs == null) return;
            PawnComponentsUtility.AddAndRemoveDynamicComponents(pawn, actAsIfSpawned: true);
            if ((!CommanderAutonomyUtility.IsAutonomous(pawn) || PersonalWorkMode != MechWorkModeDefOf.Recharge)
                && pawn.CurJobDef == JobDefOf.MechCharge)
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, startNewJob: false);
            pawn.TryGetComp<CompCanBeDormant>()?.WakeUp();
            pawn.jobs.CheckForJobOverride();
        }

        internal void ShowPersonalWorkModeMenu()
        {
            if (parent is not Pawn pawn || !CommanderAutonomyUtility.IsAutonomous(pawn)) return;
            List<FloatMenuOption> options = new List<FloatMenuOption>(3);
            foreach (MechWorkModeDef mode in new[]
                { MechWorkModeDefOf.Work, MechWorkModeDefOf.Recharge, MechWorkModeDefOf.SelfShutdown })
            {
                MechWorkModeDef selectedMode = mode;
                options.Add(new FloatMenuOption(mode.LabelCap,
                    () => SetPersonalWorkMode(selectedMode), mode.uiIcon, Color.white));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }
    }

    /// <summary>与机械族机械师相同，在原版管理表工作模式列编辑个人模式。</summary>
    [HarmonyPatch(typeof(PawnColumnWorker_WorkMode), nameof(PawnColumnWorker_WorkMode.DoCell))]
    internal static class CommanderPersonalWorkModeColumn
    {
        static bool Prefix(Rect rect, Pawn pawn)
        {
            if (!CommanderAutonomyUtility.IsAutonomous(pawn)) return true;
            CompMechCommanderMarker? comp = pawn.GetComp<CompMechCommanderMarker>();
            if (comp == null) return true;
            GameFont oldFont = Text.Font;
            TextAnchor oldAnchor = Text.Anchor;
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            Rect labelRect = rect;
            labelRect.xMin += 3f;
            Widgets.Label(labelRect, comp.PersonalWorkMode.LabelCap);
            Text.Font = oldFont;
            Text.Anchor = oldAnchor;
            if (Mouse.IsOver(rect))
            {
                TooltipHandler.TipRegion(rect, "ClickToChangeWorkMode".Translate());
                if (Widgets.ButtonInvisible(rect)) comp.ShowPersonalWorkModeMenu();
                Widgets.DrawHighlight(rect);
            }
            return false;
        }
    }

    /// <summary>仅以临时控制组承载原版窗口数据，不注册到机械师、不分配 Pawn。</summary>
    internal sealed class Dialog_CommanderRechargeSettings : Dialog_RechargeSettings
    {
        private readonly CompMechCommanderMarker comp;
        private readonly MechanitorControlGroup proxy;
        private FloatRange lastCommitted;

        internal Dialog_CommanderRechargeSettings(CompMechCommanderMarker comp, Pawn pawn)
            : this(comp, new MechanitorControlGroup(pawn.mechanitor)
                { mechRechargeThresholds = comp.PersonalRechargeThresholds }) { }

        private Dialog_CommanderRechargeSettings(CompMechCommanderMarker comp, MechanitorControlGroup proxy)
            : base(proxy)
        {
            this.comp = comp;
            this.proxy = proxy;
            lastCommitted = proxy.mechRechargeThresholds;
        }

        public override void DoWindowContents(Rect inRect)
        {
            base.DoWindowContents(inRect);
            CommitChanges();
        }

        public override void PostClose()
        {
            base.PostClose();
            CommitChanges();
        }

        private void CommitChanges()
        {
            // 原版只在 OK 时写入 proxy；取消及重置后取消均不改变个人设置。
            FloatRange value = proxy.mechRechargeThresholds;
            if (value.min == lastCommitted.min && value.max == lastCommitted.max) return;
            lastCommitted = value;
            comp.SetPersonalRechargeThresholds(value);
        }
    }
}
