using System;
using System.Collections.Generic;
using DMS_Legion.GroundSupport.SupportEffects;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace DMS_Legion.GroundSupport
{
    /// <summary>单架飞机的载荷。未释放的 Pawn 仅在此容器中深度保存。</summary>
    public sealed class AerialTroopDropState : IExposable, IThingHolder
    {
        private ThingOwner<Pawn> passengers;
        private Map? map;
        private Lord? lord;
        private ThingDef fallingPawnDef = null!;
        private List<IntVec3> landingCells = new List<IntVec3>();
        private List<Vector3> releasePositions = new List<Vector3>();
        // 部分投送可跳过不可用位置，保留每个实际载荷原有的离机时刻。
        private List<int> releaseTicks = new List<int>();
        private int nextPawn;
        private int firstReleaseTick;
        private int intervalTicks;
        private int pawnsPerDrop = 2;
        private int fallTicks;
        private bool canRoofPunch;
        private float height;
        private float dustScale;
        private SoundDef? landingSound;
        private bool releaseWarning;

        public float Height => height;
        public bool HasPassengers => passengers.Count > 0;
        public IThingHolder? ParentHolder => map;
        public ThingOwner GetDirectlyHeldThings() => passengers;
        public void GetChildHolders(List<IThingHolder> children)
            => ThingOwnerUtility.AppendThingHoldersFromThings(children, passengers);

        public AerialTroopDropState() { passengers = new ThingOwner<Pawn>(this); }

        internal AerialTroopDropState(Map map, CompProperties_AerialSupportEffect_TroopDrop props,
            int firstReleaseTick, List<IntVec3> cells, List<Vector3> positions, List<int>? ticks = null) : this()
        {
            this.map = map;
            this.firstReleaseTick = firstReleaseTick;
            landingCells = cells;
            releasePositions = positions;
            releaseTicks = ticks ?? new List<int>();
            fallingPawnDef = props.fallingPawnDef;
            intervalTicks = props.dropIntervalTicks;
            pawnsPerDrop = props.pawnsPerDrop;
            fallTicks = props.fallDurationTicks;
            canRoofPunch = props.canRoofPunch;
            height = props.dropHeight;
            dustScale = props.landingDustScale;
            landingSound = props.landingSound;
        }

        internal void SetLord(Lord value) => lord = value;
        internal bool Load(Pawn pawn) => passengers.TryAdd(pawn, false);
        internal void UnloadForRollback() => passengers.Clear();

        internal void Tick(CustomLineFlight flight, Map ownerMap)
        {
            map = ownerMap;
            // 一批内所有机兵拥有同一离机 tick；只在成功交接后推进索引。
            while (nextPawn >= 0 && nextPawn < landingCells.Count && nextPawn < releasePositions.Count && passengers.Count > 0 &&
                flight.ElapsedFlightTicks >= (nextPawn < releaseTicks.Count ? releaseTicks[nextPawn] :
                    firstReleaseTick + (nextPawn / pawnsPerDrop) * intervalTicks))
            {
                Pawn pawn = passengers[0];
                if (pawn.Destroyed || pawn.Dead)
                {
                    AerialTroopDropUtility.ReturnPawnToWorld(pawn, passengers, lord);
                    nextPawn++;
                    continue;
                }
                if (!PawnAerialDrop.TryLaunch(pawn, passengers, fallingPawnDef, map,
                    releasePositions[nextPawn], landingCells[nextPawn], fallTicks, height,
                    canRoofPunch, dustScale, landingSound, lord))
                {
                    if (!releaseWarning)
                    {
                        releaseWarning = true;
                        Log.Warning("[DMS_Legion] 空投载体暂时无法生成，保留机兵并重试。");
                    }
                    break;
                }
                nextPawn++;
            }
        }

        /// <summary>撤销、地图移除或异常离场时保留原 Pawn，交还世界系统；失败则继续保有容器。</summary>
        internal bool ReturnToWorld()
        {
            for (int i = passengers.Count - 1; i >= 0; i--)
            {
                try { AerialTroopDropUtility.ReturnPawnToWorld(passengers[i], passengers, lord); }
                catch (Exception ex)
                {
                    Log.ErrorOnce("[DMS_Legion] 空投机兵回收失败，保留载荷：" + ex, 157202061);
                }
            }
            return passengers.Count == 0;
        }

        public void ExposeData()
        {
            Scribe_Deep.Look(ref passengers, "passengers", this);
            Scribe_References.Look(ref map, "map");
            Scribe_References.Look(ref lord, "lord");
            Scribe_Defs.Look(ref fallingPawnDef, "fallingPawnDef");
            Scribe_Collections.Look(ref landingCells, "landingCells", LookMode.Value);
            Scribe_Collections.Look(ref releasePositions, "releasePositions", LookMode.Value);
            Scribe_Collections.Look(ref releaseTicks, "releaseTicks", LookMode.Value);
            Scribe_Values.Look(ref nextPawn, "nextPawn");
            Scribe_Values.Look(ref firstReleaseTick, "firstReleaseTick");
            Scribe_Values.Look(ref intervalTicks, "intervalTicks", 12);
            Scribe_Values.Look(ref pawnsPerDrop, "pawnsPerDrop", 2);
            Scribe_Values.Look(ref fallTicks, "fallTicks", 24);
            Scribe_Values.Look(ref canRoofPunch, "canRoofPunch", true);
            Scribe_Values.Look(ref height, "height", 2.4f);
            Scribe_Values.Look(ref dustScale, "dustScale", 1.5f);
            Scribe_Defs.Look(ref landingSound, "landingSound");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                passengers ??= new ThingOwner<Pawn>(this);
                pawnsPerDrop = Math.Max(2, pawnsPerDrop);
                landingCells ??= new List<IntVec3>();
                releasePositions ??= new List<Vector3>();
                releaseTicks ??= new List<int>();
            }
        }
    }
}
