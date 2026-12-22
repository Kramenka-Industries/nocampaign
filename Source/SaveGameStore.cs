using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NuclearOption.SavedMission;
using UnityEngine;

// Reads and writes the runtime side of a savegame. Each savegame is a regular User mission
// folder (mission JSON + meta.json) with an extra savegame_state.json file next to it.
namespace NoCampaign
{
    /// <summary>Stores savegame runtime state beside a regular User mission.</summary>
    public static class SaveGameStore
    {
        /// <summary>File name of the runtime state stored in a savegame mission folder.</summary>
        public const string StateFileName = "savegame_state.json";

        /// <summary>Prefix used to distinguish savegame missions in the User mission list.</summary>
        public const string SavePrefix = "Savegame - ";

        private static readonly JsonSerializerSettings DtoSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
        };

        /// <summary>Return the folder for a savegame name, creating the User group first.</summary>
        public static string GetFolder(string saveName)
        {
            MissionGroup.Init();
            return MissionGroup.UserGroup.GetFolder(saveName);
        }

        /// <summary>Return the runtime state file path for a savegame name.</summary>
        public static string GetStatePath(string saveName)
        {
            return Path.Combine(GetFolder(saveName), StateFileName);
        }

        /// <summary>Whether the named User mission has a runtime state file.</summary>
        public static bool HasSaveState(string saveName)
        {
            if (string.IsNullOrEmpty(saveName)) return false;
            try
            {
                return File.Exists(GetStatePath(saveName));
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Return all User missions that have a runtime state file, newest first.</summary>
        public static List<MissionKey> ListSaveGames()
        {
            List<MissionKey> result = new List<MissionKey>();
            try
            {
                MissionGroup.Init();
                foreach (MissionKey key in MissionGroup.User.GetMissions())
                {
                    if (!HasSaveState(key.Name)) continue;
                    result.Add(key);
                }
                result.Sort((left, right) => GetWriteTime(right.Name).CompareTo(GetWriteTime(left.Name)));
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] Failed to list savegames: " + exception);
            }
            return result;
        }

        private static DateTime GetWriteTime(string saveName)
        {
            try
            {
                string path = GetStatePath(saveName);
                return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            }
            catch (Exception)
            {
                return DateTime.MinValue;
            }
        }

        /// <summary>Serialize runtime state to the savegame folder.</summary>
        public static void SaveState(string saveName, SaveGameState state)
        {
            string folder = GetFolder(saveName);
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
            string path = GetStatePath(saveName);
            string json = JsonConvert.SerializeObject(state, DtoSettings);
            string tempPath = path + ".tmp";
            File.WriteAllText(tempPath, json);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tempPath, path);
        }

        /// <summary>Load runtime state from a savegame folder, or null when unavailable.</summary>
        public static SaveGameState LoadState(string saveName)
        {
            try
            {
                string path = GetStatePath(saveName);
                if (!File.Exists(path)) return null;
                string json = File.ReadAllText(path);
                return JsonConvert.DeserializeObject<SaveGameState>(json, DtoSettings);
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] Failed to read savegame state '" + saveName + "': " + exception);
                return null;
            }
        }

        /// <summary>Build a filesystem-safe, unique savegame name for the mission.</summary>
        public static string CreateUniqueSaveName(string missionName)
        {
            string baseName = string.IsNullOrWhiteSpace(missionName) ? "Mission" : missionName.Trim();
            string candidate = SavePrefix + baseName + " - " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            FileUtils.CheckOsSafeName(ref candidate);
            if (string.IsNullOrEmpty(candidate)) candidate = SavePrefix + "Save";

            MissionGroup.Init();
            string unique = candidate;
            int counter = 2;
            while (Directory.Exists(MissionGroup.UserGroup.GetFolder(unique)))
            {
                unique = candidate + " (" + counter + ")";
                counter++;
            }
            return unique;
        }

        /// <summary>Delete a savegame folder and clear cached mission lookups.</summary>
        public static bool DeleteSaveGame(string saveName, out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrEmpty(saveName))
                {
                    error = "No savegame was selected.";
                    return false;
                }
                string folder = GetFolder(saveName);
                if (!Directory.Exists(folder))
                {
                    error = "Savegame folder was not found: " + saveName;
                    return false;
                }
                MissionGroup.UserGroup.DeleteMission(saveName);
                MissionSaveLoad.ClearCache();
                Debug.Log("[NoCampaign] Deleted savegame '" + saveName + "'.");
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                Debug.LogError("[NoCampaign] Failed to delete savegame '" + saveName + "': " + exception);
                return false;
            }
        }

        /// <summary>Get the display label for a savegame key.</summary>
        public static string GetDisplayName(MissionKey key)
        {
            string name = key.Name ?? "";
            if (name.StartsWith(SavePrefix, StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(SavePrefix.Length);
            }
            return name;
        }

        /// <summary>Get the most recent savegame key, if any.</summary>
        public static bool TryGetLatestSaveName(out string saveName)
        {
            List<MissionKey> saves = ListSaveGames();
            if (saves.Count == 0)
            {
                saveName = null;
                return false;
            }
            saveName = saves[0].Name;
            return true;
        }

        /// <summary>Return whether a loaded mission key points at a savegame folder.</summary>
        public static bool IsSaveGameKey(MissionKey? key)
        {
            if (!key.HasValue) return false;
            MissionKey value = key.Value;
            return value.Group == MissionGroup.User && HasSaveState(value.Name);
        }
    }
}
