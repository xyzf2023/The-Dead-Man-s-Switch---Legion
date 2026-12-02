using RimWorld;
using Verse;
using Verse.AI.Group;

namespace DMS_Legion.AerialRaid
{
    /// <summary>
    /// 传呼器携带者标记：管理 pawn 头顶的红色三角 Mote
    /// </summary>
    public class Hediff_PagerCarrierMarker : Hediff
    {
        /// <summary>
        /// 关联的 Mote（用于绘制红色三角）
        /// </summary>
        private Mote_PagerCarrierMarker? attachedMote;
        private bool warnedAboutMoteDef;

        public override void PostAdd(DamageInfo? dinfo)
        {
            base.PostAdd(dinfo);
            
            // 创建并附加 Mote
            CreateAttachedMote();
        }

        public override void PostRemoved()
        {
            base.PostRemoved();
            
            // 销毁关联的 Mote
            if (attachedMote != null && !attachedMote.Destroyed)
            {
                attachedMote.Destroy(DestroyMode.Vanish);
            }
            attachedMote = null;
        }

        public override void TickInterval(int delta)
        {
            base.TickInterval(delta);

            if (pawn == null) return;
            if (!pawn.IsHashIntervalTick(60, delta)) return;
            // 也清理旧档中早已失败、但遗留在角色身上的标记。
            if (!(pawn.GetLord()?.LordJob is LordJob_PagerRaid raid) || !raid.IsAwaitingCallFrom(pawn))
            {
                pawn.health?.RemoveHediff(this);
                return;
            }

            if (!pawn.Spawned || pawn.Downed || pawn.Dead) return;
            if (attachedMote != null && !attachedMote.Destroyed && attachedMote.Map == pawn.Map) return;

            if (attachedMote != null && !attachedMote.Destroyed)
            {
                attachedMote.Destroy(DestroyMode.Vanish);
            }
            attachedMote = null;
            // Mote 不存档；读档后在角色已生成时重建。失败时限频重试。
            CreateAttachedMote();
        }

        /// <summary>
        /// 创建并附加 Mote 到 pawn
        /// </summary>
        private void CreateAttachedMote()
        {
            if (attachedMote != null && !attachedMote.Destroyed) return;
            if (pawn == null || !pawn.Spawned || pawn.Map == null || pawn.Dead || pawn.Downed)
            {
                return;
            }

            ThingDef? moteDef = DefDatabase<ThingDef>.GetNamed("Mote_DMSL_PagerCarrierMarker", false);
            if (moteDef == null)
            {
                if (!warnedAboutMoteDef)
                {
                    Log.Warning("[DMS_Legion]传呼器标记：未找到 Mote_DMSL_PagerCarrierMarker 定义");
                    warnedAboutMoteDef = true;
                }
                return;
            }

            Thing mote = ThingMaker.MakeThing(moteDef);
            if (mote is Mote_PagerCarrierMarker markerMote)
            {
                markerMote.linkedPawn = pawn;
                GenSpawn.Spawn(markerMote, pawn.Position, pawn.Map);
                attachedMote = markerMote;
            }
            else
            {
                mote.Destroy(DestroyMode.Vanish);
                if (!warnedAboutMoteDef)
                {
                    Log.Warning("[DMS_Legion]传呼器标记：Mote 定义的类型不正确");
                    warnedAboutMoteDef = true;
                }
            }
        }
    }
}
