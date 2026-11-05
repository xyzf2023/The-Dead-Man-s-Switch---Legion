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
                && (!float.IsFinite(_workDone) || _workDone < 0f || _workDone >= WorkPerPortion
                    || !float.IsFinite(_portionYieldPct) || _portionYieldPct < 0f))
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
            work.initAction = () =>
            {
                // 抵达时复核站位及深矿，处理旧缓存、地形变化和他人已采空的情况。
                if (!WorkGiver_DrillingBargeDeepDrill.CanDrillAt(CenterCell, Map)
                    || !WorkGiver_DrillingBargeDeepDrill.CellHasValuableDeepResource(CenterCell, Map, pawn))
                    pawn.jobs.curDriver.ReadyForNextToil();
            };
            work.tickIntervalAction = delegate (int delta)
            {
                Pawn actor = work.actor;
                float speed = actor.GetStatValue(StatDefOf.DeepDrillingSpeed);
                _workDone += speed * delta;
                _portionYieldPct += speed * delta * actor.GetStatValue(StatDefOf.MiningYield) / WorkPerPortion;
                actor.skills?.Learn(SkillDefOf.Mining, 0.065f * delta);

                if (_workDone >= WorkPerPortion)
                {
                    TryProducePortion(actor, _portionYieldPct);
                    _workDone = 0f;
                    _portionYieldPct = 0f;
                }

                // 包含中心的 21 格内无可采深矿时进入收尾，把下次派工推迟到后续 tick。
                if (!WorkGiver_DrillingBargeDeepDrill.CellHasValuableDeepResource(CenterCell, Map, actor))
                    actor.jobs.curDriver.ReadyForNextToil();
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

        private void TryProducePortion(Pawn driller, float yieldPct)
        {
            Map map = driller.Map;
            // 与选点共用纯深矿查询；资源已耗尽时直接返回，绝不回退产出基岩石块。
            if (!WorkGiver_DrillingBargeDeepDrill.TryGetDeepResource(CenterCell, map,
                out ThingDef resDef, out int countPresent, out IntVec3 cell))
                return;

            int num = Mathf.Min(countPresent, resDef.deepCountPerPortion);
            if (num <= 0)
                return;
            map.deepResourceGrid.SetAt(cell, resDef, countPresent - num);

            int stackCount = Mathf.Max(1, GenMath.RoundRandom(num * yieldPct));
            Thing thing = ThingMaker.MakeThing(resDef);
            thing.stackCount = stackCount;
            GenPlace.TryPlaceThing(thing, CenterCell, map, ThingPlaceMode.Near, null, (IntVec3 p) => p != driller.Position);

            if (driller != null)
                Find.HistoryEventsManager.RecordEvent(new HistoryEvent(HistoryEventDefOf.Mined, driller.Named(HistoryEventArgsNames.Doer)));
        }
    }
}
