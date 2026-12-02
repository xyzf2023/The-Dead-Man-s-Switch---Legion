using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS_Legion.Incidents.ElectronicAngel
{
    /// <summary>使用医护自身携带的一袋血液执行一次原版输血。</summary>
    public class JobDriver_ElectronicAngelTransfusion : JobDriver
    {
        private const float DefaultWorkAmount = 800f;
        private float workLeft = -1f;
        private float totalWork = DefaultWorkAmount;

        private Pawn? Patient => job.targetA.Pawn;

        private Thing? CarriedBloodPack
        {
            get
            {
                Thing? carried = pawn.carryTracker?.CarriedThing;
                return carried != null && carried == job.targetB.Thing && !carried.Destroyed &&
                    carried.def == ThingDefOf.HemogenPack && carried.stackCount == 1 ? carried : null;
            }
        }

        internal static Thing? FindBloodPack(Pawn doctor)
        {
            if (!ModsConfig.BiotechActive || doctor.inventory == null || ThingDefOf.HemogenPack == null)
                return null;

            ThingOwner<Thing> inventory = doctor.inventory.innerContainer;
            for (int i = 0; i < inventory.Count; i++)
            {
                Thing thing = inventory[i];
                if (thing.def == ThingDefOf.HemogenPack && !thing.Destroyed && thing.stackCount > 0)
                    return thing;
            }
            return null;
        }

        internal static bool NeedsTransfusion(Pawn? patient)
        {
            return LordJob_ElectronicAngelDoctor.IsEligiblePatient(patient) && patient!.Spawned &&
                (patient.health?.hediffSet?.GetFirstHediffOfDef(HediffDefOf.BloodLoss)?.Severity ?? 0f) > 0f;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref workLeft, "workLeft", -1f);
            Scribe_Values.Look(ref totalWork, "totalWork", DefaultWorkAmount);
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Pawn? patient = Patient;
            return patient != null && pawn.Reserve(patient, job, 1, -1, null, errorOnFailed);
        }

        private bool TryCarryBloodPack()
        {
            if (CarriedBloodPack != null) return true;
            if (pawn.carryTracker == null || pawn.carryTracker.CarriedThing != null || pawn.inventory == null)
                return false;
            Thing? pack = FindBloodPack(pawn);
            if (pack == null ||
                pawn.inventory.innerContainer.TryTransferToContainer(pack, pawn.carryTracker.innerContainer, 1,
                    canMergeWithExistingStacks: false) != 1)
                return false;
            job.SetTarget(TargetIndex.B, pawn.carryTracker.CarriedThing);
            return CarriedBloodPack != null;
        }

        internal void ReturnCarriedBloodPack()
        {
            Thing? pack = CarriedBloodPack;
            if (pack == null || pawn.inventory == null || pawn.carryTracker == null) return;
            // 返回失败时保留原容器，由原版任务清理处理携带物。
            pawn.carryTracker.innerContainer.TryTransferToContainer(pack, pawn.inventory.innerContainer, 1);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            RecipeDef? recipe = DefDatabase<RecipeDef>.GetNamedSilentFail("BloodTransfusion");
            if (!ModsConfig.BiotechActive || recipe == null)
                yield break;

            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOn(() => !NeedsTransfusion(Patient) ||
                (CarriedBloodPack == null && FindBloodPack(pawn) == null));
            AddFinishAction(_ => ReturnCarriedBloodPack());

            PathEndMode pathEndMode = Patient?.InBed() == true ? PathEndMode.InteractionCell : PathEndMode.ClosestTouch;
            Toil goToPatient = Toils_Goto.GotoThing(TargetIndex.A, pathEndMode);
            goToPatient.AddPreInitAction(() =>
            {
                if (!TryCarryBloodPack()) EndJobWith(JobCondition.Incompletable);
            });
            yield return goToPatient;

            Toil work = ToilMaker.MakeToil("ElectronicAngelTransfusion");
            work.initAction = () =>
            {
                if (!TryCarryBloodPack())
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                pawn.pather.StopDead();
                if (workLeft < 0f)
                {
                    totalWork = Mathf.Max(1f, recipe.WorkAmountTotal(null));
                    workLeft = totalWork;
                }
            };
            work.tickIntervalAction = delta =>
            {
                pawn.rotationTracker.FaceTarget(job.targetA);
                float speed = recipe.workSpeedStat != null ? pawn.GetStatValue(recipe.workSpeedStat) : 1f;
                if (DebugSettings.fastCrafting)
                    speed *= 30f;
                workLeft -= speed * delta;
                if (workLeft <= 0f)
                    ReadyForNextToil();
            };
            work.defaultCompleteMode = ToilCompleteMode.Never;
            work.handlingFacing = true;
            work.activeSkill = () => SkillDefOf.Medicine;
            ElectronicAngelProgressUtility.Attach(work, pawn, job, () => 1f - workLeft / Mathf.Max(1f, totalWork));
            if (recipe.effectWorking != null)
                work.WithEffect(recipe.effectWorking, TargetIndex.A);
            if (recipe.soundWorking != null)
                work.PlaySustainerOrSound(recipe.soundWorking);
            work.FailOnCannotTouch(TargetIndex.A, pathEndMode);
            work.FailOn(() => CarriedBloodPack == null);
            work.FailOn(() => recipe.workSpeedStat != null && pawn.GetStatValue(recipe.workSpeedStat) <= 0f);
            yield return work;

            Toil finish = ToilMaker.MakeToil("ElectronicAngelTransfusionFinish");
            finish.initAction = () =>
            {
                Pawn? patient = Patient;
                Thing? pack = CarriedBloodPack;
                if (patient == null || !NeedsTransfusion(patient) || pack == null)
                    return;

                // 手中恰好一袋；原版配方负责消耗该袋并应用输血效果。
                recipe.Worker.ApplyOnPawn(patient, null, pawn, new List<Thing> { pack }, null);
            };
            finish.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return finish;
        }
    }

    /// <summary>显示原版进度条，供非玩家派系的事件医护使用。</summary>
    internal static class ElectronicAngelProgressUtility
    {
        internal static void Attach(Toil work, Pawn pawn, Job job, System.Func<float> progressGetter)
        {
            // 原版 WithProgressBar 仅为玩家派系创建特效。
            Effecter? progress = null;
            work.AddPreTickIntervalAction(_ =>
            {
                progress ??= EffecterDefOf.ProgressBar.Spawn();
                progress.EffectTick(job.targetA.ToTargetInfo(pawn.Map), TargetInfo.Invalid);
                if (progress.children.Count > 0 && progress.children[0] is SubEffecter_ProgressBar bar && bar.mote != null)
                {
                    bar.mote.progress = Mathf.Clamp01(progressGetter());
                    bar.mote.offsetZ = -0.5f;
                    bar.mote.alwaysShow = true;
                }
            });
            work.AddFinishAction(() =>
            {
                progress?.Cleanup();
                progress = null;
            });
        }
    }
}
