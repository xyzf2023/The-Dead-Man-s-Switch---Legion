using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace DMS_Legion
{
    internal static class RaphaelQuestCheckLog
    {
        private sealed class GameReports
        {
            internal readonly ConditionalWeakTable<object, HashSet<(string quest, string error)>> BySource = new();
        }

        private static readonly ConditionalWeakTable<Game, GameReports> Reports = new();

        [ThreadStatic] private static QuestScriptDef? requestedQuest;
        [ThreadStatic] private static QuestScriptDef? activeQuest;

        internal static bool CanRun(QuestScriptDef def, float points, IIncidentTarget target) =>
            RunRequestedCheck(def, () => def.CanRun(points, target));

        internal static bool CanRun(QuestScriptDef def, Slate slate, IIncidentTarget target) =>
            RunRequestedCheck(def, () => def.CanRun(slate, target));

        private static bool RunRequestedCheck(QuestScriptDef def, Func<bool> check)
        {
            var previous = requestedQuest;
            requestedQuest = def;
            try
            {
                return check();
            }
            finally
            {
                requestedQuest = previous;
            }
        }

        [HarmonyPatch(typeof(QuestScriptDef), nameof(QuestScriptDef.CanRun), typeof(Slate), typeof(IIncidentTarget))]
        private static class EligibilityCheck
        {
            private struct CheckState
            {
                internal QuestScriptDef? PreviousQuest;
                internal RaphaelQuestMapAttempt? PreviousSiteSelection;
                internal bool RestoreCache;
                internal int Tick;
                internal int Points;
                internal bool Result;
            }

            // 只认领拉斐尔发起的这一次检查。嵌套的独立资格检查使用自己的日志上下文。
            private static void Prefix(QuestScriptDef __instance, Slate slate, ref int ___lastCheckCanRunTick,
                int ___lastCheckCanRunPoints, bool ___lastCanRunResult, out CheckState __state)
            {
                __state = new CheckState
                {
                    PreviousQuest = activeQuest,
                    PreviousSiteSelection = RaphaelQuestMapAttempt.SiteSelection
                };
                RaphaelQuestMapAttempt.SiteSelection = null;
                activeQuest = requestedQuest == __instance ? __instance : null;
                if (activeQuest == null)
                    return;

                requestedQuest = null;
                if (!slate.TryGet<RaphaelQuestMapAttempt>(RaphaelQuestMapAttempt.SlateKey, out var attempt, isAbsoluteName: true))
                    return;

                RaphaelQuestMapAttempt.SiteSelection = attempt;
                // 原版缓存由当前刻与整数点数决定，未区分地图。此次检查不复用也不覆盖别的调用的结果。
                __state.RestoreCache = true;
                __state.Tick = ___lastCheckCanRunTick;
                __state.Points = ___lastCheckCanRunPoints;
                __state.Result = ___lastCanRunResult;
                ___lastCheckCanRunTick = unchecked(Find.TickManager.TicksGame - 1);
            }

            private static void Finalizer(CheckState __state, ref int ___lastCheckCanRunTick,
                ref int ___lastCheckCanRunPoints, ref bool ___lastCanRunResult)
            {
                activeQuest = __state.PreviousQuest;
                RaphaelQuestMapAttempt.SiteSelection = __state.PreviousSiteSelection;
                if (!__state.RestoreCache)
                    return;

                ___lastCheckCanRunTick = __state.Tick;
                ___lastCheckCanRunPoints = __state.Points;
                ___lastCanRunResult = __state.Result;
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
                ILGenerator generator, MethodBase __originalMethod)
            {
                return PatchErrorLog(instructions, generator, __originalMethod);
            }
        }

        [HarmonyPatch(typeof(QuestNode), nameof(QuestNode.TestRun), typeof(Slate))]
        private static class NodeTest
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
                ILGenerator generator, MethodBase __originalMethod)
            {
                return PatchErrorLog(instructions, generator, __originalMethod);
            }
        }

        private static string? MessageForCheck(string message, object source)
        {
            var quest = activeQuest;
            if (quest == null)
                return message;

            // 原版消息已包含异常和堆栈。节点的变量快照会随检查而变化，仅从去重依据中去掉。
            var game = Current.Game;
            if (game != null)
            {
                int slateStart = source is QuestNode ? message.IndexOf("\n\nSlate vars:\n", StringComparison.Ordinal) : -1;
                string error = slateStart >= 0 ? message.Substring(0, slateStart) : message;
                var reports = Reports.GetValue(game, static _ => new GameReports()).BySource.GetOrCreateValue(source);
                lock (reports)
                {
                    if (!reports.Add((quest.defName, error)))
                        return null;
                }
            }
            return $"[DMS_Legion][拉斐尔额外任务][{quest.defName}] {message}";
        }

        private static IEnumerable<CodeInstruction> PatchErrorLog(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator, MethodBase original)
        {
            var codes = instructions.ToList();
            var logError = AccessTools.Method(typeof(Log), nameof(Log.Error), new[] { typeof(string) });
            int handler = codes.FindIndex(code => code.blocks.Any(block =>
                block.blockType == ExceptionBlockType.BeginCatchBlock && block.catchType == typeof(Exception)));
            int log = codes.FindIndex(code => code.Calls(logError));
            if (handler < 0 || !codes[handler].IsStloc() || log <= handler || log + 1 >= codes.Count ||
                codes.Skip(handler + 1).Take(log - handler).Any(code => code.blocks.Count != 0) ||
                codes.FindIndex(log + 1, code => code.Calls(logError)) >= 0)
            {
                Log.Error($"[DMS_Legion] 无法定位 {original.DeclaringType?.Name}.{original.Name} 的原版异常日志，保留原流程。");
                return codes;
            }

            // 消息已经由原版格式化。首报继续调用原来的 Log.Error，重复报错跳过这一条调用。
            var write = generator.DefineLabel();
            var done = generator.DefineLabel();
            var loadSource = CodeInstruction.LoadArgument(0).MoveLabelsFrom(codes[log]);
            codes[log].labels.Add(write);
            codes[log + 1].labels.Add(done);
            codes.InsertRange(log, new[]
            {
                loadSource,
                CodeInstruction.Call(typeof(RaphaelQuestCheckLog), nameof(MessageForCheck)),
                new CodeInstruction(OpCodes.Dup),
                new CodeInstruction(OpCodes.Brtrue, write),
                new CodeInstruction(OpCodes.Pop),
                new CodeInstruction(OpCodes.Br, done)
            });
            return codes;
        }
    }
}
