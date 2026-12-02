using System;
using System.Collections.Generic;
using DMS_Legion.AXF12;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;
using Verse.Sound;

namespace DMS_Legion.GroundSupport
{
    /// <summary>单个机兵的下降载体；只在接地后把同一个 Pawn 放回地图。</summary>
    public sealed class PawnAerialDrop : Thing, IThingHolderTickable, IThingHolder
    {
        private ThingOwner<Pawn> passenger;
        private Vector3 start;
        private IntVec3 destination;
        private int elapsed;
        private int duration = 24;
        private float height = 2.4f;
        private float dustScale = 1.5f;
        private bool canRoofPunch = true;
        private bool roofPunched;
        private SoundDef? landingSound;
        private Lord? lord;
        private int retryTicks;
        private static Material? shadowMaterial;

        // 下降期间暂停内部 Pawn 的 AI/需求，真实时间仅几十 tick；接地恢复原版 Pawn tick。
        public bool ShouldTickContents => false;
        public override int UpdateRateTicks => 1;
        private Pawn? Passenger => passenger.Count > 0 ? passenger[0] : null;
        private float Progress => Mathf.Clamp01((float)elapsed / Math.Max(1, duration));
        private float CurrentHeight => height * (1f - Progress * Progress);
        private Vector3 GroundPosition
        {
            get
            {
                float t = Progress;
                // 初速较快、随后适度减速；下降高度单独计算。
                return Vector3.Lerp(start, destination.ToVector3Shifted(), 1.5f * t - 0.5f * t * t);
            }
        }
        public override Vector3 DrawPos
        {
            get
            {
                Vector3 result = GroundPosition + Vector3.forward * CurrentHeight;
                float t = Progress;
                result.y = Mathf.Lerp(AltitudeLayer.Skyfaller.AltitudeFor(),
                    Passenger?.def.Altitude ?? AltitudeLayer.Pawn.AltitudeFor(), t);
                return result;
            }
        }

        public PawnAerialDrop() { passenger = new ThingOwner<Pawn>(this); }
        public ThingOwner GetDirectlyHeldThings() => passenger;
        public void GetChildHolders(List<IThingHolder> children)
            => ThingOwnerUtility.AppendThingHoldersFromThings(children, passenger);

        internal static bool TryLaunch(Pawn pawn, ThingOwner source, ThingDef def, Map map,
            Vector3 start, IntVec3 destination, int duration, float height, bool canRoofPunch,
            float dustScale, SoundDef? landingSound, Lord? lord)
        {
            PawnAerialDrop? drop = null;
            try
            {
                drop = (PawnAerialDrop)ThingMaker.MakeThing(def);
                drop.start = start;
                drop.destination = destination;
                drop.duration = duration;
                drop.height = height;
                drop.canRoofPunch = canRoofPunch;
                drop.dustScale = dustScale;
                drop.landingSound = landingSound;
                drop.lord = lord;
                drop.Rotation = pawn.Rotation;
                // 先生成空载体，成功后再转移 Pawn，失败不会丢失来源容器的机兵。
                GenSpawn.Spawn(drop, destination, map, WipeMode.Vanish);
                if (drop.Spawned && AXF12LandingUtility.TryTransferPreservingSource(pawn, source, drop.passenger))
                    return true;
            }
            catch (Exception ex)
            {
                // 转移已完成时不得重试生成另一份载体。
                if (drop?.Spawned == true && drop.passenger.Contains(pawn)) return true;
                Log.ErrorOnce("[DMS_Legion] 机兵离机失败：" + ex, 157202062);
            }
            if (drop != null && !drop.Destroyed && drop.passenger.Count == 0) drop.Destroy();
            return false;
        }

        protected override void TickInterval(int delta)
        {
            if (Passenger == null) { Destroy(); return; }
            elapsed = Math.Min(duration, elapsed + delta);
            // 下降末段检查地面变化，避免在最后一帧才修正被占用的落点。
            if (elapsed < duration)
            {
                if (elapsed >= duration / 2 && !AerialTroopDropUtility.CanLandAt(destination, Map, canRoofPunch, this))
                    TryAdjustDestination();
                return;
            }
            if (retryTicks > 0) { retryTicks -= delta; return; }
            if (!TryLand()) retryTicks = 30;
        }

        private bool TryAdjustDestination()
        {
            if (!AerialTroopDropUtility.TryFindLandingCell(Map, destination, canRoofPunch,
                6f, null, out var cell, this)) return false;
            if (cell != destination)
            {
                // 从当前画面位置续接，保留剩余下落时间；已经接地的重试不播放第二次下落。
                if (elapsed < duration)
                {
                    start = GroundPosition;
                    height = CurrentHeight;
                    duration = Math.Max(1, duration - elapsed);
                    elapsed = 0;
                }
                destination = cell;
                Position = cell;
                roofPunched = false;
            }
            return true;
        }

