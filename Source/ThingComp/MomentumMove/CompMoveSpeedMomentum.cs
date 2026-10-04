using UnityEngine;
using Verse;
using Verse.AI;

namespace DMS_Legion
{
    /// <summary>
    /// 在寻路实际进入相邻格后累计动量；停下、堵路或等待开门达到阈值后清零。
    /// 保留原有存档字段，移动进度采样在生成和读档时重新初始化。
    /// </summary>
    public class CompMoveSpeedMomentum : ThingComp
    {
        private int cellsMoved;
        private IntVec3 lastRecordedPosition = IntVec3.Invalid;
        private int ticksSinceStopped;
        private IntVec3 lastProgressCell = IntVec3.Invalid;
        private float lastMoveCostLeft;

        public CompProperties_MoveSpeedMomentum Props => (CompProperties_MoveSpeedMomentum)props;

        /// <summary>当前连续移动的格数（用于 StatPart 计算倍率）。</summary>
        public int CellsMoved => cellsMoved;

        public float SpeedFactor
        {
            get
            {
                if (Props.cellsToMaxSpeed <= 0 || Props.maxSpeedFactor <= 1f
                    || float.IsNaN(Props.maxSpeedFactor) || float.IsInfinity(Props.maxSpeedFactor))
                    return 1f;

                float progress = Mathf.Clamp01((float)cellsMoved / Props.cellsToMaxSpeed);
                return 1f + progress * (Props.maxSpeedFactor - 1f);
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            if (!respawningAfterLoad)
                ResetMomentum();

            cellsMoved = Mathf.Clamp(cellsMoved, 0, Mathf.Max(0, Props.cellsToMaxSpeed));
            ticksSinceStopped = Mathf.Clamp(ticksSinceStopped, 0, ResetThreshold);
            lastRecordedPosition = parent.Position;
            RecordPathProgress((parent as Pawn)?.pather);
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            ResetMomentum();
            lastRecordedPosition = IntVec3.Invalid;
            lastProgressCell = IntVec3.Invalid;
        }

        /// <summary>由进入下一格的后置补丁调用，因此到达终点那一步也会计入本次攻击的移速。</summary>
        public void NotifyEnteredCell(IntVec3 previousPosition)
        {
            if (parent is not Pawn pawn || !pawn.Spawned)
                return;

            IntVec3 position = pawn.Position;
            IntVec3 delta = position - previousPosition;
            bool adjacentStep = delta.y == 0 && delta.LengthHorizontalSquared > 0
                && Mathf.Abs(delta.x) <= 1 && Mathf.Abs(delta.z) <= 1;
            if (previousPosition != lastRecordedPosition || !adjacentStep)
            {
                ResetMomentum();
            }
            else if (Props.cellsToMaxSpeed > 0)
            {
                cellsMoved = Mathf.Min(cellsMoved + 1, Props.cellsToMaxSpeed);
                ticksSinceStopped = 0;
            }

            lastRecordedPosition = position;
            RecordPathProgress(pawn.pather);
        }

        public override void CompTick()
        {
            base.CompTick();
            if (parent is not Pawn pawn || !pawn.Spawned)
                return;

            // 非寻路造成的位置变化（传送、解卡等）不提供动量，也不继承旧位置的动量。
            if (pawn.Position != lastRecordedPosition)
            {
                ResetMomentum();
                lastRecordedPosition = pawn.Position;
            }

            Pawn_PathFollower? pather = pawn.pather;
            bool madeProgress = pather != null && pather.MovingNow
                && pawn.stances?.FullBodyBusy != true
                && pather.nextCell == lastProgressCell && pather.nextCellCostLeft < lastMoveCostLeft;
            RecordPathProgress(pather);

            if (cellsMoved <= 0 || madeProgress)
            {
                ticksSinceStopped = 0;
                return;
            }

            ticksSinceStopped++;
            if (ticksSinceStopped >= ResetThreshold)
                ResetMomentum();
        }

        private int ResetThreshold => Props.ticksToResetMomentum > 0 ? Props.ticksToResetMomentum : 120;

        private void ResetMomentum()
        {
            cellsMoved = 0;
            ticksSinceStopped = 0;
        }

        private void RecordPathProgress(Pawn_PathFollower? pather)
        {
            lastProgressCell = pather?.nextCell ?? IntVec3.Invalid;
            lastMoveCostLeft = pather?.nextCellCostLeft ?? 0f;
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref cellsMoved, "cellsMoved", 0);
            Scribe_Values.Look(ref lastRecordedPosition, "lastRecordedPosition");
            Scribe_Values.Look(ref ticksSinceStopped, "ticksSinceStopped", 0);
        }
    }
}
