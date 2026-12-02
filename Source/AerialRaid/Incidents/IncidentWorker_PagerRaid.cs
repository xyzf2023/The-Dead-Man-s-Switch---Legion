using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using DMS_Legion;
using DMS_Legion.AerialRaid.AerialRaidComponents;

namespace DMS_Legion.AerialRaid
{
    /// <summary>
    /// 空袭支援袭击（携带传呼器，地面等待 -> 呼叫空袭 -> 冲锋）
    /// </summary>
    public class IncidentWorker_PagerRaid : IncidentWorker_Raid
    {
        private const float MinimumColonyWealth = 300000f;

        /// <summary>
        /// 检查事件是否可以在当前条件下触发
        /// </summary>
        protected override bool CanFireNowSub(IncidentParms parms)
        {
            if (!base.CanFireNowSub(parms))
            {
                return false;
            }

            // 检查MOD设置：是否启用海盗空袭先导袭击事件
            if (DMSL_ModSettings.settings == null || !DMSL_ModSettings.settings.enableAerialRaidPager)
            {
                return false;
            }

            // 奥德赛 DLC 启用时，若玩家地图在太空中则不允许触发
            Map? map = parms.target as Map;
            if (map == null || !HasRequiredColonyWealth(map) || AerialRaidOdysseyUtility.IsMapInSpace(map) ||
                AerialRaidCancellationUtility.HasCancelableRaid(map))
            {
                return false;
            }

            return true;
        }

        protected override bool TryExecuteWorker(IncidentParms parms)
        {
            // 执行入口可能绕过 CanFireNow，且原版检查结果按 tick 而非地图缓存。
            if (parms.target is not Map map || !HasRequiredColonyWealth(map))
            {
                return false;
            }

            // 确保设置了到达方式（地图边缘生成）
            if (parms.raidArrivalMode == null)
            {
                parms.raidArrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn;
            }

            // 使用原版的 TryGenerateRaidInfo 方法生成敌人（完全按照原版流程）
            // TryGenerateRaidInfo 会调用 raidArrivalMode.Worker.Arrive，所以敌人已经到达地图
            List<Pawn> pawns;
            if (!TryGenerateRaidInfo(parms, out pawns, false))
            {
                Log.Warning("[DMS_Legion]空袭支援袭击：TryGenerateRaidInfo 失败");
                return false;
            }

            if (pawns.Count == 0)
            {
                Log.Warning("[DMS_Legion]空袭支援袭击：未生成任何敌人");
                return false;
            }

            // TryGenerateRaidInfo 已经调用了 Arrive，所以敌人应该已经在地图上
            // 使用 spawnCenter 作为集合点，如果无效则使用第一个敌人的位置
            IntVec3 rallyPoint = parms.spawnCenter.IsValid ? parms.spawnCenter : pawns[0].Position;

            // 确保所有 pawns 都没有加入其他 Lord（策略的 SpawnThreats 可能已经创建了 Lord）
            int removedFromLordCount = 0;
            foreach (var pawn in pawns)
            {
                Lord? existingLord = pawn.GetLord();
                if (existingLord != null)
                {
                    existingLord.RemovePawn(pawn);
                    removedFromLordCount++;
                }
            }
            // 创建自定义 Lord（替换原版策略创建的 Lord）
            LordJob_PagerRaid lordJob = new LordJob_PagerRaid(rallyPoint);
            Lord lord = LordMaker.MakeNewLord(parms.faction, lordJob, map, pawns);
            
            // 验证所有 pawns 都已加入 Lord
            foreach (var pawn in pawns)
            {
                if (pawn.GetLord() != lord)
                {
                    Log.Warning($"[DMS_Legion]空袭支援袭击：警告：{pawn.Name} 未正确加入 Lord");
                }
            }

            // 分配传呼器并立即下达 Job
            Pawn? caller = TryAssignPagerToPawn(pawns, map);
            if (caller != null)
            {
                // 创建 Job，设置 targetA 为 pawn 自身（用于进度条），targetB 为集合点（用于移动）
                Job callJob = JobMaker.MakeJob(DMSL_JobDefOf.DMSL_RaidCallAirSupport);
                callJob.targetA = caller;
                callJob.targetB = rallyPoint;
                Job? existingJob = caller.jobs.curJob;
                if (existingJob != null && existingJob.JobIsSameAs(caller, callJob))
                {
                    // 原版对此情况直接返回成功，实际执行的仍是现有任务。
                    lordJob.BindCallJob(caller, existingJob);
                    JobMaker.ReturnToPool(callJob);
                }
                else
                {
                    // 下达任务可能同步启动；先绑定以供 JobDriver 的检查使用。
                    lordJob.BindCallJob(caller, callJob);
                    if (!caller.jobs.TryTakeOrderedJob(callJob, JobTag.Misc))
                    {
                        JobMaker.ReturnToPool(callJob);
                        lord.ReceiveMemo(LordJob_PagerRaid.MemoCallFailed);
                    }
                }
            }
            else
            {
                Log.Warning("[DMS_Legion]空袭支援袭击：无法分配传呼器，直接进入冲锋");
                // 无携带者时直接冲锋
                lord.ReceiveMemo(LordJob_PagerRaid.MemoCallFailed);
            }

            // 发送信件（仅一次）
            SendStandardLetter(parms, new LookTargets(pawns));
            return true;
        }

