using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;
using DMS_Legion.GroundSupport;

namespace DMS_Legion
{
    /// <summary>
    /// 空中支援能力效果组件 - 处理完整流程
    /// </summary>
    public class CompAbilityEffect_AerialSupport : CompAbilityEffect
    {
        /// <summary>
        /// 获取空中支援渲染器组件
        /// </summary>
        private AerialSupportRenderer? AerialSupportRenderer
        {
            get
            {
                return parent.pawn?.Map?.GetComponent<AerialSupportRenderer>();
            }
        }

        public override bool Valid(LocalTargetInfo target, bool throwMessages = false)
        {
            // 不需要目标，总是返回 true
            return true;
        }

        public override bool CanApplyOn(LocalTargetInfo target, LocalTargetInfo dest)
        {
            // 不需要目标，即使 target 是 Invalid 也可以应用
            return true;
        }

        public override void Apply(LocalTargetInfo target, LocalTargetInfo dest)
        {
            var renderer = AerialSupportRenderer;
            if (renderer == null)
                return;

            ShowAerialSupportMenu();
        }

        /// <summary>
        /// 显示空中支援类型选择菜单
        /// </summary>
        private void ShowAerialSupportMenu()
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>();

            // 获取所有可用的空中支援类型
            var configured = ((CompProperties_AerialSupport)props).supportedSupportTypes;
            var supportTypes = DefDatabase<AerialSupportTypeDef>.AllDefsListForReading
                .Where(type => configured.Count == 0 || configured.Contains(type.defName));

            foreach (var supportType in supportTypes)
            {
                // 创建菜单选项
                FloatMenuOption option = new FloatMenuOption(
                    supportType.label,
                    () => SelectAerialSupportType(supportType)
                );

                options.Add(option);
            }

            if (options.Count > 0)
            {
                Find.WindowStack.Add(new FloatMenu(options));
            }
        }

        /// <summary>
        /// 选择空中支援类型
        /// </summary>
        private void SelectAerialSupportType(AerialSupportTypeDef supportType)
        {
            AerialSupportCoordinator.Instance?.StartSelectionJob(parent.pawn, supportType);
        }

        /// <summary>
        /// 检查能力是否可以被使用
        /// </summary>
        public override bool GizmoDisabled(out string? reason)
        {
            if (base.GizmoDisabled(out reason))
            {
                return true;
            }

            // 能力总是可用
            reason = null;
            return false;
        }
    }
}
