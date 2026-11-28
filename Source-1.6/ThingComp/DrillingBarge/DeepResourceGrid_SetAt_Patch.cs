// ============================================================================
// 在 DeepResourceGrid.SetAt 时维护 DeepResourceGridTrackerComponent 的非零格计数，
// 使 WorkGiver ShouldSkip 可 O(1) 判断“是否有可钻深矿”，避免无矿时全图扫描。
// ============================================================================

using HarmonyLib;
using Verse;

namespace DMS_Legion
{
    [HarmonyPatch(typeof(DeepResourceGrid), nameof(DeepResourceGrid.SetAt))]
    [HarmonyPatch(new[] { typeof(IntVec3), typeof(ThingDef), typeof(int) })]
    public static class DeepResourceGrid_SetAt_Patch
    {
        [HarmonyPrefix]
        public static void Prefix(DeepResourceGrid __instance, IntVec3 c, ref bool __state)
        {
            __state = __instance.CountAt(c) > 0;
        }

        [HarmonyPostfix]
        public static void Postfix(DeepResourceGrid __instance, Map ___map, IntVec3 c, bool __state)
        {
            if (___map == null)
                return;
            // 仅更新已初始化的组件；依据写入后的实际数量判断，兼容 SetAt 的数量修正。
            var comp = ___map.GetComponent<DeepResourceGridTrackerComponent>();
            comp?.NotifyPortionReserveChanged(c);
            comp?.NotifyCountChanged(__state, __instance.CountAt(c) > 0);
        }
    }
}
