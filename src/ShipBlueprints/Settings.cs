using BepInEx.Configuration;

namespace ShipBlueprints
{
    internal static class Settings
    {
        public static ConfigEntry<bool> SaveThumbnails;
        public static ConfigEntry<bool> YardSailsOnly;
        public static ConfigEntry<bool> YardColorsOnly;
        public static ConfigEntry<float> ButtonOffsetX;
        public static ConfigEntry<float> ButtonOffsetY;

        public static void Bind(ConfigFile config)
        {
            SaveThumbnails = config.Bind("1. Blueprints", "SaveThumbnails", true,
                "Save a picture of the boat next to each blueprint and show it in the list.");

            YardSailsOnly = config.Bind("2. Loading", "YardSailsOnly", true,
                "Only order sails this shipyard sells. Sails already on the boat are kept either way. "
                + "Turn off if another mod lets a yard sell sails without adding them to its sail list.");

            YardColorsOnly = config.Bind("2. Loading", "YardColorsOnly", true,
                "Only use sail and paint colors this shipyard offers. A sail in another color gets the yard's first color, "
                + "and paint in another color is left as it is. Ignored when All Sail Colors is installed.");

            ButtonOffsetX = config.Bind("3. Button", "FromExitX", 1.1f,
                "Horizontal position of the Blueprints button, in button widths from the Exit shipyard button. "
                + "Negative is left. Takes effect the next time the game starts.");

            ButtonOffsetY = config.Bind("3. Button", "FromExitY", 0f,
                "Vertical position of the Blueprints button, in button heights from the Exit shipyard button. "
                + "Negative is down. Takes effect the next time the game starts.");
        }
    }
}
