using System.Collections.Generic;
using System.Reflection;
using CombatExtended;
using HarmonyLib;

namespace DMS_Legion
{
    /// <summary>CE 使用独立近战类，需在 CE 程序集中接入其实际命中结算。</summary>
    [HarmonyPatch(typeof(Verb_MeleeAttackCE), nameof(Verb_MeleeAttackCE.ApplyMeleeDamageToTarget))]
    public static class Patch_Verb_MeleeAttackCE_LanceDamage
    {
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return LanceDamageTranspiler.ReplaceTakeDamage(instructions, __originalMethod);
        }
    }
}
