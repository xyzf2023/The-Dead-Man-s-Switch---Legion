using HarmonyLib;
using RimWorld;
using Verse;

namespace DMS_Legion
{
    public sealed class CompExplosionOnProjectileDetonation : CompExplosive
    {
        protected override bool CanEverExplodeFromDamage => false;

        internal void DetonateAfterPrimary(Map map)
        {
            // 主爆炸已销毁炮弹，仍用原地图和组件配置结算二段爆炸。
            Detonate(map, ignoreUnspawned: true);
        }
    }

    [HarmonyPatch(typeof(Projectile_Explosive), "Explode")]
    internal static class ProjectileExplosive_DetonationPatch
    {
        private static void Prefix(Projectile_Explosive __instance, out Map? __state)
        {
            __state = __instance.Map;
        }

        private static void Postfix(Projectile_Explosive __instance, Map? __state, bool __runOriginal)
        {
            if (__runOriginal && __state != null)
            {
                __instance.GetComp<CompExplosionOnProjectileDetonation>()?.DetonateAfterPrimary(__state);
            }
        }
    }
}
