using System;
using RimWorld.Planet;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>飞机出现时压低本图的音效和音乐，耳鸣仍在抵达时播放。</summary>
    public class SpawnEffectWorker_MuteExceptTinnitus : SpawnEffectWorker
    {
        public override void ExecuteEffect(IntVec3 spawnPos, AerialSupportTypeDef supportType, Map map)
        {
            if (properties == null) return;
            int durationTicks = properties.durationTicks > 0 ? properties.durationTicks : 300;
            string allowed = string.IsNullOrEmpty(properties.allowedSoundDefName)
                ? "DMSL_AerialRaid_NuclearTinnitus"
                : properties.allowedSoundDefName;
            SoundMuteState.StartMute(map, Find.TickManager.TicksGame + durationTicks, allowed);
        }
    }

    /// <summary>记录最近一次在当前视角触发的静音，切图期间仍按游戏刻计时。</summary>
    public class SoundMuteState : GameComponent
    {
        private int muteMapId = -1;
        private int muteUntilTick;
        private string allowedSoundDefName = "";

        public SoundMuteState(Game game) { }

        public override void ExposeData()
        {
            base.ExposeData();
            // 旧档未记录来源地图，其静音请求自然失效。
            Scribe_Values.Look(ref muteMapId, "muteMapId", -1);
            Scribe_Values.Look(ref muteUntilTick, "muteUntilTick", 0);
            Scribe_Values.Look(ref allowedSoundDefName, "allowedSoundDefName", "");
        }

        internal static bool IsWatchingEffectMap(Map? map) => map != null && GetWatchedEffectMap(map.uniqueID) == map;

        internal static Map? GetWatchedEffectMap(int mapId)
        {
            if (mapId < 0 || Current.ProgramState != ProgramState.Playing || DMSL_ModSettings.settings?.playNuclearStrikeAudioVisual != true)
                return null;
            Map? map = Find.CurrentMap;
            return map?.uniqueID == mapId && WorldRendererUtility.DrawingMap ? map : null;
        }

        public static void StartMute(Map map, int endTick, string allowedDefName)
        {
            if (!IsWatchingEffectMap(map)) return;
            SoundMuteState? state = Current.Game.GetComponent<SoundMuteState>();
            if (state == null) return;
            state.muteMapId = map.uniqueID;
            state.muteUntilTick = endTick;
            state.allowedSoundDefName = allowedDefName;
        }

        internal static SoundMuteState? ActiveMute
        {
            get
            {
                SoundMuteState? state = Current.Game?.GetComponent<SoundMuteState>();
                if (state == null || state.muteMapId < 0 || Find.TickManager == null || Find.TickManager.TicksGame >= state.muteUntilTick)
                    return null;
                return GetWatchedEffectMap(state.muteMapId) != null ? state : null;
            }
        }

        public static bool ShouldBlockSound(SoundDef? soundDef)
        {
            SoundMuteState? state = ActiveMute;
            return soundDef != null && state != null
                && !string.Equals(soundDef.defName, state.allowedSoundDefName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
