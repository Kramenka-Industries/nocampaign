using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// UI-facing pieces: the "Load Savegame" mission group/tab and the in-game Save button.
namespace NoCampaign
{
    /// <summary>Mission list view that shows only User missions with runtime savegame state.</summary>
    public sealed class SaveGameMissionGroup : MissionGroup
    {
        /// <summary>Tab label used in the singleplayer and multiplayer level selection.</summary>
        public const string GroupName = "Load Savegame";

        /// <summary>Shared instance inserted into the mission picker tab bar.</summary>
        public static readonly SaveGameMissionGroup Instance = new SaveGameMissionGroup();

        private SaveGameMissionGroup() : base(GroupName)
        {
        }

        /// <summary>List saved games as ordinary User mission keys.</summary>
        public override IEnumerable<MissionKey> GetMissions()
        {
            return SaveGameStore.ListSaveGames();
        }

        /// <summary>Load the mission JSON through the normal User mission folder.</summary>
        public override bool TryGetJson(MissionKey key, out string json)
        {
            return MissionGroup.User.TryGetJson(key, out json);
        }

        /// <summary>Resolve the mission JSON path through the normal User mission folder.</summary>
        public override bool TryGetFilePath(MissionKey key, out string path)
        {
            return MissionGroup.User.TryGetFilePath(key, out path);
        }

        /// <summary>Savegames have no preview image.</summary>
        public override UniTask<Sprite> GetPreview(string key, CancellationToken token = default(CancellationToken))
        {
            return UniTask.FromResult<Sprite>(null);
        }
    }

    /// <summary>Creates and maintains the runtime savegame UI buttons.</summary>
    public static class SaveGameUI
    {
        private static GameObject saveButtonObject;
        private static Button saveButton;

        /// <summary>Add the "Load Savegame" tab to a mission picker tab bar.</summary>
        public static void AddSaveGameTab(MissionSelectGroupButtons groupButtons)
        {
            if (groupButtons == null) return;
            try
            {
                Button template = Traverse.Create(groupButtons).Field("tabButtonPrefab").GetValue<Button>();
                RectTransform holder = Traverse.Create(groupButtons).Field("buttonHolder").GetValue<RectTransform>();
                MissionSelectPanel panel = Traverse.Create(groupButtons).Field("panel").GetValue<MissionSelectPanel>();
                if (template == null || holder == null || panel == null)
                {
                    Debug.LogWarning("[NoCampaign] Mission picker tab prefab was not found; Load Savegame tab was not added.");
                    return;
                }

                Button button = UnityEngine.Object.Instantiate(template, holder);
                button.name = "LoadSavegameTab";
                OffsetIfNoLayout(button.transform, template.transform, horizontal: true);
                TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>();
                if (label != null) label.text = SaveGameMissionGroup.GroupName;
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(delegate
                {
                    SelectSaveGroup(groupButtons, button, panel);
                });
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] Failed to add Load Savegame tab: " + exception);
            }
        }

