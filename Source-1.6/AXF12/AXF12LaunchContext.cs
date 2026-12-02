using System.Collections.Generic;
using Verse;

namespace DMS_Legion.AXF12
{
    public static class AXF12LaunchContext
    {
        public static string? AllowedDefName;
        public static HashSet<IThingHolder>? AllowedHolders;
        public static bool ReconFuelMultiplierActive;
        public static float ReconFuelMultiplier = 1f;
        public static bool CustomFuelCostActive;
        public static float CustomFuelCost = 0f;

        public static void Reset()
        {
            AllowedDefName = null;
            AllowedHolders = null;
            ReconFuelMultiplierActive = false;
            ReconFuelMultiplier = 1f;
            CustomFuelCostActive = false;
            CustomFuelCost = 0f;
        }
    }
}
