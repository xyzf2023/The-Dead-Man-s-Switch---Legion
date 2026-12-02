using System;
using System.Collections.Generic;
using System.Linq;
using DMS_Legion.AerialRaid;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace DMS_Legion.AXF12
{
    /// <summary>拦截任务及其完整运输内容；保留旧字段名以兼容已有存档。</summary>
    public class AXF12InterceptCacheEntry : IExposable
    {
        public List<ActiveTransporterInfo> Transporters = new List<ActiveTransporterInfo>();
        public Map? OriginMap;
        public PlanetTile OriginTile = PlanetTile.Invalid;
        public IntVec3 OriginCell;
        public Rot4 OriginRotation = Rot4.Invalid;
        public int EndTick;
        public Map? TargetMap;
        public string TransportShipDefName = "DMSL_AXF12_OffsetConfig";

        public void ExposeData()
        {
            Scribe_Collections.Look(ref Transporters, "transporters", LookMode.Deep);
            Scribe_References.Look(ref OriginMap, "originMap");
            Scribe_Values.Look(ref OriginTile, "originTile", PlanetTile.Invalid);
            Scribe_Values.Look(ref OriginCell, "originCell");
            Scribe_Values.Look(ref OriginRotation, "originRotation", Rot4.Invalid);
            Scribe_Values.Look(ref EndTick, "endTick");
            Scribe_References.Look(ref TargetMap, "targetMap");
            Scribe_Values.Look(ref TransportShipDefName, "transportShipDefName", "DMSL_AXF12_OffsetConfig");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                Transporters ??= new List<ActiveTransporterInfo>();
                TransportShipDefName ??= "DMSL_AXF12_OffsetConfig";
            }
        }
    }

    /// <summary>所有任务共用的待降落记录，成功交给入场动画或远行队后才移除。</summary>
    public class AXF12PendingLandingEntry : IExposable
    {
        public List<ActiveTransporterInfo> Transporters = new List<ActiveTransporterInfo>();
        public Map? OriginMap;
        public PlanetTile OriginTile = PlanetTile.Invalid;
        public IntVec3 OriginCell;
        public Rot4 OriginRotation = Rot4.Invalid;
        public int EndTick;
        public string TransportShipDefName = "DMSL_AXF12_OffsetConfig";
        // 旧存档的 pendingLandings 全部来自成功拦截，缺字段时仍应受损。
        public bool ApplyInterceptDurabilityDamage = true;
        public bool WarningIssued;
        public int FailedLandingAttempts;
        public bool CaravanWarningIssued;
        // 远行队由 WorldObjects 保存，船体由当前持有者保存；这里只存引用以继续未完成的交接。
        public Caravan? FallbackCaravan;
        public Building_PassengerShuttle? FallbackShuttle;

        public void ExposeData()
        {
            Scribe_Collections.Look(ref Transporters, "transporters", LookMode.Deep);
            Scribe_References.Look(ref OriginMap, "originMap");
            Scribe_Values.Look(ref OriginTile, "originTile", PlanetTile.Invalid);
            Scribe_Values.Look(ref OriginCell, "originCell");
            Scribe_Values.Look(ref OriginRotation, "originRotation", Rot4.Invalid);
            Scribe_Values.Look(ref EndTick, "endTick");
            Scribe_Values.Look(ref TransportShipDefName, "transportShipDefName", "DMSL_AXF12_OffsetConfig");
            Scribe_Values.Look(ref ApplyInterceptDurabilityDamage, "applyInterceptDurabilityDamage", true);
            Scribe_Values.Look(ref WarningIssued, "warningIssued", false);
            Scribe_Values.Look(ref FailedLandingAttempts, "failedLandingAttempts", 0);
            Scribe_Values.Look(ref CaravanWarningIssued, "caravanWarningIssued", false);
            Scribe_References.Look(ref FallbackCaravan, "fallbackCaravan");
            Scribe_References.Look(ref FallbackShuttle, "fallbackShuttle");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                Transporters ??= new List<ActiveTransporterInfo>();
                TransportShipDefName ??= "DMSL_AXF12_OffsetConfig";
            }
        }
    }

    /// <summary>复用拦截缓存保管返航飞机；按间隔重试，连续失败后安全转为停驻的远行队。</summary>
    public class AXF12InterceptCache : GameComponent, IThingHolder
    {
        private const int LandingRetryTicks = 600;
        internal const int LandingAttemptsBeforeCaravan = 3;
        public static AXF12InterceptCache? Instance => Current.Game?.GetComponent<AXF12InterceptCache>();

        private List<AXF12InterceptCacheEntry> entries = new List<AXF12InterceptCacheEntry>();
        private List<AXF12PendingLandingEntry> pendingLandings = new List<AXF12PendingLandingEntry>();

        public AXF12InterceptCache(Game game)
        {
        }

        public static AXF12InterceptCache GetOrCreate()
        {
            var cache = Instance;
            if (cache == null)
            {
                cache = new AXF12InterceptCache(Current.Game);
                Current.Game.components.Add(cache);
            }
            return cache;
        }

        public void AddEntry(AXF12InterceptCacheEntry entry)
        {
            if (entry?.Transporters == null || entry.Transporters.Count == 0 || entries.Contains(entry))
                return;
            var existing = entries.FirstOrDefault(e => e.Transporters.Any(entry.Transporters.Contains));
            if (existing != null)
            {
                foreach (var transporter in entry.Transporters)
                    if (!existing.Transporters.Contains(transporter)) existing.Transporters.Add(transporter);
                AdoptTransporters(existing.Transporters);
                return;
            }
            var pending = pendingLandings.FirstOrDefault(p => p.Transporters.Any(entry.Transporters.Contains));
            if (pending != null)
            {
                foreach (var transporter in entry.Transporters)
                    if (!pending.Transporters.Contains(transporter)) pending.Transporters.Add(transporter);
                AdoptTransporters(pending.Transporters);
                return;
            }
            entries.Add(entry);
            AdoptTransporters(entry.Transporters);
        }

        public AXF12PendingLandingEntry QueueLanding(List<ActiveTransporterInfo> transporters, Map? originMap,
            PlanetTile originTile, IntVec3 originCell, string shipDefName, bool applyDamage = false,
            Rot4? originRotation = null)
        {
            var existing = pendingLandings.FirstOrDefault(p => p.Transporters.Any(transporters.Contains));
            if (existing != null)
            {
                foreach (var transporter in transporters)
                    if (!existing.Transporters.Contains(transporter)) existing.Transporters.Add(transporter);
                AdoptTransporters(existing.Transporters);
                return existing;
            }
            // 原版 DoArrivalAction 会 Clear 原列表，必须由新列表接管同一批运输内容。
            var pending = new AXF12PendingLandingEntry
            {
                Transporters = new List<ActiveTransporterInfo>(transporters),
                OriginMap = originMap,
                OriginTile = originTile,
                OriginCell = originCell,
                OriginRotation = originRotation ?? Rot4.Invalid,
                TransportShipDefName = shipDefName,
                EndTick = Find.TickManager.TicksGame,
                ApplyInterceptDurabilityDamage = applyDamage
            };
            pendingLandings.Add(pending);
            AdoptTransporters(pending.Transporters);
            return pending;
        }

        private void AdoptTransporters(List<ActiveTransporterInfo> transporters)
        {
            foreach (var transporter in transporters)
            {
                if (transporter == null) continue;
                transporter.parent = this;
                // 缓存自行深度保存乘员，不能同时在 WorldPawns 中保存或被世界 Pawn 回收。
                foreach (Thing thing in ThingOwnerUtility.GetAllThingsRecursively(transporter))
                {
                    if (thing is Pawn pawn && pawn.IsWorldPawn())
                        Find.WorldPawns.RemovePawn(pawn);
                }
                transporter.savePawnsWithReferenceMode = false;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref entries, "entries", LookMode.Deep);
            Scribe_Collections.Look(ref pendingLandings, "pendingLandings", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                entries ??= new List<AXF12InterceptCacheEntry>();
                pendingLandings ??= new List<AXF12PendingLandingEntry>();
                entries.RemoveAll(e => e == null);
                pendingLandings.RemoveAll(e => e == null);
            }
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            foreach (var entry in entries) AdoptTransporters(entry.Transporters);
            foreach (var entry in pendingLandings) AdoptTransporters(entry.Transporters);
        }

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                var entry = entries[i];
                if (entry.EndTick > now) continue;
                entry.EndTick = now + LandingRetryTicks;
                try
                {
                    // 先接管返航内容，取消空袭或发信异常也不能丢掉飞机。
                    var pending = QueueLanding(entry.Transporters, entry.OriginMap,
                        entry.OriginTile, entry.OriginCell, entry.TransportShipDefName, originRotation: entry.OriginRotation);
                    entries.RemoveAt(i);
                    entry.Transporters.Clear();
                    if (AXF12LandingUtility.IsLoadedMap(entry.TargetMap)
                        && AerialRaidCancellationUtility.TryCancel(entry.TargetMap!))
                    {
                        pending.ApplyInterceptDurabilityDamage = true;
                        pending.EndTick = now + 600;
                        Find.LetterStack.ReceiveLetter("DMSL_AXF12_InterceptSuccessLetterTitle".Translate(),
                            "DMSL_AXF12_InterceptSuccessLetterText".Translate(), LetterDefOf.PositiveEvent);
                    }
                    else
                    {
                        Messages.Message("DMSL_AerialSupport_InterceptTooLate".Translate(), MessageTypeDefOf.NeutralEvent);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"[DMS_Legion][AXF12] 拦截结算异常，运输内容仍由缓存保管：{ex}");
                }
            }

            for (int i = pendingLandings.Count - 1; i >= 0; i--)
            {
                var pending = pendingLandings[i];
                if (pending.EndTick > now) continue;
                pending.EndTick = now + LandingRetryTicks;
                // 入场动画末尾失败也累计次数。交接开始后只继续交接，不再尝试降落剩余内容。
                bool attemptedCaravan = pending.FailedLandingAttempts >= LandingAttemptsBeforeCaravan
                    || pending.FallbackCaravan != null;
                if (attemptedCaravan)
                {
                    if (TryFinishAsCaravan(pending))
                    {
                        pendingLandings.RemoveAt(i);
                        NotifyCaravanFallback(pending);
                        continue;
                    }
                    if (pending.FallbackCaravan != null) continue;
                }
                string failureReason = "没有已加载的返航地图或玩家家园地图。";
                bool landed = false;
                try
                {
                    Map? map = ResolveLandingMap(pending);
                    if (map != null)
                    {
                        landed = TransportersArrivalAction_AXF12Return.TryDoLandingAtMap(
                            pending.Transporters, map, pending.OriginCell, pending.TransportShipDefName,
                            pending.ApplyInterceptDurabilityDamage, pending.FailedLandingAttempts, out failureReason,
                            pending.OriginRotation);
                    }
                }
                catch (Exception ex)
                {
                    failureReason = ex.ToString();
                }

                if (landed)
                {
                    pendingLandings.RemoveAt(i);
                    if (pending.WarningIssued)
                        Messages.Message("MessageShuttleArrived".Translate(), MessageTypeDefOf.TaskCompletion);
                }
                else
                {
                    pending.FailedLandingAttempts = Math.Min(LandingAttemptsBeforeCaravan - 1,
                        Math.Max(0, pending.FailedLandingAttempts)) + 1;
                    if (!attemptedCaravan && pending.FailedLandingAttempts >= LandingAttemptsBeforeCaravan
                        && TryFinishAsCaravan(pending))
                    {
                        pendingLandings.RemoveAt(i);
                        NotifyCaravanFallback(pending);
                        continue;
                    }
                    if (!pending.WarningIssued)
                    {
                        pending.WarningIssued = true;
                        Log.Warning($"[DMS_Legion][AXF12] 返航暂缓，保留飞机与内容并每 {LandingRetryTicks} tick 重试：{failureReason}");
                        Messages.Message("DMSL_AXF12_LandingDelayed".Translate(LandingAttemptsBeforeCaravan),
                            MessageTypeDefOf.NeutralEvent);
                    }
                }
            }
        }

        private static bool TryFinishAsCaravan(AXF12PendingLandingEntry pending)
        {
            string failureReason;
            try
            {
                if (AXF12CaravanFallbackUtility.TryFormCaravan(pending, out failureReason)) return true;
            }
            catch (Exception ex)
            {
                failureReason = ex.ToString();
            }
            if (!pending.CaravanWarningIssued)
            {
                pending.CaravanWarningIssued = true;
                Log.Warning($"[DMS_Legion][AXF12] 远行队交接尚未完成，保留现有持有关系等待重试：{failureReason}");
                Messages.Message("DMSL_AXF12_CaravanFallbackDelayed".Translate(), MessageTypeDefOf.NeutralEvent);
            }
            return false;
        }

        private static void NotifyCaravanFallback(AXF12PendingLandingEntry pending)
        {
            // 完成交接并移除队列后才通知；UI 回调异常不能再次生成远行队。
            try
            {
                Find.LetterStack.ReceiveLetter("DMSL_AXF12_CaravanFallbackTitle".Translate(),
                    "DMSL_AXF12_CaravanFallbackText".Translate(), LetterDefOf.NeutralEvent, pending.FallbackCaravan);
            }
            catch (Exception ex)
            {
                Log.Error($"[DMS_Legion][AXF12] 已组成远行队，但通知失败：{ex}");
            }
        }

        private static Map? ResolveLandingMap(AXF12PendingLandingEntry entry)
        {
            if (AXF12LandingUtility.IsLoadedMap(entry.OriginMap)) return entry.OriginMap;
            Map? original = Find.Maps.FirstOrDefault(m => m.Tile == entry.OriginTile && AXF12LandingUtility.IsLoadedMap(m));
            return original ?? Find.Maps.FirstOrDefault(m => m.IsPlayerHome && AXF12LandingUtility.IsLoadedMap(m));
        }

        public IThingHolder? ParentHolder => null;
        public ThingOwner GetDirectlyHeldThings() => null!;

        public bool HasLivingFreeColonist => (entries.Count > 0 || pendingLandings.Count > 0)
            && ThingOwnerUtility.GetAllThingsRecursively(this).OfType<Pawn>()
                .Any(p => !p.Dead && !p.Destroyed && p.IsColonist && p.HostFaction == null);

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            foreach (var entry in entries) outChildren.AddRange(entry.Transporters.Where(t => t != null));
            foreach (var entry in pendingLandings) outChildren.AddRange(entry.Transporters.Where(t => t != null));
        }
    }

    // 原版只统计地图、远行队和飞行世界对象；缓存中的最后一名殖民者也仍然存活。
    [HarmonyPatch(typeof(GameEnder), nameof(GameEnder.CheckOrUpdateGameOver))]
    public static class AXF12CachedPawns_GameEnder_Patch
    {
        public static bool Prefix(GameEnder __instance)
        {
            if (AXF12InterceptCache.Instance?.HasLivingFreeColonist != true) return true;
            __instance.gameEnding = false;
            return false;
        }
    }
}
