using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;
using Verse.AI;
using DMS_Legion.GroundSupport.SupportEffects;

namespace DMS_Legion.GroundSupport
{
    /// <summary>支援请求入口。地图、排队状态和受理结果均属于请求本身。</summary>
    public class AerialSupportCoordinator : GameComponent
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
                delayedFlights.RemoveAll(info => info == null || info.map == null || (!info.renderStarted && info.flight?.supportType == null));
                nextRequestId = Math.Max(1, nextRequestId);
            }
        }

        public bool StartSelectionJob(Pawn pawn, AerialSupportTypeDef type,
            RoyalTitlePermitDef? permit = null, Faction? faction = null, bool free = false)
        {
            if (pawn?.Map == null || pawn.jobs == null || type == null) return false;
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
            else if (supportType.flightPathType != "Normal" && supportType.flightPathType != "CustomLine" && supportType.flightPathType != "MultiTarget")
                reason = "DMSL_AerialSupport_InvalidConfiguration";
            else if (supportType.flightSpeed <= 0f || float.IsNaN(supportType.flightSpeed) || float.IsInfinity(supportType.flightSpeed))
                reason = "DMSL_AerialSupport_InvalidConfiguration";
            else if (points.Count != GetPointCountForSupportType(supportType) || points.Count == 0)
                reason = "DMSL_AerialSupport_InvalidTargets";
            else if (points.Any(point => !point.IsValid || !point.InBounds(map)))
                reason = "DMSL_AerialSupport_InvalidTargets";
            else if (supportType.flightPathType == "CustomLine" && points[0] == points[1])
                reason = "DMSL_AerialSupport_LineTooShort";
            return reason.Length == 0;
        }

        /// <summary>只在校验与入队成功后返回 true；返回的 ID 表示已受理，不表示效果已执行。</summary>
        public bool TryQueueSupport(List<IntVec3> points, Map map, AerialSupportTypeDef supportType,
            out int requestId, out string reason, Pawn? instigator = null, string? sourceTag = null)
        {
            requestId = 0;
            if (!ValidateRequest(points, map, supportType, out reason)) return false;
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
                    flight = flight, map = map, requestId = requestId,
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
            selector.StartSelection(pawn, map, GetPointCountForSupportType(supportType), points =>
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
            if (map == null)
            {
                Log.Error("[DMS_Legion] 无法计算飞行起点：map为null");
                return target;
            }

            if (supportType == null)
            {
                Log.Error("[DMS_Legion] 无法计算飞行起点：supportType为null");
                return target;
            }

            IntVec3 startPos;

            // 根据配置的方向选择起点
            if (!string.IsNullOrEmpty(supportType.startDirection) &&
                supportType.startDirection != "Random")
            {
                startPos = GetEdgeCellByDirection(map, supportType.startDirection, target, supportType);
            }
            else
            {
                // 随机选择边缘点
                startPos = CellFinder.RandomEdgeCell(map);
            }

            // 确保起点和目标点不同
            if (startPos == target)
            {
                // 如果选到的点和目标点相同，稍微偏移一下
                startPos = new IntVec3(
                    Mathf.Clamp(startPos.x + 1, 0, map.Size.x - 1),
                    0,
                    startPos.z
                );
            }

            return startPos;
        }

        /// <summary>
        /// 根据指定方向获取地图边缘的单元格
        /// </summary>
        private IntVec3 GetEdgeCellByDirection(Map map, string? direction, IntVec3 target, AerialSupportTypeDef supportType)
        {
            if (string.IsNullOrEmpty(direction))
            {
                return CellFinder.RandomEdgeCell(map);
            }

            // 此时direction一定不为null，使用非空断言
            string directionLower = direction!.ToLower();
            IntVec3 mapSize = map.Size;
            int margin = 5; // 边缘距离，避免太靠近角落

            switch (directionLower)
            {
                case "north":
                    // 从北边（z最大）进入；preferNorthEntry 为 true 时起点 X 与选点相同，呈垂直路线
                    int northX = supportType.preferNorthEntry
                        ? Mathf.Clamp(target.x, margin, mapSize.x - margin)
                        : Rand.Range(margin, mapSize.x - margin);
                    return new IntVec3(northX, 0, mapSize.z - 1);

                case "south":
                    // 从南边（z最小）进入；preferNorthEntry 为 true 时起点 X 与选点相同，呈垂直路线
                    int southX = supportType.preferNorthEntry
                        ? Mathf.Clamp(target.x, margin, mapSize.x - margin)
                        : Rand.Range(margin, mapSize.x - margin);
                    return new IntVec3(southX, 0, 0);

                case "east":
                    // 从东边（x最大）进入
                    if (supportType.preferNorthEntry)
                    {
                        // 优先选择目标点北边的位置（z坐标 > target.z）
                        int minZ = Mathf.Max(margin, target.z + 1);
                        int maxZ = mapSize.z - margin;
                        if (minZ >= maxZ)
                        {
                            // 如果目标点太靠北，使用全范围
                            minZ = margin;
                        }
                        return new IntVec3(
                            mapSize.x - 1,
                            0,
                            Rand.Range(minZ, maxZ)
                        );
                    }
                    else
                    {
                        // 正常随机选择
                        return new IntVec3(
                            mapSize.x - 1,
                            0,
                            Rand.Range(margin, mapSize.z - margin)
                        );
                    }

                case "west":
                    // 从西边（x最小）进入
                    if (supportType.preferNorthEntry)
                    {
                        // 优先选择目标点北边的位置（z坐标 > target.z）
                        int minZ = Mathf.Max(margin, target.z + 1);
                        int maxZ = mapSize.z - margin;
                        if (minZ >= maxZ)
                        {
                            // 如果目标点太靠北，使用全范围
                            minZ = margin;
                        }
                        return new IntVec3(
                            0,
                            0,
                            Rand.Range(minZ, maxZ)
                        );
                    }
                    else
                    {
                        // 正常随机选择
                        return new IntVec3(
                            0,
                            0,
                            Rand.Range(margin, mapSize.z - margin)
                        );
                    }

                default:
                    Log.Warning($"[DMS_Legion] 未知的起始方向: {direction}，使用随机边缘");
                    return CellFinder.RandomEdgeCell(map);
            }
        }

        /// <summary>
        /// 计算线段延长线与地图边界的交点
        /// </summary>
        private (IntVec3 start, IntVec3 end) CalculateLineBoundaryIntersections(IntVec3 point1, IntVec3 point2, Map map)
        {
            if (map == null)
            {
                Log.Error("[DMS_Legion] 无法获取当前地图，无法计算边界交点");
                return (point1, point2);
            }

            IntVec3 mapSize = new IntVec3(map.Size.x, 0, map.Size.z);

            // 计算线段的方向向量
            Vector3 direction = (point2 - point1).ToVector3().normalized;

            // 地图边界：左下角(0,0)，右上角(mapSize.x, mapSize.z)
            float minX = 0, maxX = mapSize.x - 1;
            float minZ = 0, maxZ = mapSize.z - 1;

            Vector3 start = point1.ToVector3();
            Vector3 end = point2.ToVector3();

            List<Vector3> intersections = new List<Vector3>();

            // 计算与四条边的交点
            // 左边 (x = minX)
            if (Mathf.Abs(direction.x) > 0.001f)
            {
                float t = (minX - start.x) / direction.x;
                Vector3 intersection = start + direction * t;
                if (intersection.z >= minZ && intersection.z <= maxZ)
                    intersections.Add(intersection);
            }

            // 右边 (x = maxX)
            if (Mathf.Abs(direction.x) > 0.001f)
            {
                float t = (maxX - start.x) / direction.x;
                Vector3 intersection = start + direction * t;
                if (intersection.z >= minZ && intersection.z <= maxZ)
                    intersections.Add(intersection);
            }

            // 下边 (z = minZ)
            if (Mathf.Abs(direction.z) > 0.001f)
            {
                float t = (minZ - start.z) / direction.z;
                Vector3 intersection = start + direction * t;
                if (intersection.x >= minX && intersection.x <= maxX)
                    intersections.Add(intersection);
            }

            // 上边 (z = maxZ)
            if (Mathf.Abs(direction.z) > 0.001f)
            {
                float t = (maxZ - start.z) / direction.z;
                Vector3 intersection = start + direction * t;
                if (intersection.x >= minX && intersection.x <= maxX)
                    intersections.Add(intersection);
            }

            // 应该找到2个交点（线段延长线与地图边界）
            if (intersections.Count >= 2)
            {
                // 根据用户选择的线段方向确定飞机飞行方向
                // 如果用户选择从point1到point2，飞机应该沿着这个方向飞行

                // 计算用户线段的方向
                Vector3 userDirection = (point2 - point1).ToVector3().normalized;

                // 计算两个交点中哪个更接近point1（用户起点）
                Vector3 point1Vec = point1.ToVector3();
                intersections.Sort((a, b) => Vector3.Distance(a, point1Vec).CompareTo(Vector3.Distance(b, point1Vec)));

                Vector3 closerPoint = intersections[0];  // 更接近用户起点的交点
                Vector3 fartherPoint = intersections[1]; // 更远离用户起点的交点

                // 计算从每个交点到用户终点的向量
                Vector3 toPoint2FromCloser = (point2 - closerPoint.ToIntVec3()).ToVector3();
                Vector3 toPoint2FromFarther = (point2 - fartherPoint.ToIntVec3()).ToVector3();

                // 根据用户方向，选择合适的起点和终点
                // 如果从fartherPoint到point2的方向更接近用户方向，那么从fartherPoint出发
                float dotCloser = Vector3.Dot(toPoint2FromCloser.normalized, userDirection);
                float dotFarther = Vector3.Dot(toPoint2FromFarther.normalized, userDirection);

                if (dotFarther > dotCloser)
                {
                    // 从远离的交点飞向接近的交点
                    return (fartherPoint.ToIntVec3(), closerPoint.ToIntVec3());
                }
                else
                {
                    // 从接近的交点飞向远离的交点
                    return (closerPoint.ToIntVec3(), fartherPoint.ToIntVec3());
                }
            }
            else
            {
                // 如果计算失败，使用随机边缘点
                Log.Warning("[DMS_Legion] 无法计算边界交点，使用随机边缘点");
                IntVec3 randomStart = CellFinder.RandomEdgeCell(map);
                IntVec3 randomEnd = CellFinder.RandomEdgeCell(map);
                return (randomStart, randomEnd);
            }
        }

        /// <summary>
        /// 计算CustomLine的用户线段上的效果点
        /// </summary>
        private List<IntVec3> CalculateEffectPointsOnUserLine(IntVec3 userStart, IntVec3 userEnd, AerialSupportTypeDef supportType, Map map)
        {
            List<IntVec3> effectPoints = new List<IntVec3>();

            // 根据组件配置决定效果点数量
            var bombingProps = CompAerialSupportEffect_CustomLineBombing.GetBombingProps(supportType);
            int numPoints = bombingProps?.explosionCount ?? 5;

            // 在用户线段上均匀分布效果点
            for (int i = 0; i < numPoints; i++)
            {
                float t = (float)i / (numPoints - 1); // 包括起点和终点
                IntVec3 effectPoint = userStart + ((userEnd - userStart).ToVector3() * t).ToIntVec3();

                // 确保在地图范围内（使用CurrentMap作为近似）
                if (map != null && effectPoint.InBounds(map))
                {
                    effectPoints.Add(effectPoint);
                }
            }

            return effectPoints;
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
                    delayedFlights.RemoveAt(i);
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
                        delayedFlights.RemoveAt(i);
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
