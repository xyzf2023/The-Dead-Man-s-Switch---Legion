using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    public class JobDriver_DrillingBargeDeepDrill : JobDriver
    {
        private const float WorkPerPortion = 8000f;

        private float _workDone;
        private float _portionYieldPct;

        private IntVec3 CenterCell => job.targetA.Cell;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref _workDone, "workDone", 0f);
            Scribe_Values.Look(ref _portionYieldPct, "portionYieldPct", 0f);
            if (Scribe.mode == LoadSaveMode.PostLoadInit
                && (float.IsNaN(_workDone) || _workDone < 0f || _workDone >= WorkPerPortion
                    || float.IsNaN(_portionYieldPct) || _portionYieldPct < 0f || float.IsPositiveInfinity(_portionYieldPct)))
            {
                // 旧档缺失字段默认从零开始；损坏的成对进度不可参与下一轮产出。
                _workDone = 0f;
                _portionYieldPct = 0f;
            }
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.CanReserve(CenterCell, 1, -1, null, false))
                return false;
            return pawn.Reserve(CenterCell, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            yield return Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.OnCell);

            Toil work = ToilMaker.MakeToil("DrillingBargeDeepDrill_Work");
            DeepResourceGridTrackerComponent? tracker = null;
            work.initAction = () =>
            {
                // 抵达时复核站位及深矿，处理旧缓存、地形变化和他人已采空的情况。
                if (!WorkGiver_DrillingBargeDeepDrill.CanDrillAt(CenterCell, Map)
                    || !WorkGiver_DrillingBargeDeepDrill.HasDrillWorkAt(CenterCell, Map, pawn))
                    pawn.jobs.curDriver.ReadyForNextToil();
            };
            work.tickIntervalAction = delegate (int delta)
            {
                Pawn actor = work.actor;
                tracker ??= DeepResourceGridTrackerComponent.GetOrCreate(Map)!;
                // 优先续交可尝试的批次，暂时放不下的批次可换站续交。
                if (tracker.TryDeliverPending(CenterCell, actor))
                    return;
                if (!WorkGiver_DrillingBargeDeepDrill.TryGetDeepResource(CenterCell, Map,
                    out ThingDef resource, out int available, out IntVec3 oreCell,
                    applyExclusions: true, pendingTracker: tracker))
                {
                    ReadyForNextToil();
                    return;
                }
                float speed = actor.GetStatValue(StatDefOf.DeepDrillingSpeed);
                _workDone += speed * delta;
                _portionYieldPct += speed * delta * actor.GetStatValue(StatDefOf.MiningYield) / WorkPerPortion;
                actor.skills?.Learn(SkillDefOf.Mining, 0.065f * delta);

                if (_workDone >= WorkPerPortion)
                {
                    int oreUnits = Mathf.Min(available, resource.deepCountPerPortion);
                    if (oreUnits > 0)
                    {
                        tracker.StartPortion(oreCell, resource, oreUnits, _portionYieldPct);
                        tracker.TryDeliverPending(CenterCell, actor);
                    }
                    _workDone = 0f;
                    _portionYieldPct = 0f;
                }
            };
            work.defaultCompleteMode = ToilCompleteMode.Never;
            work.WithEffect(EffecterDefOf.Drill, TargetIndex.A);
            work.WithProgressBar(TargetIndex.A, () => Mathf.Clamp01(_workDone / WorkPerPortion));
            work.FailOnCannotTouch(TargetIndex.A, PathEndMode.OnCell);
            work.activeSkill = () => SkillDefOf.Mining;
            yield return work;

            // 可选短时等待，把“找下一格”推到后续 tick，进一步分散负载
            yield return Toils_General.Wait(45, TargetIndex.None);

            Toil finish = ToilMaker.MakeToil("DrillingBargeDeepDrill_Finish");
            finish.initAction = () => { };
            finish.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return finish;
        }
    }
}
