using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace DMS_Legion.AXF12
{
    /// <summary>降落重试耗尽后，把同一架飞机和运输内容交给原版远行队；失败保留原容器。</summary>
    internal static class AXF12CaravanFallbackUtility
    {
        public static bool TryFormCaravan(AXF12PendingLandingEntry pending, out string failureReason)
        {
            failureReason = string.Empty;
            var caravan = pending.FallbackCaravan;
            // 回调可能在接收首名乘员前失败；若空队伍已被移除，原内容仍在缓存，可重新交接。
            if (caravan != null && caravan.Destroyed && caravan.PawnsListForReading.Count == 0)
                pending.FallbackCaravan = caravan = null;

            var shuttle = pending.FallbackShuttle ?? pending.Transporters
                .Where(t => t?.innerContainer != null)
                .SelectMany(t => t.innerContainer)
                .OfType<Building_PassengerShuttle>()
                .FirstOrDefault(t => !t.Destroyed && t.def.defName == "DMSL_AXF12_OffsetConfig");
            if (shuttle == null || shuttle.Destroyed || shuttle.SpawnedOrAnyParentSpawned)
            {
                failureReason = "没有可交接的、尚未落地的 AXF-12 船体。";
                return false;
            }
            var cargo = shuttle.TryGetComp<CompTransporter>()?.innerContainer;
            if (cargo == null)
            {
                failureReason = "船体缺少运输容器，保留原内容。";
                return false;
            }

            var contents = pending.Transporters.Where(t => t?.innerContainer != null)
                .SelectMany(t => t.innerContainer).Concat(cargo).Where(t => t != shuttle).Distinct().ToList();
            var pawns = contents.OfType<Pawn>().ToList();
            if (caravan != null) pawns.AddRange(caravan.PawnsListForReading.Where(p => !pawns.Contains(p)));
            // 被抱着的乘员也成为远行队成员；不拆开棺材等货物内部的持有关系。
            for (int i = 0; i < pawns.Count; i++)
            {
                if (pawns[i].carryTracker?.CarriedThing is Pawn carried && !pawns.Contains(carried))
                    pawns.Add(carried);
            }
            if (pawns.Any(p => p.Dead || p.Destroyed))
            {
                failureReason = "运输内容存在无法加入远行队的死亡或销毁乘员，保留内容等待处理。";
                return false;
            }
            Pawn? receiver = pawns.FirstOrDefault(p => p.inventory?.innerContainer != null
                && CaravanUtility.IsOwner(p, Faction.OfPlayer));
            if (receiver == null)
            {
                failureReason = "没有可持有飞机且拥有远行队的存活乘员。";
                return false;
            }

            pending.FallbackShuttle = shuttle;
            if (caravan == null)
            {
                if (!TryFindFallbackTile(pending, out PlanetTile tile))
                {
                    failureReason = "出发地附近没有可组成远行队的合法世界格。";
                    return false;
                }
                // 对照 CaravanMaker 初始化；先记录再注册，回调中断也能继续同一支队伍。
                caravan = (Caravan)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.Caravan);
                caravan.Tile = tile;
                caravan.SetFaction(Faction.OfPlayer);
                caravan.SetUniqueId(Find.UniqueIDsManager.GetNextCaravanID());
                pending.FallbackCaravan = caravan;
                Find.WorldObjects.Add(caravan);
            }
            if (caravan.Destroyed || !caravan.Spawned)
            {
                failureReason = "已开始交接的远行队不在世界地图中，剩余内容继续保管。";
                return false;
            }

            // 首先移出接收船体的乘员，防止出现“乘员背包持有仍装着自己的飞机”的持有环。
            pawns.Remove(receiver);
            pawns.Insert(0, receiver);
            foreach (Pawn pawn in pawns)
            {
                if (!TryTransferPawn(pawn, caravan))
                {
                    failureReason = $"乘员 {pawn.ThingID} 尚未交给远行队。";
                    return false;
                }
                // 与 Caravan.AddPawn 保持一致；安全转移完成后再处理非本阵营乘员的俘虏身份。
                if (CaravanUtility.ShouldAutoCapture(pawn, caravan.Faction))
                    pawn.guest.CapturedBy(caravan.Faction);
            }
            foreach (Thing thing in contents.Where(t => !(t is Pawn)))
            {
                if (thing.holdingOwner == null
                    || !AXF12LandingUtility.TryTransferPreservingSource(thing, thing.holdingOwner, receiver.inventory.innerContainer))
                {
                    failureReason = $"货物 {thing.ThingID} 尚未交给远行队。";
                    return false;
                }
            }
            // 所有乘员、货物已移出后才转交船体；燃料、航弹及其他组件状态随原实例保留。
            if (!caravan.PawnsListForReading.Any(p => p.inventory?.innerContainer.Contains(shuttle) == true))
            {
                if (shuttle.holdingOwner == null
                    || !AXF12LandingUtility.TryTransferPreservingSource(shuttle, shuttle.holdingOwner, receiver.inventory.innerContainer))
                {
                    failureReason = "船体尚未交给远行队。";
                    return false;
                }
            }
            if (cargo.Count != 0 || pending.Transporters.Any(t => t?.innerContainer?.Count > 0))
            {
                failureReason = "交接后仍有未转移内容，保留记录继续处理。";
                return false;
            }

            if (pending.ApplyInterceptDurabilityDamage)
            {
                TransportersArrivalAction_AXF12Return.ApplyInterceptDamage(shuttle);
                pending.ApplyInterceptDurabilityDamage = false;
            }
            ReleaseFailedArrival(shuttle);
            var reconComp = shuttle.TryGetComp<Comp_AXF12ReconLaunch>();
            if (reconComp != null)
            {
                reconComp.FailedReturnLandingAttempts = 0;
                reconComp.ReturnLandingInProgress = false;
            }
            if (string.IsNullOrEmpty(caravan.Name)) caravan.Name = CaravanNameGenerator.GenerateCaravanName(caravan);
            caravan.RecacheInventory();
            caravan.pather.StopDead();
            return true;
        }

        private static void ReleaseFailedArrival(Building_PassengerShuttle shuttle)
        {
            var shuttleComp = shuttle.TryGetComp<CompShuttle>();
            TransportShip? ship = shuttleComp?.shipParent;
            if (ship == null || ship.def?.playerShuttle != true) return;
            // Arrive 不可中断。留着旧任务会让玩家从远行队再次起飞后，原版 ArriveAt 一直排队。
            // 玩家穿梭机的 Dispose 只解除管理对象，不销毁船体；任务信号异常也必须解除旧任务。
            ship.started = false;
            try
            {
                ship.Dispose();
            }
            catch (System.Exception ex)
            {
                Log.Warning($"[DMS_Legion][AXF12] 远行队已接管船体，解除旧入场任务时回调异常：{ex}");
            }
            finally
            {
                Find.TransportShipManager.DeregisterShipObject(ship);
                if (shuttleComp!.shipParent == ship) shuttleComp.shipParent = null;
            }
        }

        private static bool TryTransferPawn(Pawn pawn, Caravan caravan)
        {
            if (caravan.ContainsPawn(pawn))
            {
                if (!pawn.IsWorldPawn()) Find.WorldPawns.PassToWorld(pawn);
                return pawn.IsWorldPawn();
            }
            ThingOwner? source = pawn.holdingOwner;
            if (source == null || pawn.Spawned) return false;
            bool wasWorldPawn = pawn.IsWorldPawn();
            try
            {
                // Caravan.pawns 只保存引用，先注册 WorldPawns，避免转移回调异常留下无保存入口的乘员。
                if (!wasWorldPawn) Find.WorldPawns.PassToWorld(pawn);
                return pawn.IsWorldPawn()
                    && AXF12LandingUtility.TryTransferPreservingSource(pawn, source, caravan.pawns);
            }
            finally
            {
                // 仍由缓存深度保存的乘员不能同时留在 WorldPawns；已成功转移的乘员则保留注册。
                if (!caravan.ContainsPawn(pawn) && !wasWorldPawn && pawn.IsWorldPawn())
                    Find.WorldPawns.RemovePawn(pawn);
            }
        }

        private static bool TryFindFallbackTile(AXF12PendingLandingEntry pending, out PlanetTile tile)
        {
            var roots = new List<PlanetTile>();
            if (AXF12LandingUtility.IsLoadedMap(pending.OriginMap)) roots.Add(pending.OriginMap!.Tile);
            roots.Add(pending.OriginTile);
            roots.AddRange(Find.Maps.Where(m => m.IsPlayerHome && AXF12LandingUtility.IsLoadedMap(m)).Select(m => m.Tile));
            foreach (PlanetTile root in roots.Distinct())
            {
                if (!root.Valid) continue;
                try
                {
                    // 轨道等禁止远行队的层先投影到地表，再找最近的可通行格；不生成或重新打开地图。
                    PlanetTile candidate = root.LayerDef.canFormCaravans
                        ? root : Find.WorldGrid.Surface.GetClosestTile_NewTemp(root);
                    if (candidate.Valid && GenWorldClosest.TryFindClosestTile(candidate,
                        t => t.LayerDef.canFormCaravans && !Find.World.Impassable(t), out tile))
                        return true;
                }
                catch (System.Exception)
                {
                    // 旧存档的层或世界格可能已被删除，继续检查仍可用的家园位置。
                }
            }
            tile = PlanetTile.Invalid;
            return false;
        }
    }
}