        private bool TryLand()
        {
            Pawn? pawn = Passenger;
            if (pawn == null) return true;
            if (!AerialTroopDropUtility.CanLandAt(destination, Map, canRoofPunch, this) && !TryAdjustDestination())
                return false;
            try
            {
                if (!roofPunched)
                {
                    RoofDef roof = destination.GetRoof(Map);
                    if (roof != null)
                    {
                        if (!canRoofPunch || roof.isThickRoof) return false;
                        roof.soundPunchThrough?.PlayOneShot(new TargetInfo(destination, Map));
                        // 与原版空投一致，先击穿屋顶再放出机兵，避免刚落地便承受自身造成的塌顶伤害。
                        RoofCollapserImmediate.DropRoofInCells(destination, Map);
                    }
                    roofPunched = true;
                }
                if (!passenger.TryDrop(pawn, destination, Map, ThingPlaceMode.Direct,
                    out Pawn _, null, null)) return false;
            }
            catch (Exception ex)
            {
                // GenSpawn 的后置回调可能在 Pawn 已入场后抛出；此时只完成交接，绝不再次投放。
                if (!pawn.Spawned)
                {
                    if (!pawn.Destroyed && pawn.holdingOwner == null) passenger.TryAdd(pawn, false);
                    Log.ErrorOnce("[DMS_Legion] 机兵落地暂缓，保留载体重试：" + ex, 157202063);
                    return false;
                }
                passenger.Remove(pawn);
            }
            try
            {
                if (lord != null && Map.lordManager.lords.Contains(lord) && !lord.ownedPawns.Contains(pawn))
                    lord.AddPawn(pawn);
                landingSound?.PlayOneShot(new TargetInfo(destination, Map));
                Vector3 position = destination.ToVector3Shifted();
                FleckMaker.ThrowDustPuff(position, Map, dustScale);
                for (int i = 0; i < 4; i++)
                    FleckMaker.ThrowDustPuff(position + Gen.RandomHorizontalVector(0.9f), Map, dustScale * 0.55f);
            }
            finally { Destroy(); }
            return true;
        }

        public override void DynamicDrawPhaseAt(DrawPhase phase, Vector3 drawLoc, bool flip = false)
        {
            Passenger?.DynamicDrawPhaseAt(phase, DrawPos);
            base.DynamicDrawPhaseAt(phase, drawLoc, flip);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            shadowMaterial ??= MaterialPool.MatFrom("Things/Skyfaller/SkyfallerShadowCircle", ShaderDatabase.Transparent);
            Vector3 position = GroundPosition;
            position.y = AltitudeLayer.Shadows.AltitudeFor();
            GenDraw.DrawQuad(shadowMaterial, position, Quaternion.identity,
                Mathf.Lerp(0.6f, 1f, Progress), null);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            // 异常销毁也不能让容器中的机兵失去唯一所有者。
            while (passenger.Count > 0)
                AerialTroopDropUtility.ReturnPawnToWorld(passenger[0], passenger, lord);
            base.Destroy(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref passenger, "passenger", this);
            Scribe_Values.Look(ref start, "start");
            Scribe_Values.Look(ref destination, "destination");
            Scribe_Values.Look(ref elapsed, "elapsed");
            Scribe_Values.Look(ref duration, "duration", 24);
            Scribe_Values.Look(ref height, "height", 2.4f);
            Scribe_Values.Look(ref dustScale, "dustScale", 1.5f);
            Scribe_Values.Look(ref canRoofPunch, "canRoofPunch", true);
            Scribe_Values.Look(ref roofPunched, "roofPunched");
            Scribe_Values.Look(ref retryTicks, "retryTicks");
            Scribe_Defs.Look(ref landingSound, "landingSound");
            Scribe_References.Look(ref lord, "lord");
            if (Scribe.mode == LoadSaveMode.PostLoadInit) passenger ??= new ThingOwner<Pawn>(this);
        }
    }

    // 原版会先遍历地图持有的 Pawn 再废弃地图；提前释放，避免同一 Pawn 被地图与世界重复处理。
    [HarmonyPatch(typeof(MapDeiniter), nameof(MapDeiniter.Deinit))]
    internal static class AerialTroopDropMapRemovalPatch
    {
        private static void Prefix(Map map)
        {
            if (map == null) return;
            AerialSupportCoordinator.Instance?.PrepareTroopsForMapRemoval(map);
            map.GetComponent<AerialSupportRenderer>()?.PrepareTroopsForMapRemoval();
        }
    }
}
