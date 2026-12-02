// ============================================================================
// 文件：CompProperties_GiftFromArmyIncident.cs
// 说明：来自武装殖民舰队馈赠事件的 XML 可配置属性
// ============================================================================

using System.Collections.Generic;
using Verse;

namespace DMS_Legion.Incidents.GiftFromArmy
{
    /// <summary>
    /// 来自武装殖民舰队馈赠事件的扩展属性，从 IncidentDef 的 modExtensions 读取。
    /// 根据与 Army 的好感计算赠送总价值，在允许的物品 def 中随机分配生成。
    /// </summary>
    public class CompProperties_GiftFromArmyIncident : DefModExtension
    {
        /// <summary>
        /// 可生成物品的 ThingDef defName 列表
        /// </summary>
        public List<string> thingDefNames = new List<string>();

        /// <summary>
        /// 旧版字段，仅保留以兼容其他模组的 XML；礼物价值改由设置决定。
        /// </summary>
        public int valuePerGoodwill = 5;

        /// <summary>
        /// 旧版字段，仅保留以兼容其他模组的 XML；礼物价值不再设置上限。
        /// </summary>
        public int maxTotalValue = 500;
    }
}
