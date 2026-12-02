using System.Collections.Generic;
using RimWorld;
using Verse;

namespace DMS_Legion.GroundSupport.SupportEffects
{
    public sealed class AerialTroopEntry
    {
        public PawnKindDef kind = null!;
        // 总人数，不是双侧投放的批次数。
        public int count = 1;
    }

    /// <summary>空投编成与双侧硬着陆参数；奇数批次左右交替多一人，末批保留实际剩余人数。</summary>
    public sealed class CompProperties_AerialSupportEffect_TroopDrop : CompProperties
    {
        public List<AerialTroopEntry> pawns = new List<AerialTroopEntry>();
        public FactionDef? factionDef;
        public List<HediffDef> addHediffs = new List<HediffDef>();
        public ThingDef fallingPawnDef = null!;
        public int dropIntervalTicks = 12;
        // 每批总人数，左右交替投放；默认保留旧配置的双人投放。
        public int pawnsPerDrop = 2;
        public int fallDurationTicks = 24;
        // 从离机到接地的前向滑行距离（格），独立于飞机速度和下落时间。
        public float fallForwardDistance = 12f;
        public int maxPawnsPerFlight = 12;
        public int flightIntervalTicks = 120;
        public bool canRoofPunch = true;
        public float dropHeight = 2.4f;
        public float releaseSideOffset = 1.2f;
        public float releaseRearOffset = 3f;
        public float landingSideOffset = 2.8f;
        public float landingScatterRadius = 2f;
        public float landingDustScale = 1.5f;
        public SoundDef? landingSound;

        public CompProperties_AerialSupportEffect_TroopDrop()
        {
            compClass = typeof(CompAerialSupportEffect_TroopDrop);
        }
    }

    public sealed class CompAerialSupportEffect_TroopDrop : ThingComp
    {
        // 沿用已有反射回调；复杂状态由飞行实例持有并存档，不通过静态缓存持有 Pawn。
        public static void UpdateDuringFlight(CustomLineFlight flight, float progress,
            float startProgress, float endProgress, AerialSupportTypeDef supportType, Map map,
            CompProperties_AerialSupportEffect_TroopDrop props)
        {
            flight.TroopDropState?.Tick(flight, map);
        }
    }
}