        private static void SelectSaveGroup(MissionSelectGroupButtons groupButtons, Button button, MissionSelectPanel panel)
        {
            try
            {
                MethodInfo method = typeof(MissionSelectGroupButtons).GetMethod("TabButtonOnClick", BindingFlags.Instance | BindingFlags.NonPublic);
                if (method != null)
                {
                    method.Invoke(groupButtons, new object[] { button, SaveGameMissionGroup.Instance });
                }
                else
                {
                    panel.SetActiveGroup(SaveGameMissionGroup.Instance);
                }
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] Failed to select Load Savegame tab: " + exception);
            }
        }

        /// <summary>Add the in-game Save Game button to the pause menu.</summary>
        public static void AddSaveButton(LeaderboardMenu menu)
        {
            if (menu == null || saveButtonObject != null) return;
            try
            {
                Button template = Traverse.Create(menu).Field("hideUIButton").GetValue<Button>();
                if (template == null)
                {
                    Debug.LogWarning("[NoCampaign] Pause menu template button was not found; Save Game button was not added.");
                    return;
                }

                saveButtonObject = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
                saveButtonObject.name = "SaveGameButton";
                saveButtonObject.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
                OffsetIfNoLayout(saveButtonObject.transform, template.transform, horizontal: false);

                // Remove any script copied from the template so only our click handler remains.
                JamesFrowen.ScriptableVariables.UI.ButtonController controller =
                    saveButtonObject.GetComponent<JamesFrowen.ScriptableVariables.UI.ButtonController>();
                if (controller != null) UnityEngine.Object.Destroy(controller);

                saveButton = saveButtonObject.GetComponent<Button>();
                if (saveButton == null) saveButton = saveButtonObject.AddComponent<Button>();
                saveButton.onClick.RemoveAllListeners();
                saveButton.onClick.AddListener(OnSaveClicked);

                SetLabel(saveButtonObject, "SAVE GAME");
                UpdateSaveButtonState(menu);
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] Failed to add Save Game button: " + exception);
            }
        }

        /// <summary>Refresh whether the Save Game button is available for the current host.</summary>
        public static void UpdateSaveButtonState(LeaderboardMenu menu)
        {
            if (saveButton == null) return;
            bool canSave = MissionManager.IsRunning
                && MissionManager.CurrentMission != null
                && NetworkManagerNuclearOption.i != null
                && NetworkManagerNuclearOption.i.Server.Active;
            if (menu != null)
            {
                MenuMode mode = Traverse.Create(menu).Field("currentMode").GetValue<MenuMode>();
                if (mode == MenuMode.Join) canSave = false;
            }
            saveButton.interactable = canSave;
            if (saveButtonObject != null && saveButtonObject.activeSelf != canSave)
            {
                saveButtonObject.SetActive(canSave);
            }
        }

        private static void OffsetIfNoLayout(Transform clone, Transform template, bool horizontal)
        {
            try
            {
                if (clone == null || template == null || template.parent == null) return;
                if (template.parent.GetComponent<LayoutGroup>() != null) return;
                RectTransform cloneRect = clone as RectTransform;
                RectTransform templateRect = template as RectTransform;
                if (cloneRect == null || templateRect == null) return;
                Vector2 offset = horizontal
                    ? new Vector2(templateRect.rect.width + 8f, 0f)
                    : new Vector2(0f, -(templateRect.rect.height + 8f));
                cloneRect.anchoredPosition = templateRect.anchoredPosition + offset;
            }
            catch (Exception)
            {
            }
        }

        private static void SetLabel(GameObject root, string text)
        {
            TextMeshProUGUI[] tmpLabels = root.GetComponentsInChildren<TextMeshProUGUI>(true);
            for (int i = 0; i < tmpLabels.Length; i++)
            {
                tmpLabels[i].text = text;
            }
            Text[] labels = root.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i].text = text;
            }
        }

        private static void OnSaveClicked()
        {
            string saveName;
            string error;
            if (SaveGameManager.SaveCurrentGame(out saveName, out error))
            {
                string message = "Game saved: " + SaveGameStore.GetDisplayName(new MissionKey(saveName, MissionGroup.User));
                ShowGameMessage(message);
                ShowMenuTitle(message);
            }
            else
            {
                string message = "Save failed: " + (error ?? "unknown error");
                ShowGameMessage(message);
                ShowMenuTitle(message);
                Debug.LogError("[NoCampaign] Save failed: " + error);
            }
        }

        private static void ShowMenuTitle(string message)
        {
            try
            {
                LeaderboardMenu menu = SceneSingleton<LeaderboardMenu>.i;
                if (menu == null) return;
                TextMeshProUGUI title = Traverse.Create(menu).Field("mainTitleText").GetValue<TextMeshProUGUI>();
                if (title != null) title.text = message;
            }
            catch (Exception)
            {
            }
        }

        private static void ShowGameMessage(string message)
        {
            try
            {
                GameplayUI ui = SceneSingleton<GameplayUI>.i;
                if (ui != null) ui.GameMessage(message);
            }
            catch (Exception)
            {
                Debug.Log(message);
            }
        }

        /// <summary>Reset the cached save button when the gameplay scene is unloaded.</summary>
        public static void ResetSaveButton()
        {
            saveButton = null;
            saveButtonObject = null;
        }
    }
}
