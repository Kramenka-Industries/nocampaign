using BepInEx;
using HarmonyLib;
using NoCampaign.Commander;
using UnityEngine;

namespace NoCampaign
{
    /// <summary>Registers the savegame hooks, the in-game save/load UI and the AI commander.</summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class CampaignPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "nocampaign.savegame";
        public const string PluginName = "NO Dynamic Campaign";
        public const string PluginVersion = "0.1.0";

        private Harmony harmony;
        private GameObject commanderObject;

        private void Awake()
        {
            harmony = new Harmony(PluginGuid);
            harmony.PatchAll(typeof(CampaignPlugin).Assembly);
            CommanderTargetPatch.Apply(harmony);
            CommanderFlightPatches.Apply(harmony);
            CommanderSpawnPatch.Apply(harmony);

            CommanderService.Config = new CommanderConfig(Config);
            CommanderHandshake.RegisterCommand();
            CommanderNet.Register();
            commanderObject = new GameObject("NoCampaignCommander");
            DontDestroyOnLoad(commanderObject);
            commanderObject.AddComponent<CommanderRunner>();

            Logger.LogInfo("Savegame hooks and the AI commander installed.");
        }

        private void OnDestroy()
        {
            if (commanderObject != null)
            {
                Destroy(commanderObject);
                commanderObject = null;
            }

            CommanderHandshake.Reset();
            CommanderService.Reset();

            if (harmony != null)
            {
                harmony.UnpatchSelf();
                harmony = null;
            }
        }
    }
}
