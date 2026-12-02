// ============================================================================
// 文件：LordJob_DigitalAngelAssistColony.cs
// 说明：继承原版 LordJob_AssistColony；存在普通活跃敌人时完全交给原版援军 AI。
//       猎杀人类动物由 JobGiver_DigitalAngelFightManhunterAnimals（挂于 HuntEnemiesIndividual）处理。
// ============================================================================

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS_Legion.Incidents.DigitalAngelSupport
{
    public class LordJob_DigitalAngelAssistColony : LordJob_AssistColony
    {
        private sealed class AnimalCandidateSnapshot
        {
            public IReadOnlyList<Pawn> animals = System.Array.Empty<Pawn>();
            public bool dirty = true;
        }

        private static readonly ConditionalWeakTable<MapPawns, AnimalCandidateSnapshot> animalCandidates =
            new ConditionalWeakTable<MapPawns, AnimalCandidateSnapshot>();

        public LordJob_DigitalAngelAssistColony()
        {
        }

        public LordJob_DigitalAngelAssistColony(Faction faction, IntVec3 exitSpot)
            : base(faction, exitSpot)
        {
        }

        internal static bool HasNormalActiveThreat(Map map)
        {
            HashSet<IAttackTarget>? hostileTargets = map.attackTargetsCache?.TargetsHostileToColony;
            if (hostileTargets == null)
                return false;

            foreach (IAttackTarget t in hostileTargets)
            {
                if (t?.Thing == null)
                    continue;

                Thing thing = t.Thing;
                if (!thing.Spawned || thing.Destroyed)
                    continue;

                if (!GenHostility.IsActiveThreatToPlayer(t))
                    continue;

                if (thing is Pawn pawn)
                {
                    if (pawn.Dead || pawn.Downed)
                        continue;

                    if (IsValidManhunterAnimal(pawn))
                        continue;
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// 共享地图中动物的有序快照；精神状态、阵营、倒地等可变条件仍由每次查询即时检查。
        /// </summary>
        internal static IReadOnlyList<Pawn> GetSpawnedAnimalCandidates(Map map)
        {
            MapPawns? mapPawns = map.mapPawns;
            if (mapPawns == null)
                return System.Array.Empty<Pawn>();

            AnimalCandidateSnapshot snapshot = animalCandidates.GetValue(mapPawns, _ => new AnimalCandidateSnapshot());
            if (!snapshot.dirty)
                return snapshot.animals;

            var animals = new List<Pawn>();
            IReadOnlyList<Pawn> spawned = mapPawns.AllPawnsSpawned;
            for (int i = 0; i < spawned.Count; i++)
                if (spawned[i].RaceProps?.Animal == true)
                    animals.Add(spawned[i]);

            // 替换快照而非修改旧列表；嵌套查询或注册通知不会破坏正在遍历的候选。
            snapshot.animals = animals;
            snapshot.dirty = false;
            return animals;
        }

        internal static void InvalidateAnimalCandidates(MapPawns mapPawns)
        {
            if (animalCandidates.TryGetValue(mapPawns, out AnimalCandidateSnapshot? snapshot))
            {
                snapshot.dirty = true;
                snapshot.animals = System.Array.Empty<Pawn>();
            }
        }

        internal static void ForEachValidManhunterAnimal(Map map, System.Action<Pawn> action)
        {
            IReadOnlyList<Pawn> animals = GetSpawnedAnimalCandidates(map);
            for (int i = 0; i < animals.Count; i++)
            {
                Pawn pawn = animals[i];
                if (pawn.Map == map && IsValidManhunterAnimal(pawn))
                    action(pawn);
            }
        }

        internal static bool IsValidManhunterAnimal(Pawn pawn)
        {
            if (pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed)
                return false;

            if (pawn.RaceProps == null || !pawn.RaceProps.Animal)
                return false;

            if (!pawn.InMentalState || pawn.MentalStateDef == null)
                return false;

            if (pawn.Faction == Faction.OfPlayer)
                return false;

            string defName = pawn.MentalStateDef.defName;
            if (string.IsNullOrEmpty(defName))
                return false;

            return defName == "Manhunter" ||
                   defName == "ManhunterPermanent" ||
                   defName.Contains("Manhunter");
        }
    }

    // 原版在已生成 Pawn 列表增删后、通知 UI 前调用此方法；同 tick 出生、销毁和换图立即失效。
    [HarmonyPatch(typeof(MapPawns), "DoListChangedNotifications")]
    internal static class DigitalAngelAnimalCandidatesChangedPatch
    {
        [HarmonyPrefix]
        private static void Prefix(MapPawns __instance)
        {
            LordJob_DigitalAngelAssistColony.InvalidateAnimalCandidates(__instance);
        }
    }
}
