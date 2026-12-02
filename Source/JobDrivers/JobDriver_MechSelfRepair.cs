using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    /// <summary>工程师和指挥官原地自修的独立工作，不预约自身或结束自身工作。</summary>
    public class JobDriver_MechSelfRepair : JobDriver
    {
        private int ticksToNextRepair;

        /// <summary>判断机械体是否属于支持自修的类型。</summary>
        public static bool IsEligible(Pawn pawn)
        {
            return pawn != null && !pawn.Destroyed && pawn.RaceProps.IsMechanoid
                && (pawn.def?.defName == "DMSL_Mech_Engineer" || CompMechCommanderMarker.PawnHasMarker(pawn));
        }

        private int TicksPerHeal => JobDriver_MechRepairMech.GetTicksPerHeal(pawn);

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            // 自修不需要对执行者自己建立预约。
            return IsEligible(pawn) && job?.targetA.Thing == pawn;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            if (!ModsConfig.BiotechActive || !IsEligible(pawn) || job.targetA.Thing != pawn
                || pawn.Dead || pawn.health?.hediffSet == null || pawn.needs?.energy == null)
            {
                yield break;
            }

            this.FailOn(() => !IsEligible(pawn) || pawn.Dead || pawn.Downed
                || job.targetA.Thing != pawn || pawn.health?.hediffSet == null || pawn.needs?.energy == null
                || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation));

            // 自动任务关闭开关后停止；手动指定的自修不依赖此开关。
            this.FailOn(() => job.workGiverDef?.defName == WorkGiver_MechRepairMech.WorkGiverDefName
                && (pawn.TryGetComp<CompMechRepairable>()?.autoRepair != true || pawn.IsBurning()));

            // 原地等待，不使用会强制目标等待的 WaitWith，也不在结束时结束目标工作。
            Toil repair = Toils_General.Wait(int.MaxValue);
            repair.WithEffect(EffecterDefOf.MechRepairing, TargetIndex.A);
            repair.PlaySustainerOrSound(SoundDefOf.RepairMech_Touch);
            repair.AddPreInitAction(() =>
            {
                if (ticksToNextRepair <= 0)
                {
                    ticksToNextRepair = TicksPerHeal;
                }
            });
            repair.tickIntervalAction = delegate(int delta)
            {
                ticksToNextRepair -= delta;
                if (ticksToNextRepair <= 0)
                {
                    pawn.needs.energy.CurLevel -= pawn.GetStatValue(StatDefOf.MechEnergyLossPerHP, true, -1);
                    MechRepairUtility.RepairTick(pawn);
                    ticksToNextRepair = TicksPerHeal;
                }

                pawn.skills?.Learn(SkillDefOf.Crafting, 0.05f * delta, false, false);
            };
            repair.AddEndCondition(() => MechRepairUtility.CanRepair(pawn)
                ? JobCondition.Ongoing : JobCondition.Succeeded);
            repair.activeSkill = () => SkillDefOf.Crafting;
            yield return repair;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref ticksToNextRepair, "ticksToNextRepair", 0);
        }
    }
}
