using BepInEx;
using HarmonyLib;

namespace NoCampaign
{
    /// <summary>Registers the savegame hooks and the in-game save/load UI.</summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class CampaignPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "nocampaign.savegame";
        public const string PluginName = "NO Dynamic Campaign - Save/Load";
        public const string PluginVersion = "0.1.0";

        private Harmony harmony;

        private void Awake()
        {
            harmony = new Harmony(PluginGuid);
            harmony.PatchAll(typeof(CampaignPlugin).Assembly);
            Logger.LogInfo("Savegame hooks installed.");
        }

        private void OnDestroy()
        {
            if (harmony != null)
            {
                harmony.UnpatchSelf();
                harmony = null;
            }
        }
    }
}
