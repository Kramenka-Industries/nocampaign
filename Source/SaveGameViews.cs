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
        private static GameObject deleteConfirmRoot;
        private static MissionPicker deleteDialogPicker;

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

        /// <summary>Add the Delete Savegame button to the mission picker.</summary>
        public static void AddDeleteButton(MissionPicker picker)
        {
            if (picker == null) return;
            try
            {
                Button template = Traverse.Create(picker).Field("openUserFolder").GetValue<Button>();
                if (template == null) template = Traverse.Create(picker).Field("confirmButton").GetValue<Button>();
                if (template == null) template = Traverse.Create(picker).Field("closeFailed").GetValue<Button>();
                if (template == null)
                {
                    Debug.LogWarning("[NoCampaign] Mission picker button template was not found; Delete Savegame button was not added.");
                    return;
                }

                Transform parent = template.transform.parent ?? picker.transform;
                if (parent.Find("DeleteSavegameButton") != null) return;

                GameObject buttonObject = UnityEngine.Object.Instantiate(template.gameObject, parent);
                buttonObject.name = "DeleteSavegameButton";
                buttonObject.SetActive(true);
                buttonObject.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
                PlaceDeleteButton(buttonObject.transform, template.transform);

                JamesFrowen.ScriptableVariables.UI.ButtonController controller =
                    buttonObject.GetComponent<JamesFrowen.ScriptableVariables.UI.ButtonController>();
                if (controller != null) UnityEngine.Object.Destroy(controller);

                Button button = buttonObject.GetComponent<Button>();
                if (button == null) button = buttonObject.AddComponent<Button>();
                button.onClick.RemoveAllListeners();
                button.interactable = false;
                if (button.targetGraphic != null) button.targetGraphic.raycastTarget = true;
                SetLabel(buttonObject, "DELETE SAVEGAME");

                SaveGameDeleteButton behavior = buttonObject.GetComponent<SaveGameDeleteButton>();
                if (behavior == null) behavior = buttonObject.AddComponent<SaveGameDeleteButton>();
                behavior.Initialize(picker, button);
                Debug.Log("[NoCampaign] Delete Savegame button added to mission picker.");
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] Failed to add Delete Savegame button: " + exception);
            }
        }

        /// <summary>Whether a selected mission key points at a deletable savegame.</summary>
        public static bool IsDeletableKey(MissionKey key)
        {
            if (!key.IsValid()) return false;
            MissionGroup group = key.Group;
            bool userGroup = group == MissionGroup.User
                || group == SaveGameMissionGroup.Instance
                || (group != null && group.Name == SaveGameMissionGroup.GroupName);
            if (!userGroup) return false;
            return SaveGameStore.HasSaveState(key.Name);
        }

        /// <summary>Show the confirmation dialog for deleting a savegame.</summary>
        public static void ShowDeleteConfirmDialog(MissionPicker picker, MissionKey key)
        {
            if (picker == null) picker = SceneSingleton<MissionPicker>.i;
            if (picker == null) return;
            CloseDeleteConfirmDialog();
            deleteDialogPicker = picker;
            string saveName = key.Name;
            try
            {
                Canvas canvas = picker.GetComponentInParent<Canvas>();
                if (canvas == null) canvas = picker.GetComponentInChildren<Canvas>(true);
                if (canvas == null) canvas = UnityEngine.Object.FindAnyObjectByType<Canvas>();
                if (canvas == null)
                {
                    Debug.LogError("[NoCampaign] No canvas was found for the delete confirmation dialog.");
                    return;
                }
                // Use the picker's own canvas so the dialog shares its sorting context.
                Transform parent = canvas.transform;
                bool hasRaycaster = canvas.GetComponentInParent<GraphicRaycaster>() != null ||
                    canvas.GetComponentInChildren<GraphicRaycaster>() != null;
                if (!hasRaycaster) canvas.gameObject.AddComponent<GraphicRaycaster>();

                deleteConfirmRoot = new GameObject("DeleteSavegameDialog", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform rootRect = deleteConfirmRoot.GetComponent<RectTransform>();
                rootRect.SetParent(parent, false);
                rootRect.anchorMin = Vector2.zero;
                rootRect.anchorMax = Vector2.one;
                rootRect.offsetMin = Vector2.zero;
                rootRect.offsetMax = Vector2.zero;
                rootRect.localScale = Vector3.one;
                CanvasGroup group = deleteConfirmRoot.AddComponent<CanvasGroup>();
                group.interactable = true;
                group.blocksRaycasts = true;
                group.alpha = 1f;
                Image dim = deleteConfirmRoot.GetComponent<Image>();
                dim.color = new Color(0f, 0f, 0f, 0.75f);
                dim.raycastTarget = true;

                GameObject panel = new GameObject("Panel", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                RectTransform panelRect = panel.GetComponent<RectTransform>();
                panelRect.SetParent(deleteConfirmRoot.transform, false);
                panelRect.anchorMin = new Vector2(0.5f, 0.5f);
                panelRect.anchorMax = new Vector2(0.5f, 0.5f);
                panelRect.pivot = new Vector2(0.5f, 0.5f);
                panelRect.sizeDelta = new Vector2(560f, 240f);
                panelRect.anchoredPosition = Vector2.zero;
                panelRect.localScale = Vector3.one;
                Image panelImage = panel.GetComponent<Image>();
                panelImage.color = new Color(0.11f, 0.13f, 0.17f, 0.98f);
                panelImage.raycastTarget = true;

                TextMeshProUGUI templateText = Traverse.Create(picker).Field("missionDescription").GetValue<TextMeshProUGUI>();
                TextMeshProUGUI message;
                if (templateText != null)
                {
                    GameObject textObject = UnityEngine.Object.Instantiate(templateText.gameObject, panel.transform);
                    textObject.name = "Message";
                    textObject.SetActive(true);
                    message = textObject.GetComponent<TextMeshProUGUI>();
                }
                else
                {
                    GameObject textObject = new GameObject("Message", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                    textObject.transform.SetParent(panel.transform, false);
                    message = textObject.GetComponent<TextMeshProUGUI>();
                }
                if (message != null)
                {
                    RemoveLayoutDrivers(message.gameObject);
                    RectTransform messageRect = message.rectTransform;
                    messageRect.anchorMin = new Vector2(0f, 0f);
                    messageRect.anchorMax = new Vector2(1f, 1f);
                    messageRect.offsetMin = new Vector2(24f, 96f);
                    messageRect.offsetMax = new Vector2(-24f, -24f);
                    messageRect.localScale = Vector3.one;
                    Color normalColor = Traverse.Create(picker).Field("normalColor").GetValue<Color>();
                    message.color = normalColor.a > 0f ? normalColor : Color.white;
                    message.alignment = TextAlignmentOptions.Center;
                    message.enableAutoSizing = true;
                    message.fontSizeMin = 14f;
                    message.fontSizeMax = 32f;
                    message.richText = false;
                    message.raycastTarget = false;
                    message.text = "Are you sure you want to delete\n" + saveName + "?";
                }

                Button templateButton = Traverse.Create(picker).Field("confirmButton").GetValue<Button>();
                CreateDialogButton(templateButton, panel.transform, "DELETE", new Vector2(-120f, 54f), delegate
                {
                    ConfirmDelete(saveName);
                });
                CreateDialogButton(templateButton, panel.transform, "CANCEL", new Vector2(120f, 54f), CloseDeleteConfirmDialog);

                deleteConfirmRoot.transform.SetAsLastSibling();
                Debug.Log("[NoCampaign] Delete confirmation dialog opened for '" + saveName + "'.");
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] Failed to show delete confirmation dialog: " + exception);
                CloseDeleteConfirmDialog();
            }
        }

        private static Button CreateDialogButton(Button template, Transform parent, string label, Vector2 anchoredPosition, Action onClick)
        {
            Button button;
            if (template != null)
            {
                GameObject clone = UnityEngine.Object.Instantiate(template.gameObject, parent);
                clone.name = "DialogButton_" + label;
                clone.SetActive(true);
                JamesFrowen.ScriptableVariables.UI.ButtonController controller =
                    clone.GetComponent<JamesFrowen.ScriptableVariables.UI.ButtonController>();
                if (controller != null) UnityEngine.Object.Destroy(controller);
                button = clone.GetComponent<Button>();
            }
            else
            {
                GameObject clone = new GameObject("DialogButton_" + label, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                clone.transform.SetParent(parent, false);
                Image image = clone.GetComponent<Image>();
                if (image != null) image.color = new Color(0.2f, 0.24f, 0.32f, 1f);
                button = clone.GetComponent<Button>();
            }
            if (button == null) return null;

            RemoveLayoutDrivers(button.gameObject);
            button.interactable = true;
            if (button.targetGraphic != null) button.targetGraphic.raycastTarget = true;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(delegate
            {
                if (onClick != null) onClick();
            });
            RectTransform rect = button.transform as RectTransform;
            if (rect != null)
            {
                rect.anchorMin = new Vector2(0.5f, 0f);
                rect.anchorMax = new Vector2(0.5f, 0f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(200f, 54f);
                rect.anchoredPosition = anchoredPosition;
                rect.localScale = Vector3.one;
            }
            SetLabel(button.gameObject, label);
            return button;
        }

        private static void RemoveLayoutDrivers(GameObject target)
        {
            if (target == null) return;
            LayoutElement layoutElement = target.GetComponent<LayoutElement>();
            if (layoutElement != null) UnityEngine.Object.Destroy(layoutElement);
            ContentSizeFitter sizeFitter = target.GetComponent<ContentSizeFitter>();
            if (sizeFitter != null) UnityEngine.Object.Destroy(sizeFitter);
        }

        private static void ConfirmDelete(string saveName)
        {
            MissionPicker picker = deleteDialogPicker;
            CloseDeleteConfirmDialog();
            string error;
            if (!SaveGameStore.DeleteSaveGame(saveName, out error))
            {
                ShowPickerError(picker, error ?? "Could not delete savegame.");
                return;
            }
            RefreshAfterDelete(picker);
        }

        private static void RefreshAfterDelete(MissionPicker picker)
        {
            if (picker == null) picker = SceneSingleton<MissionPicker>.i;
            if (picker == null) return;
            try
            {
                MissionSelectPanel panel = Traverse.Create(picker).Field("missionSelect").GetValue<MissionSelectPanel>();
                if (panel == null) return;
                MissionGroup activeGroup = Traverse.Create(panel).Field("activeGroup").GetValue<MissionGroup>();
                if (activeGroup == null) activeGroup = SaveGameMissionGroup.Instance;
                panel.SetActiveGroup(activeGroup);

                MissionKey next = default(MissionKey);
                bool found = false;
                foreach (MissionKey key in activeGroup.GetMissions())
                {
                    MissionQuickLoad quickLoad;
                    string error;
                    if (MissionSaveLoad.QuickLoadOne(key, out quickLoad, out error))
                    {
                        next = key;
                        found = true;
                        break;
                    }
                }
                panel.SetSelectedMission(found ? next : default(MissionKey));
                if (!found)
                {
                    Traverse.Create(picker).Field("mission").SetValue(null);
                }
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] Failed to refresh mission picker after delete: " + exception);
            }
        }

        private static void CloseDeleteConfirmDialog()
        {
            if (deleteConfirmRoot != null)
            {
                UnityEngine.Object.Destroy(deleteConfirmRoot);
            }
            deleteConfirmRoot = null;
            deleteDialogPicker = null;
        }

        /// <summary>Show an error using the picker's existing failure overlay when available.</summary>
        public static void ShowPickerError(MissionPicker picker, string message)
        {
            if (picker == null) picker = SceneSingleton<MissionPicker>.i;
            try
            {
                if (picker == null)
                {
                    Debug.LogError("[NoCampaign] " + message);
                    return;
                }
                GameObject failedOverlay = Traverse.Create(picker).Field("failedOverlay").GetValue<GameObject>();
                TextMeshProUGUI failedText = Traverse.Create(picker).Field("failedText").GetValue<TextMeshProUGUI>();
                if (failedOverlay != null && failedText != null)
                {
                    failedText.text = message;
                    failedOverlay.SetActive(true);
                }
                else
                {
                    Debug.LogError("[NoCampaign] " + message);
                }
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] " + message + " (" + exception.Message + ")");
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

        /// <summary>Place the delete button without covering other picker controls.</summary>
        private static void PlaceDeleteButton(Transform clone, Transform template)
        {
            try
            {
                if (clone == null || template == null || template.parent == null) return;
                clone.SetAsLastSibling();
                if (template.parent.GetComponent<LayoutGroup>() != null) return;
                RectTransform cloneRect = clone as RectTransform;
                RectTransform templateRect = template as RectTransform;
                if (cloneRect == null || templateRect == null) return;
                // Place above the template button so we never overlap sibling buttons that intercept clicks.
                cloneRect.anchoredPosition = templateRect.anchoredPosition +
                    new Vector2(0f, templateRect.rect.height + 8f);
            }
            catch (Exception)
            {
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
                tmpLabels[i].raycastTarget = false;
            }
            Text[] labels = root.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i].text = text;
                labels[i].raycastTarget = false;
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
