using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DMS_Legion.Incidents.ElectronicAngel
{
    /// <summary>为事件医护选择玩家床位或附近有掩护的放置点。</summary>
    internal static class ElectronicAngelRelocationUtility
    {
        private const float BedThreatRadius = 10f;
        private const float CoverSearchRadius = 12f;
        private const float CoverThreatRadius = 35f;

        internal static Job? TryMakeJob(Pawn doctor, Pawn patient)
        {
            if (doctor == null || patient == null || doctor.Dead || doctor.Downed || !doctor.Spawned || !patient.Spawned ||
                doctor.Map != patient.Map || patient.Dead || !patient.Downed || patient.InBed() ||
                !doctor.CanReserveAndReach(patient, PathEndMode.ClosestTouch, Danger.Deadly))
                return null;

            JobDef? jobDef = DefDatabase<JobDef>.GetNamedSilentFail("DMSL_ElectronicAngelCarry");
            if (jobDef == null) return null;

            Building_Bed? bed = FindBed(doctor, patient);
            if (bed != null)
            {
                Job bedJob = JobMaker.MakeJob(jobDef, patient, bed);
                bedJob.count = 1;
                return bedJob;
            }

            IntVec3 cover = FindCover(doctor, patient);
            if (!cover.IsValid || cover == patient.Position) return null;
            Job coverJob = JobMaker.MakeJob(jobDef, patient, cover);
            coverJob.count = 1;
            return coverJob;
        }

        private static Building_Bed? FindBed(Pawn doctor, Pawn patient)
        {
            Map map = doctor.Map;
            List<Thing> beds = map.listerThings.ThingsInGroup(ThingRequestGroup.Bed);
            Building_Bed? best = null;
            float bestDistance = float.MaxValue;
            bool bestMedical = false;
            for (int i = 0; i < beds.Count; i++)
            {
                if (beds[i] is not Building_Bed bed || bed.Faction != Faction.OfPlayer ||
                    !IsBedSafe(bed, doctor, patient) || bed.IsForbidden(doctor) ||
                    !doctor.CanReserve(bed, bed.SleepingSlotsCount, 0) ||
                    !map.reachability.CanReach(patient.Position, bed, PathEndMode.Touch,
                        TraverseParms.For(doctor, Danger.Deadly)))
                    continue;
                float distance = (bed.Position - patient.Position).LengthHorizontalSquared;
                if (best != null && (bestMedical && !bed.Medical || bestMedical == bed.Medical && distance >= bestDistance))
                    continue;
                if (!PatientRouteAcceptable(doctor, patient, bed, PathEndMode.Touch))
                    continue;
                best = bed;
                bestMedical = bed.Medical;
                bestDistance = distance;
            }
            return best;
        }

        internal static bool IsBedSafe(Building_Bed bed, Pawn doctor, Pawn patient)
        {
            Map? map = doctor.MapHeld;
            return map != null && bed != null && bed.Spawned && bed.Map == map &&
                bed.Faction == Faction.OfPlayer && !bed.IsForbidden(doctor) && patient.MapHeld == map &&
                RestUtility.CanUseBedNow(bed, patient, checkSocialProperness: false) &&
                !bed.Position.ContainsStaticFire(map) &&
                bed.Position.GetDangerFor(patient, map) != Danger.Deadly &&
                !HasThreatNear(bed.Position, map, patient, BedThreatRadius);
        }

        private static bool HasThreatNear(IntVec3 center, Map map, Pawn patient, float radius)
        {
            List<IAttackTarget> targets = map.attackTargetsCache.GetPotentialTargetsFor(patient);
            bool patientFogged = patient.PositionHeld.Fogged(map);
            for (int i = 0; i < targets.Count; i++)
            {
                IAttackTarget target = targets[i];
                Thing? thing = target.Thing;
                if (thing == null || !thing.Spawned || target.ThreatDisabled(patient) ||
                    (!patientFogged && thing.Position.Fogged(map)))
                    continue;
                if (center.InHorDistOf(thing.Position, radius)) return true;
            }
            return false;
        }

        private static IntVec3 FindCover(Pawn doctor, Pawn patient)
        {
            Map map = doctor.Map;
            IntVec3 origin = patient.Position;
            var threats = new List<IntVec3>();
            List<IAttackTarget> targets = map.attackTargetsCache.GetPotentialTargetsFor(patient);
            bool patientFogged = origin.Fogged(map);
            for (int i = 0; i < targets.Count; i++)
            {
                IAttackTarget target = targets[i];
                Thing? thing = target.Thing;
                if (thing != null && thing.Spawned && !target.ThreatDisabled(patient) &&
                    (patientFogged || !thing.Position.Fogged(map)) && origin.InHorDistOf(thing.Position, CoverThreatRadius))
                    threats.Add(thing.Position);
            }
            if (threats.Count == 0) return IntVec3.Invalid;

            float bestScore = CoverScore(origin, map, threats);
            IntVec3 best = IntVec3.Invalid;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(origin, CoverSearchRadius, false))
            {
                if (!IsCoverCellValid(cell, map, patient) ||
                    !map.reachability.CanReach(origin, cell, PathEndMode.OnCell, TraverseParms.For(doctor, Danger.Deadly)))
                    continue;
                float score = CoverScore(cell, map, threats);
                // 避免为了几乎没有差别的掩护反复搬运，也尽量选择较近的格子。
                if (score <= bestScore + 0.05f || !PatientRouteAcceptable(doctor, patient, cell, PathEndMode.OnCell))
                    continue;
                best = cell;
                bestScore = score;
            }
            return best;
        }

        internal static bool IsCoverCellValid(IntVec3 cell, Map map, Pawn patient)
        {
            return cell.InBounds(map) && cell.Standable(map) && !cell.Fogged(map) && !cell.ContainsStaticFire(map) &&
                cell.GetDangerFor(patient, map) != Danger.Deadly && !PawnUtility.KnownDangerAt(cell, map, patient);
        }

        private static float CoverScore(IntVec3 cell, Map map, List<IntVec3> threats)
        {
            float total = 0f;
            for (int i = 0; i < threats.Count; i++)
            {
                IntVec3 threat = threats[i];
                total += !GenSight.LineOfSight(threat, cell, map)
                    ? 1f
                    : CoverUtility.CalculateOverallBlockChance(cell, threat, map);
            }
            return total / threats.Count;
        }

        private static bool PatientRouteAcceptable(Pawn doctor, Pawn patient, LocalTargetInfo destination, PathEndMode mode)
        {
            Map map = doctor.Map;
            using PawnPath path = map.pathFinder.FindPathNow(patient.Position, destination,
                TraverseParms.For(doctor, Danger.Deadly), null, mode);
            if (!path.Found) return false;
            List<IntVec3> nodes = path.NodesReversed;
            for (int i = 0; i < nodes.Count; i++)
            {
                IntVec3 cell = nodes[i];
                if (cell != patient.Position &&
                    (cell.GetDangerFor(patient, map) == Danger.Deadly || cell.ContainsStaticFire(map)))
                    return false;
            }
            return true;
        }
    }
}
