using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS_Legion.Incidents.ElectronicAngel
{
    /// <summary>将患者搬到床位或选定的掩护格；中断时就地放下。</summary>
    public class JobDriver_ElectronicAngelCarry : JobDriver
    {
        private bool targetsBed;
        private Pawn? Patient => job.targetA.Pawn;
        private Building_Bed? Bed => job.targetB.Thing as Building_Bed;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref targetsBed, "targetsBed", false);
        }

        public override void Notify_Starting()
        {
            base.Notify_Starting();
            targetsBed = job.targetB.Thing is Building_Bed;
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (Patient == null || !pawn.Reserve(Patient, job, 1, -1, null, errorOnFailed))
                return false;
            Building_Bed? bed = Bed;
            return bed == null || pawn.Reserve(bed, job, bed.SleepingSlotsCount, 0, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDestroyedOrNull(TargetIndex.A);
            AddFinishAction(condition =>
            {
                Pawn? patient = Patient;
                if (patient != null && pawn.carryTracker?.CarriedThing == patient && pawn.Spawned)
                    pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
                if (patient != null && pawn.GetLord()?.LordJob is LordJob_ElectronicAngelDoctor doctorJob)
                    doctorJob.NotifyRelocationEnded(patient, condition == JobCondition.Succeeded);
            });

            Toil goToPatient = Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch)
                .FailOnDespawnedNullOrForbidden(TargetIndex.A)
                .FailOn(() => !LordJob_ElectronicAngelDoctor.IsEligiblePatient(Patient) || !Patient!.Downed || Patient.InBed());
            yield return goToPatient;
            // 始终保留相同的 Toil 数量，避免床在存档期间失效导致读档后步骤错位。
            Toil prepareBed = ToilMaker.MakeToil("ElectronicAngelPrepareBed");
            prepareBed.initAction = () =>
            {
                if (!targetsBed) return;
                Building_Bed? bed = Bed;
                Pawn? patient = Patient;
                if (bed == null || patient == null || !ElectronicAngelRelocationUtility.IsBedSafe(bed, pawn, patient))
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (patient.ownership != null && (!patient.IsMutant || !patient.mutant.Def.disableOwnership))
                    patient.ownership.ClaimBedIfNonMedical(bed);
            };
            prepareBed.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return prepareBed;
            yield return Toils_Haul.StartCarryThing(TargetIndex.A);

            Toil goToDestination = targetsBed
                ? Toils_Goto.GotoThing(TargetIndex.B, PathEndMode.Touch)
                : Toils_Goto.GotoCell(TargetIndex.B, PathEndMode.OnCell);
            goToDestination.FailOn(() => !LordJob_ElectronicAngelDoctor.IsEligiblePatient(Patient) || !Patient!.Downed ||
                pawn.carryTracker.CarriedThing != Patient || Patient.MapHeld != pawn.MapHeld);
            goToDestination.FailOn(() =>
            {
                Pawn? patient = Patient;
                Map? map = pawn.MapHeld;
                if (patient == null || map == null) return true;
                // 实际路径可被原版重算；同时检查下一格和剩余路径，避免携带患者进入致命环境。
                IntVec3 next = pawn.pather.nextCell;
                if (next.IsValid && next != pawn.Position && next.InBounds(map) &&
                    (next.GetDangerFor(patient, map) == Danger.Deadly || next.ContainsStaticFire(map)))
                    return true;
                if (!pawn.IsHashIntervalTick(60)) return false;
                PawnPath? path = pawn.pather.curPath;
                if (path != null && path.Found)
                    for (int i = 0; i < path.NodesLeftCount; i++)
                    {
                        IntVec3 cell = path.Peek(i);
                        if (cell != pawn.Position && (cell.GetDangerFor(patient, map) == Danger.Deadly || cell.ContainsStaticFire(map)))
                            return true;
                    }
                Building_Bed? bed = Bed;
                return targetsBed
                    ? bed == null || !ElectronicAngelRelocationUtility.IsBedSafe(bed, pawn, patient)
                    : !ElectronicAngelRelocationUtility.IsCoverCellValid(job.targetB.Cell, map, patient);
            });
            yield return goToDestination;

            Toil putDown = ToilMaker.MakeToil("ElectronicAngelPutDownPatient");
            putDown.initAction = () =>
            {
                Building_Bed? bed = Bed;
                Pawn? patient = Patient;
                if (patient == null || patient.Dead || pawn.MapHeld == null || pawn.carryTracker.CarriedThing != patient)
                {
                    EndJobWith(JobCondition.Incompletable);
                    return;
                }
                if (targetsBed)
                {
                    if (bed == null || !ElectronicAngelRelocationUtility.IsBedSafe(bed, pawn, patient))
                    {
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    // 与原版救援一致，先释放医护的床位预留，让患者的躺下任务取得预留。
                    if (pawn.MapHeld.reservationManager.ReservedBy(job.targetB, pawn, job))
                        pawn.MapHeld.reservationManager.Release(job.targetB, pawn, job);
                    pawn.jobs.ReleaseReservations(job.targetB);
                    RestUtility.TuckIntoBed(bed, pawn, patient, rescued: true);
                    if (pawn.carryTracker.CarriedThing == patient)
                        EndJobWith(JobCondition.Incompletable);
                }
                else if (!ElectronicAngelRelocationUtility.IsCoverCellValid(job.targetB.Cell, pawn.MapHeld, patient) ||
                    !pawn.carryTracker.TryDropCarriedThing(job.targetB.Cell, ThingPlaceMode.Direct, out _))
                {
                    EndJobWith(JobCondition.Incompletable);
                }
            };
            putDown.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return putDown;
        }
    }
}
