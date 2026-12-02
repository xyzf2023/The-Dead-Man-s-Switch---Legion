using System;
using System.Collections.Generic;
using System.Linq;
using DMS_Legion.GroundSupport;
using DMS_Legion.Incidents.DigitalAngelSupport;
using RimWorld;
using UnityEngine;
using Verse;

namespace DMS_Legion.Incidents.ElectronicAngel
{
    /// <summary>为电子天使不同编队选择投放中心；敌群优先，剩余位置尽量分散。</summary>
    internal static class ElectronicAngelDropPlacement
    {
        private const float EnemyClusterRadius = 30f;
        private const float OffsetFromEnemy = 15f;
        private const int SamplesPerCenter = 256;

        internal static List<IntVec3> FindCenters(Map map, int count)
        {
            var centers = new List<IntVec3>();
            if (map == null || count <= 0 || map.Size.x <= 0 || map.Size.z <= 0) return centers;

            var threats = map.attackTargetsCache?.TargetsHostileToColony;
            var positions = threats == null
                ? new List<IntVec3>()
                : threats.Where(t => t?.Thing != null && t.Thing.Spawned &&
                    GenHostility.IsActiveThreatToPlayer(t))
                    .Select(t => t.Thing.Position).Distinct().ToList();
            LordJob_DigitalAngelAssistColony.ForEachValidManhunterAnimal(map, pawn => positions.Add(pawn.Position));
            positions = positions.Distinct().ToList();
            if (positions.Count == 0)
            {
                // 无敌人时按西北、东北、东南、西南依次选择地图四角内侧；
                // 搜索安全中心只作优先，中心不可落地时仍由航线两侧寻找真正落点。
                float[] fractionsX = { 0.18f, 0.85f, 0.85f, 0.15f };
                float[] fractionsZ = { 0.86f, 0.86f, 0.13f, 0.13f };
                int radius = Math.Max(1, Math.Min(20, Mathf.RoundToInt(Math.Min(map.Size.x, map.Size.z) * 0.08f)));
                float minSeparation = Math.Min(20f, Math.Max(2f, Math.Min(map.Size.x, map.Size.z) * 0.12f));
                for (int i = 0; i < Math.Min(count, fractionsX.Length); i++)
                {
                    var desired = new IntVec3(Mathf.RoundToInt((map.Size.x - 1) * fractionsX[i]), 0,
                        Mathf.RoundToInt((map.Size.z - 1) * fractionsZ[i]));
                    if (CellFinder.TryFindRandomCellNear(desired, map, radius,
                        c => c.InBounds(map) && DistanceSquared(c, desired) <= (long)radius * radius &&
                            centers.All(other => DistanceSquared(c, other) >= minSeparation * minSeparation) &&
                            AerialTroopDropUtility.CanLandAt(c, map, true), out IntVec3 cell))
                        centers.Add(cell);
                    else
                        centers.Add(desired);
                }
            }
            var clusters = ClusterEnemies(positions);
            clusters.Shuffle();
            // 当敌群多于编队时，优先人数较多的敌群；同规模敌群随机选择。
            foreach (var cluster in clusters.OrderByDescending(group => group.Count))
            {
                IntVec3 enemyCenter = CenterOf(cluster);
                Vector3 towardsColony = (map.Center - enemyCenter).ToVector3();
                if (towardsColony.sqrMagnitude > 0.01f) towardsColony.Normalize();
                IntVec3 desired = (enemyCenter.ToVector3() + towardsColony * OffsetFromEnemy)
                    .ToIntVec3().ClampInsideMap(map);
                float minSeparation = Math.Min(20f, Math.Max(2f, Math.Min(map.Size.x, map.Size.z) * 0.12f));
                bool Separated(IntVec3 c) => c.InBounds(map) &&
                    centers.All(other => DistanceSquared(c, other) >= minSeparation * minSeparation);
                // 中心只是规划航线的目标，并不要求机兵落在该格；若附近无安全中心，
                // 仍尝试该敌群附近的几何点，由投放框架检查航线两侧的实际落点。
                if (CellFinder.TryFindRandomCellNear(desired, map, 10,
                        c => Separated(c) && AerialTroopDropUtility.CanLandAt(c, map, true), out IntVec3 cell) ||
                    CellFinder.TryFindRandomCellNear(desired, map, 10, Separated, out cell))
                {
                    centers.Add(cell);
                    if (centers.Count == count) return centers;
                }
            }

            while (centers.Count < count)
            {
                // 找不到可降落中心时仍保留图内几何点；实际投放带会逐格独立寻找安全落点。
                IntVec3 bestSafe = IntVec3.Invalid;
                IntVec3 bestAny = IntVec3.Invalid;
                long safeScore = -1;
                long anyScore = -1;
                for (int i = 0; i < SamplesPerCenter; i++)
                {
                    var candidate = new IntVec3(Rand.Range(0, map.Size.x), 0, Rand.Range(0, map.Size.z));
                    long score = centers.Count == 0 ? 0 : centers.Min(center => DistanceSquared(candidate, center));
                    if (score > anyScore) { bestAny = candidate; anyScore = score; }
                    if (score > safeScore && AerialTroopDropUtility.CanLandAt(candidate, map, true))
                    { bestSafe = candidate; safeScore = score; }
                }
                // 仅有的安全中心已被占用时，优先尝试另一个几何中心；
                // 具体落点仍由后续投放规划校验，避免多队机械地选择同一格。
                centers.Add(bestSafe.IsValid && (centers.Count == 0 || safeScore > 0 || anyScore <= 0)
                    ? bestSafe : bestAny);
            }
            return centers;
        }

        private static List<List<IntVec3>> ClusterEnemies(List<IntVec3> positions)
        {
            var result = new List<List<IntVec3>>();
            var seen = new bool[positions.Count];
            long radiusSquared = (long)(EnemyClusterRadius * EnemyClusterRadius);
            for (int i = 0; i < positions.Count; i++)
            {
                if (seen[i]) continue;
                var group = new List<IntVec3> { positions[i] };
                seen[i] = true;
                for (int member = 0; member < group.Count; member++)
                    for (int candidate = 0; candidate < positions.Count; candidate++)
                        if (!seen[candidate] && DistanceSquared(group[member], positions[candidate]) <= radiusSquared)
                        {
                            seen[candidate] = true;
                            group.Add(positions[candidate]);
                        }
                result.Add(group);
            }
            return result;
        }

        private static IntVec3 CenterOf(List<IntVec3> cells)
        {
            long x = 0, z = 0;
            foreach (var cell in cells) { x += cell.x; z += cell.z; }
            return new IntVec3((int)(x / cells.Count), 0, (int)(z / cells.Count));
        }

        private static long DistanceSquared(IntVec3 a, IntVec3 b)
        {
            long x = (long)a.x - b.x, z = (long)a.z - b.z;
            return x * x + z * z;
        }
    }
}
