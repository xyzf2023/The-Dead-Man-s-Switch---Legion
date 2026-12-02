using System.Collections.Generic;
using RimWorld;
using Verse;

namespace DMS_Legion
{
    public class CompProperties_FleetCommunicator : CompProperties
    {
        public CompProperties_FleetCommunicator()
        {
            compClass = typeof(CompFleetCommunicator);
        }
    }

    /// <summary>为穿戴者提供直接打开舰队原版通讯对话的指令。</summary>
    public class CompFleetCommunicator : ThingComp
    {
        public override IEnumerable<Gizmo> CompGetWornGizmosExtra()
        {
            if (parent is not Apparel apparel || apparel.Wearer is not Pawn wearer || !wearer.IsColonistPlayerControlled)
                yield break;

            var command = new Command_Action
            {
                defaultLabel = "DMSL_FleetCommunicator_Label".Translate(),
                defaultDesc = "DMSL_FleetCommunicator_Desc".Translate(),
                icon = parent.def.uiIcon,
                // 每个按钮只代表自己的穿戴者，避免多选时一次打开多个对话。
                groupable = false,
                action = () =>
                {
                    if (apparel.Wearer != wearer)
                        return;
                    Faction? faction = GetFleet();
                    if (GetUnavailableReason(wearer, faction) == null)
                        faction!.TryOpenComms(wearer);
                }
            };

            string? reason = GetUnavailableReason(wearer, GetFleet());
            if (reason != null)
                command.Disable(reason);
            yield return command;
        }

        private static Faction? GetFleet()
        {
            FactionDef? def = DefDatabase<FactionDef>.GetNamedSilentFail("DMS_Army");
            return def == null ? null : Find.FactionManager?.FirstFactionOfDef(def);
        }

        private static string? GetUnavailableReason(Pawn wearer, Faction? faction)
        {
            if (!wearer.IsColonistPlayerControlled || !wearer.Spawned || wearer.Map == null ||
                wearer.DeadOrDowned || !wearer.Awake() || wearer.InMentalState)
                return "DMSL_FleetCommunicator_WearerUnavailable".Translate();
            if (wearer.Map.gameConditionManager.ElectricityDisabled(wearer.Map))
                return "CannotUseSolarFlare".Translate();
            if (!wearer.health.capacities.CapableOf(PawnCapacityDefOf.Talking))
                return "CannotUseReason".Translate("IncapableOfCapacity".Translate(PawnCapacityDefOf.Talking.label, wearer.Named("PAWN")));
            // 原版通讯台只列出可见、非临时且非玩家的派系。
            if (faction == null || faction.Hidden || faction.temporary || faction.IsPlayer)
                return "DMSL_FleetCommunicator_FactionUnavailable".Translate();

            Pawn? leader = faction.leader;
            if (leader == null)
                return "LeaderUnavailableNoLeader".Translate();
            if (leader.Spawned && (leader.Downed || leader.IsPrisoner || !leader.Awake() || leader.InMentalState))
                return "LeaderUnavailable".Translate(leader.LabelShort, leader);
            return null;
        }
    }
}
