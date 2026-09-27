using System;
using System.Collections.Generic;
using DMS_Legion.GroundSupport.SupportEffects;
using Verse;

namespace DMS_Legion.GroundSupport
{
    internal static class AerialSupportConfigUtility
    {
        private static bool Positive(float value) => value > 0f && !float.IsInfinity(value) && !float.IsNaN(value);
        private static bool NonNegative(float value) => value >= 0f && !float.IsInfinity(value) && !float.IsNaN(value);

        public static IEnumerable<string> Errors(AerialSupportTypeDef type)
        {
            if (type.replacementSupportType != null)
            {
                if (type.replacementSupportType == type || type.replacementSupportType.replacementSupportType != null)
                    yield return "replacementSupportType 必须指向无替换配置的其他支援类型。";
                else
                    foreach (string error in Errors(type.replacementSupportType)) yield return error;
                yield break;
            }
            if (type.flightPathType != "Normal" && type.flightPathType != "CustomLine" && type.flightPathType != "MultiTarget")
                yield return "flightPathType 必须为 Normal、CustomLine 或 MultiTarget。";
            if (!Positive(type.flightSpeed)) yield return "flightSpeed 必须为有限正数。";
            if (!Positive(type.drawSize)) yield return "drawSize 必须为有限正数。";
            if (type.renderDelayTicks < 0 || type.soundDelayTicks < 0 || type.selectionIntervalFrames < 0)
                yield return "支援延迟和多目标间隔不能小于 0。";
            if (type.flightPathType == "MultiTarget" && type.selectionPointCount < 1)
                yield return "多目标支援必须至少选择一个目标。";
            if (!string.IsNullOrEmpty(type.startDirection) &&
                !new[] { "random", "north", "south", "east", "west" }.ContainsDirection(type.startDirection))
                yield return "startDirection 配置无效。";
            if (type.effectComps == null) yield break;
            for (int i = 0; i < type.effectComps.Count; i++)
            {
                var props = type.effectComps[i];
                string prefix = "effectComps[" + i + "]: ";
                if (props?.compClass == null) { yield return prefix + "缺少组件类型。"; continue; }
                bool continuous = props.compClass.GetMethod("UpdateDuringFlight",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static) != null;
                if (continuous != (type.flightPathType == "CustomLine"))
                    yield return prefix + "效果接口与 flightPathType 不匹配。";
                if (props is CompProperties_AerialSupportEffect_Bombing bombing &&
                    (bombing.explosionCount < 1 || bombing.explosionsPerTick < 1 ||
                     !Positive(bombing.explosionRadius) || !NonNegative(bombing.targetAreaRadius) ||
                     !NonNegative(bombing.explosionIntervalSeconds)))
                    yield return prefix + "轰炸次数、半径或间隔无效。";
                if (props is CompProperties_AerialSupportEffect_CustomLineBombing line &&
                    (line.explosionCount < 1 || !Positive(line.explosionRadius)))
                    yield return prefix + "航线轰炸次数或半径无效。";
                if (props is CompProperties_AerialSupportEffect_CustomLineBulletFire bullets &&
                    (bullets.bulletCount < 1 || bullets.bulletsPerShot < 1 || !Positive(bullets.fireInterval) ||
                     !Positive(bullets.bulletRange) || !NonNegative(bullets.bulletSpacing) ||
                     bullets.bulletThingDef?.thingClass == null ||
                     !typeof(Projectile).IsAssignableFrom(bullets.bulletThingDef.thingClass)))
                    yield return prefix + "扫射次数、间隔、射程或原版弹体配置无效。";
                if (props is CompProperties_AerialSupportEffect_EmpRipple emp &&
                    (!Positive(emp.maxRadius) || !Positive(emp.expandSpeedCellsPerTick)))
                    yield return prefix + "EMP 波纹半径和扩散速度必须为有限正数。";
                if (props is CompProperties_AerialSupportEffect_NuclearShockwave nuclear &&
                    (!Positive(nuclear.maxRadius) || !Positive(nuclear.expandSpeedCellsPerTick)))
                    yield return prefix + "冲击波半径和扩散速度必须为有限正数。";
                if (props is CompProperties_AerialSupportEffect_FirefoamRipple foam &&
                    (!Positive(foam.maxRadius) || !Positive(foam.expandSpeedCellsPerTick)))
                    yield return prefix + "消防泡沫半径和扩散速度必须为有限正数。";
            }
        }

        private static bool ContainsDirection(this string[] options, string? value)
        {
            foreach (string option in options)
                if (string.Equals(option, value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
