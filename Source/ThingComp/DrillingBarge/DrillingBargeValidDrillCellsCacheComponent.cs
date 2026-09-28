// ============================================================================
// 缓存 + 分布式扫描：每 tick 仅扫描 K 格，全图遍历完成后更新候选缓存；派工时仍需校验候选。
// K=4；仅在深钻及实验设置开启、场上有钻井驳机且地图有深矿时执行。缓存按值保存。
// ============================================================================

using System.Collections.Generic;
using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 按固定速度（K 格/tick）分布式遍历地图，缓存「可钻格」列表；仅在整轮遍历完成时更新缓存。
    /// 无深矿或相关设置关闭时停止扫描。旧版错误序列化的缓存和扫描进度一起废弃。
    /// </summary>
    public class DrillingBargeValidDrillCellsCacheComponent : MapComponent
    {
        private const string DrillingBargeRaceDefName = "DMSL_Mech_DrillingBarge";
        private const int CellsPerTick = 4;
        private const int CacheFormatVersion = 1;

        private List<IntVec3> _cache = new List<IntVec3>();
        private List<IntVec3> _building = new List<IntVec3>();
        private int _scanIndex;

        public DrillingBargeValidDrillCellsCacheComponent(Map map) : base(map)
        {
        }

        public override void ExposeData()
        {
            int formatVersion = CacheFormatVersion;
            Scribe_Values.Look(ref formatVersion, "drillCellsCacheFormatVersion", 0);
            if (Scribe.mode == LoadSaveMode.LoadingVars && formatVersion != CacheFormatVersion)
            {
                // 旧版用 LookMode.Deep 保存 IntVec3，可能只剩扫描进度而没有有效的列表。
                // 不读取旧列表，也不继承旧进度，避免从残缺的半轮结果继续扫描。
                ResetCache();
                return;
            }

            Scribe_Collections.Look(ref _cache, "validDrillCellsCache", LookMode.Value);
            Scribe_Collections.Look(ref _building, "validDrillCellsBuilding", LookMode.Value);
            Scribe_Values.Look(ref _scanIndex, "scanIndex", 0);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (_cache == null || _building == null || _scanIndex < 0
                    || _scanIndex > map.cellIndices.NumGridCells)
                {
                    ResetCache();
                }
                else
                {
                    _cache.RemoveAll(c => !c.InBounds(map));
                    _building.RemoveAll(c => !c.InBounds(map));
                }
            }
        }

        public override void MapComponentTick()
        {
            if (map?.Biome == null || !map.Biome.hasBedrock || map.deepResourceGrid == null)
                return;
            if (DMSL_ModSettings.settings?.enableDrillingBargeDeepDrill != true
                || DMSL_ModSettings.settings?.enableDrillingBargeExperimentalWorkLogic != true)
                return;
            if (!MapHasDrillingBarge())
                return;
            if (!DeepResourceGridTrackerComponent.HasAnyDeepResource(map))
            {
                ResetCache();
                return;
            }

            int numCells = map.cellIndices.NumGridCells;
            if (numCells == 0)
                return;

            int remaining = CellsPerTick;
            while (remaining > 0 && _scanIndex < numCells)
            {
                IntVec3 c = map.cellIndices.IndexToCell(_scanIndex);
                _scanIndex++;
                remaining--;

                if (!WorkGiver_DrillingBargeDeepDrill.CanDrillAt(c, map))
                    continue;
                if (!WorkGiver_DrillingBargeDeepDrill.CellHasValuableDeepResource(c, map))
                    continue;
                _building.Add(c);
            }

            if (_scanIndex >= numCells)
            {
                _cache.Clear();
                _cache.AddRange(_building);
                _building.Clear();
                _scanIndex = 0;
            }
        }

        private void ResetCache()
        {
            _cache ??= new List<IntVec3>();
            _building ??= new List<IntVec3>();
            _cache.Clear();
            _building.Clear();
            _scanIndex = 0;
        }

        private bool MapHasDrillingBarge()
        {
            var pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                if (pawns[i].def?.defName == DrillingBargeRaceDefName)
                    return true;
            }
            return false;
        }

        /// <summary>当前缓存的可钻格列表（只读）；派工仅遍历此列表。</summary>
        public IReadOnlyList<IntVec3> GetCachedCells()
        {
            return _cache;
        }

        /// <summary>获取或创建本图的缓存组件；若不存在则创建并加入 map.components，以便参与 MapComponentTick。</summary>
        public static DrillingBargeValidDrillCellsCacheComponent? GetOrCreate(Map map)
        {
            if (map == null)
                return null;
            var comp = map.GetComponent<DrillingBargeValidDrillCellsCacheComponent>();
            if (comp == null)
            {
                comp = new DrillingBargeValidDrillCellsCacheComponent(map);
                map.components.Add(comp);
            }
            return comp;
        }
    }
}
