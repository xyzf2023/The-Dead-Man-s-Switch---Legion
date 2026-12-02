using UnityEngine;
using Verse;
using Verse.Sound;

namespace DMS_Legion.GroundSupport.SupportEffects
{
    /// <summary>
    /// 空中支援抵达时的白屏与耳鸣效果，仅在玩家观看来源地图时触发及显示。
    /// </summary>
    public class CompProperties_AerialSupportEffect_WhiteScreenTinnitus : CompProperties
    {
        /// <summary>白屏渐显持续时间（tick）</summary>
        public int whiteScreenFadeInTicks = 60;

        /// <summary>白屏到达最大程度后的保持时间（tick）</summary>
        public int whiteScreenHoldTicks = 180;

        /// <summary>白屏渐隐持续时间（tick）</summary>
        public int whiteScreenFadeOutTicks = 120;

        /// <summary>播放的音效 defName，默认 DMSL_AerialRaid_NuclearTinnitus（静音由 SpawnEffect 在贴图出现时触发）</summary>
        public string soundDefDefName = "DMSL_AerialRaid_NuclearTinnitus";

        public CompProperties_AerialSupportEffect_WhiteScreenTinnitus()
        {
            compClass = typeof(CompAerialSupportEffect_WhiteScreenTinnitus);
        }
    }

    /// <summary>
    /// 空中支援效果组件：白屏 + 耳鸣（供渲染器反射调用）
    /// </summary>
    public class CompAerialSupportEffect_WhiteScreenTinnitus : ThingComp
    {
        public CompProperties_AerialSupportEffect_WhiteScreenTinnitus Props => (CompProperties_AerialSupportEffect_WhiteScreenTinnitus)props;

        /// <summary>
        /// 玩家正在观看支援地图时，启动白屏与耳鸣序列。
        /// </summary>
        public static void ExecuteEffect(IntVec3 targetPos, AerialSupportTypeDef supportType, Map map, CompProperties_AerialSupportEffect_WhiteScreenTinnitus props)
        {
            if (props == null || !SoundMuteState.IsWatchingEffectMap(map))
                return;

            Game? game = Current.Game;
            WhiteScreenTinnitusController? controller = game?.GetComponent<WhiteScreenTinnitusController>();
            if (controller == null && game != null)
            {
                controller = new WhiteScreenTinnitusController(game);
                game.components.Add(controller);
            }
            controller?.StartSequence(map, targetPos, props);
        }
    }

    /// <summary>
    /// 管理活跃的白屏与耳鸣序列，按游戏 tick 更新并绘制白屏。
    /// </summary>
    public class WhiteScreenTinnitusController : GameComponent
    {
        private WhiteScreenTinnitusRequest? activeRequest;

