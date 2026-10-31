using System;
using RimWorld;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>每个选点 Job 独占的请求及皇权费用上下文；排队时由协调器保存，开始后交给 JobDriver。</summary>
    public sealed class AerialSupportSelectionContext : IExposable
    {
        public Pawn? caller;
        public Map? map;
        public AerialSupportTypeDef? supportType;
        public int jobLoadId;
        public RoyalTitlePermitDef? permitDef;
        public Faction? faction;
        public bool free;
        private bool consumed;

        public bool CanAccept()
        {
            if (consumed || caller == null || caller.Map != map || supportType == null) return false;
            if (permitDef == null) return true;
            var permit = faction == null ? null : caller.royalty?.GetPermit(permitDef, faction);
            if (permit == null || faction!.HostileTo(Faction.OfPlayer)) return false;
            bool currentlyFree = permit.LastUsedTick < 0 ||
                Math.Max(0, Find.TickManager.TicksGame - permit.LastUsedTick) >= permitDef.CooldownTicks;
            // 免费次数在排队期间已被使用时，取消本次请求，避免未经确认改为付费。
            if (free && !currentlyFree) return false;
            if (currentlyFree) free = true;
            return free || (caller.royalty!.GetFavor(faction) >= (permitDef.royalAid?.favorCost ?? 0));
        }

        public void ConsumeOnce()
        {
            if (consumed) return;
            consumed = true;
            if (permitDef == null || faction == null || caller?.royalty == null) return;
            caller.royalty.GetPermit(permitDef, faction)?.Notify_Used();
            if (!free && permitDef.royalAid != null)
                caller.royalty.TryRemoveFavor(faction, permitDef.royalAid.favorCost);
        }

        public void ExposeData()
        {
            Scribe_References.Look(ref caller, "caller");
            Scribe_References.Look(ref map, "map");
            Scribe_Defs.Look(ref supportType, "supportType");
            Scribe_Values.Look(ref jobLoadId, "jobLoadId");
            Scribe_Defs.Look(ref permitDef, "permitDef");
            Scribe_References.Look(ref faction, "faction");
            Scribe_Values.Look(ref free, "free");
            Scribe_Values.Look(ref consumed, "consumed");
        }
    }
}
