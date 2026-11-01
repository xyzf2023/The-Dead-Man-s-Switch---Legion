using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS_Legion.Incidents.ElectronicAngel
{
    /// <summary>对床上或倒地的患者包扎一次，只使用医护自身物品栏中的药。</summary>
    public class JobDriver_ElectronicAngelTend : JobDriver
    {
        private bool medicinePrepared;
        private bool usingMedicine;

        private Pawn? Patient => job.targetA.Pawn;

        private Medicine? CarriedMedicine
        {
            get
            {
                Thing? carried = pawn.carryTracker?.CarriedThing;
                return carried is Medicine medicine && carried == job.targetB.Thing &&
                    !carried.Destroyed && carried.stackCount == 1 ? medicine : null;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref medicinePrepared, "medicinePrepared", false);
            Scribe_Values.Look(ref usingMedicine, "usingMedicine", false);
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            Pawn? patient = Patient;
            return patient != null && pawn.Reserve(patient, job, 1, -1, null, errorOnFailed);
        }

        private bool TryPrepareMedicine(Pawn patient)
        {
            if (medicinePrepared)
                return !usingMedicine || CarriedMedicine != null;

            Thing? medicine = pawn.inventory == null ? null :
                HealthAIUtility.FindBestMedicine(pawn, patient, onlyUseInventory: true);
            if (medicine == null)
            {
                job.SetTarget(TargetIndex.B, LocalTargetInfo.Invalid);
                medicinePrepared = true;
                return true;
            }
            if (medicine is not Medicine || pawn.inventory == null || pawn.carryTracker == null ||
                pawn.carryTracker.CarriedThing != null ||
                pawn.inventory.innerContainer.TryTransferToContainer(medicine, pawn.carryTracker.innerContainer, 1,
                    canMergeWithExistingStacks: false) != 1)
                return false;

            job.SetTarget(TargetIndex.B, pawn.carryTracker.CarriedThing);
            usingMedicine = true;
            medicinePrepared = true;
            return CarriedMedicine != null;
        }

        internal void ReturnCarriedMedicine()
        {
            Medicine? medicine = CarriedMedicine;
            if (medicine == null || pawn.inventory == null || pawn.carryTracker == null) return;
            // 转移失败时由原版任务清理处理仍持有的药品。
            pawn.carryTracker.innerContainer.TryTransferToContainer(medicine, pawn.inventory.innerContainer, 1);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            Pawn? patient = Patient;
            if (patient == null) yield break;
            bool startedInBed = patient.InBed();
            PathEndMode pathEndMode = startedInBed ? PathEndMode.InteractionCell : PathEndMode.ClosestTouch;

            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOnAggroMentalState(TargetIndex.A);
            this.FailOn(() => !LordJob_ElectronicAngelDoctor.IsEligiblePatient(patient) ||
                patient.Map != pawn.Map || patient.InBed() != startedInBed ||
                (!patient.InBed() && !patient.Downed) ||
                !HealthAIUtility.ShouldBeTendedNowByPlayer(patient) ||
                pawn.GetStatValue(StatDefOf.MedicalTendSpeed) <= 0f);
            this.FailOn(() => usingMedicine && (CarriedMedicine == null ||
                (patient.playerSettings != null && !patient.playerSettings.medCare.AllowsMedicine(CarriedMedicine.def))));
            AddFinishAction(_ => ReturnCarriedMedicine());

            Toil goToPatient = Toils_Goto.GotoThing(TargetIndex.A, pathEndMode);
            goToPatient.AddPreInitAction(() =>
            {
                if (!TryPrepareMedicine(patient)) EndJobWith(JobCondition.Incompletable);
            });
            yield return goToPatient;

            int ticks = Mathf.Max(1, (int)(600f / Mathf.Max(0.01f, pawn.GetStatValue(StatDefOf.MedicalTendSpeed))));
            Toil work = Toils_General.Wait(ticks, TargetIndex.A);
            work.AddPreInitAction(() =>
            {
                if (!TryPrepareMedicine(patient)) EndJobWith(JobCondition.Incompletable);
            });
            work.AddPreTickIntervalAction(_ =>
            {
                if (!medicinePrepared && !TryPrepareMedicine(patient))
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            });
            ElectronicAngelProgressUtility.Attach(work, pawn, job,
                () => 1f - (float)ticksLeftThisToil / Mathf.Max(1, work.defaultDuration));
            work.PlaySustainerOrSound(SoundDefOf.Interact_Tend);
            work.activeSkill = () => SkillDefOf.Medicine;
            work.FailOn(() => !pawn.CanReachImmediate(patient.SpawnedParentOrMe, pathEndMode));
            yield return work;

            // 检查当前手持药品；原版结算会计算品质、消耗一份药并记录治疗。
            Toil selectMedicine = ToilMaker.MakeToil("SelectCarriedMedicine");
            selectMedicine.initAction = delegate
            {
                if (!TryPrepareMedicine(patient) ||
                    (usingMedicine && (CarriedMedicine == null ||
                        (patient.playerSettings != null && !patient.playerSettings.medCare.AllowsMedicine(CarriedMedicine.def)))))
                    EndJobWith(JobCondition.Incompletable);
            };
            selectMedicine.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return selectMedicine;
            yield return Toils_Tend.FinalizeTend(patient);
        }
    }
}
