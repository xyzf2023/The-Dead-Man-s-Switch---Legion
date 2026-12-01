using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse.Sound;

namespace DMS_Legion.GroundSupport.SupportEffects
{
    [HarmonyPatch(typeof(Sample), "ContextVolumeMultiplier", MethodType.Getter)]
    public static class SampleContextVolumeMutePatch
    {
        [HarmonyPostfix]
        public static void Postfix(Sample __instance, ref float __result)
        {
            // 地图或设置切换后，已经开始播放的本次耳鸣也随之结束。
            if (__instance is SampleOneShot shot && shot.ExternalParams.TryGetValue(WhiteScreenTinnitusRequest.SoundMarker, out _)
                && !SoundMuteState.IsWatchingEffectMap(shot.Map))
            {
                shot.info.volumeFactor = 0f;
                __result = 0f;
                return;
            }

            if (SoundMuteState.ShouldBlockSound(__instance.subDef?.parentDef))
                __result = 0f;
        }
    }

    [HarmonyPatch]
    public static class NuclearStrikeMusicVolumePatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(MusicManagerPlay), nameof(MusicManagerPlay.MusicUpdate));
            yield return AccessTools.Method(typeof(MusicManagerPlay), "PlaySong");
        }

        // 仅过滤更新音源和开始播放时写入的音量，保留原版曲序及环境声混音判断。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo volumeGetter = AccessTools.PropertyGetter(typeof(MusicManagerPlay), nameof(MusicManagerPlay.CurSanitizedVolume));
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
                if (instruction.Calls(volumeGetter))
                    yield return CodeInstruction.Call(typeof(NuclearStrikeMusicVolumePatch), nameof(ApplyMute));
            }
        }

        private static float ApplyMute(float volume) => SoundMuteState.ActiveMute == null ? volume : 0f;
    }
}
