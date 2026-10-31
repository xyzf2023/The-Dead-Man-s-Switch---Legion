using System.Collections.Generic;
using Verse.AI;

namespace DMS_Legion
{
    // 保留旧类名及单 toil 索引，CustomLine 和 MultiTarget 共用请求级选点上下文。
    public class JobDriver_AerialSupport_SelectCustomLine : JobDriver_AerialSupport_SelectTarget
    {
        protected override IEnumerable<Toil> MakeNewToils()
        {
            yield return CreateSelectionToil();
        }

        public void OnTargetSelectionCompleted() => EndJobWith(JobCondition.Succeeded);
        public void OnTargetSelectionCancelled() => EndJobWith(JobCondition.Incompletable);
    }
}
