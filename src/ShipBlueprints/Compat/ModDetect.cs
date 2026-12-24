using System;
using BepInEx.Bootstrap;

namespace ShipBlueprints.Compat
{
    /// <summary>Presence checks through the chainloader, so no mod here is a hard reference.</summary>
    internal static class ModDetect
    {
        public const string ShipyardExpansionGuid = "com.nandbrew.shipyardexpansion";

        /// <summary>
        /// Shipyard Expansion checks for this GUID to decide which sail texture button to show
        /// (ShipyardUIPatches.AwakePatch), so it is taken to mean every sail color is on offer.
        /// </summary>
        public const string AllSailColorsGuid = "net.lilith.allsailcolors";

        public static bool ShipyardExpansionInstalled { get; private set; }
        public static string ShipyardExpansionVersion { get; private set; } = "";
        public static bool AllSailColorsInstalled { get; private set; }

        public static void Init()
        {
            try
            {
                var infos = Chainloader.PluginInfos;

                if (infos.TryGetValue(ShipyardExpansionGuid, out var se) && se != null)
                {
                    ShipyardExpansionInstalled = true;
                    ShipyardExpansionVersion = se.Metadata?.Version?.ToString() ?? "unknown";
                }

                AllSailColorsInstalled = infos.ContainsKey(AllSailColorsGuid);

                Plugin.Log.LogInfo("[Compat] Shipyard Expansion: "
                    + (ShipyardExpansionInstalled ? "v" + ShipyardExpansionVersion : "not installed")
                    + "; All Sail Colors: " + (AllSailColorsInstalled ? "installed" : "not installed"));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Compat] mod detection failed; continuing without it. " + e.Message);
            }
        }
    }
}
