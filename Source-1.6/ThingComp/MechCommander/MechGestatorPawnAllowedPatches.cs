using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    /// <summary>
    /// 在逐账单资格筛选时禁止指挥官组装指挥官，让派工循环继续检查后续账单。
    /// </summary>
    [HarmonyPatch(typeof(Bill), nameof(Bill.PawnAllowedToStartAnew))]
    public static class Patch_Bill_PawnAllowedToStartAnew_Gestation
    {
        [HarmonyPrefix]
        public static bool Prefix(Bill __instance, Pawn p, ref bool __result)
        {
            if (!MechGestatorRecipeUtility.IsCommanderDisabledForGestation(__instance.recipe, p))
                return true;

            __result = false;
            JobFailReason.Is(MechGestatorRecipeUtility.GetCommanderDisabledReasonKey(__instance.recipe).Translate(), __instance.Label);
            return false;
        }
    }
}
