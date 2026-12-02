using System;
using System.Collections.Generic;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>按原有 x/z 顺序枚举环带候选格；调用方保留原距离条件，确保边界和随机顺序不变。</summary>
    public static class AerialSupportWaveUtility
    {
        public static IEnumerable<IntVec3> AnnulusCandidates(IntVec3 center, float innerRadius,
            float outerRadius, IntVec3 mapSize)
        {
            if (outerRadius < 0f || innerRadius > outerRadius || float.IsNaN(outerRadius)) yield break;
            int extent = (int)Math.Min(Math.Ceiling(outerRadius) + 1, Math.Max(mapSize.x, mapSize.z));
            double outerSquared = (double)outerRadius * outerRadius;
            double inner = Math.Max(0, innerRadius), innerSquared = inner * inner;
            int firstX = Math.Max(-extent, -center.x), lastX = Math.Min(extent, mapSize.x - 1 - center.x);
            for (int dx = firstX; dx <= lastX; dx++)
            {
                double xSquared = (double)dx * dx;
                // 多保留一格，原调用方的 float 距离判定负责精确边界。
                int outerZ = (int)Math.Min(Math.Ceiling(Math.Sqrt(Math.Max(0, outerSquared - xSquared))) + 1, extent);
                int hole = innerSquared > xSquared
                    ? (int)Math.Min(Math.Floor(Math.Sqrt(innerSquared - xSquared)) - 1, extent) : -1;
                int firstZ = Math.Max(-outerZ, -center.z), lastZ = Math.Min(outerZ, mapSize.z - 1 - center.z);
                for (int dz = firstZ; dz <= lastZ; dz++)
                {
                    if (hole >= 0 && dz >= -hole && dz <= hole)
                    {
                        dz = hole;
                        continue;
                    }
                    yield return center + new IntVec3(dx, 0, dz);
                }
            }
        }
    }

    /// <summary>新波记录已扫完的外沿；旧档或中断的波用原格号集合继续结算。</summary>
    internal sealed class AerialSupportWaveProgress
    {
        private const float CellHitPadding = 0.75f;
        private const float LegacyFormat = -1f;
        private float processedOuterRadius = -CellHitPadding;
        private HashSet<int>? legacyCells;

        public void ExposeData()
        {
            // 缺少外沿字段即为旧档；尚未推进的新波会明确写入 -0.75。
            Scribe_Values.Look(ref processedOuterRadius, "processedOuterRadius", LegacyFormat);
            if (processedOuterRadius != LegacyFormat)
                return;

            List<int>? indices = Scribe.mode == LoadSaveMode.Saving && legacyCells != null
                ? new List<int>(legacyCells) : null;
            Scribe_Collections.Look(ref indices, "processedCellIndices", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.LoadingVars)
                legacyCells = indices == null ? new HashSet<int>() : new HashSet<int>(indices);
        }

        public IEnumerable<IntVec3> SweptCells(Map map, IntVec3 center, float fromRadius, float toRadius)
        {
            float outer = toRadius + CellHitPadding;
            if (legacyCells != null)
            {
                foreach (IntVec3 cell in CellsInRing(map, center, fromRadius - CellHitPadding, outer))
                    if (legacyCells.Add(map.cellIndices.CellToIndex(cell)))
                        yield return cell;
                yield break;
            }

            if (outer <= processedOuterRadius)
                yield break;
            IntVec3 lastCell = IntVec3.Invalid;
            bool completed = false;
            try
            {
                foreach (IntVec3 cell in CellsInRing(map, center, processedOuterRadius, outer))
                {
                    lastCell = cell;
                    yield return cell;
                }
                processedOuterRadius = outer;
                completed = true;
            }
            finally
            {
                // 实体效果可能中断遍历。旧规则在处理格内实体前即记格，须保留已交付的最后一格。
                if (!completed)
                    PreserveInterruptedSweep(map, center, outer, lastCell);
            }
        }

        private void PreserveInterruptedSweep(Map map, IntVec3 center, float outer, IntVec3 lastCell)
        {
            var cells = new HashSet<int>();
            foreach (IntVec3 cell in CellsInRing(map, center, -CellHitPadding, processedOuterRadius))
                cells.Add(map.cellIndices.CellToIndex(cell));
            if (lastCell.IsValid)
            {
                foreach (IntVec3 cell in CellsInRing(map, center, processedOuterRadius, outer))
                {
                    cells.Add(map.cellIndices.CellToIndex(cell));
                    if (cell == lastCell)
                        break;
                }
            }
            legacyCells = cells;
            processedOuterRadius = LegacyFormat;
        }

        private static IEnumerable<IntVec3> CellsInRing(Map map, IntVec3 center, float inner, float outer)
        {
            foreach (IntVec3 cell in AerialSupportWaveUtility.AnnulusCandidates(center, inner, outer, map.Size))
            {
                float distance = (cell - center).LengthHorizontal;
                if (inner < distance && distance <= outer)
                    yield return cell;
            }
        }
    }
}
