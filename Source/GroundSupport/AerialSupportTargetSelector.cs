using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>一次性选点会话，绑定发起时的地图，结束时仅清理自己的 Targeter。</summary>
    public class AerialSupportTargetSelector
    {
        private static AerialSupportTargetSelector? activeSelector;
        private Pawn? instigator;
        private Map? targetMap;
        private int selectionCount;
        private Action<List<IntVec3>>? onComplete;
        private Action? onCancelled;
        private readonly List<IntVec3> selectedPoints = new List<IntVec3>();
        private bool isActive;

        public void StartSelection(Pawn? instigator, int count, Action<List<IntVec3>> complete, Action cancelled)
            => StartSelection(instigator, instigator?.Map ?? Find.CurrentMap, count, complete, cancelled);

        public void StartSelection(Pawn? instigator, Map? map, int count, Action<List<IntVec3>> complete, Action cancelled)
        {
            activeSelector?.Cancel();
            if (map == null || count <= 0 || map.generatorDef?.isUnderground == true)
            {
                cancelled?.Invoke();
                return;
            }
            this.instigator = instigator;
            targetMap = map;
            selectionCount = count;
            onComplete = complete;
            onCancelled = cancelled;
            selectedPoints.Clear();
            isActive = true;
            activeSelector = this;
            Current.Game.CurrentMap = map;
            StartSelectingNextPoint();
        }

        private bool IsValidTarget(LocalTargetInfo target) =>
            isActive && targetMap != null && Find.CurrentMap == targetMap &&
            target.IsValid && target.Cell.InBounds(targetMap) && target.Cell.Walkable(targetMap);

        private void StartSelectingNextPoint()
        {
            var parameters = new TargetingParameters
            {
                canTargetLocations = true, canTargetBuildings = true,
                canTargetPawns = false, canTargetItems = false
            };
            Find.Targeter.BeginTargeting(parameters, OnPointSelected, null, IsValidTarget,
                instigator, OnTargeterFinished, null, true, null, _ =>
                {
                    if (isActive && (Find.CurrentMap != targetMap || !Find.Maps.Contains(targetMap!))) Cancel();
                });
        }

        private void OnPointSelected(LocalTargetInfo target)
        {
            if (!IsValidTarget(target)) return;
            selectedPoints.Add(target.Cell);
            if (selectedPoints.Count < selectionCount)
            {
                Messages.Message("DMSL_AerialSupport_PointSelected".Translate(selectedPoints.Count, selectionCount),
                    MessageTypeDefOf.NeutralEvent);
                StartSelectingNextPoint();
                return;
            }
            isActive = false;
            activeSelector = null;
            onComplete?.Invoke(new List<IntVec3>(selectedPoints));
        }

        private void OnTargeterFinished()
        {
            if (!isActive) return;
            isActive = false;
            if (activeSelector == this) activeSelector = null;
            onCancelled?.Invoke();
        }

        public void Cancel()
        {
            if (!isActive) return;
            // 先切换状态，避免 StopTargeting 的完成回调再次取消 Job。
            isActive = false;
            if (activeSelector == this)
            {
                activeSelector = null;
                Find.Targeter.StopTargeting();
            }
            onCancelled?.Invoke();
        }
    }
}
