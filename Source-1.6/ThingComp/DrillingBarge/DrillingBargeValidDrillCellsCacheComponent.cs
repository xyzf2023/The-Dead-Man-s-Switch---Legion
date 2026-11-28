using Verse;

namespace DMS_Legion
{
    /// <summary>供旧存档按类型还原已停用的实验组件。新地图不创建它，旧扫描进度也无需读取。</summary>
    public class DrillingBargeValidDrillCellsCacheComponent : CustomMapComponent
    {
        public DrillingBargeValidDrillCellsCacheComponent(Map map) : base(map)
        {
        }
    }
}
