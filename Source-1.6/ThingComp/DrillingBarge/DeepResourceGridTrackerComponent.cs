// ============================================================================
// 为 WorkGiver ShouldSkip 提供 O(1)“当前地图是否存在可钻深矿”查询，避免无矿时全图扫描。
// 首次使用时从实际网格初始化，此后由 DeepResourceGrid_SetAt_Patch 维护非零格计数。
// 地图完成初始化/读档后废弃旧计数，避免把初始化前的部分 SetAt 事件当成完整统计。
// ============================================================================

using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 按 Map 维护 deepResourceGrid 非零格数量，用于 O(1) HasAnyDeepResource 查询。
    /// </summary>
    public partial class DeepResourceGridTrackerComponent : MapComponent
    {
        private int _nonZeroCellCount;

        private bool _initialized;

        public DeepResourceGridTrackerComponent(Map map) : base(map)
        {
        }

        public override void FinalizeInit()
        {
            _nonZeroCellCount = 0;
            _initialized = false;
        }

        /// <summary>当前地图上 deepResourceGrid 中数量大于 0 的格子数。</summary>
        public int NonZeroCellCount
        {
            get => _nonZeroCellCount;
            set => _nonZeroCellCount = value < 0 ? 0 : value;
        }

        /// <summary>是否存在至少一格深矿（O(1)），仅供本类静态方法使用。</summary>
        private bool HasAnyResource => _nonZeroCellCount > 0;

        /// <summary>
        /// 获取或创建追踪组件；包括原版自动创建的组件，都在首次查询时从实际网格初始化。
        /// </summary>
        public static DeepResourceGridTrackerComponent? GetOrCreate(Map map)
        {
            if (map == null)
                return null;
            var comp = map.GetComponent<DeepResourceGridTrackerComponent>();
            if (comp == null)
            {
                comp = new DeepResourceGridTrackerComponent(map);
                map.components.Add(comp);
            }
            if (!comp._initialized)
                comp.InitFromGrid();
            return comp;
        }

        /// <summary>首次查询统计网格，之后以 O(1) 判断是否有深矿；初始化状态不依赖计数是否为零。</summary>
        public static bool HasAnyDeepResource(Map map)
        {
            var comp = GetOrCreate(map);
            return comp?.HasAnyResource == true;
        }

        /// <summary>只对已完成初始化的计数应用增量，未初始化时由首次查询统一读取实际网格。</summary>
        internal void NotifyCountChanged(bool wasNonZero, bool isNonZero)
        {
            if (!_initialized || wasNonZero == isNonZero)
                return;
            NonZeroCellCount += isNonZero ? 1 : -1;
        }

        /// <summary>遍历当前地图 deepResourceGrid 一次，统计非零格数量。</summary>
        public void InitFromGrid()
        {
            _nonZeroCellCount = 0;
            _initialized = false;
            if (map?.deepResourceGrid == null)
                return;
            CellIndices ci = map.cellIndices;
            for (int i = 0; i < ci.NumGridCells; i++)
            {
                if (map.deepResourceGrid.CountAt(ci.IndexToCell(i)) > 0)
                    _nonZeroCellCount++;
            }
            _initialized = true;
        }
    }
}
