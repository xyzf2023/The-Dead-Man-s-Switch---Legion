using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS_Legion.AXF12
{
    /// <summary>
    /// 为需要补充航弹的 AXF12 储备建筑分配搬运工作。
    /// </summary>
    public class WorkGiver_FillAXF12Ammo : WorkGiver_Scanner
    {
        private static ThingDef[]? reserveBuildingDefs;

        private static ThingDef[] ReserveBuildingDefs => reserveBuildingDefs ??=
            DefDatabase<ThingDef>.AllDefsListForReading
                .Where(def => def.IsBuildingArtificial && def.GetCompProperties<CompProperties_AXF12AmmoReserve>() != null)
                .ToArray();

        public override ThingRequest PotentialWorkThingRequest =>
            ThingRequest.ForGroup(ThingRequestGroup.BuildingArtificial);

        // 让普通工作直接从精确候选中搜索可达目标。所有目标沿用相同优先级，按距离选择。
        public override bool Prioritized => true;

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            Map? map = pawn?.Map;
            if (map == null)
                yield break;

            ListerThings lister = map.listerThings;
            foreach (ThingDef buildingDef in ReserveBuildingDefs)
            {
                foreach (Thing building in lister.ThingsOfDef(buildingDef))
                {
                    var reserve = building.TryGetComp<CompAXF12AmmoReserve>();
                    if (reserve != null && reserve.ReserveThingDef is ThingDef ammoDef
                        && lister.ThingsOfDef(ammoDef).Count > 0 && reserve.AmountToAutofill > 0)
                        yield return building;
                }
            }
        }

        public override PathEndMode PathEndMode => PathEndMode.Touch;

        public override bool ShouldSkip(Pawn pawn, bool forced = false) =>
            !PotentialWorkThingsGlobal(pawn).Any();

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (pawn == null || pawn.Map is not Map map || t == null || !t.Spawned || t.Map != map)
                return false;

            var reserve = t.TryGetComp<CompAXF12AmmoReserve>();
            if (reserve == null || reserve.ReserveThingDef is not ThingDef ammoDef
                || map.listerThings.ThingsOfDef(ammoDef).Count == 0 || reserve.AmountToAutofill <= 0)
                return false;

            if (t.IsForbidden(pawn) || !pawn.CanReserve(t, 1, -1, null, forced))
                return false;

            return !HaulAIUtility.FindFixedIngredientCount(pawn, ammoDef, 1).NullOrEmpty();
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            if (pawn == null || pawn.Map is not Map map || t == null || !t.Spawned || t.Map != map)
                return null!;

            var reserve = t.TryGetComp<CompAXF12AmmoReserve>();
            if (reserve == null || reserve.ReserveThingDef is not ThingDef ammoDef
                || map.listerThings.ThingsOfDef(ammoDef).Count == 0)
                return null!;

            int amountToAutofill = reserve.AmountToAutofill;
            if (amountToAutofill <= 0)
                return null!;

            List<Thing> list = HaulAIUtility.FindFixedIngredientCount(pawn, ammoDef, amountToAutofill);
            if (list.NullOrEmpty())
                return null!;

            JobDef fillDef = DefDatabase<JobDef>.GetNamedSilentFail("DMSL_Job_FillAXF12Ammo");
            if (fillDef == null)
                return null!;

            Job job = JobMaker.MakeJob(fillDef, t, list[0]);
            job.count = Mathf.Min(list[0].stackCount, amountToAutofill);
            job.targetQueueB = list.Skip(1).Select(i => new LocalTargetInfo(i)).ToList();
            return job;
        }
    }
}
