using HarmonyLib;
using Verse;
using UnityEngine;

namespace DMS_Legion
{
    /// <summary>
    /// 骑士长枪持握时按 XML 的最终角度、镜像和偏移绘制。
    /// 只替换持握入口；攻击瞄准继续使用原版 equippedAngleOffset。
    /// </summary>
    [HarmonyPatch(typeof(PawnRenderUtility), nameof(PawnRenderUtility.DrawCarriedWeapon))]
    public static class Patch_DrawCarriedWeapon
    {
        // 与原版 PawnRenderUtility 一致的持握位置偏移（原版为 private，此处复制以便自定义绘制）
        private static readonly Vector3 EqLocNorth = new Vector3(0f, 0f, -0.11f);
        private static readonly Vector3 EqLocEast = new Vector3(0.22f, 0f, -0.22f);
        private static readonly Vector3 EqLocSouth = new Vector3(0f, 0f, -0.22f);
        private static readonly Vector3 EqLocWest = new Vector3(-0.22f, 0f, -0.22f);

        [HarmonyPrefix]
        public static bool Prefix(ThingWithComps? weapon, Vector3 drawPos, Rot4 facing, float equipmentDrawDistanceFactor)
        {
            if (weapon == null)
                return true;
            CompLanceDrawRotation? comp = weapon.GetComp<CompLanceDrawRotation>();
            if (comp == null)
                return true; // 非长枪：走原版

            CompProperties_LanceDrawRotation props = comp.Props;
            Vector3 loc = drawPos + EquipmentDrawOffset(facing, equipmentDrawDistanceFactor);
            float angle;
            bool flip;
            if (facing == Rot4.East)
            {
                loc.x += props.eastDrawOffsetX;
                loc.z += props.eastDrawOffsetZ;
                angle = props.eastRotationOffset;
                flip = props.eastFlip;
            }
            else if (facing == Rot4.West)
            {
                loc.x += props.westDrawOffsetX;
                loc.z += props.westDrawOffsetZ;
                angle = props.westRotationOffset;
                flip = props.westFlip;
            }
            else if (facing == Rot4.South)
            {
                loc.x += props.southDrawOffsetX;
                loc.z += props.southDrawOffsetZ;
                angle = props.southRotationOffset;
                flip = props.southFlip;
            }
            else
            {
                loc.x += props.northDrawOffsetX;
                loc.z += props.northDrawOffsetZ;
                angle = props.northRotationOffset;
                flip = props.northFlip;
            }
            DrawWeaponMesh(weapon, loc, angle, flip);
            return false; // 已自定义绘制，跳过原版
        }

        private static Vector3 EquipmentDrawOffset(Rot4 facing, float factor)
        {
            switch (facing.AsInt)
            {
                case 0: return EqLocNorth * factor;
                case 1: return EqLocEast * factor;
                case 2: return EqLocSouth * factor;
                case 3: return EqLocWest * factor;
                default: return EqLocSouth * factor;
            }
        }

        private static void DrawWeaponMesh(Thing eq, Vector3 drawLoc, float angleDeg, bool flip)
        {
            Mesh mesh = flip ? MeshPool.plane10Flip : MeshPool.plane10;

            Material mat = eq.Graphic is Graphic_StackCount gsc
                ? gsc.SubGraphicForStackCount(1, eq.def).MatSingleFor(eq)
                : eq.Graphic.MatSingleFor(eq);
            Vector3 scale = new Vector3(eq.Graphic.drawSize.x, 0f, eq.Graphic.drawSize.y);
            Matrix4x4 m = Matrix4x4.TRS(drawLoc, Quaternion.AngleAxis(angleDeg, Vector3.up), scale);
            Graphics.DrawMesh(mesh, m, mat, 0);
        }
    }
}
