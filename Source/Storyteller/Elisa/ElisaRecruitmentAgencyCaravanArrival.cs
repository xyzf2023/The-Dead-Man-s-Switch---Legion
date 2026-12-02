using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DMS_Legion
{
    /// <summary>在原版贸易商队事件内处理艾丽萨定期派出的招募代理商队。</summary>
    internal sealed class ElisaRecruitmentAgencyCaravanArrival : IncidentWorker_TraderCaravanArrival
    {
        private static readonly ConditionalWeakTable<IncidentParms, StorytellerComp_ElisaRecruitmentAgencyCaravan> Requests =
            new ConditionalWeakTable<IncidentParms, StorytellerComp_ElisaRecruitmentAgencyCaravan>();

        internal static void Register(IncidentParms parms, StorytellerComp_ElisaRecruitmentAgencyCaravan source)
        {
            Requests.Add(parms, source);
        }

        [HarmonyPatch(typeof(IncidentWorker_TraderCaravanArrival), "TryExecuteWorker")]
        private static class ArrivalPatch
        {
            private static bool Prefix(IncidentWorker_TraderCaravanArrival __instance, IncidentParms parms, ref bool __result)
            {
                if (__instance.def != IncidentDefOf.TraderCaravanArrival || !Requests.TryGetValue(parms, out var source))
                    return true;

                var arrival = new ElisaRecruitmentAgencyCaravanArrival { def = __instance.def };
                __result = arrival.TryArrive(parms, source.IntervalDays);
                return false;
            }
        }

        private bool TryArrive(IncidentParms parms, float intervalDays)
        {
            var comp = Current.Game?.GetComponent<DMSL_GameComponent_ElisaRecruitmentAgencyCaravan>();
            if (comp == null || parms.target is not Map map || !comp.ShouldAttemptNow(map, intervalDays) ||
                !map.IsPlayerHome || map.mapPawns.FreeColonistsSpawnedCount == 0 ||
                !TryResolveParms(parms) || parms.faction is not Faction faction || faction.HostileTo(Faction.OfPlayer))
                return false;

            var pawns = new List<Pawn>();
            Lord? lord = null;
            bool grouped = false;
            TraderKindDef traderKind;
            try
            {
                var groupParms = IncidentParmsUtility.GetDefaultPawnGroupMakerParms(
                    PawnGroupKindDef, parms, ensureCanGenerateAtLeastOnePawn: true);
                pawns.AddRange(PawnGroupMakerUtility.GeneratePawns(groupParms, warnOnZeroResults: false));
                foreach (Pawn pawn in pawns)
                {
                    IntVec3 cell = CellFinder.RandomClosewalkCellNear(parms.spawnCenter, map, 5);
                    GenSpawn.Spawn(pawn, cell, map);
                    if (!pawn.Spawned || pawn.Map != map)
                        return false;
                    if (pawn.needs?.food is Need_Food food)
                        food.CurLevel = food.MaxLevel;
                }

                if (pawns.Select(pawn => pawn.TraderKind).FirstOrDefault(candidateKind => candidateKind != null)
                    is not TraderKindDef kind)
                    return false;
                traderKind = kind;

                Pawn firstPawn = pawns[0];
                if (!RCellFinder.TryFindRandomSpotJustOutsideColony(firstPawn.Position, map, firstPawn, out var rallyPoint,
                    cell => pawns.All(pawn => pawn.CanReach(cell, PathEndMode.OnCell, Danger.Deadly))))
                    return false;

                // 先持有本次编队的引用，再按原版顺序初始化，以便撤回已经登记但尚未设定任务的编队。
                var lordJob = new LordJob_TradeWithColony(faction, rallyPoint);
                lord = new Lord { loadID = Find.UniqueIDsManager.GetNextLordID(), faction = faction };
                map.lordManager.AddLord(lord);
                lord.AddPawns(pawns, updateDuties: false);
                lord.SetJob(lordJob);
                lord.GotoToil(lord.Graph.StartingToil);
                foreach (Pawn pawn in lord.ownedPawns)
                    lordJob.Notify_PawnAdded(pawn);

                if (!map.lordManager.lords.Contains(lord) ||
                    pawns.Any(pawn => !pawn.Spawned || pawn.Map != map || pawn.GetLord() != lord))
                    return false;

                comp.MarkRun();
                grouped = true;
            }
            catch (Exception ex)
            {
                Log.Error("[DMS_Legion] 招募代理商队组建失败：" + ex);
                return false;
            }
            finally
            {
                if (!grouped)
                {
                    map.GetComponent<DMSL_MapComponent_ElisaRecruitmentAgencyCaravan>().RecordFailure();
                    WithdrawPawns(map, lord, pawns);
                }
            }

            try
            {
                parms.storeGeneratedNeutralPawns?.AddRange(pawns);
                SendLetter(parms, pawns, traderKind);
            }
            catch (Exception ex)
            {
                Log.Error("[DMS_Legion] 招募代理商队组建后发送到达通知失败：" + ex);
            }
            return true;
        }

        private static void WithdrawPawns(Map map, Lord? lord, List<Pawn> pawns)
        {
            try
            {
                if (lord != null && map.lordManager.lords.Contains(lord))
                {
                    if (lord.LordJob != null)
                    {
                        map.lordManager.RemoveLord(lord);
                    }
                    else
                    {
                        // 原版 RemoveLord 的清理需要已装入任务。只撤销这个尚未完成初始化的编队。
                        map.lordManager.lords.Remove(lord);
                        Find.SignalManager.DeregisterReceiver(lord);
                        foreach (Pawn pawn in pawns)
                            if (pawn.GetLord() == lord)
                                lord.RemovePawn(pawn);
                        map.events.Notify_LordRemoved(lord);
                    }
                }
            }
            finally
            {
                // 原版生成器会把复用角色移出世界池。撤回时交还原版，由世界池决定保留和回收。
                var worldPawns = Find.WorldPawns;
                foreach (Pawn pawn in pawns)
                {
                    if (pawn.Spawned && pawn.Map == map)
                        pawn.DeSpawn();
                    if (!pawn.Spawned && !pawn.Destroyed && pawn.holdingOwner == null && !worldPawns.Contains(pawn))
                        worldPawns.PassToWorld(pawn);
                }
            }
        }
    }

    /// <summary>让艾丽萨的指定请求按实际目标检查资格，再恢复原版事件缓存。</summary>
    [HarmonyPatch(typeof(IncidentWorker), nameof(IncidentWorker.CanFireNow))]
    internal static class ElisaIncidentEligibility
    {
        private static readonly ConditionalWeakTable<IncidentParms, object> Requests = new();
        private static readonly object RequestMarker = new();

        internal static bool CanFireNow(IncidentWorker worker, IncidentParms parms)
        {
            // 筛选和叙事者派发使用同一个参数实例，第二次检查也需要隔离。
            Requests.GetValue(parms, static _ => RequestMarker);
            return worker.CanFireNow(parms);
        }

        private static void Prefix(IncidentParms parms, ref int ___lastCheckCanRunTick,
            bool ___lastCanRunResult, out (int tick, bool result)? __state)
        {
            __state = null;
            if (!Requests.TryGetValue(parms, out _))
                return;

            __state = (___lastCheckCanRunTick, ___lastCanRunResult);
            ___lastCheckCanRunTick = int.MinValue;
        }

        private static void Finalizer(ref int ___lastCheckCanRunTick, ref bool ___lastCanRunResult,
            (int tick, bool result)? __state)
        {
            if (__state is not { } cache)
                return;

            ___lastCheckCanRunTick = cache.tick;
            ___lastCanRunResult = cache.result;
        }
    }
}
