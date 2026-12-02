using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 只在长枪自身的伤害计算中增伤，避免加成扩散到拳击和 CE 的整体近战穿甲倍率。
    /// 两个底层重载分别服务于实际武器和 Def 预览；不补丁会转调它们的 Verb 重载，避免重复乘算。
    /// </summary>
    [HarmonyPatch]
    public static class Patch_VerbProperties_LanceDamage
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(VerbProperties), nameof(VerbProperties.AdjustedMeleeDamageAmount),
                new[] { typeof(Tool), typeof(Pawn), typeof(Thing), typeof(HediffComp_VerbGiver) });
            yield return AccessTools.Method(typeof(VerbProperties), nameof(VerbProperties.AdjustedMeleeDamageAmount),
                new[] { typeof(Tool), typeof(Pawn), typeof(ThingDef), typeof(ThingDef), typeof(HediffComp_VerbGiver) });
        }

        [HarmonyPostfix]
        public static void Postfix(VerbProperties __instance, Pawn attacker, object equipment, ref float __result)
        {
            if (!__instance.IsMeleeAttack)
                return;

            ThingDef? weaponDef = equipment is Thing thing ? thing.def : equipment as ThingDef;
            if (LanceDamageUtility.IsLance(weaponDef))
                __result *= LanceDamageUtility.DamageMultiplier(attacker, weaponDef);
        }
    }

    [HarmonyPatch(typeof(Verb_MeleeAttackDamage), "ApplyMeleeDamageToTarget")]
    public static class Patch_Verb_MeleeAttackDamage_LanceDamage
    {
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            return LanceDamageTranspiler.ReplaceTakeDamage(instructions, __originalMethod);
        }
    }

    /// <summary>原版和 CE 共用的局部调用替换，不补丁全局 Thing.TakeDamage。</summary>
    public static class LanceDamageTranspiler
    {
        public static IEnumerable<CodeInstruction> ReplaceTakeDamage(IEnumerable<CodeInstruction> instructions, MethodBase originalMethod)
        {
            var codes = new List<CodeInstruction>(instructions);
            MethodInfo takeDamage = AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage), new[] { typeof(DamageInfo) });
            MethodInfo applyDamage = AccessTools.Method(typeof(LanceDamageUtility), nameof(LanceDamageUtility.ApplyDamage));
            int matchIndex = -1;
            int matches = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if ((codes[i].opcode == OpCodes.Call || codes[i].opcode == OpCodes.Callvirt)
                    && Equals(codes[i].operand, takeDamage))
                {
                    matchIndex = i;
                    matches++;
                }
            }

            if (matches != 1)
            {
                Log.Error("[DMS_Legion] 长枪直伤补丁未应用：" + originalMethod.DeclaringType?.FullName
                    + "." + originalMethod.Name + " 中 TakeDamage 调用数量为 " + matches + "，保留原流程。");
                return codes;
            }

            // 实例调用的 target、DamageInfo 与静态包装方法的两个参数保持相同的栈布局。
            // 原指令的标签和异常块不变；命中判定、CE 暴击状态清理和日志仍由原方法处理。
            codes[matchIndex].opcode = OpCodes.Call;
            codes[matchIndex].operand = applyDamage;
            return codes;
        }
    }
}
