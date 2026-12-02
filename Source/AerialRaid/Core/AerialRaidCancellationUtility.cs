using DMS_Legion.AerialRaid.AerialRaidComponents;
using DMS_Legion.GroundSupport;
using Verse;

namespace DMS_Legion.AerialRaid
{
    /// <summary>拦截与返航共同撤销倒计时及未入场队列，不影响已经投放的效果。</summary>
    public static class AerialRaidCancellationUtility
    {
        public const string SourceTag = "EnemyRaid";

        public static bool HasCancelableRaid(Map map) =>
            map.GetComponent<AerialRaidPrePhaseComponent>()?.GetRemainingTicks() > 0 ||
            AerialSupportCoordinator.Instance?.HasQueuedRequests(map, SourceTag) == true;

        public static bool TryCancel(Map map)
        {
            var prePhase = map.GetComponent<AerialRaidPrePhaseComponent>();
            bool countdown = prePhase?.GetRemainingTicks() > 0;
            if (countdown) prePhase!.SetExecutionCount(0);
            int queued = AerialSupportCoordinator.Instance?.CancelQueuedRequests(map, SourceTag) ?? 0;
            if ((countdown || queued > 0) && prePhase?.LastGeneratedRequest != null)
                prePhase.LastGeneratedRequest.IsIntercepted = true;
            return countdown || queued > 0;
        }
    }
}
