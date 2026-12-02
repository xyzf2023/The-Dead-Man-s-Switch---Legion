using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    /// <summary>为受损的工程师和指挥官提供手动自修指令。</summary>
    public class FloatMenuOptionProvider_MechSelfRepair : FloatMenuOptionProvider
    {
        private const string SelfRepairJobDefName = "DMSL_Job_MechSelfRepair";

        protected override bool Drafted => true;
        protected override bool Undrafted => true;
        protected override bool Multiselect => false;
        protected override bool MechanoidCanDo => true;
        protected override bool RequiresManipulation => true;
        protected override bool CanSelfTarget => true;

        protected override bool AppliesInt(FloatMenuContext context)
        {
            return ModsConfig.BiotechActive && context.FirstSelectedPawn != null;
        }

        public override IEnumerable<FloatMenuOption> GetOptionsFor(Pawn clickedPawn, FloatMenuContext context)
        {
            Pawn pawn = context.FirstSelectedPawn;
            if (pawn == null || pawn != clickedPawn || !pawn.Spawned || pawn.Dead || pawn.Downed || pawn.Destroyed ||
                pawn.Faction != Faction.OfPlayer || pawn.jobs == null || pawn.health?.hediffSet == null ||
                pawn.needs?.energy == null ||
                !JobDriver_MechSelfRepair.IsEligible(pawn) || !MechRepairUtility.CanRepair(pawn))
            {
                yield break;
            }

            JobDef jobDef = DefDatabase<JobDef>.GetNamedSilentFail(SelfRepairJobDefName);
            if (jobDef == null || pawn.CurJob?.def == jobDef)
            {
                yield break;
            }

            yield return new FloatMenuOption(jobDef.label.CapitalizeFirst(), delegate
            {
                // 菜单打开后状态可能发生变化，发出指令前再次检查。
                if (pawn.Spawned && !pawn.Dead && !pawn.Downed && !pawn.Destroyed && pawn.Faction == Faction.OfPlayer &&
                    pawn.jobs != null && pawn.health?.hediffSet != null && pawn.needs?.energy != null &&
                    pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) &&
                    JobDriver_MechSelfRepair.IsEligible(pawn) &&
                    MechRepairUtility.CanRepair(pawn) && pawn.CurJob?.def != jobDef)
                {
                    pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(jobDef, pawn), JobTag.Misc);
                }
            });
        }
    }
}
