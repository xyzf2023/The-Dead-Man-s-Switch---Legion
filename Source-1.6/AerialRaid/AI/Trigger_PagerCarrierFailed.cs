using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS_Legion.AerialRaid
{
    /// <summary>
    /// 检测传呼器携带者是否死亡或Job失败
    /// 如果携带者死亡、消失或不在执行Job，触发失败信号
    /// </summary>
    public class Trigger_PagerCarrierFailed : Trigger
    {
        /// <summary>
        /// 检查间隔（Tick），每 30 tick 检查一次
        /// </summary>
        private const int CheckIntervalTicks = 30;

        /// <summary>
        /// 上一次检查的 Tick
        /// </summary>
        private int lastCheckTick = -1;

        public override bool ActivateOn(Lord lord, TriggerSignal signal)
        {
            // 只在 Tick 信号时检查
            if (signal.type != TriggerSignalType.Tick)
            {
                return false;
            }

            int currentTick = Find.TickManager.TicksGame;

            // 控制检查频率
            if (currentTick - lastCheckTick < CheckIntervalTicks)
            {
                return false;
            }

            lastCheckTick = currentTick;

            // 已排队的任务也是有效呼叫，不应因尚未成为当前任务而判失败。
            return !(lord.LordJob is LordJob_PagerRaid raid) || !raid.HasActiveCall();
        }
    }
}
