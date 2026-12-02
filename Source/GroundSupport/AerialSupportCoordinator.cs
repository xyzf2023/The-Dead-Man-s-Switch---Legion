using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;
using Verse.AI;
using Verse.AI.Group;
using DMS_Legion.GroundSupport.SupportEffects;

namespace DMS_Legion.GroundSupport
{
    /// <summary>支援请求入口。地图、排队状态和受理结果均属于请求本身。</summary>
    public class AerialSupportCoordinator : GameComponent, IThingHolder
    {
        public static AerialSupportCoordinator? Instance => Current.Game?.GetComponent<AerialSupportCoordinator>();
        private readonly Dictionary<string, List<AerialSupportTypeDef>> componentSupportTypes = new Dictionary<string, List<AerialSupportTypeDef>>();
        private List<DelayedFlightInfo> delayedFlights = new List<DelayedFlightInfo>();
        private int nextRequestId = 1;
        private List<AerialSupportSelectionContext> queuedSelections = new List<AerialSupportSelectionContext>();

        // 旧版本没有保存此队列；缺失节点按空队列读取，不改动已保存的 activeFlights。
        private sealed class DelayedFlightInfo : IExposable
        {
            public AircraftFlight? flight;
            public Map? map;
            public int requestId;
            public int creationTick;
            public int renderDelayTicks;
            public int soundDelayTicks;
            public SoundDef? soundDef;
            public bool soundPlayed;
            public bool renderStarted;
            public string? sourceTag;

            public void ExposeData()
            {
                Scribe_Deep.Look(ref flight, "flight");
                Scribe_References.Look(ref map, "map");
                Scribe_Values.Look(ref requestId, "requestId");
                Scribe_Values.Look(ref creationTick, "creationTick");
                Scribe_Values.Look(ref renderDelayTicks, "renderDelayTicks");
                Scribe_Values.Look(ref soundDelayTicks, "soundDelayTicks");
                Scribe_Defs.Look(ref soundDef, "soundDef");
                Scribe_Values.Look(ref soundPlayed, "soundPlayed");
                Scribe_Values.Look(ref renderStarted, "renderStarted");
                Scribe_Values.Look(ref sourceTag, "sourceTag");
            }
        }

        public AerialSupportCoordinator(Game game)
        {
            foreach (var ability in DefDatabase<AbilityDef>.AllDefs)
            {
                var props = ability.comps?.OfType<CompProperties_AerialSupport>().FirstOrDefault();
                if (props?.supportedSupportTypes?.Count > 0)
                    componentSupportTypes[ability.defName] = props.supportedSupportTypes
                        .Select(name => DefDatabase<AerialSupportTypeDef>.GetNamedSilentFail(name))
                        .Where(def => def != null).ToList();
            }
        }

        public IThingHolder? ParentHolder => null;
        public ThingOwner GetDirectlyHeldThings() => null!;
        public void GetChildHolders(List<IThingHolder> children)
        {
            foreach (var info in delayedFlights)
                if (info.flight != null) children.Add(info.flight);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref queuedSelections, "aerialSupportQueuedSelections", LookMode.Deep);
            Scribe_Collections.Look(ref delayedFlights, "aerialSupportDelayedFlights", LookMode.Deep);
            Scribe_Values.Look(ref nextRequestId, "aerialSupportNextRequestId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                queuedSelections ??= new List<AerialSupportSelectionContext>();
                delayedFlights ??= new List<DelayedFlightInfo>();
                delayedFlights.RemoveAll(info => info == null ||
                    ((info.map == null || (!info.renderStarted && info.flight?.supportType == null)) &&
                        (info.flight?.TryReleaseContents() ?? true)));
                nextRequestId = Math.Max(1, nextRequestId);
            }
        }

        /// <summary>仅查询还未交给地图渲染器的指定来源请求。</summary>
        public bool HasQueuedRequests(Map map, string sourceTag) =>
            map != null && !string.IsNullOrEmpty(sourceTag) &&
            delayedFlights.Any(info => info.map == map && !info.renderStarted &&
                (info.sourceTag ?? info.flight?.sourceTag) == sourceTag);

        /// <summary>只撤销未入场请求；已入场飞行和已生成的效果不在此阶段撤销。</summary>
        public int CancelQueuedRequests(Map map, string sourceTag) =>
            map == null || string.IsNullOrEmpty(sourceTag) ? 0 :
            delayedFlights.RemoveAll(info => info.map == map && !info.renderStarted &&
                (info.sourceTag ?? info.flight?.sourceTag) == sourceTag &&
                (info.flight?.TryReleaseContents() ?? true));

