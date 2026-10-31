using System;
using RimWorld;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>
    /// 飞机出现时：仅负责静音（不播放任何音效）。在一段时间内将除 allowedSoundDefName 外的所有音效的 ContextVolumeMultiplier 置 0；
    /// 耳鸣由白屏组件在到达时播放。通过 Harmony 对 Sample.get_ContextVolumeMultiplier 的 Postfix 实现（方案 A，不修改 Prefs）。
    /// </summary>
    public class SpawnEffectWorker_MuteExceptTinnitus : SpawnEffectWorker
    {
        public override void ExecuteEffect(IntVec3 spawnPos, AerialSupportTypeDef supportType, Map map)
        {
            if (properties == null) return;
            int durationTicks = properties.durationTicks > 0 ? properties.durationTicks : 300;
            string allowed = string.IsNullOrEmpty(properties.allowedSoundDefName)
                ? "DMSL_AerialRaid_NuclearTinnitus"
                : properties.allowedSoundDefName;
            SoundMuteState.StartMute(Find.TickManager.TicksGame + durationTicks, allowed);

            // 背景音乐：调用原版 API 立即停止并静音 durationTicks 对应时长，结束后自动播下一首
            float durationSec = durationTicks / 60f;
            Find.MusicManagerPlay?.ForceFadeoutAndSilenceFor(durationSec, 0f, true);
        }
    }

    /// <summary>
    /// 当前游戏的静音状态：随存档保存截止 tick 和允许音效，避免跨游戏会话残留或重启后丢失。
    /// 在 muteUntilTick 之前，除 allowedSoundDefName 外的所有音效的 ContextVolumeMultiplier 被置 0（方案 A）。
    /// </summary>
    public class SoundMuteState : GameComponent
    {
        private int muteUntilTick;
        private string allowedSoundDefName = "";

        public SoundMuteState(Game game) { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref muteUntilTick, "muteUntilTick", 0);
            Scribe_Values.Look(ref allowedSoundDefName, "allowedSoundDefName", "");
        }

        public static void StartMute(int endTick, string allowedDefName)
        {
            SoundMuteState? state = Current.Game?.GetComponent<SoundMuteState>();
            if (state == null) return;
            // 保留后一次请求覆盖截止时间和允许音效的规则，不叠加静音时长。
            state.muteUntilTick = endTick;
            state.allowedSoundDefName = allowedDefName ?? "";
        }

        /// <summary>当前是否处于静音期且应拦截该音效（即：在静音期内且 defName 不是允许的）</summary>
        public static bool ShouldBlockSound(SoundDef? soundDef)
        {
            try
            {
                if (soundDef == null) return false;
                // 未进入存档（主菜单、存档加载中等）时不拦截
                SoundMuteState? state = Current.Game?.GetComponent<SoundMuteState>();
                if (state == null || state.muteUntilTick <= 0 || Find.TickManager == null) return false;
                if (Find.TickManager.TicksGame >= state.muteUntilTick) return false;
                if (string.IsNullOrEmpty(state.allowedSoundDefName)) return true;
                return !string.Equals(soundDef.defName, state.allowedSoundDefName, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }
}
