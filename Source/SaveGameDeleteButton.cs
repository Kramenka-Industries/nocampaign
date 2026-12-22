using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.UI;

// Keeps the Delete Savegame button in sync with the mission picker's current selection.
// Polling the selection avoids depending on picker events, which may not fire when the
// picker is reused or when a list item is re-selected.
namespace NoCampaign
{
    /// <summary>Drives the Delete Savegame button from the picker's selected mission.</summary>
    public sealed class SaveGameDeleteButton : MonoBehaviour
    {
        private MissionPicker picker;
        private Button button;
        private MissionSelectPanel panel;

        /// <summary>Bind the button to its picker and install the click handler.</summary>
        public void Initialize(MissionPicker owner, Button target)
        {
            picker = owner;
            button = target;
            if (button != null)
            {
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(OnClicked);
            }
            CachePanel();
            Refresh();
        }

        private void CachePanel()
        {
            panel = null;
            if (picker == null) return;
            try
            {
                panel = Traverse.Create(picker).Field("missionSelect").GetValue<MissionSelectPanel>();
            }
            catch (System.Exception)
            {
            }
        }

        private void Update()
        {
            Refresh();
        }

        private void Refresh()
        {
            if (button == null) return;
            MissionKey key = GetSelectedKey();
            bool canDelete = SaveGameUI.IsDeletableKey(key);
            if (button.interactable != canDelete)
            {
                button.interactable = canDelete;
                if (canDelete) Debug.Log("[NoCampaign] Delete Savegame button enabled for '" + key.Name + "'.");
            }
        }

        /// <summary>Check the selected key is actually part of the active mission group's list.</summary>
        private bool IsSelectedInActiveGroup(MissionKey selected)
        {
            if (panel == null) return true;
            MissionGroup activeGroup = null;
            try
            {
                activeGroup = Traverse.Create(panel).Field("activeGroup").GetValue<MissionGroup>();
            }
            catch (System.Exception)
            {
            }
            if (activeGroup == null) return true;
            if (activeGroup == SaveGameMissionGroup.Instance || activeGroup == MissionGroup.User) return true;
            try
            {
                foreach (MissionKey key in activeGroup.GetMissions())
                {
                    if (key.Equals(selected)) return true;
                }
                return false;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        /// <summary>Resolve the currently selected mission from the picker or its list panel.</summary>
        public MissionKey GetSelectedKey()
        {
            if (panel == null) CachePanel();
            if (panel != null)
            {
                MissionKey selected = panel.SelectedMission;
                if (selected.IsValid() && IsSelectedInActiveGroup(selected)) return selected;
            }
            if (picker != null)
            {
                Mission mission = picker.Mission;
                if (mission != null && mission.LoadKey.HasValue) return mission.LoadKey.Value;
            }
            return default(MissionKey);
        }

        private void OnClicked()
        {
            MissionKey key = GetSelectedKey();
            Debug.Log("[NoCampaign] Delete Savegame clicked, selected='" + (key.IsValid() ? key.Name : "<none>") +
                "', deletable=" + SaveGameUI.IsDeletableKey(key));
            if (!SaveGameUI.IsDeletableKey(key))
            {
                SaveGameUI.ShowPickerError(picker, "Select a savegame to delete.");
                return;
            }
            SaveGameUI.ShowDeleteConfirmDialog(picker, key);
        }
    }
}
