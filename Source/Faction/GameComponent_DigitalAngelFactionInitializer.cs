using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    /// <summary>为缺少电子天使的世界补建派系，只续办该次创建留下的关系。</summary>
    public class GameComponent_DigitalAngelFactionInitializer : GameComponent
    {
        private const string DigitalAngelFactionDefName = "DMSL_Faction_DigitalAngel";

        // 沿用旧档标志。只有保存了待办的存档才会在派系已存在时继续处理关系。
        private bool digitalAngelFactionProcessed;
        private int pendingFactionId = -1;
        private List<PendingRelation>? pendingRelations;

        public GameComponent_DigitalAngelFactionInitializer(Game game)
        {
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            TryEnsureDigitalAngelFaction();
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            TryEnsureDigitalAngelFaction();
        }

        private void TryEnsureDigitalAngelFaction()
        {
            if (DMSL_ModSettings.settings?.autoAddDigitalAngelFaction != true)
                return;

            if (pendingRelations != null && pendingRelations.Count > 0)
            {
                // 待办绑定到原实例。派系已移除时，不把它的外交关系交给同 Def 的新派系。
                Faction? owner = Find.FactionManager.AllFactionsListForReading.Find(f => f.loadID == pendingFactionId);
                if (owner?.def?.defName == DigitalAngelFactionDefName)
                    ApplyPendingRelations(owner);
                else
                    ClearPendingRelations();
                return;
            }

            if (digitalAngelFactionProcessed)
                return;

            List<Faction> factions = Find.FactionManager.AllFactionsListForReading;
            if (factions.Exists(f => f.def?.defName == DigitalAngelFactionDefName))
            {
                digitalAngelFactionProcessed = true;
                return;
            }

            FactionDef? def = DefDatabase<FactionDef>.GetNamedSilentFail(DigitalAngelFactionDefName);
            if (def == null)
            {
                Log.Warning($"[DMS_Legion] Failed to auto-add Digital Angel faction: cannot find FactionDef '{DigitalAngelFactionDefName}'.");
                return;
            }

            Faction player = Faction.OfPlayer;
            if (player == null)
                return;

            var parms = new FactionGeneratorParms(def, default(IdeoGenerationParms), hidden: true);
            Faction faction = FactionGenerator.NewGeneratedFaction(parms);
            faction.hidden = true;

            // 生成器已建立双向关系。在加入世界和发出外交通知之前，固定本次对象、原值及目标值。
            pendingFactionId = faction.loadID;
            pendingRelations = new List<PendingRelation>();
            RememberRelation(faction, player, player);
            foreach (Faction other in factions)
            {
                if (other != player)
                    RememberRelation(faction, other, player);
            }

            Find.FactionManager.Add(faction);
            digitalAngelFactionProcessed = true;
            ApplyPendingRelations(faction);
            RefreshAttackTargets();
        }

        private static void RefreshAttackTargets()
        {
            // 原版新增派系时只创建空的攻击目标集合。外交初始化后，刷新各地图已登记的目标。
            foreach (Map map in Find.Maps)
            {
                foreach (Thing thing in map.spawnedThings)
                {
                    if (thing is IAttackTarget target)
                        map.attackTargetsCache.UpdateTarget(target);
                }
            }
        }

        private void RememberRelation(Faction owner, Faction other, Faction player)
        {
            try
            {
                FactionRelation? forward = owner.RelationWith(other, allowNull: true);
                FactionRelation? reverse = other.RelationWith(owner, allowNull: true);
                if (forward == null || reverse == null)
                    throw new InvalidOperationException("生成派系后缺少原始双向关系。");

                var entry = new PendingRelation(other.loadID, forward.kind, reverse.kind);
                pendingRelations!.Add(entry);
                entry.SetTarget(other, player);
            }
            catch (Exception ex)
            {
                Log.Warning($"[DMS_Legion] 读取电子天使初始外交关系时发生异常。派系 {owner.loadID}/{other.loadID}\n{ex}");
            }
        }

        private void ApplyPendingRelations(Faction owner)
        {
            List<Faction> factions = Find.FactionManager.AllFactionsListForReading;
            pendingRelations!.RemoveAll(entry =>
            {
                Faction? other = factions.Find(f => f.loadID == entry.OtherId);
                if (other == null)
                    return true;

                try
                {
                    return entry.Apply(owner, other);
                }
                catch (Exception ex)
                {
                    Log.Warning($"[DMS_Legion] 电子天使补建关系时发生异常。派系 {owner.loadID}/{other.loadID}\n{ex}");
                    return entry.BothApplied;
                }
            });

            if (pendingRelations.Count == 0)
                ClearPendingRelations();
        }

        private void ClearPendingRelations()
        {
            pendingRelations = null;
            pendingFactionId = -1;
            digitalAngelFactionProcessed = true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref digitalAngelFactionProcessed, "digitalAngelFactionProcessed", false);
            if (Scribe.mode != LoadSaveMode.Saving || pendingRelations?.Count > 0)
            {
                Scribe_Values.Look(ref pendingFactionId, "pendingDigitalAngelFactionId", -1);
                Scribe_Collections.Look(ref pendingRelations, "pendingDigitalAngelRelations", LookMode.Deep);
            }
        }

        private sealed class PendingRelation : IExposable
        {
            private int otherId;
            // 每一侧起初记录生成时的原值，成功写入后推进到目标值，供恢复时识别后来的外交变化。
            private FactionRelationKind expectedForward;
            private FactionRelationKind expectedReverse;
            private FactionRelationKind target;
            private bool targetKnown;

            public int OtherId => otherId;
            public bool BothApplied => targetKnown && expectedForward == target && expectedReverse == target;

            public PendingRelation()
            {
            }

            public PendingRelation(int otherId, FactionRelationKind forward, FactionRelationKind reverse)
            {
                this.otherId = otherId;
                expectedForward = forward;
                expectedReverse = reverse;
            }

            public void SetTarget(Faction other, Faction player)
            {
                target = DigitalAngelRelationAligner.TargetRelationKind(other, player);
                targetKnown = true;
            }

            public bool Apply(Faction owner, Faction other)
            {
                FactionRelation forward = owner.RelationWith(other, allowNull: true);
                FactionRelation reverse = other.RelationWith(owner, allowNull: true);
                if (forward == null || reverse == null)
                    throw new InvalidOperationException("待办中的双向派系关系缺失。");

                if (owner.HasGoodwill && other.HasGoodwill)
                    return true;

                // 首次查询目标时若失败，只有双方仍为当时的原值才继续。
                if (!targetKnown)
                {
                    if (forward.kind != expectedForward || reverse.kind != expectedReverse)
                        return true;
                    SetTarget(other, Faction.OfPlayer);
                }

                // 现值既非待办预期值也非目标，说明期间发生过外交变化，整对保留。
                if ((forward.kind != expectedForward && forward.kind != target)
                    || (reverse.kind != expectedReverse && reverse.kind != target))
                    return true;

                try
                {
                    if (forward.kind != target && reverse.kind != target)
                        owner.SetRelationDirect(other, target, canSendHostilityLetter: false);
                    else if (forward.kind != target)
                        ApplyOneSide(owner, other, forward);
                    else if (reverse.kind != target)
                        ApplyOneSide(other, owner, reverse);
                }
                finally
                {
                    // 原版先写 kind 再通知；即使通知中途抛错，已写的一侧也不再通知。
                    if (forward.kind == target)
                        expectedForward = target;
                    if (reverse.kind == target)
                        expectedReverse = target;
                }

                return BothApplied;
            }

            private void ApplyOneSide(Faction from, Faction to, FactionRelation relation)
            {
                FactionRelationKind previous = relation.kind;
                relation.kind = target;
                from.Notify_RelationKindChanged(to, previous, false, null, GlobalTargetInfo.Invalid, out _);
            }

            public void ExposeData()
            {
                Scribe_Values.Look(ref otherId, "otherFactionId", -1);
                Scribe_Values.Look(ref expectedForward, "expectedForward");
                Scribe_Values.Look(ref expectedReverse, "expectedReverse");
                Scribe_Values.Look(ref target, "target");
                Scribe_Values.Look(ref targetKnown, "targetKnown", true);
            }
        }
    }
}

