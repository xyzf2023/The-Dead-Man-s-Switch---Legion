using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace DMS_Legion.AXF12
{
    public class TransportersArrivalAction_AXF12Return : TransportersArrivalAction
    {
        private IntVec3 originCell;
        private Rot4 originRotation = Rot4.Invalid;
        private string? transportShipDefName = "DMSL_AXF12_OffsetConfig";

        // 返航不再强行生成已经被放弃的地图；交给可存档的待降落队列选图、重试。
        public override bool GeneratesMap => false;

        public TransportersArrivalAction_AXF12Return()
        {
        }

        public TransportersArrivalAction_AXF12Return(IntVec3 originCell, string transportShipDefName,
            Rot4? originRotation = null)
        {
            this.originCell = originCell;
            this.originRotation = originRotation ?? Rot4.Invalid;
            this.transportShipDefName = transportShipDefName;
        }

        public override void Arrived(List<ActiveTransporterInfo> transporters, PlanetTile tile)
        {
            AXF12InterceptCache.GetOrCreate().QueueLanding(transporters,
                Find.Maps.FirstOrDefault(m => m.Tile == tile), tile, originCell,
                transportShipDefName ?? "DMSL_AXF12_OffsetConfig", originRotation: originRotation);
        }

        /// <summary>
        /// 先校验落点、转移货物，再交给原版入场任务。失败保留原物体并撤销入场任务，供缓存重试。
        /// </summary>
        public static bool TryDoLandingAtMap(List<ActiveTransporterInfo> transporters, Map map,
            IntVec3 originCell, string shipDefName, bool applyInterceptDurabilityDamage,
            int failedLandingAttempts, out string failureReason, Rot4? originRotation = null)
        {
            failureReason = string.Empty;
            var shipDef = DefDatabase<TransportShipDef>.GetNamedSilentFail(shipDefName);
            if (shipDef?.shipThing == null || shipDef.arrivingSkyfaller == null)
            {
                failureReason = $"运输船或入场定义缺失：{shipDefName}";
                return false;
            }

            Thing? shuttle = null;
            ThingOwner? source = null;
            foreach (var info in transporters)
            {
                shuttle = info?.innerContainer?.FirstOrDefault(t => t.def == shipDef.shipThing && !t.Destroyed);
                if (shuttle == null) continue;
                source = info!.innerContainer;
                break;
            }
            if (shuttle == null || source == null)
            {
                failureReason = "运输内容中没有可用的 AXF-12，保留内容等待处理。";
                return false;
            }

            var shuttleComp = shuttle.TryGetComp<CompShuttle>();
            var cargoComp = shuttle.TryGetComp<CompTransporter>();
            if (shuttleComp == null || cargoComp?.innerContainer == null)
            {
                failureReason = $"{shuttle.ThingID} 缺少穿梭机或运输组件。";
                return false;
            }
            // 旧存档没有朝向字段，继续使用过去的默认朝向。
            Rot4 landingRotation = originRotation.HasValue && originRotation.Value.IsValid
                ? originRotation.Value : shuttle.def.defaultPlacingRot;
            if (!AXF12LandingUtility.TryFindLandingCell(map, originCell, shuttle.def, out IntVec3 landingCell, landingRotation))
            {
                failureReason = $"地图 {map.uniqueID} 没有同时满足机身、交互格和入场占地要求的安全落点。";
                return false;
            }

            // 船体仍留在原运输容器中。部分转移失败时，已转入机舱的货物也仍被缓存持有。
            foreach (var info in transporters)
            {
                if (info?.innerContainer == null) continue;
                foreach (Thing thing in info.innerContainer.ToList())
                {
                    if (thing == shuttle) continue;
                    if (!AXF12LandingUtility.TryTransferPreservingSource(thing, info.innerContainer, cargoComp.innerContainer))
                    {
                        failureReason = $"{shuttle.ThingID} 无法接收货物 {thing.ThingID}，未销毁剩余物品。";
                        return false;
                    }
                }
            }

            TransportShip? transportShip = null;
            ShipJob_Arrive? arriveJob = null;
            bool landed = false;
            try
            {
                shuttle.SetFactionDirect(Faction.OfPlayer);
                shuttle.Rotation = landingRotation;
                shuttleComp.acceptChildren = true;
                var reconComp = shuttle.TryGetComp<Comp_AXF12ReconLaunch>();
                if (reconComp != null)
                {
                    reconComp.FailedReturnLandingAttempts = failedLandingAttempts;
                    reconComp.ReturnLandingInProgress = true;
                }
                // 与原版 DropShuttle 一致复用原 TransportShip，避免重复注册同一船体。
                transportShip = shuttleComp.shipParent;
                if (transportShip == null || transportShip.Disposed)
                    transportShip = TransportShipMaker.MakeTransportShip(shipDef, null, shuttle);

                arriveJob = (ShipJob_Arrive)ShipJobMaker.MakeShipJob(ShipJobDefOf.Arrive);
                arriveJob.cell = landingCell;
                arriveJob.mapParent = map.Parent;
                // ForceJob 自身会启动本任务，不能先由 Start 执行残留的旧任务队列。
                transportShip.started = true;
                source.Remove(shuttle);
                // 保留具体任务引用，以便失败时撤销它，防止重试再生成一份入场动画。
                transportShip.ForceJob(arriveJob);
                landed = shuttle.SpawnedOrAnyParentSpawned;
                if (!landed)
                    failureReason = $"{shuttle.ThingID} 的入场任务没有生成地图实体。";
            }
            catch (Exception ex)
            {
                // 生成之后的信号回调即使报错，飞机已经由地图接管，不能再次降落同一架飞机。
                landed = shuttle.SpawnedOrAnyParentSpawned;
                failureReason = ex.ToString();
                if (landed)
                {
                    if (transportShip != null && arriveJob != null)
                    {
                        // TryStart 在生成动画之后抛异常时，原版还没把任务从队列移到 curJob。
                        // 接续已生成动画的等待阶段，禁止下一 tick 再次执行 TryStart。
                        transportShip.RemoveJob(arriveJob);
                        arriveJob.jobState = ShipJobState.Working;
                        transportShip.curJob = arriveJob;
                    }
                    Log.Warning($"[DMS_Legion][AXF12] 飞机已入场，后续回调异常：{ex}");
                }
            }
            finally
            {
                if (!landed)
                {
                    try
                    {
                        if (arriveJob != null) transportShip?.RemoveJob(arriveJob);
                    }
                    finally
                    {
                        // 包括 SkyfallerMaker 已接管船体、GenSpawn 尚未成功的中间状态。
                        if (!shuttle.Destroyed && !source.Contains(shuttle)
                            && !source.TryAddOrTransfer(shuttle, false))
                        {
                            Log.Error($"[DMS_Legion][AXF12] 无法把 {shuttle.ThingID} 退回返航容器。");
                        }
                    }
                }
            }

            if (!landed) return false;
            try
            {
                if (applyInterceptDurabilityDamage) ApplyInterceptDamage(shuttle);
                if (shipDef.playerShuttle)
                {
                    var unloadJob = (ShipJob_Unload)ShipJobMaker.MakeShipJob(ShipJobDefOf.Unload);
                    unloadJob.dropMode = TransportShipDropMode.PawnsOnly;
                    transportShip!.AddJob(unloadJob);
                }
            }
            catch (Exception ex)
            {
                // 已完成内容交接，后处理异常不能令旧记录再尝试降落、再次扣耐久。
                Log.Error($"[DMS_Legion][AXF12] {shuttle.ThingID} 已入场，但返航后处理失败：{ex}");
            }
            return true;
        }

        internal static void ApplyInterceptDamage(Thing shuttle)
        {
            if (shuttle.HitPoints <= 0) return;
            int takeoffHP = shuttle.HitPoints;
            int minHP = Math.Max(1, (int)Math.Ceiling(takeoffHP / 2.0));
            shuttle.HitPoints = Rand.Range(minHP, takeoffHP + 1);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref originCell, "originCell");
            Scribe_Values.Look(ref originRotation, "originRotation", Rot4.Invalid);
            Scribe_Values.Look(ref transportShipDefName, "transportShipDefName");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
                transportShipDefName ??= "DMSL_AXF12_OffsetConfig";
        }
    }
}
