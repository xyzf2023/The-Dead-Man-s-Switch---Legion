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
            // 以原版写入后的实际数量为准。同一矿格仍有存量时，其覆盖的站位不变。
            var comp = ___map?.GetComponent<DeepResourceGridTrackerComponent>();
            comp?.NotifyPortionReserveChanged(c);
            bool isNonZero = __instance.CountAt(c) > 0;
            if (isNonZero == __state)
                return;
            comp?.NotifyCountChanged(c, isNonZero);
        }
    }
}
