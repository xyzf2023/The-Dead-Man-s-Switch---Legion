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
            if (!Positive(type.flightSpeed) || !Positive(type.FlightSpeedCellsPerTick)) yield return "flightSpeed 必须为有限正数。";
            if (!Positive(type.drawSize)) yield return "drawSize 必须为有限正数。";
            if (type.renderDelayTicks < 0 || type.soundDelayTicks < 0 || type.selectionIntervalFrames < 0)
                yield return "支援延迟和多目标间隔不能小于 0。";
            if (type.flightPathType == "MultiTarget" && type.selectionPointCount < 1)
                yield return "多目标支援必须至少选择一个目标。";
            if (!string.IsNullOrEmpty(type.startDirection) &&
                !new[] { "random", "north", "south", "east", "west" }.ContainsDirection(type.startDirection))
                yield return "startDirection 配置无效。";
            if (type.effectComps == null) yield break;
            int troopEffects = 0;
            for (int i = 0; i < type.effectComps.Count; i++)
            {
                var props = type.effectComps[i];
                string prefix = "effectComps[" + i + "]: ";
                if (props?.compClass == null) { yield return prefix + "缺少组件类型。"; continue; }
                bool continuous = props.compClass.GetMethod("UpdateDuringFlight",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static) != null;
                if (continuous != (type.flightPathType == "CustomLine"))
                    yield return prefix + "效果接口与 flightPathType 不匹配。";
                if (props is CompProperties_AerialSupportEffect_TroopDrop troops)
                {
                    if (++troopEffects > 1) yield return prefix + "同一支援只允许一个空投兵力效果。";
                    long total = 0;
                    var roster = type.troopDropPawns ?? troops.pawns;
                    if (roster == null || roster.Count == 0)
                        yield return prefix + "空投编成不能为空。";
                    else
                        foreach (var entry in roster)
                        {
                            if (entry?.kind == null || entry.count < 1 || entry.count > 1000)
                                yield return prefix + "空投兵种或人数无效。";
                            else total += entry.count;
                        }
                    if (total > 1000) yield return prefix + "单次空投总人数不能超过 1000。";
                    if (troops.dropIntervalTicks < 1 || troops.dropIntervalTicks > 60000 ||
                        troops.pawnsPerDrop < 2 || troops.pawnsPerDrop > 1000 ||
                        troops.fallDurationTicks < 1 || troops.fallDurationTicks > 6000 ||
                        troops.maxPawnsPerFlight < 2 || troops.maxPawnsPerFlight > 1000 ||
                        troops.flightIntervalTicks < 0 || troops.flightIntervalTicks > 360000)
                        yield return prefix + "空投间隔、下落时间或人数无效；每批人数必须为 2 至 1000。";
                    if (troops.fallingPawnDef?.thingClass == null ||
                        !typeof(PawnAerialDrop).IsAssignableFrom(troops.fallingPawnDef.thingClass))
                        yield return prefix + "空投下降载体必须使用 PawnAerialDrop。";
                    if (!Positive(troops.dropHeight) || !Positive(troops.releaseSideOffset) ||
                        !NonNegative(troops.fallForwardDistance) ||
                        !NonNegative(troops.releaseRearOffset) || !Positive(troops.landingSideOffset) ||
                        !NonNegative(troops.landingScatterRadius) || troops.landingScatterRadius > 20f ||
                        !Positive(troops.landingDustScale))
                        yield return prefix + "空投高度、滑行距离、偏移、落点搜索半径或尘土大小无效。";
                    if (troops.addHediffs == null || troops.addHediffs.Exists(h => h == null))
                        yield return prefix + "空投 Hediff 列表无效。";
                }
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
