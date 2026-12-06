#nullable disable
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace SolarExpanseFasterCargoPlanner
{
    [BepInPlugin(PluginGuid, "Faster Cargo Planner", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal const string PluginGuid = "com.mod.solarexpanse.fastercargoplanner";

        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> ReuseRows;
        internal static ConfigEntry<bool> LogTimings;

        void Awake()
        {
            Log = base.Logger;

            ReuseRows = Config.Bind("General", "ReuseCargoRows", true,
                "When a cargo edit (the + / shift+ module buttons, module removal, drag-and-drop) refreshes " +
                "the mission planner's cargo list, keep the rows that did not change instead of destroying " +
                "and rebuilding every row. Turn off to get the game's original behaviour for comparison.");

            LogTimings = Config.Bind("Diagnostics", "LogTimings", false,
                "Log how long each cargo-list refresh takes, how many rows it kept and how many it built.");

            new Harmony(PluginGuid).PatchAll();
            Log.LogInfo("FasterCargoPlanner loaded");
        }
    }
}
