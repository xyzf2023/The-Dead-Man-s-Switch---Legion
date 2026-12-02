// ============================================================================
// 集群收发器研究完成缓存：初始化时同步当前科研，之后仅在「完成科研」时更新，不重复调用 ResearchManager。
// 研究完成后存档会保存该标记；旧档缺失组件或字段时，在研究数据就绪后补齐。
// ============================================================================

using System.Linq;
using RimWorld;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 缓存「集群收发器」(DMS_Mechlink) 是否已完成研究；初始化时同步，之后由研究完成事件更新，避免每 tick/每间隔调用 ResearchManager。
    /// </summary>
    public class DMSL_GameComponent_ClusterTransceiverResearchCache : GameComponent
    {
        private const string ResearchDefName = "DMS_Mechlink";

        private bool _clusterTransceiverCompleted;
        private bool _syncedFromResearchManager;

        /// <summary>集群收发器研究是否已完成（缓存，仅在研究完成时更新或初始化时同步一次）。</summary>
        public bool ClusterTransceiverCompleted => _clusterTransceiverCompleted;

        public DMSL_GameComponent_ClusterTransceiverResearchCache(Game game) { }

        /// <summary>获取或创建组件；包括原版自动补齐的实例，在研究数据就绪后同步一次，之后仅依赖 FinishProject 更新。</summary>
        public static DMSL_GameComponent_ClusterTransceiverResearchCache? GetOrCreate()
        {
            Game? game = Current.Game;
            if (game == null) return null;
            var comp = game.components.OfType<DMSL_GameComponent_ClusterTransceiverResearchCache>().FirstOrDefault();
            if (comp == null)
            {
                comp = new DMSL_GameComponent_ClusterTransceiverResearchCache(game);
                game.components.Add(comp);
            }
            EnsureCreatedAndSynced(comp);
            return comp;
        }

        /// <summary>仅在研究完成时由 patch 调用，标记集群收发器已完成。</summary>
        public void MarkClusterTransceiverCompleted()
        {
            _clusterTransceiverCompleted = true;
        }

        /// <summary>每个组件实例在研究数据就绪后同步一次；同步标记不存档，以便旧档缺失完成标记时重新核对。</summary>
        public void SyncFromResearchManagerOnce()
        {
            if (_clusterTransceiverCompleted || _syncedFromResearchManager) return;
            // PostLoadInit 前研究进度的 Def 引用尚未完整恢复，不能提前缓存未完成状态。
            if (Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.ResolvingCrossRefs)
                return;
            var def = DefDatabase<ResearchProjectDef>.GetNamed(ResearchDefName, false);
            if (def != null && def.IsFinished)
                _clusterTransceiverCompleted = true;
            _syncedFromResearchManager = true;
        }

        private static void EnsureCreatedAndSynced(DMSL_GameComponent_ClusterTransceiverResearchCache comp)
        {
            comp.SyncFromResearchManagerOnce();
        }

        public override void ExposeData()
        {
            Scribe_Values.Look(ref _clusterTransceiverCompleted, "clusterTransceiverCompleted", false);
        }
    }
}
