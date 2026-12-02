using System.Runtime.CompilerServices;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 修理速度提升缓存管理器
    /// 避免在 JobDriver 中频繁扫描 Hediff
    /// </summary>
    public static class RepairSpeedBoostCache
    {
        // 弱键不延长 Pawn 的生命周期；读档后的新 Pawn 会按自身 Hediff 重建。
        private static ConditionalWeakTable<Pawn, CachedMultiplier> speedMultipliers = new ConditionalWeakTable<Pawn, CachedMultiplier>();

        private sealed class CachedMultiplier
        {
            public readonly float Value;

            public CachedMultiplier(float value)
            {
                Value = value;
            }
        }

        /// <summary>
        /// 获取 Pawn 的修理速度修正值（默认1.0）
        /// </summary>
        public static float GetSpeedMultiplier(Pawn pawn)
        {
            if (pawn?.health?.hediffSet == null)
            {
                return 1f;
            }

            return speedMultipliers.GetValue(pawn, ReadSpeedMultiplier).Value;
        }

        private static CachedMultiplier ReadSpeedMultiplier(Pawn pawn)
        {
            var hediffs = pawn.health.hediffSet.hediffs;
            // 与添加时后写入的倍率优先保持一致，不将多个 Buff 的倍率相乘。
            for (int i = hediffs.Count - 1; i >= 0; i--)
            {
                var boost = hediffs[i].TryGetComp<HediffComp_RepairSpeedBoost>();
                if (boost != null)
                {
                    return new CachedMultiplier(boost.Props.speedMultiplier);
                }
            }

            return new CachedMultiplier(1f);
        }

        /// <summary>
        /// 设置 Pawn 的修理速度修正值
        /// </summary>
        public static void SetSpeedMultiplier(Pawn pawn, float multiplier)
        {
            if (pawn == null)
            {
                return;
            }

            speedMultipliers.Remove(pawn);
            if (multiplier != 1f)
            {
                speedMultipliers.Add(pawn, new CachedMultiplier(multiplier));
            }
        }

        /// <summary>
        /// 清除 Pawn 的缓存（当 Pawn 被销毁时调用）
        /// </summary>
        public static void ClearCache(Pawn pawn)
        {
            if (pawn != null)
            {
                speedMultipliers.Remove(pawn);
            }
        }

        /// <summary>
        /// 清除所有缓存（用于调试或重置）
        /// </summary>
        public static void ClearAllCache()
        {
            speedMultipliers = new ConditionalWeakTable<Pawn, CachedMultiplier>();
        }
    }
}

