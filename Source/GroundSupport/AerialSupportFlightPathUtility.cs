using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>请求与预览共用的航线几何，不读取当前视图。</summary>
    public static class AerialSupportFlightPathUtility
    {
        public static (IntVec3 start, IntVec3 end) LineBoundary(IntVec3 first, IntVec3 second, IntVec3 size)
        {
            if (first == second) return (first, second);
            double dx = second.x - first.x, dz = second.z - first.z;
            double min = double.NegativeInfinity, max = double.PositiveInfinity;
            ClipAxis(first.x, dx, size.x - 1, ref min, ref max);
            ClipAxis(first.z, dz, size.z - 1, ref min, ref max);
            IntVec3 At(double t) => new IntVec3(
                Mathf.Clamp((int)Math.Round(first.x + dx * t), 0, size.x - 1), 0,
                Mathf.Clamp((int)Math.Round(first.z + dz * t), 0, size.z - 1));
            return (At(min), At(max));
        }

        private static void ClipAxis(double origin, double delta, int maxCell, ref double min, ref double max)
        {
            if (delta == 0) return;
            double a = -origin / delta, b = (maxCell - origin) / delta;
            min = Math.Max(min, Math.Min(a, b));
            max = Math.Min(max, Math.Max(a, b));
        }

        public static List<IntVec3> PointsOnLine(IntVec3 start, IntVec3 end, int count)
        {
            var points = new List<IntVec3>(Math.Max(0, count));
            for (int i = 0; i < count; i++)
                points.Add(PointOnLine(start, end, i, count));
            return points;
        }

        public static IntVec3 PointOnLine(IntVec3 start, IntVec3 end, int index, int count) =>
            Vector3.Lerp(start.ToVector3(), end.ToVector3(), count <= 1 ? 0.5f : (float)index / (count - 1)).ToIntVec3();

        public static IntVec3 FlightStart(IntVec3 target, Map map, AerialSupportTypeDef? type)
        {
            int minX = Math.Min(5, (map.Size.x - 1) / 2), maxX = map.Size.x - 1 - minX;
            int minZ = Math.Min(5, (map.Size.z - 1) / 2), maxZ = map.Size.z - 1 - minZ;
            int AlongX() => type?.preferNorthEntry == true ? Mathf.Clamp(target.x, minX, maxX) : Rand.RangeInclusive(minX, maxX);
            int AlongZ()
            {
                int northMin = type?.preferNorthEntry == true ? Math.Max(minZ, target.z + 1) : minZ;
                return Rand.RangeInclusive(northMin <= maxZ ? northMin : minZ, maxZ);
            }
            IntVec3 result;
            switch (type?.startDirection?.ToLowerInvariant())
            {
                case "north": result = new IntVec3(AlongX(), 0, map.Size.z - 1); break;
                case "south": result = new IntVec3(AlongX(), 0, 0); break;
                case "east": result = new IntVec3(map.Size.x - 1, 0, AlongZ()); break;
                case "west": result = new IntVec3(0, 0, AlongZ()); break;
                default: result = CellFinder.RandomEdgeCell(map); break;
            }
            if (result == target)
                result = new IntVec3(target.x < map.Size.x / 2 ? map.Size.x - 1 : 0, 0,
                    target.z < map.Size.z / 2 ? map.Size.z - 1 : 0);
            return result;
        }

        // interval 是相对进度间隔；过大的间隔压缩到航线内，保证发射次数。
        public static float ShotProgress(int index, int count, float interval)
            => count <= 1 ? 0f : index * Math.Min(interval, 1f / (count - 1));
    }
}
