using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 放行指挥官在 Smithing/Crafting 工作优先级为 0 时仍显示「在机械组装平台进行工作」等右键优先选项。
    /// </summary>
    [HarmonyPatch(typeof(FloatMenuOptionProvider_WorkGivers), "GetWorkGiverOption")]
    public static class Patch_FloatMenuOptionProvider_WorkGivers_AllowCommanderZeroPriority
    {
        private static bool AllowZeroPriority(Pawn pawn, WorkTypeDef workType)
        {
            if (pawn == null || workType == null)
                return false;
            if (!CompMechCommanderMarker.PawnHasMarker(pawn))
                return false;
            return (workType == WorkTypeDefOf.Crafting || workType == WorkTypeDefOf.Smithing)
                && !pawn.WorkTypeIsDisabled(workType);
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
            MethodInfo getPriority = AccessTools.Method(typeof(Pawn_WorkSettings), nameof(Pawn_WorkSettings.GetPriority));
            MethodInfo allowZeroPriority = AccessTools.Method(typeof(Patch_FloatMenuOptionProvider_WorkGivers_AllowCommanderZeroPriority), nameof(AllowZeroPriority));

            int matchIndex = -1;
            int matchCount = 0;
            for (int i = 1; i < codes.Count - 1; i++)
            {
                CodeInstruction first = codes[i];
                if (first.opcode == OpCodes.Callvirt && (MethodInfo)first.operand == getPriority
                    && (codes[i + 1].opcode == OpCodes.Brtrue || codes[i + 1].opcode == OpCodes.Brtrue_S)
                    && IsLoadLocal(codes[i - 1].opcode))
                {
                    matchIndex = i;
                    matchCount++;
                }
            }

            if (matchCount != 1)
            {
                Log.Warning($"[DMS_Legion] 指挥官零优先级右键补丁匹配到 {matchCount} 处预期 IL（应为 1），保留原版判断。");
                return codes;
            }

            CodeInstruction loadWorkType = codes[matchIndex - 1];
            CodeInstruction loadPawn = new CodeInstruction(OpCodes.Ldarg_1);
            // 保留原 brtrue 的目标，仅将条件扩展为「有优先级或允许零优先级」。
            loadPawn.labels.AddRange(codes[matchIndex + 1].labels);
            codes[matchIndex + 1].labels.Clear();
            codes.InsertRange(matchIndex + 1, new[]
            {
                loadPawn,
                new CodeInstruction(loadWorkType.opcode, loadWorkType.operand),
                new CodeInstruction(OpCodes.Call, allowZeroPriority),
                new CodeInstruction(OpCodes.Or)
            });

            return codes;
        }

        private static bool IsLoadLocal(OpCode opcode)
        {
            return opcode == OpCodes.Ldloc_0 || opcode == OpCodes.Ldloc_1
                || opcode == OpCodes.Ldloc_2 || opcode == OpCodes.Ldloc_3
                || opcode == OpCodes.Ldloc || opcode == OpCodes.Ldloc_S;
        }
    }
}
