// ============================================================================
// 文件：JobGiver_DigitalAngelFightManhunterAnimals.cs
// 说明：电子天使/未知机兵援军专用；在无普通活跃敌人时攻击非玩家猎杀人类动物。
//       远程单位使用 AttackStatic / Goto，避免 Wait_Combat 的原版自动选敌逻辑。
// ============================================================================

using System.Collections.Generic;
using RimWorld;
using UnityEngine.Pool;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS_Legion.Incidents.DigitalAngelSupport
{
    public class JobGiver_DigitalAngelFightManhunterAnimals : JobGiver_AIFightEnemies
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            if (pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed || pawn.Map == null)
                return null!;

            Lord? lord = pawn.GetLord();
            if (lord?.LordJob is not LordJob_DigitalAngelAssistColony)
                return null!;

            Map map = pawn.Map;
            if (LordJob_DigitalAngelAssistColony.HasNormalActiveThreat(map))
                return null!;

            Thing? target = FindNearestManhunterAnimal(pawn, map, out Verb? verb, out IntVec3 shootingPosition);
            if (target == null)
                return null!;

            if (verb == null || verb.verbProps == null)
                return null!;

            Job? job = null;

            if (verb.verbProps.IsMeleeAttack)
            {
                job = MeleeAttackJob(pawn, target);
            }
            else if (verb.CanHitTarget(target))
            {
                job = MakeRangedAttackStaticJob(target);
            }
            else
            {
                if (shootingPosition == pawn.Position)
                {
                    if (!verb.CanHitTarget(target))
                        return null!;

                    job = MakeRangedAttackStaticJob(target);
                }
                else
                {
                    job = JobMaker.MakeJob(JobDefOf.Goto, shootingPosition);
                    job.expiryInterval = ExpiryInterval_ShooterSucceeded.RandomInRange;
                    job.checkOverrideOnExpire = true;
                }
            }

            if (job == null)
                return null!;

            pawn.mindState.enemyTarget = target;
            pawn.mindState.lastEngageTargetTick = Find.TickManager.TicksGame;
            lord.Notify_PawnAcquiredTarget(pawn, target);

            return job;
        }

        protected override Thing FindAttackTarget(Pawn pawn)
        {
            if (pawn == null || !pawn.Spawned || pawn.Dead || pawn.Downed || pawn.Map == null)
                return null!;

            Lord? lord = pawn.GetLord();
            if (lord?.LordJob is not LordJob_DigitalAngelAssistColony)
                return null!;

            Map map = pawn.Map;
            if (LordJob_DigitalAngelAssistColony.HasNormalActiveThreat(map))
                return null!;

            return FindNearestManhunterAnimal(pawn, map, out _, out _)!;
        }

        private readonly struct Candidate
        {
            public readonly Pawn Pawn;
            public readonly int DistanceSquared;
            public readonly int Order;

            public Candidate(Pawn pawn, int distanceSquared, int order)
            {
                Pawn = pawn;
                DistanceSquared = distanceSquared;
                Order = order;
            }
        }

        private Thing? FindNearestManhunterAnimal(Pawn pawn, Map map, out Verb? selectedVerb, out IntVec3 shootingPosition)
        {
            selectedVerb = null;
            shootingPosition = IntVec3.Invalid;
            IReadOnlyList<Pawn> animals = LordJob_DigitalAngelAssistColony.GetSpawnedAnimalCandidates(map);
            if (animals.Count == 0)
                return null;

            List<Candidate> candidates = ListPool<Candidate>.Get();
            try
            {
                IntVec3 pos = pawn.Position;
                for (int i = 0; i < animals.Count; i++)
                {
                    Pawn candidate = animals[i];
                    if (candidate.Map != map || !LordJob_DigitalAngelAssistColony.IsValidManhunterAnimal(candidate) ||
                        !candidate.Position.IsValid || !candidate.Position.InBounds(map))
                        continue;

                    candidates.Add(new Candidate(candidate, (candidate.Position - pos).LengthHorizontalSquared, i));
                }

                // 每名援军按自身位置排序；同距离时保留原地图列表顺序。
                candidates.Sort((a, b) =>
                {
                    int distanceComparison = a.DistanceSquared.CompareTo(b.DistanceSquared);
                    return distanceComparison != 0 ? distanceComparison : a.Order.CompareTo(b.Order);
                });

                foreach (Candidate candidate in candidates)
                {
                    if (IsUsableManhunterTargetFor(pawn, candidate.Pawn, map, out selectedVerb, out shootingPosition))
                        return candidate.Pawn;
                }

                selectedVerb = null;
                shootingPosition = IntVec3.Invalid;
                return null;
            }
            finally
            {
                // 清空 Pawn 引用后回收；嵌套求职各自借用列表，不共享排序中的可变状态。
                ListPool<Candidate>.Release(candidates);
            }
        }

        private bool IsUsableManhunterTargetFor(Pawn pawn, Pawn candidate, Map map, out Verb? verb, out IntVec3 shootingPosition)
        {
            verb = null;
            shootingPosition = IntVec3.Invalid;
            if (pawn == null || candidate == null || map == null || pawn.Map != map || candidate.Map != map)
                return false;

            if (!LordJob_DigitalAngelAssistColony.IsValidManhunterAnimal(candidate))
                return false;

            if (!candidate.Position.IsValid || !candidate.Position.InBounds(map))
                return false;

            bool allowManualCastWeapons = !pawn.IsColonist && !pawn.IsColonySubhuman;
            verb = pawn.TryGetAttackVerb(candidate, allowManualCastWeapons, allowTurrets);
            if (verb == null || verb.verbProps == null)
                return false;

            if (verb.verbProps.IsMeleeAttack)
                return pawn.CanReach(candidate, PathEndMode.Touch, Danger.Deadly);

            if (verb.CanHitTarget(candidate))
                return true;

            Thing? previousTarget = pawn.mindState.enemyTarget;
            pawn.mindState.enemyTarget = candidate;
            try
            {
                return TryFindShootingPosition(pawn, out shootingPosition, verb);
            }
            finally
            {
                pawn.mindState.enemyTarget = previousTarget;
            }
        }

        private static Job MakeRangedAttackStaticJob(Thing target)
        {
            Job job = JobMaker.MakeJob(JobDefOf.AttackStatic, target);
            job.expiryInterval = Rand.RangeInclusive(450, 550);
            job.checkOverrideOnExpire = true;
            job.endIfCantShootTargetFromCurPos = true;
            return job;
        }
    }
}
