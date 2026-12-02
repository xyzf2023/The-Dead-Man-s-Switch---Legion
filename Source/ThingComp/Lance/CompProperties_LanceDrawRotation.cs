using Verse;

namespace DMS_Legion
{
    /// <summary>
    /// 骑士长枪持握绘制参数：各朝向独立指定最终世界旋转角与是否镜像。
    /// </summary>
    public class CompProperties_LanceDrawRotation : CompProperties
    {
        /// <summary>面向 South 时的最终旋转角，不再根据角度隐式翻转贴图。</summary>
        public float southRotationOffset = 90f;

        /// <summary>面向 North 时的最终旋转角。</summary>
        public float northRotationOffset = 90f;

        public float eastRotationOffset = 0f;
        public float westRotationOffset = 2f;
        public bool southFlip = true;
        public bool northFlip = false;
        public bool eastFlip = false;
        public bool westFlip = true;

        /// <summary>面向 East 时的绘制位置偏移 X（世界单位，正值=向右）。默认 0。</summary>
        public float eastDrawOffsetX = 0f;

        /// <summary>面向 East 时的绘制位置偏移 Z（世界单位）。默认 0。</summary>
        public float eastDrawOffsetZ = 0f;

        /// <summary>面向 West 时的绘制位置偏移 X（世界单位，XML 中可用负值向左）。默认 0。</summary>
        public float westDrawOffsetX = 0f;

        /// <summary>面向 West 时的绘制位置偏移 Z（世界单位）。默认 0。</summary>
        public float westDrawOffsetZ = 0f;

        /// <summary>面向 South 时的绘制位置偏移 X（世界单位）。默认 0。</summary>
        public float southDrawOffsetX = 0f;

        /// <summary>面向 South 时的绘制位置偏移 Z（世界单位）。默认 0。</summary>
        public float southDrawOffsetZ = 0f;

        /// <summary>面向 North 时的绘制位置偏移 X（世界单位）。默认 0。</summary>
        public float northDrawOffsetX = 0f;

        /// <summary>面向 North 时的绘制位置偏移 Z（世界单位）。默认 0。</summary>
        public float northDrawOffsetZ = 0f;

        public CompProperties_LanceDrawRotation()
        {
            compClass = typeof(CompLanceDrawRotation);
        }
    }
}
