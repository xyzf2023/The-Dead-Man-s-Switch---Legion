using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Verse;

namespace DMS_Legion.GroundSupport
{
    internal static class AerialSupportWaveErrorLog
    {
        // 每局单独去重。波、格和实体的实例信息只用于定位首次异常。
        private static readonly ConditionalWeakTable<Game, HashSet<(string effect, string stage, string targetDef, Type error)>> reports =
            new ConditionalWeakTable<Game, HashSet<(string effect, string stage, string targetDef, Type error)>>();

        internal static void Report(string effect, string stage, Thing target, Map map, IntVec3 cell, Exception exception)
        {
            Report(effect, stage, target.def?.defName ?? target.GetType().Name, target.thingIDNumber, map, cell, exception);
        }

        internal static void Report(string effect, string stage, string targetDef, int? targetId, Map map, IntVec3 cell, Exception exception)
        {
            var seen = reports.GetOrCreateValue(Current.Game);
            lock (seen)
            {
                if (!seen.Add((effect, stage, targetDef, exception.GetType())))
                    return;
            }

            string targetInfo = targetId.HasValue ? $"{targetDef} ID={targetId.Value}" : targetDef;
            Log.Error($"[DMS_Legion] 波纹效果={effect} 阶段={stage} 目标={targetInfo} 地图={map.uniqueID} 格={cell} tick={Find.TickManager.TicksGame}\n{exception}");
        }
    }
}