        private static bool HasRequiredColonyWealth(Map map)
        {
            return map.wealthWatcher != null && map.wealthWatcher.WealthTotal >= MinimumColonyWealth;
        }

        /// <summary>
        /// 随机选一个 pawn，给予传呼器（若没有）并返回该 pawn
        /// </summary>
        private Pawn? TryAssignPagerToPawn(List<Pawn> pawns, Map map)
        {
            if (pawns.Count == 0)
            {
                Log.Warning("[DMS_Legion]空袭支援袭击：TryAssignPagerToPawn - pawns 列表为空");
                return null;
            }

            Pawn pawn = pawns.RandomElement();
            ThingDef? pagerDef = DefDatabase<ThingDef>.GetNamed("DMSL_AirSupportPager", false);
            if (pagerDef == null)
            {
                Log.Error("[DMS_Legion]空袭支援袭击：未找到 DMSL_AirSupportPager 定义");
                return null;
            }
            Thing pager = ThingMaker.MakeThing(pagerDef);

            // 呼叫任务也支持物品栏持有；避免强制穿戴替换袭击者原有装备。
            if (pager.stackCount > 1) pager.stackCount = 1;
            if (pawn.inventory?.innerContainer.TryAdd(pager) != true)
            {
                pager.Destroy(DestroyMode.Vanish);
                return null;
            }

            // 给持有传呼器的 pawn 添加标记 Hediff
            AddPagerMarkerHediff(pawn);

            return pawn;
        }

        /// <summary>
        /// 给 pawn 添加传呼器携带者标记 Hediff
        /// </summary>
        private void AddPagerMarkerHediff(Pawn pawn)
        {
            if (pawn?.health?.hediffSet == null)
            {
                return;
            }

            HediffDef? markerDef = DefDatabase<HediffDef>.GetNamed("DMSL_PagerCarrierMarker", false);
            if (markerDef == null)
            {
                Log.Warning("[DMS_Legion]空袭支援袭击：未找到 DMSL_PagerCarrierMarker HediffDef");
                return;
            }

            // 检查是否已经有这个 Hediff
            if (pawn.health.hediffSet.GetFirstHediffOfDef(markerDef) != null)
            {
                return; // 已经有了，不需要重复添加
            }

            // 添加 Hediff
            Hediff markerHediff = HediffMaker.MakeHediff(markerDef, pawn);
            pawn.health.AddHediff(markerHediff);
        }

        // ========== 以下方法是为了满足基类抽象成员要求 ==========

        /// <summary>
        /// 解析袭击点数
        /// </summary>
        protected override void ResolveRaidPoints(IncidentParms parms)
        {
            if (parms.points <= 0f)
            {
                parms.points = StorytellerUtility.DefaultThreatPointsNow(parms.target);
            }
        }

