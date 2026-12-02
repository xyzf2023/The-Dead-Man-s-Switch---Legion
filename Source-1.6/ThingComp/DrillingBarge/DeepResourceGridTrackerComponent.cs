using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace DMS_Legion
{
    /// <summary>按地图索引保存每个候选站位附近的非空矿格数。站位是否能派工由工作分配器实时判断。</summary>
    public partial class DeepResourceGridTrackerComponent : MapComponent
    {
        private readonly SortedDictionary<int, int> _coveringOreCounts = new();
        private List<IntVec3>? _candidateCells;
        private bool _initialized;

        public DeepResourceGridTrackerComponent(Map map) : base(map)
        {
        }

        public override void FinalizeInit()
        {
            // 读档会直接还原深矿网格，首次派工时再从完整网格建索引。
            _initialized = false;
            _coveringOreCounts.Clear();
            _candidateCells = null;
        }

        public static DeepResourceGridTrackerComponent? GetOrCreate(Map map)
        {
            if (map == null)
                return null;
            var comp = map.GetComponent<DeepResourceGridTrackerComponent>();
            if (comp == null)
            {
                comp = new DeepResourceGridTrackerComponent(map);
                map.components.Add(comp);
            }
            if (!comp._initialized && map.deepResourceGrid != null)
                comp.InitFromGrid();
            return comp;
        }

        public static bool HasAnyDeepResource(Map map)
        {
            return GetOrCreate(map)?._coveringOreCounts.Count > 0;
        }

        public static IReadOnlyList<IntVec3> GetPotentialDrillCells(Map map)
        {
            var comp = GetOrCreate(map);
            if (comp == null || comp._coveringOreCounts.Count == 0)
                return Array.Empty<IntVec3>();

            if (comp._candidateCells == null)
            {
                // 与原全图枚举同序，确保等距时仍选中同一格。已交给派工的列表不再修改。
                var cells = new List<IntVec3>(comp._coveringOreCounts.Count);
                foreach (int index in comp._coveringOreCounts.Keys)
                    cells.Add(map.cellIndices.IndexToCell(index));
                comp._candidateCells = cells;
            }
            return comp._candidateCells;
        }

        public void InitFromGrid()
        {
            _initialized = false;
            _coveringOreCounts.Clear();
            _candidateCells = null;
            if (map?.deepResourceGrid == null)
                return;

            for (int i = 0; i < map.cellIndices.NumGridCells; i++)
            {
                IntVec3 cell = map.cellIndices.IndexToCell(i);
                if (map.deepResourceGrid.CountAt(cell) > 0)
                    UpdateCoverage(cell, 1);
            }
            _initialized = true;
        }

        internal void NotifyCountChanged(IntVec3 oreCell, bool isNonZero)
        {
            if (_initialized)
                UpdateCoverage(oreCell, isNonZero ? 1 : -1);
        }

        private void UpdateCoverage(IntVec3 oreCell, int delta)
        {
            for (int i = 0; i < DeepDrillUtility.NumCellsToScan; i++)
            {
                // 查矿时使用“站位 + 偏移”，反推能查到该矿的站位须减去同一偏移。
                IntVec3 center = oreCell - GenRadial.RadialPattern[i];
                if (!center.InBounds(map))
                    continue;

                int index = map.cellIndices.CellToIndex(center);
                int before;
                if (delta > 0)
                    _coveringOreCounts.TryGetValue(index, out before);
                else
                    before = _coveringOreCounts[index];
                int after = before + delta;
                if (after == 0)
                    _coveringOreCounts.Remove(index);
                else
                    _coveringOreCounts[index] = after;

                // 重叠矿格增减时，只要站位仍受覆盖即可复用已发布的候选列表。
                if (before == 0 || after == 0)
                    _candidateCells = null;
            }
        }
    }
}
