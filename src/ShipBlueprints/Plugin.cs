using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace ShipBlueprints
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    // Load after Shipyard Expansion when it is present, so its sails and parts already exist.
    [BepInDependency(Compat.ModDetect.ShipyardExpansionGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.diamondminer99.shipblueprints";
        public const string PluginName = "Ship Blueprints";
        // BepInEx 5 parses this as a strict System.Version. A suffix such as "-alpha" makes the
        // chainloader skip the plugin.
        public const string PluginVersion = "0.1.0";

        public static Plugin Instance { get; private set; }
        public static ManualLogSource Log { get; private set; }

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            Settings.Bind(Config);
            ApplyPatches();
            gameObject.AddComponent<UI.BlueprintPanel>();

            Log.LogInfo($"{PluginName} v{PluginVersion} loaded. Blueprints are stored in {Data.BlueprintStore.Root}");
        }

        // Start, not Awake: the chainloader roster is only complete once every plugin's Awake has run.
        private void Start()
        {
            Compat.ModDetect.Init();
        }

        /// <summary>
        /// Applies each patch class on its own, so one target that fails to match costs one feature
        /// instead of every patch after it.
        /// </summary>
        private static void ApplyPatches()
        {
            var harmony = new Harmony(PluginGuid);
            int applied = 0, failed = 0;

            foreach (Type type in typeof(Plugin).Assembly.GetTypes())
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                    applied++;
                }
                catch (Exception e)
                {
                    failed++;
                    Log.LogWarning($"[Init] patch '{type.FullName}' did not apply: {e.Message}");
                }
            }

            Log.LogInfo($"[Init] {applied} patch(es) applied, {failed} failed.");
        }
    }
}