        /// <summary>
        /// 解析袭击派系
        /// 选择海盗或其他敌对的工业及以上科技派系
        /// </summary>
        protected override bool TryResolveRaidFaction(IncidentParms parms)
        {
            if (parms.target is not Map)
            {
                return false;
            }

            // 对指定派系保留原版强制事件例外，但不将不合适的派系悄然替换。
            if (parms.faction != null)
            {
                return parms.faction.HostileTo(Faction.OfPlayer) &&
                    (!parms.faction.deactivated || parms.forced) &&
                    CanGenerateRaidGroup(parms.faction, parms);
            }

            // 自动选择时先排除不能在目标地图发起袭击或不能生成队伍的派系。
            Faction? targetFaction = null;
            foreach (Faction faction in Find.FactionManager.AllFactions)
            {
                if (faction.def.hidden || faction.deactivated || faction.def.raidsForbidden ||
                    !faction.HostileTo(Faction.OfPlayer) || faction.def.techLevel < TechLevel.Industrial ||
                    !FactionCanBeGroupSource(faction, parms) || !CanGenerateRaidGroup(faction, parms))
                {
                    continue;
                }

                // 优先选择海盗派系
                if (faction.def.defName == "Pirate")
                {
                    targetFaction = faction;
                    break;
                }
                else if (targetFaction == null)
                {
                    targetFaction = faction;
                }
            }

            if (targetFaction == null)
            {
                return false;
            }

            parms.faction = targetFaction;
            return true;
        }

        private static bool CanGenerateRaidGroup(Faction faction, IncidentParms parms)
        {
            // 指定 PawnKind 或自定义策略可能直接生成单位，不一定使用 PawnGroupMaker。
            if ((parms.pawnKind != null && parms.pawnCount > 0) ||
                (parms.raidStrategy != null && parms.raidStrategy != RaidStrategyDefOf.ImmediateAttack))
            {
                return true;
            }

            PawnGroupKindDef groupKind = parms.pawnGroupKind ?? PawnGroupKindDefOf.Combat;
            if (faction.def.pawnGroupMakers.NullOrEmpty() ||
                !faction.def.pawnGroupMakers.Any(maker => maker.kindDef == groupKind))
            {
                return false;
            }

            // 使用副本还原原版生成前的策略、到达方式与点数，避免候选检查污染事件参数。
            IncidentParms candidateParms = parms.ShallowCopy();
            candidateParms.faction = faction;
            candidateParms.raidStrategy ??= RaidStrategyDefOf.ImmediateAttack;
            candidateParms.raidArrivalMode ??= PawnsArrivalModeDefOf.EdgeWalkIn;
            candidateParms.points = AdjustedRaidPoints(candidateParms.points, candidateParms.raidArrivalMode,
                candidateParms.raidStrategy, faction, groupKind, candidateParms.target, candidateParms.raidAgeRestriction);

            PawnGroupMakerParms groupParms = IncidentParmsUtility.GetDefaultPawnGroupMakerParms(groupKind, candidateParms);
            return faction.def.pawnGroupMakers.Any(maker => maker.kindDef == groupKind &&
                (groupParms.ignoreGroupCommonality || maker.commonality > 0f) && maker.CanGenerateFrom(groupParms));
        }

        /// <summary>
        /// 获取信件标签（基类要求实现，由 IncidentDef 配置）
        /// </summary>
        protected override string GetLetterLabel(IncidentParms parms)
        {
            return def.letterLabel ?? "";
        }

        /// <summary>
        /// 获取信件文本（基类要求实现，由 IncidentDef 配置）
        /// </summary>
        protected override string GetLetterText(IncidentParms parms, List<Pawn> pawns)
        {
            return def.letterText ?? "";
        }

        /// <summary>
        /// 获取信件定义（基类要求实现）
        /// </summary>
        protected override LetterDef GetLetterDef()
        {
            // 使用 IncidentDef 中定义的 letterDef
            if (def.letterDef != null)
            {
                return def.letterDef;
            }
            return LetterDefOf.ThreatBig;
        }

        /// <summary>
        /// 解析袭击策略（基类要求实现）
        /// </summary>
        public override void ResolveRaidStrategy(IncidentParms parms, PawnGroupKindDef groupKind)
        {
            // 如果未指定策略，使用默认策略
            if (parms.raidStrategy == null)
            {
                parms.raidStrategy = RaidStrategyDefOf.ImmediateAttack;
            }
        }

        /// <summary>
        /// 获取相关Pawns信息的信件文本（基类要求实现）
        /// </summary>
        protected override string GetRelatedPawnsInfoLetterText(IncidentParms parms)
        {
            // 返回空字符串（信件文本已在 GetLetterText 中处理）
            return "";
        }
    }
}
