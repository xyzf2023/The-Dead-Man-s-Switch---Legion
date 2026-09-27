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
}
