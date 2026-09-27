using System.Collections.Generic;
using DMS_Legion.GroundSupport;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    public class JobDriver_AerialSupport_SelectTarget : JobDriver
    {
        private AerialSupportSelectionContext? context;
        private AerialSupportTargetSelector? selector;
        private bool selectionStarted;
        private bool finishing;

        public override bool TryMakePreToilReservations(bool errorOnFailed) => pawn.Reserve(pawn, job);
        public override bool? IsSameJobAs(Job other) => ReferenceEquals(job, other);

        public override void ExposeData()
        {
            Scribe_Deep.Look(ref context, "aerialSupportSelectionContext");
            base.ExposeData();
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            // 保持旧版的两个 toil 及其索引，读档后在原选点 toil 重新启动 UI。
            yield return new Toil { defaultCompleteMode = ToilCompleteMode.Instant };
            yield return CreateSelectionToil();
        }

        protected Toil CreateSelectionToil()
        {
            AddFinishAction(_ =>
            {
                finishing = true;
                selector?.Cancel();
            });
            return new Toil
            {
                defaultCompleteMode = ToilCompleteMode.Never,
                initAction = BeginSelection,
                tickAction = BeginSelection
            };
        }

        public void BeginSelection()
        {
            if (selectionStarted || finishing) return;
            selectionStarted = true;
            var coordinator = AerialSupportCoordinator.Instance;
            context ??= coordinator?.TakeSelectionContext(pawn, job.loadID)
                ?? pawn.Map?.GetComponent<AerialSupportRenderer>()?.TakeLegacySelectionContext(pawn, job.loadID);
            if (coordinator == null || context?.map == null || context.supportType == null || !context.CanAccept())
            {
                EndJobWith(JobCondition.Incompletable);
                return;
            }

            selector = new AerialSupportTargetSelector();
            selector.StartSelection(pawn, context.map,
                AerialSupportCoordinator.GetPointCountForSupportType(context.supportType),
                points =>
                {
                    if (finishing) return;
                    if (!context.CanAccept())
                    {
                        Messages.Message("DMSL_AerialSupport_RequestChanged".Translate(), MessageTypeDefOf.RejectInput);
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    if (!coordinator.TryQueueSupport(points, context.map, context.supportType, out _, out var reason, pawn))
                    {
                        Messages.Message(reason.Translate(), MessageTypeDefOf.RejectInput);
                        EndJobWith(JobCondition.Incompletable);
                        return;
                    }
                    context.ConsumeOnce();
                    AerialSupportCoordinator.NotifySupportAccepted(pawn, context.supportType, points);
                    EndJobWith(JobCondition.Succeeded);
                },
                () =>
                {
                    if (finishing) return;
                    Messages.Message("DMSL_AerialSupport_Cancelled".Translate(), MessageTypeDefOf.RejectInput);
                    EndJobWith(JobCondition.Incompletable);
                });
        }
    }
}
