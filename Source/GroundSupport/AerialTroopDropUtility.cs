using System;
using System.Collections.Generic;
using System.Linq;
using DMS_Legion.GroundSupport.SupportEffects;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace DMS_Legion.GroundSupport
{
    /// <summary>调用参数，不存档；成功受理后，真实载荷与 Lord 引用归飞行状态所有。</summary>
    public sealed class AerialTroopDropRequest
    {
        public IReadOnlyList<Pawn>? existingPawns;
        public Faction? faction;
        public Lord? existingLord;
        public LordJob? lordJob;
    }

    /// <summary>同一次请求的独立编组，例如电子天使战斗部队与医护框架。</summary>
    public sealed class AerialTroopDropGroup
    {
        public IntVec3 center;
        public AerialSupportTypeDef supportType = null!;
        public AerialTroopDropRequest? request;
        // 0 表示不限制；事件可避免航线过短时自动拆出额外飞机。
        public int maxFlights;
        // 仅对自动生成的部队启用；现成 Pawn 必须完整交接。
        public bool allowPartial;
        // 可选的水平飞行方向；不指定时沿用支援定义的原有随机路线。
        public Vector3? preferredDirection;
    }

    internal sealed class PreparedTroopDrop
    {
        internal readonly List<CustomLineFlight> flights = new List<CustomLineFlight>();
        internal readonly List<Pawn> pawns = new List<Pawn>();
        internal readonly HashSet<Pawn> previouslyWorldPawns = new HashSet<Pawn>();
        internal bool generated;
        internal bool createdLord;
        internal readonly List<Pawn> addedToLord = new List<Pawn>();
        internal Lord? lord;
        internal int flightIntervalTicks;
        // 规划阶段的落点数；预览不会生成或持有 Pawn。
        internal int plannedCount;

        internal void Rollback()
        {
            foreach (var flight in flights) flight.TroopDropState?.UnloadForRollback();
            foreach (var pawn in pawns)
            {
                if ((createdLord || addedToLord.Contains(pawn)) && lord?.ownedPawns.Contains(pawn) == true)
                    lord.Notify_PawnLost(pawn, PawnLostCondition.ForcedToJoinOtherLord);
                if (!pawn.Destroyed && !pawn.Spawned && !Find.WorldPawns.Contains(pawn))
                {
                    if (generated) Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.Discard);
                    else if (previouslyWorldPawns.Contains(pawn)) Find.WorldPawns.PassToWorld(pawn);
                }
            }
            pawns.Clear();
            previouslyWorldPawns.Clear();
        }
    }

    /// <summary>编成、航线、落点及真实 Pawn 的公共交接；不另建全局调度器。</summary>
    public static class AerialTroopDropUtility
    {
        public static CompProperties_AerialSupportEffect_TroopDrop? Properties(AerialSupportTypeDef type)
            => type.EffectiveType.effectComps?.OfType<CompProperties_AerialSupportEffect_TroopDrop>().FirstOrDefault();

        /// <summary>在中心附近自动选择航线，供事件或其他逻辑使用。成功表示载荷已被接管。</summary>
        public static bool TryQueueAt(IntVec3 center, Map map, AerialSupportTypeDef supportType,
            out int requestId, out string reason, AerialTroopDropRequest? request = null, string? sourceTag = null)
        {
            requestId = 0;
            reason = "DMSL_AerialSupport_Unavailable";
            var coordinator = AerialSupportCoordinator.Instance;
            return coordinator != null && coordinator.TryQueueTroopDrops(new List<AerialTroopDropGroup>
            {
                new AerialTroopDropGroup { center = center, supportType = supportType, request = request }
            }, map, out requestId, out reason, sourceTag);
        }

        internal static bool TryAutoLine(IntVec3 center, Map map, AerialSupportTypeDef type,
            out List<IntVec3> points)
        {
            points = new List<IntVec3>();
            var props = Properties(type);
            if (props == null || !center.IsValid || !center.InBounds(map)) return false;
            IntVec3 entry = AerialSupportFlightPathUtility.FlightStart(center, map, type);
            var boundary = AerialSupportFlightPathUtility.LineBoundary(entry, center, map.Size);
            return TryAutoLineBetween(center, map, type, boundary.start, boundary.end, out points);
        }

        /// <summary>沿指定方向穿过编组中心；地图边界不能容纳航线时交给调用方回退。</summary>
        internal static bool TryAutoLine(IntVec3 center, Map map, AerialSupportTypeDef type,
            Vector3 preferredDirection, out List<IntVec3> points)
        {
            points = new List<IntVec3>();
            if (map == null || !center.IsValid || !center.InBounds(map) ||
                float.IsNaN(preferredDirection.x) || float.IsInfinity(preferredDirection.x) ||
                float.IsNaN(preferredDirection.z) || float.IsInfinity(preferredDirection.z)) return false;
            preferredDirection.y = 0f;
            if (preferredDirection.sqrMagnitude < 0.0001f) return false;
            Vector3 direction = preferredDirection.normalized;
            float distance = Math.Max(4f, Math.Max(map.Size.x, map.Size.z) * 2f);
            Vector3 middle = center.ToVector3Shifted();
            IntVec3 before = (middle - direction * distance).ToIntVec3();
            IntVec3 after = (middle + direction * distance).ToIntVec3();
            var boundary = AerialSupportFlightPathUtility.LineBoundary(before, after, map.Size);
            return TryAutoLineBetween(center, map, type, boundary.start, boundary.end, out points);
        }

        private static bool TryRandomEdgeLine(IntVec3 center, Map map, AerialSupportTypeDef type,
            out List<IntVec3> points)
        {
            points = new List<IntVec3>();
            if (map == null || !center.IsValid || !center.InBounds(map)) return false;
            IntVec3 entry = CellFinder.RandomEdgeCell(map);
            if (entry == center) return false;
            var boundary = AerialSupportFlightPathUtility.LineBoundary(entry, center, map.Size);
            return TryAutoLineBetween(center, map, type, boundary.start, boundary.end, out points);
        }

        private static bool TryAutoLineBetween(IntVec3 center, Map map, AerialSupportTypeDef type,
            IntVec3 boundaryStart, IntVec3 boundaryEnd, out List<IntVec3> points)
        {
            points = new List<IntVec3>();
            var props = Properties(type);
            if (props == null || !center.IsValid || !center.InBounds(map)) return false;
            Vector3 start = boundaryStart.ToVector3Shifted();
            Vector3 direction = (boundaryEnd - boundaryStart).ToVector3().normalized;
            float length = (boundaryEnd - boundaryStart).LengthHorizontal;
            if (length < 4f) return false;
            float span = (float)Math.Min(length - 2f, Math.Max(4d,
                (Math.Ceiling((double)props.maxPawnsPerFlight / props.pawnsPerDrop) - 1d)
                    * props.dropIntervalTicks * type.FlightSpeedCellsPerTick + 2d));
            float middle = Mathf.Clamp(Vector3.Dot(center.ToVector3Shifted() - start, direction),
                1f + span / 2f, length - 1f - span / 2f);
            points.Add((start + direction * (middle - span / 2f)).ToIntVec3().ClampInsideMap(map));
            points.Add((start + direction * (middle + span / 2f)).ToIntVec3().ClampInsideMap(map));
            return points[0] != points[1];
        }

        internal static bool TryPrepare(List<IntVec3> points, Map map, AerialSupportTypeDef type,
            AerialTroopDropRequest? request, out PreparedTroopDrop prepared, out string reason,
            HashSet<IntVec3>? reservedCells = null, int maxFlights = 0, bool allowPartial = false,
            bool previewOnly = false)
        {
            prepared = new PreparedTroopDrop();
            reason = "DMSL_AerialSupport_InvalidConfiguration";
            var props = Properties(type);
            if (props == null || !AerialSupportCoordinator.ValidateRequest(points, map, type, out reason)) return false;
            if (!Find.Maps.Contains(map)) { reason = "DMSL_AerialSupport_Unavailable"; return false; }
            Faction? faction = request?.faction ?? request?.existingPawns?.FirstOrDefault()?.Faction ??
                (props.factionDef == null ? null : Find.FactionManager.FirstFactionOfDef(props.factionDef));
            if (faction == null) { reason = "DMSL_AerialTroopDrop_NoFaction"; return false; }
            var supplied = request?.existingPawns;
            if (allowPartial && supplied != null)
            {
                reason = "DMSL_AerialTroopDrop_InvalidPassengers";
                return false;
            }
            var roster = type.troopDropPawns ?? props.pawns;
            int total = supplied?.Count ?? roster.Sum(entry => entry.count);
            if (total <= 0 || total > 1000 || (supplied != null &&
                (supplied.Distinct().Count() != total || supplied.Any(p => p == null || p.Destroyed || p.Dead ||
                    p.Spawned || p.holdingOwner != null || p.Faction != faction ||
                    (p.GetLord() != null && p.GetLord() != request?.existingLord)))))
            {
                reason = "DMSL_AerialTroopDrop_InvalidPassengers";
                return false;
            }
            if (request?.existingLord is Lord existing &&
                (!map.lordManager.lords.Contains(existing) || existing.faction != faction ||
                    (supplied != null && supplied.Any(p => !existing.ownedPawns.Contains(p)))))
            {
                reason = "DMSL_AerialTroopDrop_InvalidPassengers";
                return false;
            }

            var renderer = map.GetComponent<AerialSupportRenderer>();
            if (renderer == null) { reason = "DMSL_AerialSupport_Unavailable"; return false; }
            prepared.flightIntervalTicks = props.flightIntervalTicks;
            // 航线能容纳多少批由固定速度及 tick 间隔决定；末批保留精确总人数。
            float speed = type.FlightSpeedCellsPerTick;
            float lineLength = (points[1] - points[0]).LengthHorizontal;
            int capacity = Math.Min(props.maxPawnsPerFlight,
                Math.Max(1, (int)Math.Min(1000d, Math.Floor((lineLength + 0.001f) / (speed * props.dropIntervalTicks)) + 1d))
                    * props.pawnsPerDrop);
            // 优先按完整批次分机；单机上限小于一批时仍遵守上限。
            if (capacity >= props.pawnsPerDrop) capacity -= capacity % props.pawnsPerDrop;
            if (maxFlights > 0 && total > (long)capacity * maxFlights)
            {
                if (!allowPartial)
                {
                    reason = "DMSL_AerialTroopDrop_NoLandingCells";
                    return false;
                }
                total = (int)Math.Min(total, (long)capacity * maxFlights);
            }
            var boundary = AerialSupportFlightPathUtility.LineBoundary(points[0], points[1], map.Size);
            // 编队各架共用预留落点；本次准备完全成功后才提交，失败重试不留下预留。
            var occupied = reservedCells == null ? new HashSet<IntVec3>() : new HashSet<IntVec3>(reservedCells);
            var selectedIndices = new HashSet<int>();
            var flightCounts = new List<int>();
            int sourceOffset = 0;
            for (int remaining = total; remaining > 0; remaining -= Math.Min(capacity, remaining))
            {
                int count = Math.Min(capacity, remaining);
                var flight = new CustomLineFlight(boundary.start, boundary.end, new List<IntVec3>(),
                    type, renderer, points[0], points[1]);
                // 机体完全进入/离开边界后才开始/结束；允许在地图外做近地进场。
                flight.ExtendTroopDropPath(type.drawSize);
                Vector3 direction = flight.FlightDirection;
                Vector3 right = new Vector3(direction.z, 0f, -direction.x);
                float middle = Vector3.Dot((points[0].ToVector3Shifted() + points[1].ToVector3Shifted()) * 0.5f
                    - flight.startPos, direction);
                int batches = (count + props.pawnsPerDrop - 1) / props.pawnsPerDrop;
                float drift = props.fallForwardDistance;
                float firstDistance = middle - (batches - 1) * props.dropIntervalTicks * speed * 0.5f
                    + props.releaseRearOffset - drift;
                if (firstDistance < 0f || firstDistance + (batches - 1) * props.dropIntervalTicks * speed
                    > Vector3.Distance(flight.startPos, flight.endPos))
                {
                    reason = "DMSL_AerialTroopDrop_NoLandingCells";
                    return false;
                }
                int firstTick = Math.Max(1, Mathf.CeilToInt(firstDistance / speed));
                var cells = new List<IntVec3>();
                var starts = new List<Vector3>();
                var ticks = new List<int>();
                for (int i = 0; i < count; i++)
                {
                    // 奇数批次轮流由左右舷多投一人，避免长期偏向同一侧。
                    float side = i % 2 == 0 ? -1f : 1f;
                    // 固定整数 tick 触发；越过离机点的当 tick 在精确航迹位置释放，
                    // 避免高速时向上取整把整组落点推偏一整个 tick 的航程。
                    Vector3 aircraft = flight.startPos + direction * (firstDistance
                        + speed * (i / props.pawnsPerDrop) * props.dropIntervalTicks);
                    // 同侧多人沿机身前后错开一格，避免同批机兵完全重叠。
                    float rearOffset = props.releaseRearOffset + (i % props.pawnsPerDrop) / 2;
                    Vector3 release = aircraft - direction * rearOffset + right * (side * props.releaseSideOffset);
                    Vector3 desired = aircraft + direction * (drift - rearOffset) + right * (side * props.landingSideOffset);
                    if (!TryFindLandingCell(map, desired.ToIntVec3(), props.canRoofPunch,
                        props.landingScatterRadius, occupied, out IntVec3 cell))
                    {
                        if (allowPartial) continue;
                        reason = "DMSL_AerialTroopDrop_NoLandingCells";
                        return false;
                    }
                    occupied.Add(cell);
                    cells.Add(cell);
                    starts.Add(release);
                    ticks.Add(firstTick + (i / props.pawnsPerDrop) * props.dropIntervalTicks);
                    selectedIndices.Add(sourceOffset + i);
                }
                sourceOffset += count;
                if (cells.Count > 0)
                {
                    flight.SetTroopDropState(props, new AerialTroopDropState(map, props, firstTick, cells, starts,
                        allowPartial ? ticks : null));
                    prepared.flights.Add(flight);
                    flightCounts.Add(cells.Count);
                }
            }

            if (prepared.flights.Count == 0)
            {
                reason = "DMSL_AerialTroopDrop_NoLandingCells";
                return false;
            }

            prepared.plannedCount = selectedIndices.Count;
            if (previewOnly)
            {
                reason = string.Empty;
                return true;
            }

            try
            {
                prepared.generated = supplied == null;
                if (supplied != null) prepared.pawns.AddRange(supplied);
                else
                {
                    int rosterIndex = 0;
                    foreach (var entry in roster)
                        for (int i = 0; i < entry.count; i++)
                        {
                            if (!selectedIndices.Contains(rosterIndex++)) continue;
                            Pawn pawn = PawnGenerator.GeneratePawn(entry.kind, faction);
                            prepared.pawns.Add(pawn);
                            foreach (var hediff in props.addHediffs)
                                if (!pawn.health.hediffSet.HasHediff(hediff)) pawn.health.AddHediff(hediff);
                        }
                }
                int index = 0;
                for (int flightIndex = 0; flightIndex < prepared.flights.Count; flightIndex++)
                {
                    var flight = prepared.flights[flightIndex];
                    int count = flightCounts[flightIndex];
                    for (int i = 0; i < count; i++)
                    {
                        Pawn pawn = prepared.pawns[index++];
                        if (Find.WorldPawns.Contains(pawn))
                        {
                            prepared.previouslyWorldPawns.Add(pawn);
                            Find.WorldPawns.RemovePawn(pawn);
                        }
                        if (!flight.TroopDropState!.Load(pawn)) throw new InvalidOperationException("空投载荷接管失败");
                    }
                }
                prepared.createdLord = request?.existingLord == null;
                prepared.lord = request?.existingLord ?? LordMaker.MakeNewLord(faction,
                    request?.lordJob ?? new LordJob_AssistColony(faction, points[0]), map, prepared.pawns);
                if (!prepared.createdLord)
                    foreach (var pawn in prepared.pawns)
                        if (!prepared.lord.ownedPawns.Contains(pawn))
                        {
                            prepared.addedToLord.Add(pawn);
                            prepared.lord.AddPawn(pawn);
                        }
                foreach (var flight in prepared.flights) flight.TroopDropState!.SetLord(prepared.lord);
                reservedCells?.UnionWith(occupied);
                reason = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                prepared.Rollback();
                prepared.pawns.Clear();
                reason = "DMSL_AerialSupport_Unavailable";
                Log.Error("[DMS_Legion] 空投准备失败：" + ex);
                return false;
            }
        }

        internal static bool TryPrepareNear(IntVec3 center, Map map, AerialSupportTypeDef type,
            AerialTroopDropRequest? request, out PreparedTroopDrop prepared, out string reason,
            HashSet<IntVec3>? reservedCells = null, int maxFlights = 0, bool allowPartial = false,
            Vector3? preferredDirection = null)
        {
            prepared = new PreparedTroopDrop();
            reason = "DMSL_AerialTroopDrop_NoLandingCells";
            if (allowPartial && request?.existingPawns != null)
            {
                reason = "DMSL_AerialTroopDrop_InvalidPassengers";
                return false;
            }
            if (allowPartial)
            {
                var props = Properties(type);
                if (props == null) { reason = "DMSL_AerialSupport_InvalidConfiguration"; return false; }
                if (!Find.Maps.Contains(map) || map.GetComponent<AerialSupportRenderer>() == null)
                { reason = "DMSL_AerialSupport_Unavailable"; return false; }
                if (!center.IsValid || !center.InBounds(map))
                { reason = "DMSL_AerialSupport_InvalidTargets"; return false; }
                var faction = request?.faction ??
                    (props.factionDef == null ? null : Find.FactionManager.FirstFactionOfDef(props.factionDef));
                if (faction == null) { reason = "DMSL_AerialTroopDrop_NoFaction"; return false; }
                if (request?.existingLord is Lord existing &&
                    (!map.lordManager.lords.Contains(existing) || existing.faction != faction))
                { reason = "DMSL_AerialTroopDrop_InvalidPassengers"; return false; }
            }
            List<IntVec3>? preferredPoints = null;
            if (preferredDirection.HasValue &&
                TryAutoLine(center, map, type, preferredDirection.Value, out var desiredPoints))
            {
                preferredPoints = desiredPoints;
                if (TryPrepare(preferredPoints, map, type, request, out prepared, out reason,
                    reservedCells, maxFlights)) return true;
                if (!IsRetryableAutoLineFailure(reason)) return false;
            }
            // 指定航线无法完整投放时才尝试其他入场方向，生成失败不重试。
            for (int attempt = 0; attempt < 8; attempt++)
            {
                List<IntVec3> points;
                if (!(preferredDirection.HasValue
                    ? TryRandomEdgeLine(center, map, type, out points)
                    : TryAutoLine(center, map, type, out points))) continue;
                if (TryPrepare(points, map, type, request, out prepared, out reason, reservedCells, maxFlights)) return true;
                if (reason != "DMSL_AerialTroopDrop_NoLandingCells" &&
                    !(preferredDirection.HasValue && IsRetryableAutoLineFailure(reason))) return false;
            }
            if (allowPartial)
            {
                List<IntVec3>? bestPoints = null;
                int bestCount = 0;
                // 可投人数相同时保留指定航线；若其他航线能投放更多则选择后者。
                if (preferredPoints != null)
                {
                    if (TryPrepare(preferredPoints, map, type, request, out var preferred, out reason,
                        reservedCells, maxFlights, true, previewOnly: true))
                    {
                        bestCount = preferred.plannedCount;
                        bestPoints = preferredPoints;
                    }
                    else if (!IsRetryableAutoLineFailure(reason)) return false;
                }
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    List<IntVec3> points;
                    if (!(preferredDirection.HasValue
                        ? TryRandomEdgeLine(center, map, type, out points)
                        : TryAutoLine(center, map, type, out points))) continue;
                    if (TryPrepare(points, map, type, request, out var candidate, out reason,
                        reservedCells, maxFlights, true, previewOnly: true))
                    {
                        if (candidate.plannedCount > bestCount)
                        {
                            bestCount = candidate.plannedCount;
                            bestPoints = points;
                        }
                    }
                    else if (reason != "DMSL_AerialTroopDrop_NoLandingCells" &&
                        !(preferredDirection.HasValue && IsRetryableAutoLineFailure(reason))) return false;
                }
                if (bestPoints != null)
                    return TryPrepare(bestPoints, map, type, request, out prepared, out reason,
                        reservedCells, maxFlights, true);
                // 无可用落点时没有载荷、Lord 或飞机；由调用方决定如何提示。
                prepared = new PreparedTroopDrop();
                reason = "DMSL_AerialTroopDrop_NoLandingCells";
                return true;
            }
            return false;
        }

        private static bool IsRetryableAutoLineFailure(string reason)
            => reason == "DMSL_AerialTroopDrop_NoLandingCells" ||
                reason == "DMSL_AerialSupport_InvalidTargets" ||
                reason == "DMSL_AerialSupport_LineTooShort";

        /// <summary>保留原版空投检查，仅允许可通行水域及真空地形；此入口允许迷雾与室内。</summary>
        internal static bool IsGoodDropSpotAllowWaterAndVacuum(IntVec3 cell, Map map, bool canRoofPunch)
        {
            if (map == null || !cell.IsValid || !cell.InBounds(map)) return false;
            var terrain = cell.GetTerrain(map);
            if (!terrain.IsWater && !terrain.exposesToVacuum)
                return DropCellFinder.IsGoodDropSpot(cell, map, true, canRoofPunch);

            // 原版 CanPhysicallyDropInto 的其余限制仍适用，只有水域和真空不再直接拒绝。
            if (!cell.Standable(map) || !cell.Walkable(map)) return false;
            var roof = cell.GetRoof(map);
            if (roof != null && (!canRoofPunch || roof.isThickRoof)) return false;
            if (!canRoofPunch)
                foreach (var marker in map.listerBuildings.allBuildingsAnimalPenMarkers)
                    if (marker.Position.GetDistrict(map) == cell.GetDistrict(map))
                    {
                        var pen = marker.TryGetComp<CompAnimalPenMarker>();
                        if (pen != null && map.animalPenManager.GetPenMarkerState(pen).Enclosed) return false;
                    }

            // 与原版 IsGoodDropSpot 一致：可清除建筑和植物按原版规则处理。
            foreach (Thing thing in cell.GetThingList(map))
            {
                if (thing is IActiveTransporter || thing is Skyfaller) return false;
                if (thing is Building { IsClearableFreeBuilding: not false }) continue;
                if (thing.def.IsEdifice() || thing.def.preventSkyfallersLandingOn ||
                    (thing.def.category != ThingCategory.Plant && GenSpawn.SpawningWipes(ThingDefOf.ActiveDropPod, thing.def)))
                    return false;
            }
            return true;
        }

        internal static bool CanLandAt(IntVec3 cell, Map map, bool canRoofPunch, PawnAerialDrop? ignored = null)
        {
            if (!IsGoodDropSpotAllowWaterAndVacuum(cell, map, canRoofPunch))
                return false;
            if (cell.GetFirstPawn(map) != null) return false;
            foreach (Thing thing in cell.GetThingList(map))
                if (thing is PawnAerialDrop drop && drop != ignored) return false;
            return true;
        }

        internal static bool TryFindLandingCell(Map map, IntVec3 desired, bool canRoofPunch,
            float radius, HashSet<IntVec3>? occupied, out IntVec3 result, PawnAerialDrop? ignored = null)
        {
            foreach (var cell in GenRadial.RadialCellsAround(desired, radius, true))
            {
                if (occupied?.Contains(cell) != true && CanLandAt(cell, map, canRoofPunch, ignored))
                {
                    result = cell;
                    return true;
                }
            }
            result = IntVec3.Invalid;
            return false;
        }

        internal static void ReturnPawnToWorld(Pawn pawn, ThingOwner source, Lord? lord)
        {
            source.Remove(pawn);
            try
            {
                if (!pawn.Destroyed && !pawn.Spawned && !Find.WorldPawns.Contains(pawn))
                    Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);
            }
            catch
            {
                if (!pawn.Destroyed && !pawn.Spawned && !Find.WorldPawns.Contains(pawn) && pawn.holdingOwner == null)
                    source.TryAdd(pawn, false);
                throw;
            }
            if (lord?.ownedPawns.Contains(pawn) == true)
                lord.Notify_PawnLost(pawn, PawnLostCondition.ForcedToJoinOtherLord);
        }
    }
}
