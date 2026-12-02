using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 能力扩展：配置吟唱时长及完成后切换的健康状态。
    /// </summary>
    public class AbilityExtension_ChannelingToggle : DefModExtension
    {
        public int chantTicks = 600; // 默认10秒
        public HediffDef? hediffOnComplete;

        public static AbilityExtension_ChannelingToggle? Get(Def? def)
        {
            return def?.GetModExtension<AbilityExtension_ChannelingToggle>();
        }
    }
}

