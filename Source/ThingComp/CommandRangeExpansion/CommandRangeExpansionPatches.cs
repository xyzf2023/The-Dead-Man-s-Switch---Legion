using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 指挥范围扩展补丁：当机械体处于任意挂载了 CompCommandRangeExpansion 的友方机械体范围内时，
    /// 视为处于监管者控制范围内；同时，目标点若处于任意扩展范围内，也视为合法指挥目标
    /// （与原版 CanCommandTo(target) 的检查方式一致，使玩家可直接指挥机械体前往扩展范围）。
    /// </summary>
    [HarmonyPatch(typeof(MechanitorUtility), nameof(MechanitorUtility.InMechanitorCommandRange))]
    public static class Patch_MechanitorUtility_InMechanitorCommandRange_CommandRangeExpansion
    {
        private static List<ThingDef>? expansionDefs;

        private static List<ThingDef> ExpansionDefs
        {
            get
            {
                if (expansionDefs != null)
                    return expansionDefs;

                // 首次实际查询时所有 XML 和启动注入均已完成；只缓存 Def，不持有地图或 Pawn。
                expansionDefs = new List<ThingDef>();
                foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
                {
                    if (def.race == null || def.comps == null)
                        continue;
                    for (int i = 0; i < def.comps.Count; i++)
                    {
                        System.Type compClass = def.comps[i].compClass;
                        if (compClass != null && typeof(CompCommandRangeExpansion).IsAssignableFrom(compClass))
                        {
                            expansionDefs.Add(def);
                            break;
                        }
                    }
                }
                return expansionDefs;
            }
        }

        [HarmonyPostfix]
        public static void Postfix(Pawn mech, LocalTargetInfo target, ref bool __result)
        {
            if (__result || mech == null || mech.Map == null)
                return;
            if (!mech.RaceProps.IsMechanoid || mech.Faction == null || !mech.Faction.IsPlayer)
                return;

            Map map = mech.Map;
            IntVec3 mechPos = mech.Position;
            bool targetInBounds = target.IsValid && target.Cell.InBounds(map);

            foreach (ThingDef def in ExpansionDefs)
            {
                // 原版列表即时维护生成、销毁和换图；派系、位置及组件半径每次读取。
                List<Thing> candidates = map.listerThings.ThingsOfDef(def);
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i] is not Pawn p || p == mech || !p.Spawned || p.Map != map
                        || p.mindState?.Active != true || p.Faction != mech.Faction || !p.RaceProps.IsMechanoid)
                        continue;
                    var comp = p.TryGetComp<CompCommandRangeExpansion>();
                    if (comp == null || comp.Radius <= 0f)
                        continue;
                    float r = comp.Radius;
                    float rSq = r * r;

                    // 机械体当前在扩展范围内 → 视为在指挥范围内
                    if ((p.Position - mechPos).LengthHorizontalSquared <= rSq)
                    {
                        __result = true;
                        return;
                    }

                    // 目标点在扩展范围内 → 视为合法指挥目标（与原版按 target 判断的方式一致）
                    if (targetInBounds && (p.Position - target.Cell).LengthHorizontalSquared <= rSq)
                    {
                        __result = true;
                        return;
                    }
                }
            }
        }
    }
}
