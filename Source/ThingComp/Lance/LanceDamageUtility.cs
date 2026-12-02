using RimWorld;
using UnityEngine;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 长枪的移速增伤与意识部位直伤。只替换命中后的生命结算，不参与命中、闪避和招架判定。
    /// </summary>
    public static class LanceDamageUtility
    {
        public const string LanceDefName = "DMSL_Weapon_Lance";
        public const float DamageBonusStartSpeed = 10f;
        public const float DirectDamageSpeed = 40f;
        private const float DamageFactorPerSpeed = 0.5f;

        public static bool IsLance(ThingDef? weaponDef)
        {
            return weaponDef?.defName == LanceDefName;
        }

        public static float DamageMultiplier(Pawn? attacker, ThingDef? weaponDef)
        {
            if (attacker == null || !IsLance(weaponDef))
                return 1f;

            return 1f + Mathf.Max(0f, MoveSpeed(attacker) - DamageBonusStartSpeed) * DamageFactorPerSpeed;
        }

        private static float MoveSpeed(Pawn pawn)
        {
            float speed = pawn.GetStatValue(StatDefOf.MoveSpeed);
            return float.IsNaN(speed) || float.IsInfinity(speed) ? 0f : speed;
        }

        /// <summary>
        /// 由原版和 CE 的近战命中方法调用；伤害值已包含长枪增伤及各自的伤害浮动。
        /// 达到阈值时直接添加部位伤势，不进入 TakeDamage、护甲或 DamageWorker 的伤害传播流程。
        /// </summary>
        public static DamageWorker.DamageResult ApplyDamage(Thing target, DamageInfo dinfo)
        {
            if (!IsLance(dinfo.Weapon) || !dinfo.Def.harmsHealth || target is not Pawn victim
                || dinfo.Instigator is not Pawn attacker || attacker.Dead || attacker.Downed
                || !attacker.Spawned || MoveSpeed(attacker) < DirectDamageSpeed)
            {
                return target.TakeDamage(dinfo);
            }

            if (victim.Destroyed || victim.Dead || dinfo.Amount <= 0f
                || float.IsNaN(dinfo.Amount) || float.IsInfinity(dinfo.Amount))
            {
                return new DamageWorker.DamageResult();
            }

            Pawn_HealthTracker? health = victim.health;
            if (health == null)
                return target.TakeDamage(dinfo);

            BodyPartRecord? consciousnessPart = health.hediffSet.GetBrain();
            if (consciousnessPart == null)
                return target.TakeDamage(dinfo);

            HediffDef injuryDef = HealthUtility.GetHediffDefFromDamage(dinfo.Def, victim, consciousnessPart);
            if (injuryDef == null || !typeof(Hediff_Injury).IsAssignableFrom(injuryDef.hediffClass))
                return target.TakeDamage(dinfo);

            float healthBefore = health.hediffSet.GetPartHealth(consciousnessPart);
            float damage = Mathf.Min(dinfo.Amount, healthBefore);
            if (damage <= 0f)
                return new DamageWorker.DamageResult();

            Hediff_Injury injury = (Hediff_Injury)HediffMaker.MakeHediff(injuryDef, victim, consciousnessPart);
            injury.Severity = damage;
            injury.sourceDef = dinfo.Weapon;
            injury.sourceLabel = dinfo.Weapon.label;
            injury.sourceBodyPartGroup = dinfo.WeaponBodyPartGroup;
            injury.sourceHediffDef = dinfo.WeaponLinkedHediff;
            injury.sourceToolLabel = dinfo.Tool?.labelNoLocation ?? dinfo.Tool?.label;

            dinfo.SetHitPart(consciousnessPart);
            dinfo.SetBodyRegion(consciousnessPart.height, consciousnessPart.depth);
            dinfo.SetAmount(damage);
            dinfo.SetIgnoreArmor(true);
            dinfo.SetIgnoreInstantKillProtection(true);
            dinfo.SetAllowDamagePropagation(false);

            Map? map = victim.MapHeld;
            bool wasSpawned = victim.SpawnedOrAnyParentSpawned;
            var result = new DamageWorker.DamageResult();

            // 部位生命由伤势严重度计算。AddHediff 会处理部位缺失、能力刷新及死亡，并能正常存档。
            // 从这里开始不得在异常后补跑普通伤害，否则已添加的伤势会造成重复结算。
            health.AddHediff(injury, consciousnessPart, dinfo, result);
            result.totalDamageDealt = Mathf.Max(0f, healthBefore - health.hediffSet.GetPartHealth(consciousnessPart));
            result.wounded = result.totalDamageDealt > 0f;
            result.AddPart(victim, consciousnessPart);
            result.AddHediff(injury);

            NotifyDirectDamage(victim, attacker, dinfo, result, map, wasSpawned);
            return result;
        }

        private static void NotifyDirectDamage(Pawn victim, Pawn attacker, DamageInfo dinfo,
            DamageWorker.DamageResult result, Map? map, bool wasSpawned)
        {
            // 仅保留受伤后的通知，不调用 PreApplyDamage 或 DamageWorker 再次扣血。
            if (wasSpawned && map != null)
                map.damageWatcher.Notify_DamageTaken(victim, result.totalDamageDealt);

            foreach (Hediff hediff in attacker.health.hediffSet.hediffs)
                hediff.Notify_PawnDamagedThing(victim, dinfo, result);

            if (dinfo.Def.ExternalViolenceFor(victim))
            {
                attacker.records?.AddTo(RecordDefOf.DamageDealt, result.totalDamageDealt);
                if (attacker.Faction == Faction.OfPlayer)
                {
                    QuestUtility.SendQuestTargetSignals(victim.questTags, "TookDamageFromPlayer",
                        victim.Named("SUBJECT"), attacker.Named("INSTIGATOR"));
                }
                QuestUtility.SendQuestTargetSignals(victim.questTags, "TookDamage",
                    victim.Named("SUBJECT"), attacker.Named("INSTIGATOR"), map.Named("MAP"));
            }

            victim.PostApplyDamage(dinfo, result.totalDamageDealt);
        }
    }
}