        public WhiteScreenTinnitusController(Game game) : base() { }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref activeRequest, "activeWhiteScreenTinnitusRequest");
        }

        public override void GameComponentTick()
        {
            if (activeRequest == null) return;
            if (activeRequest.Tick())
                activeRequest = null;
        }

        public override void GameComponentOnGUI()
        {
            if (activeRequest == null) return;
            activeRequest.Draw();
        }

        public void StartSequence(Map map, IntVec3 targetPos, CompProperties_AerialSupportEffect_WhiteScreenTinnitus props)
        {
            activeRequest = new WhiteScreenTinnitusRequest(map, targetPos, props);
        }
    }

    /// <summary>
    /// 单次白屏与耳鸣请求，离开来源地图时仍按原定时间推进。
    /// </summary>
    public class WhiteScreenTinnitusRequest : IExposable
    {
        internal const string SoundMarker = "DMSL_WhiteScreenTinnitus";

        private int sourceMapId = -1;
        private IntVec3 targetPos;
        private int startTick;
        private int fadeInTicks;
        private int holdTicks;
        private int fadeOutTicks;
        private string? soundDefDefName;
        private bool soundPlayed;

        private int ElapsedTicks => Find.TickManager.TicksGame - startTick;
        private int TotalTicks => fadeInTicks + holdTicks + fadeOutTicks;

        private Map? WatchedSourceMap => SoundMuteState.GetWatchedEffectMap(sourceMapId);

        public WhiteScreenTinnitusRequest() { }

        public WhiteScreenTinnitusRequest(Map map, IntVec3 targetPos, CompProperties_AerialSupportEffect_WhiteScreenTinnitus props)
        {
            sourceMapId = map.uniqueID;
            this.targetPos = targetPos;
            startTick = Find.TickManager.TicksGame;
            fadeInTicks = props.whiteScreenFadeInTicks > 0 ? props.whiteScreenFadeInTicks : 60;
            holdTicks = props.whiteScreenHoldTicks >= 0 ? props.whiteScreenHoldTicks : 180;
            fadeOutTicks = props.whiteScreenFadeOutTicks > 0 ? props.whiteScreenFadeOutTicks : 120;
            soundDefDefName = string.IsNullOrEmpty(props.soundDefDefName) ? "DMSL_AerialRaid_NuclearTinnitus" : props.soundDefDefName;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref sourceMapId, "sourceMapId", -1);
            Scribe_Values.Look(ref targetPos, "targetPos", IntVec3.Invalid);
            Scribe_Values.Look(ref startTick, "startTick");
            Scribe_Values.Look(ref fadeInTicks, "fadeInTicks", 60);
            Scribe_Values.Look(ref holdTicks, "holdTicks", 180);
            Scribe_Values.Look(ref fadeOutTicks, "fadeOutTicks", 120);
            Scribe_Values.Look(ref soundDefDefName, "soundDefDefName", "DMSL_AerialRaid_NuclearTinnitus");
            Scribe_Values.Look(ref soundPlayed, "soundPlayed", false);
        }

        /// <summary>返回 true 表示序列已结束，可移除</summary>
        public bool Tick()
        {
            if (sourceMapId < 0 || ElapsedTicks >= TotalTicks)
                return true;

            if (!soundPlayed)
            {
                // 首次处理时消费播放机会，返回地图后不会补播。
                soundPlayed = true;
                PlayTinnitus();
            }

            return false;
        }

        private void PlayTinnitus()
        {
            Map? map = WatchedSourceMap;
            if (map == null)
                return;

            SoundDef? def = DefDatabase<SoundDef>.GetNamedSilentFail(soundDefDefName ?? "DMSL_AerialRaid_NuclearTinnitus");
            if (def == null)
                return;

            // 原版按来源地图结束一次性音效，采样仍按音效定义的 onCamera 设置播放。
            SoundInfo info = SoundInfo.InMap(new TargetInfo(targetPos, map));
            info.SetParameter(SoundMarker, 1f);
            try
            {
                def.PlayOneShot(info);
            }
            catch (System.Exception exception)
            {
                Log.ErrorOnce($"[DMS_Legion] 播放核打击耳鸣 {def.defName} 失败：{exception}", Gen.HashCombineInt(GenText.StableStringHash(SoundMarker), def.shortHash));
            }
        }

        /// <summary>根据当前 tick 计算白屏 alpha (0~1)，并在 OnGUI 中绘制全屏白底</summary>
        public void Draw()
        {
            int elapsed = ElapsedTicks;
            if (elapsed >= TotalTicks || WatchedSourceMap == null)
                return;

            float alpha;
            if (elapsed < fadeInTicks)
                alpha = fadeInTicks > 0 ? (float)elapsed / fadeInTicks : 1f;
            else if (elapsed < fadeInTicks + holdTicks)
                alpha = 1f;
            else
                alpha = fadeOutTicks > 0 ? 1f - (float)(elapsed - fadeInTicks - holdTicks) / fadeOutTicks : 0f;

            if (alpha <= 0f) return;

            Rect fullScreen = new Rect(0f, 0f, UI.screenWidth, UI.screenHeight);
            GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
            GUI.DrawTexture(fullScreen, BaseContent.WhiteTex);
            GUI.color = Color.white;
        }
    }
}