        internal void PrepareTroopsForMapRemoval(Map map)
        {
            foreach (var info in delayedFlights)
                if (info.map == map) info.flight?.TryReleaseContents();
        }

        public bool StartSelectionJob(Pawn pawn, AerialSupportTypeDef type,
            RoyalTitlePermitDef? permit = null, Faction? faction = null, bool free = false)
        {
            if (pawn?.Map == null || pawn.jobs == null || type == null) return false;
            type = type.EffectiveType;
            var jobDef = type.flightPathType == "Normal"
                ? DMSL_JobDefOf.DMSL_AerialSupport_SelectTarget : DMSL_JobDefOf.DMSL_AerialSupport_SelectCustomLine;
            Job job = JobMaker.MakeJob(jobDef);
            job.playerForced = true;
            var context = new AerialSupportSelectionContext
            {
                caller = pawn, map = pawn.Map, supportType = type, jobLoadId = job.loadID,
                permitDef = permit, faction = faction, free = free
            };
            // TryTakeOrderedJob 可能立即启动，也可能进入 shift 队列；cachedDriver 不会随排队 Job 存档。
            queuedSelections.Add(context);
            if (pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc)) return true;
            queuedSelections.Remove(context);
            return false;
        }

        internal AerialSupportSelectionContext? TakeSelectionContext(Pawn pawn, int jobLoadId)
        {
            var context = queuedSelections.Find(c => c.caller == pawn && c.jobLoadId == jobLoadId);
            if (context != null) queuedSelections.Remove(context);
            return context;
        }

        public void RequestAerialSupportTypes(Pawn instigator, string sourceDefName, Action<List<AerialSupportTypeDef>> callback)
        {
            callback(componentSupportTypes.TryGetValue(sourceDefName, out var types)
                ? new List<AerialSupportTypeDef>(types) : new List<AerialSupportTypeDef>());
        }

        public static bool ValidateRequest(List<IntVec3>? points, Map? map, AerialSupportTypeDef? supportType, out string reason)
        {
            reason = string.Empty;
            if (map == null || supportType == null || points == null)
                reason = "DMSL_AerialSupport_InvalidRequest";
            else if (map.generatorDef?.isUnderground == true)
                reason = "DMSL_AerialSupport_AreaUnavailable";
            else if (AerialSupportConfigUtility.Errors(supportType).Any())
                reason = "DMSL_AerialSupport_InvalidConfiguration";
            else if (points.Count != GetPointCountForSupportType(supportType) || points.Count == 0)
                reason = "DMSL_AerialSupport_InvalidTargets";
            else if (points.Any(point => !supportType.EffectiveType.AllowsTarget(point, map)))
                reason = "DMSL_AerialSupport_InvalidTargets";
            else if (supportType.EffectiveType.flightPathType == "CustomLine" && points[0] == points[1])
                reason = "DMSL_AerialSupport_LineTooShort";
            return reason.Length == 0;
        }

        /// <summary>只在校验与入队成功后返回 true；返回的 ID 表示已受理，不表示效果已执行。</summary>
        public bool TryQueueSupport(List<IntVec3> points, Map map, AerialSupportTypeDef supportType,
            out int requestId, out string reason, Pawn? instigator = null, string? sourceTag = null)
            => TryQueueSupport(points, map, supportType, out requestId, out reason, instigator, sourceTag, null);

        public bool TryQueueSupport(List<IntVec3> points, Map map, AerialSupportTypeDef supportType,
            out int requestId, out string reason, Pawn? instigator, string? sourceTag,
            AerialTroopDropRequest? troopRequest)
        {
            requestId = 0;
            if (!ValidateRequest(points, map, supportType, out reason)) return false;
            supportType = supportType.EffectiveType;
            if (AerialTroopDropUtility.Properties(supportType) != null)
            {
                if (!AerialTroopDropUtility.TryPrepare(points, map, supportType, troopRequest,
                    out var prepared, out reason)) return false;
                return QueuePreparedTroops(new List<PreparedTroopDrop> { prepared }, map,
                    out requestId, out reason, instigator, sourceTag);
            }
            var renderer = map.GetComponent<AerialSupportRenderer>();
            if (renderer == null)
            {
                reason = "DMSL_AerialSupport_Unavailable";
                return false;
            }
            try
            {
                var flight = CreateFlightForSupportType(new List<IntVec3>(points), supportType, renderer);
                requestId = nextRequestId++;
                flight.requestId = requestId;
                flight.instigator = instigator;
                flight.sourceTag = sourceTag;
                delayedFlights.Add(new DelayedFlightInfo
                {
                    flight = flight, map = map, requestId = requestId, sourceTag = sourceTag,
                    creationTick = Find.TickManager.TicksGame,
                    renderDelayTicks = Math.Max(0, supportType.renderDelayTicks),
                    soundDelayTicks = Math.Max(0, supportType.soundDelayTicks),
                    soundDef = supportType.appearSoundDef
                });
                return true;
            }
            catch (Exception ex)
            {
                requestId = 0;
                reason = "DMSL_AerialSupport_Unavailable";
                Log.Error($"[DMS_Legion] 支援入队失败 ({supportType.defName}): {ex}");
                return false;
            }
        }

        /// <summary>多个编组整体受理，共享请求 ID；所有落点和载荷准备完成后才入队。</summary>
        public bool TryQueueTroopDrops(List<AerialTroopDropGroup> groups, Map map,
            out int requestId, out string reason, string? sourceTag = null)
            => TryQueueTroopDrops(groups, map, out requestId, out reason, sourceTag, null);

        /// <summary>可选返回实际入队的编组中心，用于定位支援抵达信。</summary>
        public bool TryQueueTroopDrops(List<AerialTroopDropGroup> groups, Map map,
            out int requestId, out string reason, string? sourceTag, List<IntVec3>? queuedCenters)
        {
            requestId = 0;
            reason = "DMSL_AerialSupport_InvalidRequest";
            queuedCenters?.Clear();
            if (groups == null || groups.Count == 0 || map == null) return false;
            var prepared = new List<PreparedTroopDrop>();
            var sharedLords = new Dictionary<AerialTroopDropRequest, Lord>();
            var reservedCells = new HashSet<IntVec3>();
            try
            {
                foreach (var group in groups)
                {
                    if (group?.supportType == null || AerialSupportConfigUtility.Errors(group.supportType).Any())
                    {
                        reason = "DMSL_AerialSupport_InvalidConfiguration";
                        foreach (var item in prepared) item.Rollback();
                        return false;
                    }
                    var request = group.request;
                    // 同一请求对象代表同一部队；不同飞机编组仍共享战斗/医疗 Lord。
                    if (request != null && sharedLords.TryGetValue(request, out var sharedLord))
                        request = new AerialTroopDropRequest
                        {
                            existingPawns = request.existingPawns, faction = request.faction,
                            existingLord = sharedLord, lordJob = request.lordJob
                        };
                    if (!AerialTroopDropUtility.TryPrepareNear(group.center, map, group.supportType.EffectiveType,
                        request, out var itemPrepared, out reason, reservedCells, group.maxFlights,
                        group.allowPartial, group.preferredDirection))
                    {
                        foreach (var item in prepared) item.Rollback();
                        return false;
                    }
                    prepared.Add(itemPrepared);
                    if (group.request != null && itemPrepared.lord != null)
                        sharedLords[group.request] = itemPrepared.lord;
                }
                if (prepared.All(item => item.flights.Count == 0))
                {
                    reason = "DMSL_AerialTroopDrop_NoLandingCells";
                    return true;
                }
                if (!QueuePreparedTroops(prepared, map, out requestId, out reason, null, sourceTag)) return false;
                if (queuedCenters != null)
                    for (int i = 0; i < prepared.Count; i++)
                        if (prepared[i].flights.Count > 0) queuedCenters.Add(groups[i].center);
                return true;
            }
            catch (Exception ex)
            {
                foreach (var item in prepared) item.Rollback();
                reason = "DMSL_AerialSupport_Unavailable";
                Log.Error("[DMS_Legion] 空投编组受理失败：" + ex);
                return false;
            }
        }

        private bool QueuePreparedTroops(List<PreparedTroopDrop> groups, Map map,
            out int requestId, out string reason, Pawn? instigator, string? sourceTag)
        {
            requestId = 0;
            reason = string.Empty;
            int id = nextRequestId++;
            try
            {
                var pending = new List<DelayedFlightInfo>();
                int delay = 0;
                foreach (var group in groups)
                    foreach (var flight in group.flights)
                    {
                        var type = flight.supportType!;
                        flight.requestId = id;
                        flight.instigator = instigator;
                        flight.sourceTag = sourceTag;
                        pending.Add(new DelayedFlightInfo
                        {
                            flight = flight, map = map, requestId = id, sourceTag = sourceTag,
                            creationTick = Find.TickManager.TicksGame,
                            renderDelayTicks = checked(Math.Max(0, type.renderDelayTicks) + delay),
                            soundDelayTicks = checked(Math.Max(0, type.soundDelayTicks) + delay),
                            soundDef = type.appearSoundDef
                        });
                        delay = checked(delay + group.flightIntervalTicks);
                    }
                delayedFlights.AddRange(pending);
                requestId = id;
                return true;
            }
            catch (Exception ex)
            {
                delayedFlights.RemoveAll(info => info.requestId == id);
                foreach (var group in groups) group.Rollback();
                reason = "DMSL_AerialSupport_Unavailable";
                Log.Error("[DMS_Legion] 空投入队失败：" + ex);
                return false;
            }
        }

        // 保留既有公开入口，供旧调用方使用。
        public void RequestSupportAt(IntVec3 targetCell, Map map, AerialSupportTypeDef supportType)
            => RequestSupportAt(targetCell, map, supportType, null);

        public void RequestSupportAt(List<IntVec3> points, Map map, AerialSupportTypeDef supportType)
        {
            if (!TryQueueSupport(points, map, supportType, out _, out var reason))
                Log.Warning($"[DMS_Legion] 支援未受理: {reason}");
        }

        public void RequestSupportAt(IntVec3 targetCell, Map map, AerialSupportTypeDef supportType, Pawn? instigator)
        {
            var points = new List<IntVec3> { targetCell };
            if (TryQueueSupport(points, map, supportType, out _, out var reason, instigator))
            {
                if (instigator != null) NotifySupportAccepted(instigator, supportType, points);
            }
            else Messages.Message(reason.Translate(), MessageTypeDefOf.RejectInput);
        }

        public void ExecuteAerialSupport(Pawn instigator, AerialSupportTypeDef supportType,
            Action<List<IntVec3>>? onCompleted = null, Action? onCancelled = null)
            => BeginSelection(instigator, instigator?.Map, supportType, onCompleted, onCancelled);

        public void ExecuteAerialSupport(Map map, AerialSupportTypeDef supportType,
            Action<List<IntVec3>>? onCompleted = null, Action? onCancelled = null)
            => BeginSelection(null, map, supportType, onCompleted, onCancelled);

        private void BeginSelection(Pawn? pawn, Map? map, AerialSupportTypeDef supportType,
            Action<List<IntVec3>>? onAccepted, Action? onCancelled)
        {
            if (map == null || supportType == null || map.generatorDef?.isUnderground == true)
            {
                Messages.Message("DMSL_AerialSupport_AreaUnavailable".Translate(), MessageTypeDefOf.RejectInput);
                onCancelled?.Invoke();
                return;
            }
            var selector = new AerialSupportTargetSelector();
            selector.StartSelection(pawn, map, supportType, points =>
            {
                if (TryQueueSupport(points, map, supportType, out _, out var reason, pawn)) onAccepted?.Invoke(points);
                else
                {
                    Messages.Message(reason.Translate(), MessageTypeDefOf.RejectInput);
                    onCancelled?.Invoke();
                }
            }, () => onCancelled?.Invoke());
        }

        public static int GetPointCountForSupportType(AerialSupportTypeDef supportType)
        {
            if (supportType == null) return 1;
            supportType = supportType.EffectiveType;
            if (supportType.flightPathType == "CustomLine") return 2;
            if (supportType.flightPathType == "MultiTarget") return supportType.selectionPointCount;
            return 1;
        }

        public void StartTargetSelectionForJob(Pawn pawn, JobDriver_AerialSupport_SelectCustomLine jobDriver)
            => jobDriver.BeginSelection();

        internal static void NotifySupportAccepted(Pawn pawn, AerialSupportTypeDef supportType, List<IntVec3> points)
        {
            if (supportType.cooldownTicks > 0)
                pawn.abilities?.abilities.Find(ab => ab.def.defName == "DMSL_Ability_AerialSupport")?.StartCooldown(supportType.cooldownTicks);
            string key = points.Count == 1 ? "DMSL_AerialSupport_ConfirmedSingle" : "DMSL_AerialSupport_ConfirmedMultiple";
            var message = points.Count == 1 ? key.Translate(supportType.label, points[0]) : key.Translate(supportType.label, points.Count);
            Messages.Message(message, new TargetInfo(points[0], pawn.Map), MessageTypeDefOf.PositiveEvent);
        }

        private IntVec3 CalculateFlightStartPosition(IntVec3 target, Map map, AerialSupportTypeDef? supportType)
        {
            return AerialSupportFlightPathUtility.FlightStart(target, map, supportType);
        }

        /// <summary>
        /// 根据指定方向获取地图边缘的单元格
        /// </summary>
        private IntVec3 GetEdgeCellByDirection(Map map, string? direction, IntVec3 target, AerialSupportTypeDef supportType)
        {
            return AerialSupportFlightPathUtility.FlightStart(target, map, supportType);
        }

        /// <summary>
        /// 计算线段延长线与地图边界的交点
        /// </summary>
        private (IntVec3 start, IntVec3 end) CalculateLineBoundaryIntersections(IntVec3 point1, IntVec3 point2, Map map)
        {
            return AerialSupportFlightPathUtility.LineBoundary(point1, point2, map.Size);
        }

        /// <summary>
        /// 计算CustomLine的用户线段上的效果点
        /// </summary>
        private List<IntVec3> CalculateEffectPointsOnUserLine(IntVec3 userStart, IntVec3 userEnd, AerialSupportTypeDef supportType, Map map)
        {
            return AerialSupportFlightPathUtility.PointsOnLine(userStart, userEnd,
                CompAerialSupportEffect_CustomLineBombing.GetBombingProps(supportType)?.explosionCount ?? 5);
        }


        private AircraftFlight CreateFlightForSupportType(List<IntVec3> points, AerialSupportTypeDef type, AerialSupportRenderer renderer)
        {
            Map map = renderer.map;
            switch (type.flightPathType)
            {
                case "CustomLine":
                    var boundary = CalculateLineBoundaryIntersections(points[0], points[1], map);
                    return new CustomLineFlight(boundary.start, boundary.end,
                        CalculateEffectPointsOnUserLine(points[0], points[1], type, map), type, renderer, points[0], points[1]);
                case "MultiTarget":
                    return new MultiTargetFlight(points, type, renderer);
                default:
                    return new AircraftFlight(CalculateFlightStartPosition(points[0], map, type), points[0], type, renderer);
            }
        }

        public override void GameComponentTick()
        {
            int now = Find.TickManager.TicksGame;
            if (now % 250 == 0)
                queuedSelections.RemoveAll(c => c.caller?.jobs == null ||
                    (c.caller.CurJob?.loadID != c.jobLoadId &&
                     !c.caller.jobs.jobQueue.Any(q => q.job.loadID == c.jobLoadId)));
            for (int i = delayedFlights.Count - 1; i >= 0; i--)
            {
                var info = delayedFlights[i];
                if (info.map == null || !Find.Maps.Contains(info.map))
                {
                    if (info.flight?.TryReleaseContents() ?? true) delayedFlights.RemoveAt(i);
                    continue;
                }
                int elapsed = now - info.creationTick;
                if (!info.soundPlayed && elapsed >= info.soundDelayTicks)
                {
                    if (info.soundDef != null && Find.CurrentMap == info.map)
                        info.soundDef.PlayOneShotOnCamera(info.map);
                    info.soundPlayed = true;
                }
                if (!info.renderStarted && elapsed >= info.renderDelayTicks)
                {
                    var renderer = info.map.GetComponent<AerialSupportRenderer>();
                    if (renderer == null || info.flight == null)
                    {
                        Log.Warning($"[DMS_Legion] 支援 {info.requestId} 无法启动，目标地图或飞行已失效。");
                        if (info.flight?.TryReleaseContents() ?? true) delayedFlights.RemoveAt(i);
                        continue;
                    }
                    renderer.StartFlight(info.flight);
                    info.renderStarted = true;
                    // 所有权转交 MapComponent；声音仍在等待时也不会重复 deep-save 同一飞行。
                    info.flight = null;
                }
                if (info.renderStarted && (info.soundPlayed || info.soundDef == null)) delayedFlights.RemoveAt(i);
            }
        }
    }
}
