using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>按原有 x/z 顺序枚举环带候选格；调用方保留原距离条件，确保边界和随机顺序不变。</summary>
    public static class AerialSupportWaveUtility
    {
        public static IEnumerable<IntVec3> AnnulusCandidates(IntVec3 center, float innerRadius,
            float outerRadius, IntVec3 mapSize)
        {
            return AnnulusCandidates(center, innerRadius, outerRadius, mapSize, null);
        }

        public static IEnumerable<IntVec3> AnnulusCandidates(IntVec3 center, float innerRadius,
            float outerRadius, IntVec3 mapSize, CellRect? bounds)
        {
            if (outerRadius < 0f || innerRadius > outerRadius || float.IsNaN(outerRadius)) yield break;
            int extent = (int)Math.Min(Math.Ceiling(outerRadius) + 1, Math.Max(mapSize.x, mapSize.z));
            double outerSquared = (double)outerRadius * outerRadius;
            double inner = Math.Max(0, innerRadius), innerSquared = inner * inner;
            int firstX = Math.Max(-extent, -center.x), lastX = Math.Min(extent, mapSize.x - 1 - center.x);
            if (bounds.HasValue)
            {
                firstX = Math.Max(firstX, bounds.Value.minX - center.x);
                lastX = Math.Min(lastX, bounds.Value.maxX - center.x);
            }
            for (int dx = firstX; dx <= lastX; dx++)
            {
                double xSquared = (double)dx * dx;
                // 多保留一格，原调用方的 float 距离判定负责精确边界。
                int outerZ = (int)Math.Min(Math.Ceiling(Math.Sqrt(Math.Max(0, outerSquared - xSquared))) + 1, extent);
                int hole = innerSquared > xSquared
                    ? (int)Math.Min(Math.Floor(Math.Sqrt(innerSquared - xSquared)) - 1, extent) : -1;
                int firstZ = Math.Max(-outerZ, -center.z), lastZ = Math.Min(outerZ, mapSize.z - 1 - center.z);
                if (bounds.HasValue)
                {
                    firstZ = Math.Max(firstZ, bounds.Value.minZ - center.z);
                    lastZ = Math.Min(lastZ, bounds.Value.maxZ - center.z);
                }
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

    /// <summary>主体环的视觉参数；参与几何缓存比较，运行时修改参数也会使缓存失效。</summary>
    internal struct AerialSupportRingDrawStyle
    {
        public float DrawY;
        public float BaseScale;
        public float SizeMultiplier;
        public float MinScale;
        public float MaxScale;
        public float MinAlpha;
        public float MaxAlpha;
        public float MinBrightness;
        public float MaxBrightness;
        public Color BaseColor;
        public float AlphaMultiplier;
        public bool RandomRotation;
        public bool SubtlePulse;
        public float PulseAmplitude;
        public int RandomSalt;
        public int RandomMultiplier;

        public bool Equals(AerialSupportRingDrawStyle other) =>
            DrawY == other.DrawY && BaseScale == other.BaseScale && SizeMultiplier == other.SizeMultiplier
            && MinScale == other.MinScale && MaxScale == other.MaxScale
            && MinAlpha == other.MinAlpha && MaxAlpha == other.MaxAlpha
            && MinBrightness == other.MinBrightness && MaxBrightness == other.MaxBrightness
            && BaseColor.Equals(other.BaseColor) && AlphaMultiplier == other.AlphaMultiplier
            && RandomRotation == other.RandomRotation && SubtlePulse == other.SubtlePulse
            && PulseAmplitude == other.PulseAmplitude && RandomSalt == other.RandomSalt
            && RandomMultiplier == other.RandomMultiplier;
    }

    /// <summary>每个波环独立持有的临时绘制缓存；不参与存档，也不参与伤害或 EMP 结算。</summary>
    internal sealed class AerialSupportRingDrawCache
    {
        private struct DrawCell
        {
            public Matrix4x4 Matrix;
            public Color Color;
            public float AlphaBeforePulse;
            public float PulsePhase;
        }

        private readonly List<DrawCell> cells = new List<DrawCell>();
        private bool hasGeometry;
        private IntVec3 cachedCenter;
        private IntVec3 cachedMapSize;
        private float cachedInnerRadius;
        private float cachedOuterRadius;
        private CellRect cachedView;
        private AerialSupportRingDrawStyle cachedStyle;
        private int cachedColorTick = int.MinValue;
        private float cachedFadeAlpha = float.NaN;

        public void Clear()
        {
            cells.Clear();
            hasGeometry = false;
            cachedColorTick = int.MinValue;
            cachedFadeAlpha = float.NaN;
        }

        public void Draw(Map map, IntVec3 center, float innerRadius, float outerRadius,
            AerialSupportRingDrawStyle style, int ticksGame, float fadeAlpha,
            Material material, MaterialPropertyBlock propertyBlock)
        {
            // 原版相机矩形逐帧更新。按旋转方片的最大外接半径扩边，保留中心在镜头外的可见片段。
            float maxScale = style.BaseScale * Mathf.Max(Mathf.Abs(style.MinScale), Mathf.Abs(style.MaxScale))
                * style.SizeMultiplier;
            int padding = Mathf.CeilToInt(Mathf.Min(Mathf.Abs(maxScale) * 0.707107f,
                Math.Max(map.Size.x, map.Size.z))) + 1;
            CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(padding).ClipInsideMap(map);

            if (!hasGeometry || cachedCenter != center || cachedMapSize != map.Size
                || cachedInnerRadius != innerRadius || cachedOuterRadius != outerRadius
                || !cachedView.Equals(view) || !cachedStyle.Equals(style))
            {
                RebuildGeometry(map, center, innerRadius, outerRadius, view, style);
            }

            // 半径在淡出期间不变；颜色仍按 tick 和淡出系数独立更新。暂停时复用最终颜色。
            if (cachedColorTick != ticksGame || cachedFadeAlpha != fadeAlpha)
            {
                for (int i = 0; i < cells.Count; i++)
                {
                    DrawCell cell = cells[i];
                    float pulse = 1f;
                    if (style.SubtlePulse)
                    {
                        pulse = 1f + Mathf.Sin((ticksGame + cell.PulsePhase) * 0.15f) * style.PulseAmplitude;
                        pulse = Mathf.Clamp(pulse, 1f - style.PulseAmplitude, 1f + style.PulseAmplitude);
                    }
                    cell.Color.a = Mathf.Clamp01(Mathf.Clamp01(cell.AlphaBeforePulse * pulse) * fadeAlpha);
                    cells[i] = cell;
                }
                cachedColorTick = ticksGame;
                cachedFadeAlpha = fadeAlpha;
            }

            for (int i = 0; i < cells.Count; i++)
            {
                DrawCell cell = cells[i];
                propertyBlock.SetColor(ShaderPropertyIDs.Color, cell.Color);
                Graphics.DrawMesh(MeshPool.plane10, cell.Matrix, material, 0, null, 0, propertyBlock);
            }
        }

        private void RebuildGeometry(Map map, IntVec3 center, float innerRadius, float outerRadius,
            CellRect view, AerialSupportRingDrawStyle style)
        {
            Clear();
            foreach (IntVec3 cell in AerialSupportWaveUtility.AnnulusCandidates(center,
                innerRadius, outerRadius, map.Size, view))
            {
                float dist = (cell - center).LengthHorizontal;
                if (dist < innerRadius || dist > outerRadius) continue;

                float scale = Mathf.Lerp(style.MinScale, style.MaxScale,
                    StableRandom01(center, cell, style.RandomSalt + 1, style.RandomMultiplier));
                float finalScale = style.BaseScale * scale * style.SizeMultiplier;
                float alpha = Mathf.Lerp(style.MinAlpha, style.MaxAlpha,
                    StableRandom01(center, cell, style.RandomSalt + 3, style.RandomMultiplier));
                float brightness = Mathf.Lerp(style.MinBrightness, style.MaxBrightness,
                    StableRandom01(center, cell, style.RandomSalt + 4, style.RandomMultiplier));
                Quaternion rotation = Quaternion.identity;
                if (style.RandomRotation)
                {
                    float angle = StableRandom01(center, cell, style.RandomSalt, style.RandomMultiplier) * 360f;
                    rotation = Quaternion.AngleAxis(angle, Vector3.up);
                }
                Vector3 position = cell.ToVector3Shifted();
                position.y = style.DrawY;
                Color color = style.BaseColor;
                color.r = Mathf.Clamp01(color.r * brightness);
                color.g = Mathf.Clamp01(color.g * brightness);
                color.b = Mathf.Clamp01(color.b * brightness);
                cells.Add(new DrawCell
                {
                    Matrix = Matrix4x4.TRS(position, rotation, new Vector3(finalScale, 1f, finalScale)),
                    Color = color,
                    AlphaBeforePulse = color.a * style.AlphaMultiplier * alpha,
                    PulsePhase = style.SubtlePulse
                        ? StableRandom01(center, cell, style.RandomSalt + 2, style.RandomMultiplier) * 100f : 0f
                });
            }
            cachedCenter = center;
            cachedMapSize = map.Size;
            cachedInnerRadius = innerRadius;
            cachedOuterRadius = outerRadius;
            cachedView = view;
            cachedStyle = style;
            hasGeometry = true;
        }

        private static float StableRandom01(IntVec3 center, IntVec3 cell, int salt, int multiplier)
        {
            unchecked
            {
                int h = cell.x * 73856093 ^ cell.z * 19349663 ^ center.x * 83492791 ^ center.z * 297121507 ^ salt * multiplier;
                h = (h << 13) ^ h;
                h = h * (h * h * 15731 + 789221) + 961748927;
                return Mathf.Clamp01((uint)h / (float)uint.MaxValue);
            }
        }
    }
}
