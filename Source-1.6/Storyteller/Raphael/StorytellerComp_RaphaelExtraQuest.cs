// ============================================================================
// 拉斐尔叙事者组件：独立计时，按原版袭击点数直接生成白名单任务（不走事件校验）
// ============================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 按固定 tick 间隔，用原版 StorytellerUtility.DefaultThreatPointsNow 计算点数，
    /// 选中合格任务后用同一地图和点数生成，加入任务列表后才记账。
    /// </summary>
    public class StorytellerComp_RaphaelExtraQuest : RimWorld.StorytellerComp
    {
        private StorytellerCompProperties_RaphaelExtraQuest Props =>
            (StorytellerCompProperties_RaphaelExtraQuest)props;

        public override IEnumerable<RimWorld.FiringIncident> MakeIntervalIncidents(IIncidentTarget target)
        {
            if (DMSL_ModSettings.settings == null || !DMSL_ModSettings.settings.enableRaphaelExtraQuest)
            {
                yield break;
            }

            Map? map = target as Map;
            if (map == null || !map.IsPlayerHome)
            {
                yield break;
            }

            if (Props.intervalTicks <= 0)
            {
                yield break;
            }

            if (GenDate.DaysPassedSinceSettleFloat < Props.minDaysPassed)
            {
                yield break;
            }

            var comp = DMSL_GameComponent_RaphaelExtraQuest.GetOrCreate();
            if (comp == null)
            {
                yield break;
            }

            if (!comp.ShouldFireNow(Props.intervalTicks))
            {
                yield break;
            }

            // 原版逻辑：任务/袭击点数由 DefaultThreatPointsNow 计算（财富、殖民者等）
            float points = StorytellerUtility.DefaultThreatPointsNow(target);

            if (Props.questDefs.NullOrEmpty())
            {
                yield break;
            }

            var shuffled = Props.questDefs
                .Where(s => !string.IsNullOrEmpty(s))
                .OrderBy(_ => Rand.Value)
                .ToList();

            foreach (string defName in shuffled)
            {
                QuestScriptDef? def = DefDatabase<QuestScriptDef>.GetNamedSilentFail(defName);
                if (def == null || def.rootIncreasesPopulation)
                    continue;

                Quest? quest = TryGenerateOnMap(def, points, map);
                if (quest == null)
                    continue;

                QuestManager questManager = Find.QuestManager;
                questManager.Add(quest);
                if (!questManager.Contains(quest))
                    continue;

                comp.MarkFired();

                // 只有已登记的任务才计入该地图的叙事状态。
                IncidentParms parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.GiveQuest, map);
                parms.questScriptDef = def;
                var fi = new FiringIncident(IncidentDefOf.GiveQuest_Random, this, parms);
                map.StoryState.Notify_IncidentFired(fi);

                if (!quest.hidden && def.sendAvailableLetter)
                    QuestUtility.SendLetterQuestAvailable(quest);
                yield break;
            }
        }

        private static Quest? TryGenerateOnMap(QuestScriptDef def, float points, Map map)
        {
            var attempt = new RaphaelQuestMapAttempt(map);
            var slate = new Slate();
            slate.Set("points", points);
            slate.Set(RaphaelQuestMapAttempt.SlateKey, attempt, isAbsoluteName: true);

            try
            {
                if (!RaphaelQuestCheckLog.CanRun(def, slate, map))
                    return null;
            }
            catch (Exception)
            {
                // 原版检查已记下异常；继续筛选其他任务。
                return null;
            }

            return attempt.Generate(def, slate);
        }
    }

    [HarmonyPatch(typeof(QuestNode_GetMap), "TryFindMap")]
    internal sealed class RaphaelQuestMapAttempt
    {
        internal const string SlateKey = "dmslRaphaelQuestMapAttempt";

        private static readonly Func<QuestNode_GetMap, Map, Slate, bool> IsAcceptableMap =
            AccessTools.MethodDelegate<Func<QuestNode_GetMap, Map, Slate, bool>>(
                AccessTools.Method(typeof(QuestNode_GetMap), "IsAcceptableMap"));

        // 世界选址接口不接收 Slate。资格检查和生成分别限定这次选址的作用域。
        [ThreadStatic] internal static RaphaelQuestMapAttempt? SiteSelection;

        private readonly Map map;
        private bool requiredLocationRejected;
        private int requiredSiteNodeDepth;
        private bool triedWorldSiteOnGeneration;
        private bool foundWorldSiteOnGeneration;

        internal RaphaelQuestMapAttempt(Map map)
        {
            this.map = map;
        }

        internal Quest? Generate(QuestScriptDef def, Slate slate)
        {
            var previous = SiteSelection;
            SiteSelection = this;
            try
            {
                Quest? quest = QuestGen.Generate(def, slate);
                return requiredLocationRejected || (triedWorldSiteOnGeneration && !foundWorldSiteOnGeneration)
                    ? null : quest;
            }
            finally
            {
                SiteSelection = previous;
            }
        }

        private static bool Prefix(QuestNode_GetMap __instance, Slate slate, ref Map? map, ref bool __result)
        {
            // 仅限制本轮原版为根 map 变量寻找新地图的调用。
            if (!slate.TryGet<RaphaelQuestMapAttempt>(SlateKey, out var attempt, isAbsoluteName: true)
                || !string.IsNullOrEmpty(slate.CurrentPrefix)
                || __instance.storeAs.GetValue(slate) != "map")
            {
                return true;
            }

            __result = attempt.CanSelectOrigin(__instance, slate);
            map = __result ? attempt.map : null;
            if (!__result && ReferenceEquals(slate, QuestGen.slate))
                attempt.requiredLocationRejected = true;

            return false;
        }

        private bool CanSelectOrigin(QuestNode_GetMap node, Slate slate)
        {
            int colonists = map.mapPawns.FreeColonists.Count;
            if (colonists == 0 || !map.IsPlayerHome || !IsAcceptableMap(node, map, slate))
                return false;

            if (!node.preferMapWithMinFreeColonists.TryGetValue(slate, out int preferred) || colonists >= preferred)
                return true;

            // 只有满足原版人数偏好的合格家园都不存在时，才允许回退到人数较少的家园。
            foreach (Map other in Find.Maps)
            {
                if (other.IsPlayerHome && other.mapPawns.FreeColonists.Count >= preferred
                    && IsAcceptableMap(node, other, slate))
                {
                    return false;
                }
            }

            return true;
        }

        private bool CanUseSiteOrigin(bool allowCaravans)
        {
            if (!map.IsPlayerHome || !map.Tile.Valid)
                return false;

            if (map.mapPawns.FreeColonistsSpawnedCount != 0)
                return true;

            // 原版只有找不到有常住殖民者的家园或可用商队时，才回退到空家园。
            return !Find.Maps.Any(other => other.IsPlayerHome && other.mapPawns.FreeColonistsSpawnedCount != 0)
                && (!allowCaravans || !Find.WorldObjects.Caravans.Any(caravan => caravan.IsPlayerControlled));
        }

        private static RaphaelQuestMapAttempt? ActiveGeneration()
        {
            var attempt = SiteSelection;
            return attempt != null && QuestGen.Working
                && ReferenceEquals(QuestGen.slate.Get<RaphaelQuestMapAttempt>(SlateKey, isAbsoluteName: true), attempt)
                ? attempt : null;
        }

        [HarmonyPatch(typeof(QuestNode_GetSiteTile), "RunInt")]
        private static class RequiredSiteSelection
        {
            private static void Prefix(QuestNode_GetSiteTile __instance,
                out (RaphaelQuestMapAttempt? Attempt, string? StoreAs) __state)
            {
                var attempt = ActiveGeneration();
                __state = (attempt, null);
                if (attempt == null)
                    return;

                attempt.requiredSiteNodeDepth++;
                __state.StoreAs = __instance.storeAs.GetValue(QuestGen.slate);
            }

            private static void Finalizer((RaphaelQuestMapAttempt? Attempt, string? StoreAs) __state, Exception? __exception)
            {
                var attempt = __state.Attempt;
                if (attempt == null)
                    return;

                attempt.requiredSiteNodeDepth--;
                // 在子脚本退出前检查原版实际留在当前 Slate 里的地点。
                if (__exception != null || !HasSiteTile(QuestGen.slate.Get<object>(__state.StoreAs)))
                    attempt.requiredLocationRejected = true;
            }

            private static bool HasSiteTile(object? value)
            {
                return value switch
                {
                    PlanetTile tile => tile.Valid,
                    int tileId => tileId >= 0,
                    string text => PlanetTile.TryParse(text, out _),
                    _ => false
                };
            }
        }

        [HarmonyPatch]
        private static class WorldSiteSelection
        {
            private static MethodBase TargetMethod() =>
                AccessTools.Method(typeof(TileFinder), nameof(TileFinder.TryFindNewSiteTile), new[]
                {
                    typeof(PlanetTile).MakeByRefType(), typeof(PlanetTile), typeof(int), typeof(int), typeof(bool),
                    typeof(List<LandmarkDef>), typeof(float), typeof(bool), typeof(TileFinderMode), typeof(bool),
                    typeof(bool), typeof(PlanetLayer), typeof(Predicate<PlanetTile>)
                });

            private static bool Prefix(ref PlanetTile tile, ref PlanetTile nearTile, bool allowCaravans,
                ref bool __result, out RaphaelQuestMapAttempt? __state)
            {
                __state = SiteSelection;
                if (__state == null || nearTile.Valid)
                {
                    __state = null;
                    return true;
                }

                // 无指定锚点时用本轮家园。原版继续负责距离、图层、限制条件和选址。
                if (__state.CanUseSiteOrigin(allowCaravans))
                {
                    nearTile = __state.map.Tile;
                    return true;
                }

                tile = PlanetTile.Invalid;
                __result = false;
                return false;
            }

            private static void Postfix(bool __result, RaphaelQuestMapAttempt? __state)
            {
                if (__state == null || __state.requiredSiteNodeDepth != 0
                    || !ReferenceEquals(__state, ActiveGeneration()))
                {
                    return;
                }

                // 直接选址的任务可能在地标选址失败后重试。只有这些尝试都失败，才放弃生成结果。
                __state.triedWorldSiteOnGeneration = true;
                __state.foundWorldSiteOnGeneration |= __result;
            }
        }
    }
}
