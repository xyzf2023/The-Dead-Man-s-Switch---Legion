using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS_Legion
{
    public partial class DeepResourceGridTrackerComponent
    {
        // 未交完的一批属于实际矿格，所有能钻到这格的驳机共用。
        private Dictionary<IntVec3, DrillPortion> _portions = new Dictionary<IntVec3, DrillPortion>();

        private sealed class DrillPortion : IExposable
        {
            internal ThingDef Resource = null!;
            internal int OreUnits;
            internal int OutputTotal;
            internal int Delivered;
            internal int OutputLimit;
            // 本轮只跳过放置失败的站位，让驳机有时间试完其他候选。短时退避无需存档。
            private HashSet<IntVec3>? _deferredCenters;
            private int _retryAfter;

            internal bool WasDeferredAt(IntVec3 center) => _deferredCenters?.Contains(center) == true;

            internal bool CanRetry(int tick) => tick >= _retryAfter;

            internal void DeferAt(IntVec3 center, int tick)
            {
                _deferredCenters ??= new HashSet<IntVec3>();
                // 重新尝试已失败站位才开启新一轮；走到未尝试的站位时，即使已超时也保留本轮记录。
                if (!_deferredCenters.Add(center))
                {
                    _deferredCenters.Clear();
                    _deferredCenters.Add(center);
                }
                _retryAfter = tick + 120;
            }

            // 每次扣除累计应扣量的差额。向上取整确保已交付的成品都有原矿支付。
            internal int OreCharged => (int)(((long)OreUnits * Delivered + OutputTotal - 1) / OutputTotal);

            internal void LimitToReserve(int available)
            {
                long supported = ((long)OreCharged + available) * OutputTotal / OreUnits;
                OutputLimit = (int)Math.Min(OutputLimit, supported);
            }

            public void ExposeData()
            {
                Scribe_Defs.Look(ref Resource, "resource");
                Scribe_Values.Look(ref OreUnits, "oreUnits");
                Scribe_Values.Look(ref OutputTotal, "outputTotal");
                Scribe_Values.Look(ref Delivered, "delivered");
                Scribe_Values.Look(ref OutputLimit, "outputLimit");
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref _portions, "drillingBargePendingPortions", LookMode.Value, LookMode.Deep);
            _portions ??= new Dictionary<IntVec3, DrillPortion>();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                foreach (var entry in _portions.ToList())
                {
                    var portion = entry.Value;
                    if (!entry.Key.InBounds(map) || portion?.Resource == null || portion.OreUnits <= 0
                        || portion.Delivered < 0 || portion.Delivered >= portion.OutputLimit
                        || portion.OutputLimit > portion.OutputTotal)
                        _portions.Remove(entry.Key);
                }
            }
        }

        internal bool HasPendingPortions => _portions.Count > 0;

        internal bool HasPendingPortionAt(IntVec3 cell) => _portions.ContainsKey(cell);

        internal bool HasReadyPortionNear(IntVec3 center, Pawn driller) => FindReadyPortionCell(center, driller).IsValid;

        private IntVec3 FindReadyPortionCell(IntVec3 center, Pawn driller)
        {
            if (_portions.Count > 0)
            {
                int tick = Find.TickManager.TicksGame;
                for (int i = 0; i < DeepDrillUtility.NumCellsToScan; i++)
                {
                    IntVec3 cell = center + GenRadial.RadialPattern[i];
                    if (!_portions.TryGetValue(cell, out var portion))
                        continue;
                    if (!portion.WasDeferredAt(center)
                        || (portion.CanRetry(tick) && !HasUntriedDeliveryCenter(cell, portion, driller)))
                        return cell;
                }
            }
            return IntVec3.Invalid;
        }

        private bool HasUntriedDeliveryCenter(IntVec3 oreCell, DrillPortion portion, Pawn driller)
        {
            // 冷却届满只允许重试；同一批次还有这台驳机可用的未试站位时，优先换站。
            for (int i = 0; i < DeepDrillUtility.NumCellsToScan; i++)
            {
                IntVec3 center = oreCell - GenRadial.RadialPattern[i];
                if (!portion.WasDeferredAt(center)
                    && WorkGiver_DrillingBargeDeepDrill.CanUseDeliveryCenter(center, map, driller))
                    return true;
            }
            return false;
        }

        internal IEnumerable<IntVec3> IncludePendingWorkCells(IEnumerable<IntVec3> candidates)
        {
            // 最后一单位原矿可能已支付多件成品。矿脉索引移除此格后仍须能派工交完尾数。
            HashSet<IntVec3>? extra = null;
            foreach (IntVec3 cell in _portions.Keys)
            {
                if (map.deepResourceGrid.CountAt(cell) > 0)
                    continue;
                extra ??= new HashSet<IntVec3>();
                for (int i = 0; i < DeepDrillUtility.NumCellsToScan; i++)
                {
                    IntVec3 center = cell - GenRadial.RadialPattern[i];
                    if (center.InBounds(map))
                        extra.Add(center);
                }
            }
            return extra == null ? candidates : candidates.Union(extra);
        }

        internal void StartPortion(IntVec3 oreCell, ThingDef ore, int oreUnits, float yieldPct)
        {
            int total = Mathf.Max(1, GenMath.RoundRandom(oreUnits * yieldPct));
            _portions.Add(oreCell, new DrillPortion
            {
                Resource = ore,
                OreUnits = oreUnits,
                OutputTotal = total,
                OutputLimit = total
            });
        }

        // 其他钻机可能采少、采空或换掉本格矿种。已支付的尾数仍可交付，未支付的部分不再占用新矿。
        internal void NotifyPortionReserveChanged(IntVec3 cell)
        {
            if (!_portions.TryGetValue(cell, out var portion))
                return;
            int available = map.deepResourceGrid.ThingDefAt(cell) == portion.Resource ? map.deepResourceGrid.CountAt(cell) : 0;
            portion.LimitToReserve(available);
            if (portion.Delivered >= portion.OutputLimit)
                _portions.Remove(cell);
        }

        internal bool TryDeliverPending(IntVec3 center, Pawn driller)
        {
            IntVec3 cell = FindReadyPortionCell(center, driller);
            if (!cell.IsValid)
                return false;
            var portion = _portions[cell];

            NotifyPortionReserveChanged(cell);
            int remaining = portion.OutputLimit - portion.Delivered;
            if (remaining <= 0)
                return true;

            Thing product = ThingMaker.MakeThing(portion.Resource);
            product.stackCount = remaining;
            int placed = 0;
            try
            {
                GenPlace.TryPlaceThing(product, center, map, ThingPlaceMode.Near,
                    (_, count) => placed += count, p => p != driller.Position);
            }
            finally
            {
                if (placed < remaining)
                    portion.DeferAt(center, Find.TickManager.TicksGame);

                // 原版返回失败前可能已并入多堆。只按回调确认的地面增量结算，余量由批次持有。
                if (placed > 0)
                {
                    bool firstDelivery = portion.Delivered == 0;
                    int previouslyCharged = portion.OreCharged;
                    portion.Delivered += placed;
                    int debit = portion.OreCharged - previouslyCharged;
                    if (debit > 0)
                        map.deepResourceGrid.SetAt(cell, portion.Resource, map.deepResourceGrid.CountAt(cell) - debit);
                    if (portion.Delivered == portion.OutputLimit)
                        _portions.Remove(cell);
                    if (firstDelivery)
                        Find.HistoryEventsManager.RecordEvent(new HistoryEvent(HistoryEventDefOf.Mined, driller.Named(HistoryEventArgsNames.Doer)));
                }
            }
            // 本次只处理一批；同站其他批次和该批次未受阻的站位仍可尝试。
            return true;
        }
    }
}
