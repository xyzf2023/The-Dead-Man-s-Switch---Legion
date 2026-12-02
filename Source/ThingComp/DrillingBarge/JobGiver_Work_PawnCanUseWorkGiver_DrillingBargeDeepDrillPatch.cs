using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    /// <summary>
    /// 允许钻井驳机操作原版深钻井，并沿用原版的其他派工资格判断。
    /// </summary>
    [HarmonyPatch(typeof(JobGiver_Work), "PawnCanUseWorkGiver")]
    public static class JobGiver_Work_PawnCanUseWorkGiver_DrillingBargeDeepDrillPatch
    {
        private const string DrillingBargeRaceDefName = "DMSL_Mech_DrillingBarge";
        private const string DrillWorkGiverDefName = "Drill";

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            var isMechanoid = AccessTools.PropertyGetter(typeof(RaceProperties), nameof(RaceProperties.IsMechanoid));
            var workGiverDef = AccessTools.Field(typeof(WorkGiver), nameof(WorkGiver.def));
            var canBeDoneByMechs = AccessTools.Field(typeof(WorkGiverDef), nameof(WorkGiverDef.canBeDoneByMechs));

            int matchIndex = -1;
            int matchCount = 0;
            for (int i = 4; i < codes.Count - 1; i++)
            {
                var nonMechBranch = codes[i - 3];
                var allowedMechBranch = codes[i + 1];
                if (!codes[i].LoadsField(canBeDoneByMechs) || codes[i].blocks.Count != 0
                    || !codes[i - 1].LoadsField(workGiverDef) || codes[i - 2].opcode != OpCodes.Ldarg_2
                    || !codes[i - 4].Calls(isMechanoid)
                    || (nonMechBranch.opcode != OpCodes.Brfalse && nonMechBranch.opcode != OpCodes.Brfalse_S)
                    || (allowedMechBranch.opcode != OpCodes.Brtrue && allowedMechBranch.opcode != OpCodes.Brtrue_S)
                    || nonMechBranch.operand is not Label nonMechTarget || allowedMechBranch.operand is not Label allowedMechTarget)
                    continue;

                // Harmony 可能为同一条目标指令分配两个不同的标签。
                if (!codes.Exists(code => code.labels.Contains(nonMechTarget) && code.labels.Contains(allowedMechTarget)))
                    continue;

                matchIndex = i;
                matchCount++;
            }

            if (matchCount != 1)
            {
                Log.Warning($"[DMS_Legion] 钻井驳机深钻井补丁匹配到 {matchCount} 处机械体资格判断（应为 1），保留现有指令。");
                return codes;
            }

            // 保留字段读取位置的跳转标签，以工作定义和当前角色计算机械体资格。
            codes[matchIndex].opcode = OpCodes.Ldarg_1;
            codes[matchIndex].operand = null;
            var canMechUse = AccessTools.Method(typeof(JobGiver_Work_PawnCanUseWorkGiver_DrillingBargeDeepDrillPatch), nameof(CanMechUse));
            codes.Insert(matchIndex + 1, new CodeInstruction(OpCodes.Call, canMechUse));
            return codes;
        }

        private static bool CanMechUse(WorkGiverDef workGiverDef, Pawn pawn)
        {
            return workGiverDef.canBeDoneByMechs
                || (workGiverDef.defName == DrillWorkGiverDefName && pawn.def.defName == DrillingBargeRaceDefName);
        }
    }
}
