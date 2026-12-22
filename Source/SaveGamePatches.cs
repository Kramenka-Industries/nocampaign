using HarmonyLib;
using NuclearOption.SavedMission;
using NuclearOption.UI;

// Harmony hooks that connect the savegame manager and UI pieces to the game.
namespace NoCampaign
{
    [HarmonyPatch(typeof(MissionManager), nameof(MissionManager.SetMission))]
    internal static class MissionSetPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Mission __0)
        {
            SaveGameManager.OnMissionSet(__0);
        }
    }

    [HarmonyPatch(typeof(MissionManager), nameof(MissionManager.StartMission))]
    internal static class MissionStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            SaveGameManager.OnMissionStarted();
        }
    }

    [HarmonyPatch(typeof(MissionManager), "get_MissionTime")]
    internal static class MissionTimePatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref float __result)
        {
            if (GameManager.gameState == GameState.SinglePlayer)
            {
                __result += SaveGameManager.SinglePlayerMissionTimeOffset;
            }
        }
    }

    /// <summary>
    /// A player-controlled aircraft is queued by the spawner at mission start and spawned only when a player takes
    /// it. Its saved runtime state (velocity, damage, ammo) is applied here as soon as it spawns.
    /// </summary>
    [HarmonyPatch(typeof(Spawner), nameof(Spawner.TrySpawnPlayerControlled))]
    internal static class PlayerAircraftSpawnPatch
    {
        [HarmonyPostfix]
        private static void Postfix(bool __result, object[] __args)
        {
            if (!__result || __args == null || __args.Length < 2) return;
            SaveGameManager.ApplyLateSpawnedUnit(__args[1] as Aircraft);
        }
    }

    [HarmonyPatch(typeof(MissionSelectGroupButtons), "Awake")]
    internal static class MissionSelectGroupButtonsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MissionSelectGroupButtons __instance)
        {
            SaveGameUI.AddSaveGameTab(__instance);
        }
    }

    [HarmonyPatch(typeof(MissionPicker), "Start")]
    internal static class MissionPickerStartPatch
    {
        [HarmonyPostfix]
        private static void Postfix(MissionPicker __instance)
        {
            SaveGameUI.AddDeleteButton(__instance);
        }
    }

    [HarmonyPatch(typeof(LeaderboardMenu), "Awake")]
    internal static class LeaderboardMenuAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(LeaderboardMenu __instance)
        {
            SaveGameUI.AddSaveButton(__instance);
        }
    }

    [HarmonyPatch(typeof(LeaderboardMenu), nameof(LeaderboardMenu.Open))]
    internal static class LeaderboardMenuOpenPatch
    {
        [HarmonyPostfix]
        private static void Postfix(LeaderboardMenu __instance)
        {
            SaveGameUI.UpdateSaveButtonState(__instance);
        }
    }

    [HarmonyPatch(typeof(LeaderboardMenu), "OnDestroy")]
    internal static class LeaderboardMenuDestroyPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            SaveGameUI.ResetSaveButton();
        }
    }
}
