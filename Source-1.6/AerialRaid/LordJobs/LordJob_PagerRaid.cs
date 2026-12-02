using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS_Legion.AerialRaid
{
    /// <summary>
    /// Lord：等待 -> 接收信号后 assault
    /// </summary>
    public class LordJob_PagerRaid : LordJob
    {
        private sealed class LordToil_WaitForCall : LordToil_DefendPoint
        {
            private readonly LordJob_PagerRaid owner;

            public LordToil_WaitForCall(IntVec3 defendPoint, LordJob_PagerRaid owner) : base(defendPoint)
            {
                this.owner = owner;
            }

            public override void Cleanup()
            {
                base.Cleanup();
                owner.RemoveQueuedCallJob();
            }
        }

        public const string MemoCallDone = "AirSupportDone";
        public const string MemoCallFailed = "AirSupportFailed";

        private IntVec3 rallyPoint;
        private int airRaidId;
        // -1 表示旧档尚未恢复绑定；-2 表示呼叫已经终止。
        private int callJobId = -1;
        private Pawn? caller;
        private LordToil? waitForCallToil;
        private LordToil? waitForAirstrikeToil;

        public int AirRaidId => airRaidId;

        public bool IsWaitingForAirstrike => lord != null && waitForAirstrikeToil != null &&
                                             lord.CurLordToil == waitForAirstrikeToil;

        public void BindAirRaid(int raidId)
        {
            airRaidId = raidId;
        }

        public void BindCallJob(Pawn pawn, Job job)
        {
            caller = pawn;
            callJobId = job.loadID;
        }

        public bool IsTrackedCall(Pawn pawn, Job job)
        {
            RestoreLegacyCallBinding();
            return callJobId >= 0 && caller == pawn && pawn.GetLord() == lord &&
                   waitForCallToil != null && lord.CurLordToil == waitForCallToil &&
                   job.def == DMSL_JobDefOf.DMSL_RaidCallAirSupport && job.loadID == callJobId;
        }

        public bool HasActiveCall()
        {
            RestoreLegacyCallBinding();
            Pawn? pawn = caller;
            if (callJobId < 0 || pawn == null || pawn.GetLord() != lord || pawn.Dead ||
                pawn.Downed || !pawn.Spawned || !HasPager(pawn) || !HasRequiredCapacities(pawn))
            {
                return false;
            }

            var jobs = pawn.jobs;
            if (jobs == null) return false;
            if (jobs.curJob != null && IsTrackedCall(pawn, jobs.curJob)) return true;
            foreach (var queued in jobs.jobQueue)
            {
                if (queued.job != null && IsTrackedCall(pawn, queued.job)) return true;
            }
            return false;
        }

        public bool IsAwaitingCallFrom(Pawn pawn)
        {
            return lord != null && waitForCallToil != null && lord.CurLordToil == waitForCallToil &&
                   HasActiveCall() && caller == pawn;
        }

        public static bool HasPager(Pawn pawn)
        {
            return pawn.apparel?.WornApparel.Any(a => a.def.defName == "DMSL_AirSupportPager") == true ||
                   pawn.inventory?.innerContainer.Any(t => t.def.defName == "DMSL_AirSupportPager") == true;
        }

        public static bool HasRequiredCapacities(Pawn pawn)
        {
            var capacities = pawn.health?.capacities;
            return capacities != null && capacities.CapableOf(PawnCapacityDefOf.Manipulation) &&
                   capacities.CapableOf(PawnCapacityDefOf.Talking) && capacities.CapableOf(PawnCapacityDefOf.Sight);
        }

        private void RestoreLegacyCallBinding()
        {
            if (callJobId != -1 || lord == null) return;
            HediffDef? markerDef = DefDatabase<HediffDef>.GetNamed("DMSL_PagerCarrierMarker", false);
            if (markerDef == null) return;

            foreach (Pawn pawn in lord.ownedPawns)
            {
                if (pawn?.health?.hediffSet?.GetFirstHediffOfDef(markerDef) == null) continue;
                caller = pawn;
                var jobs = pawn.jobs;
                if (jobs == null) return;
                if (jobs.curJob?.def == DMSL_JobDefOf.DMSL_RaidCallAirSupport)
                {
                    callJobId = jobs.curJob.loadID;
                    return;
                }
                foreach (var queued in jobs.jobQueue)
                {
                    if (queued.job?.def == DMSL_JobDefOf.DMSL_RaidCallAirSupport)
                    {
                        callJobId = queued.job.loadID;
                        return;
                    }
                }
                return;
            }
        }

        private void RemoveQueuedCallJob()
        {
            RestoreLegacyCallBinding();
            Pawn? pawn = caller;
            int queuedJobId = callJobId;
            if (pawn?.jobs == null || queuedJobId < 0) return;

            // 只移除本次呼叫，不打断当前任务或其他排队工作。
            pawn.jobs.jobQueue.RemoveAll(pawn, job => job.def == DMSL_JobDefOf.DMSL_RaidCallAirSupport &&
                                                        job.loadID == queuedJobId);
        }

        private void CancelCallJob()
        {
            RestoreLegacyCallBinding();
            RemoveQueuedCallJob();
            callJobId = -2;
            Pawn? pawn = caller;
            if (pawn?.health?.hediffSet != null)
            {
                HediffDef? markerDef = DefDatabase<HediffDef>.GetNamed("DMSL_PagerCarrierMarker", false);
                Hediff? marker = markerDef != null ? pawn.health.hediffSet.GetFirstHediffOfDef(markerDef) : null;
                if (marker != null) pawn.health.RemoveHediff(marker);
            }
        }

        public LordJob_PagerRaid()
        {
        }

        public LordJob_PagerRaid(IntVec3 rallyPoint)
        {
            this.rallyPoint = rallyPoint;
        }

        public override StateGraph CreateGraph()
        {
            StateGraph graph = new StateGraph();

            // Toil A：等待/防御（其他敌人在这里等待）
            LordToil_DefendPoint waitToil = new LordToil_WaitForCall(rallyPoint, this);
            graph.AddToil(waitToil);
            waitForCallToil = waitToil;

            // Toil B：等待空袭完成（Job 完成后进入此状态）
            LordToil_DefendPoint waitForAirstrike = new LordToil_DefendPoint(rallyPoint);
            waitForAirstrikeToil = waitForAirstrike;
            graph.AddToil(waitForAirstrike);

            // Toil C：冲锋
            LordToil_AssaultColony assaultToil = new LordToil_AssaultColony(false);
            graph.AddToil(assaultToil);

            graph.StartingToil = waitToil;

            // 转换1：Job 失败时立即进入 assault（包括携带者死亡的情况）
            Transition failToAssault = new Transition(waitToil, assaultToil);
            failToAssault.AddTrigger(new Trigger_Memo(MemoCallFailed)); // Job 失败信号（来自JobDriver）
            failToAssault.AddTrigger(new Trigger_PagerCarrierFailed()); // 检测携带者死亡或Job失败
            failToAssault.AddPreAction(new TransitionAction_Message("DMSL_PagerRaid_MessageCallFailed".Translate()));
            // 在切换职责前先撤销排队任务，避免进攻状态启动时抢先执行旧呼叫。
            failToAssault.AddPreAction(new TransitionAction_Custom(CancelCallJob));
            graph.AddTransition(failToAssault);

            // 转换2：Job 完成，进入等待空袭状态
            Transition jobDoneToWait = new Transition(waitToil, waitForAirstrike);
            jobDoneToWait.AddTrigger(new Trigger_Memo(MemoCallDone)); // Job 完成信号
            graph.AddTransition(jobDoneToWait);

            // 转换3：空袭完成时进入 assault
            Transition completeToAssault = new Transition(waitForAirstrike, assaultToil);
            completeToAssault.AddTrigger(new Trigger_AerialRaidCompleted()); // 空袭完成信号
            completeToAssault.AddPreAction(new TransitionAction_Message("DMSL_PagerRaid_MessageRaidComplete".Translate()));
            graph.AddTransition(completeToAssault);

            return graph;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref rallyPoint, "rallyPoint");
            Scribe_Values.Look(ref airRaidId, "airRaidId", 0);
            Scribe_Values.Look(ref callJobId, "callJobId", -1);
            Scribe_References.Look(ref caller, "pagerCaller");
        }
    }
}
