using System.Collections.Generic;
using Verse;

namespace DMS_Legion.GroundSupport
{
    /// <summary>现有援军事件的飞机编组表；每项引用独立空中支援定义。</summary>
    public sealed class AerialTroopSupportExtension : DefModExtension
    {
        public List<AerialTroopSupportWave> waves = new List<AerialTroopSupportWave>();
    }

    public sealed class AerialTroopSupportWave
    {
        public AerialSupportTypeDef supportType = null!;
        // 重复调用次数；支援 Def 的人数是每次调用的人数。
        public int count = 1;
        public bool medical;
    }
}
