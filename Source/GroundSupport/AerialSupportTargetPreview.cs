using System;
using System.Collections.Generic;
using DMS_Legion.GroundSupport.SupportEffects;
using UnityEngine;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>仅绘制范围示意；不生成效果或消耗随机数，航线和投弹点复用实际执行的几何。</summary>
    internal static class AerialSupportTargetPreview
    {
        public static float MaxRadius(AerialSupportTypeDef type)
        {
            float radius = 0f;
            if (type.effectComps == null) return radius;
            foreach (var props in type.effectComps)
            {
                float current = 0f;
                switch (props)
                {
                    case CompProperties_AerialSupportEffect_Bombing p: current = p.targetAreaRadius + p.explosionRadius; break;
                    case CompProperties_AerialSupportEffect_CustomLineBombing p: current = p.explosionRadius; break;
                    case CompProperties_AerialSupportEffect_EmpRipple p: current = p.maxRadius; break;
                    case CompProperties_AerialSupportEffect_NuclearShockwave p: current = p.maxRadius; break;
                    case CompProperties_AerialSupportEffect_FirefoamRipple p: current = p.maxRadius; break;
                    case CompProperties_AerialSupportEffect_Smoke p: current = p.smokeRadius; break;
                    case CompProperties_AerialSupportEffect_ToxGas p: current = p.gasRadius; break;
                    case CompProperties_AerialSupportEffect_TroopDrop p: current = p.landingSideOffset + p.landingScatterRadius; break;
                    case CompProperties_AerialSupportEffect_DestroyArea p: current = p.radius; break;
                    case CompProperties_AerialSupportEffect_PolluteArea p: current = p.maxRadius; break;
                }
                if (!float.IsNaN(current) && !float.IsInfinity(current)) radius = Math.Max(radius, current);
            }
            return radius;
        }

        public static void Draw(AerialSupportTypeDef type, Map map, List<IntVec3> selected, IntVec3 hover)
        {
            float radius = MaxRadius(type);
            foreach (var point in selected) Marker(point, SimpleColor.Green);
            Marker(hover, SimpleColor.Yellow);
            if (type.flightPathType != "CustomLine" || selected.Count == 0)
            {
                Circle(hover, radius, map);
                return;
            }
            var boundary = AerialSupportFlightPathUtility.LineBoundary(selected[0], hover, map.Size);
            Line(boundary.start, boundary.end, SimpleColor.White, 0.1f);
            Line(selected[0], hover, SimpleColor.Yellow, 0.3f);
            if (type.effectComps == null) return;
            foreach (var props in type.effectComps)
            {
                if (props is CompProperties_AerialSupportEffect_TroopDrop troops)
                {
                    Vector3 forward = (hover - selected[0]).ToVector3().normalized;
                    Vector3 side = new Vector3(forward.z, 0f, -forward.x) * troops.landingSideOffset;
                    foreach (float sign in new[] { -1f, 1f })
                    {
                        var first = (selected[0].ToVector3Shifted() + side * sign).ToIntVec3();
                        var last = (hover.ToVector3Shifted() + side * sign).ToIntVec3();
                        Line(first, last, SimpleColor.Cyan, 0.2f);
                    }
                    continue;
                }
                if (!(props is CompProperties_AerialSupportEffect_CustomLineBombing bombs)) continue;
                int count = Math.Max(1, bombs.explosionCount), visible = Math.Min(count, 128);
                for (int i = 0; i < visible; i++)
                {
                    int index = visible == 1 ? 0 : (int)((long)i * (count - 1) / (visible - 1));
                    Marker(AerialSupportFlightPathUtility.PointOnLine(selected[0], hover, index, count), SimpleColor.Cyan);
                }
                // 两端圆圈表示爆炸半径，避免为每一发爆炸扫描/绘制整片格子。
                Circle(AerialSupportFlightPathUtility.PointOnLine(selected[0], hover, 0, count), bombs.explosionRadius, map);
                if (count > 1) Circle(hover, bombs.explosionRadius, map);
            }
        }

        private static Vector3 Position(IntVec3 cell)
        {
            var point = cell.ToVector3Shifted();
            point.y = AltitudeLayer.MetaOverlays.AltitudeFor();
            return point;
        }

        private static void Line(IntVec3 a, IntVec3 b, SimpleColor color, float width)
            => GenDraw.DrawLineBetween(Position(a), Position(b), color, width);

        private static void Marker(IntVec3 cell, SimpleColor color)
        {
            var point = Position(cell);
            GenDraw.DrawLineBetween(point - Vector3.right * 0.5f, point + Vector3.right * 0.5f, color);
            GenDraw.DrawLineBetween(point - Vector3.forward * 0.5f, point + Vector3.forward * 0.5f, color);
        }

        private static void Circle(IntVec3 cell, float radius, Map map)
        {
            if (radius <= 0f || float.IsNaN(radius) || float.IsInfinity(radius)) return;
            float farX = Math.Max(cell.x, map.Size.x - 1 - cell.x);
            float farZ = Math.Max(cell.z, map.Size.z - 1 - cell.z);
            if (radius * radius >= farX * farX + farZ * farZ)
            {
                var a = new IntVec3(0, 0, 0); var b = new IntVec3(map.Size.x - 1, 0, 0);
                var c = new IntVec3(map.Size.x - 1, 0, map.Size.z - 1); var d = new IntVec3(0, 0, map.Size.z - 1);
                Line(a, b, SimpleColor.Yellow, 0.2f); Line(b, c, SimpleColor.Yellow, 0.2f);
                Line(c, d, SimpleColor.Yellow, 0.2f); Line(d, a, SimpleColor.Yellow, 0.2f);
                return;
            }
            // 固定段数的轮廓支持核冲击波大半径，不受 GenRadial 表大小限制。
            var center = Position(cell);
            var previous = center + Vector3.right * radius;
            for (int i = 1; i <= 64; i++)
            {
                double angle = 2 * Math.PI * i / 64;
                var next = center + new Vector3((float)Math.Cos(angle) * radius, 0f, (float)Math.Sin(angle) * radius);
                GenDraw.DrawLineBetween(previous, next, SimpleColor.Yellow, 0.1f);
                previous = next;
            }
        }
    }
}
