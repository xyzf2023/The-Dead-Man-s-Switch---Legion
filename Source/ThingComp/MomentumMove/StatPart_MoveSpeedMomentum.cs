using RimWorld;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 移动速度的 StatPart：对带有 CompMoveSpeedMomentum 的 Pawn，按已移动格数线性提升 MoveSpeed，最高为配置的倍率。
    /// </summary>
    public class StatPart_MoveSpeedMomentum : StatPart
    {
        public override void TransformValue(StatRequest req, ref float val)
        {
            if (!req.HasThing || req.Thing is not Pawn pawn)
                return;

            var comp = pawn.GetComp<CompMoveSpeedMomentum>();
            if (comp == null)
                return;

            val *= comp.SpeedFactor;
        }

        public override string ExplanationPart(StatRequest req)
        {
            if (!req.HasThing || req.Thing is not Pawn pawn)
                return null!;

            var comp = pawn.GetComp<CompMoveSpeedMomentum>();
            if (comp == null || comp.SpeedFactor <= 1f)
                return null!;

            return "DMSL_MomentumMoveSpeed".Translate(comp.CellsMoved, comp.Props.cellsToMaxSpeed, comp.SpeedFactor.ToStringPercent());
        }
    }
}
