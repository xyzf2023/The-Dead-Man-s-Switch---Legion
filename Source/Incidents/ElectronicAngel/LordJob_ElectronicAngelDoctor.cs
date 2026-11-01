using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS_Legion.Incidents.ElectronicAngel
{
    /// <summary>保存单名事件医护的患者、处置状态和离场时间。</summary>
    public class LordJob_ElectronicAngelDoctor : LordJob
    {
        private const int NoWorkTimeoutTicks = 30000;
        private int lastMedicalWorkTick = -1;
        // 沿用旧档字段，避免重新对已经处理的患者使用胶水。
        private List<int> treatedByMedicalGlue = new List<int>();
        private Pawn? patient;
        private Pawn? guardedPatient;
        private bool treatingPatient;
        private bool relocationResolved;
        private int relocationFailures;
        private Pawn? deferredPatient;
        private int retryPatientAfterTick;

        public LordJob_ElectronicAngelDoctor() { }

        public LordJob_ElectronicAngelDoctor(Pawn patient)
        {
            this.patient = patient;
            treatingPatient = true;
        }

        public override StateGraph CreateGraph()
        {
            var graph = new StateGraph();
            var toil = new LordToil_ElectronicAngelDoctor();
            graph.AddToil(toil);
            graph.StartingToil = toil;
            return graph;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref lastMedicalWorkTick, "lastMedicalWorkTick", -1);
            Scribe_Collections.Look(ref treatedByMedicalGlue, "treatedByMedicalGlue", LookMode.Value);
            Scribe_References.Look(ref patient, "patient");
            Scribe_References.Look(ref guardedPatient, "guardedPatient");
            Scribe_Values.Look(ref treatingPatient, "treatingPatient", false);
            Scribe_Values.Look(ref relocationResolved, "relocationResolved", false);
            Scribe_Values.Look(ref relocationFailures, "relocationFailures", 0);
            Scribe_References.Look(ref deferredPatient, "deferredPatient");
            Scribe_Values.Look(ref retryPatientAfterTick, "retryPatientAfterTick", 0);
            treatedByMedicalGlue ??= new List<int>();
        }

        public override void LordJobTick()
        {
            base.LordJobTick();
            if (lord == null || lord.ownedPawns.Count == 0)
                return;
            Pawn doctor = lord.ownedPawns[0];
            if (doctor == null || doctor.Dead || !doctor.Spawned)
                return;
            // 旧档可能保存的是原版 Idle duty；读档后切换到事件专用职责。
            DutyDef? medicalDuty = DefDatabase<DutyDef>.GetNamedSilentFail("DMSL_ElectronicAngelDoctor");
            if (medicalDuty != null && doctor.mindState != null && doctor.mindState.duty?.def != medicalDuty)
                doctor.mindState.duty = new PawnDuty(medicalDuty);
            if (medicalDuty != null && doctor.mindState?.duty?.def == medicalDuty)
                doctor.mindState.duty.focus = ValidPatient(guardedPatient, doctor.Map)
                    ? new LocalTargetInfo(guardedPatient) : new LocalTargetInfo(doctor.Position);
            int now = Find.TickManager.TicksGame;
            if (lastMedicalWorkTick < 0 || IsMedicalJob(doctor.CurJob))
                lastMedicalWorkTick = now;
        }

        public override void Notify_PawnLost(Pawn pawn, PawnLostCondition condition)
        {
            base.Notify_PawnLost(pawn, condition);
            // 原版离图会在清理任务前销毁手中物品，先归还本次尚未使用的耗材。
            if (condition == PawnLostCondition.ExitedMap)
            {
                if (pawn.jobs?.curDriver is JobDriver_ElectronicAngelTransfusion transfusion)
                    transfusion.ReturnCarriedBloodPack();
                else if (pawn.jobs?.curDriver is JobDriver_ElectronicAngelTend tending)
                    tending.ReturnCarriedMedicine();
            }
        }

        private static bool IsMedicalJob(Job? job)
        {
            if (job == null) return false;
            return job.ability != null || job.def == JobDefOf.TendPatient ||
                job.def == JobDefOf.Rescue || job.def == JobDefOf.FeedPatient ||
                job.def.defName == "DMSL_ElectronicAngelCarry" ||
                job.def.defName == "DMSL_ElectronicAngelTransfusion" ||
                job.def.defName == "DMSL_ElectronicAngelTend";
        }

        internal void NotifyMedicalGlueTended(Pawn target)
        {
            if (!treatedByMedicalGlue.Contains(target.thingIDNumber))
                treatedByMedicalGlue.Add(target.thingIDNumber);
        }

        internal void NotifyRelocationEnded(Pawn target, bool succeeded)
        {
            if (treatingPatient && patient == target)
            {
                if (!succeeded) relocationFailures++;
                relocationResolved = succeeded || relocationFailures >= 2;
            }
        }

        private static bool ValidPatient(Pawn? target, Map map)
        {
            return IsEligiblePatient(target) && target!.Spawned && target.Map == map;
        }

        internal static bool IsEligiblePatient(Pawn? target)
            => target != null && !target.Dead && target.Faction == Faction.OfPlayer &&
               target.HostFaction == null && target.RaceProps.Humanlike &&
               (!ModsConfig.AnomalyActive || !target.IsSubhuman);

        private bool ClaimedByAnother(Pawn candidate, Map map)
        {
            foreach (Lord other in map.lordManager.lords)
            {
                if (other == lord || other.LordJob is not LordJob_ElectronicAngelDoctor job ||
                    !job.treatingPatient || job.patient != candidate || other.ownedPawns.Count == 0)
                    continue;
                Pawn otherDoctor = other.ownedPawns[0];
                if (otherDoctor != null && !otherDoctor.Dead && !otherDoctor.Downed)
                    return true;
            }
            return false;
        }

        private bool HasWorkFor(Pawn target, Pawn doctor)
        {
            AbilityDef? glueDef = DefDatabase<AbilityDef>.GetNamedSilentFail("DMSL_Ability_MedicalGlue");
            Ability? glue = glueDef == null ? null : doctor.abilities?.GetAbility(glueDef);
            return (target.Downed && !treatedByMedicalGlue.Contains(target.thingIDNumber) &&
                    glue != null && glue.CanQueueCast && glue.CanApplyOn((LocalTargetInfo)target)) ||
                CanTransfuse(doctor, target) ||
                ((target.Downed || target.InBed()) && !target.InAggroMentalState &&
                 doctor.GetStatValue(StatDefOf.MedicalTendSpeed) > 0f &&
                 HealthAIUtility.ShouldBeTendedNowByPlayer(target));
        }

        private static bool CanTransfuse(Pawn doctor, Pawn target)
        {
            RecipeDef? recipe = DefDatabase<RecipeDef>.GetNamedSilentFail("BloodTransfusion");
            return recipe != null && JobDriver_ElectronicAngelTransfusion.NeedsTransfusion(target) &&
                JobDriver_ElectronicAngelTransfusion.FindBloodPack(doctor) != null &&
                (recipe.workSpeedStat == null || doctor.GetStatValue(recipe.workSpeedStat) > 0f);
        }

        private void FindPatient(Pawn doctor)
        {
            Map map = doctor.Map;
            Pawn? best = null;
            float distance = float.MaxValue;
            foreach (Pawn candidate in map.mapPawns.FreeColonistsSpawned)
            {
                if (!ValidPatient(candidate, map) || ClaimedByAnother(candidate, map) ||
                    (candidate == deferredPatient && Find.TickManager.TicksGame < retryPatientAfterTick) ||
                    !HasWorkFor(candidate, doctor) || !doctor.CanReserve(candidate) ||
                    !doctor.CanReach(candidate, candidate.InBed() ? PathEndMode.InteractionCell : PathEndMode.ClosestTouch, Danger.Deadly))
                    continue;
                float dist = (candidate.Position - doctor.Position).LengthHorizontalSquared;
                if (dist < distance) { best = candidate; distance = dist; }
            }
            if (best != null)
            {
                patient = best;
                treatingPatient = true;
                relocationResolved = best.InBed();
                relocationFailures = 0;
            }
        }

        internal Job? TryGiveTreatmentJob(Pawn doctor)
        {
            Map map = doctor.Map;
            if (map == null) return null;
            // 重求职时保留正在执行的医疗和离场任务，避免闲逛节点抢占搬运或输血。
            Job? current = doctor.CurJob;
            if (IsMedicalJob(current) || (current != null && current.def == JobDefOf.Goto && current.exitMapOnArrival))
                return current;
            // 正在搬运时患者不在地图格子上，不能误认为患者失效。
            if (patient != null && doctor.carryTracker?.CarriedThing == patient)
                return null;
            if (treatingPatient && !ValidPatient(patient, map))
            {
                patient = null;
                treatingPatient = false;
                relocationResolved = false;
                relocationFailures = 0;
            }
            if (!treatingPatient)
                FindPatient(doctor);

            if (!treatingPatient || patient == null)
                return guardedPatient != null && !ClaimedByAnother(guardedPatient, map)
                    ? TryGiveFeedJob(doctor, guardedPatient) : null;

            Pawn target = patient;
            if (!doctor.CanReserve(target) ||
                !doctor.CanReach(target, target.InBed() ? PathEndMode.InteractionCell : PathEndMode.ClosestTouch, Danger.Deadly))
            {
                deferredPatient = target;
                retryPatientAfterTick = Find.TickManager.TicksGame + 250;
                patient = null;
                treatingPatient = false;
                relocationResolved = false;
                relocationFailures = 0;
                return null;
            }

            AbilityDef? glueDef = DefDatabase<AbilityDef>.GetNamedSilentFail("DMSL_Ability_MedicalGlue");
            Ability? glue = glueDef == null ? null : doctor.abilities?.GetAbility(glueDef);
            if (target.Downed && !treatedByMedicalGlue.Contains(target.thingIDNumber) &&
                glue != null && glue.CanQueueCast && glue.CanApplyOn((LocalTargetInfo)target))
                return glue.GetJob(target, LocalTargetInfo.Invalid);

            if (!relocationResolved)
            {
                if (target.Downed && !target.InBed())
                {
                    Job? carry = ElectronicAngelRelocationUtility.TryMakeJob(doctor, target);
                    if (carry != null) return carry;
                }
                relocationResolved = true;
            }

            JobDef? transfusionDef = DefDatabase<JobDef>.GetNamedSilentFail("DMSL_ElectronicAngelTransfusion");
            if (transfusionDef != null && CanTransfuse(doctor, target))
                return JobMaker.MakeJob(transfusionDef, target);

            JobDef? tendDef = DefDatabase<JobDef>.GetNamedSilentFail("DMSL_ElectronicAngelTend");
            if (tendDef != null && (target.Downed || target.InBed()) && !target.InAggroMentalState &&
                doctor.GetStatValue(StatDefOf.MedicalTendSpeed) > 0f &&
                HealthAIUtility.ShouldBeTendedNowByPlayer(target))
                return JobMaker.MakeJob(tendDef, target);

            Job? feed = TryGiveFeedJob(doctor, target);
            if (feed != null) return feed;

            guardedPatient = target;
            patient = null;
            treatingPatient = false;
            relocationResolved = false;
            relocationFailures = 0;
            return null;
        }

        private static Job? TryGiveFeedJob(Pawn doctor, Pawn? target)
        {
            if (target == null || doctor.Map == null || !ValidPatient(target, doctor.Map) ||
                target.DevelopmentalStage.Baby() || !FeedPatientUtility.ShouldBeFed(target) ||
                !FeedPatientUtility.IsHungry(target) || !doctor.CanReserve(target) ||
                !doctor.CanReach(target, PathEndMode.Touch, Danger.Deadly) || doctor.inventory == null)
                return null;
            foreach (Thing food in doctor.inventory.innerContainer)
            {
                if (food.def != ThingDefOf.MealSurvivalPack || !food.IngestibleNow ||
                    !target.WillEat(food, doctor, allowVenerated: true))
                    continue;
                float nutrition = FoodUtility.GetNutrition(target, food, food.def);
                Job job = JobMaker.MakeJob(JobDefOf.FeedPatient, food, target);
                job.count = FoodUtility.WillIngestStackCountOf(target, food.def, nutrition);
                return job;
            }
            return null;
        }

        internal Job? TryGiveIdleJob(Pawn doctor)
        {
            Map map = doctor.Map;
            if (map == null) return null;
            int now = Find.TickManager.TicksGame;
            if (lastMedicalWorkTick >= 0 && now - lastMedicalWorkTick >= NoWorkTimeoutTicks &&
                map.CanEverExit && RCellFinder.TryFindBestExitSpot(doctor, out IntVec3 exit, TraverseMode.ByPawn))
            {
                Job leave = JobMaker.MakeJob(JobDefOf.Goto, exit);
                leave.exitMapOnArrival = true;
                leave.locomotionUrgency = PawnUtility.ResolveLocomotion(doctor, LocomotionUrgency.Walk, LocomotionUrgency.Jog);
                return leave;
            }
            if (doctor.mindState?.duty != null)
                doctor.mindState.duty.focus = ValidPatient(guardedPatient, map)
                    ? new LocalTargetInfo(guardedPatient) : new LocalTargetInfo(doctor.Position);
            return null;
        }
    }

    public class LordToil_ElectronicAngelDoctor : LordToil
    {
        public override void UpdateAllDuties()
        {
            DutyDef? duty = DefDatabase<DutyDef>.GetNamedSilentFail("DMSL_ElectronicAngelDoctor");
            if (duty == null || lord?.ownedPawns == null) return;
            foreach (Pawn pawn in lord.ownedPawns)
                if (pawn?.mindState != null)
                    pawn.mindState.duty = new PawnDuty(duty, pawn.Position);
        }
    }

    public class JobGiver_ElectronicAngelTreatment : ThinkNode_JobGiver
    {
        protected override Job? TryGiveJob(Pawn pawn)
            => (pawn.GetLord()?.LordJob as LordJob_ElectronicAngelDoctor)?.TryGiveTreatmentJob(pawn);
    }

    public class JobGiver_ElectronicAngelIdle : ThinkNode_JobGiver
    {
        protected override Job? TryGiveJob(Pawn pawn)
            => (pawn.GetLord()?.LordJob as LordJob_ElectronicAngelDoctor)?.TryGiveIdleJob(pawn);
    }
}
