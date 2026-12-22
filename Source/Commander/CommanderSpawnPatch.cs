using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using NuclearOption;
using NuclearOption.SavedMission;
using UnityEngine;

// Makes the faction's own AI aircraft deployments follow the commander's plan:
//   SortAirbases      - the plan's attack-line base leads the base order, the anchor base follows; the rest keep
//                       the game's own closeness order.
//   DeployAIAircraft  - try one task-fitting aircraft first (the same role counts CommanderAirModel uses), and
//                       only when that cannot be done hand the tick back to the game's random pick.
// Both hooks are guarded: any error, or no plan, or a spawn we cannot safely make, leaves the game exactly as it
// was. See docs/FLIGHT_TASKING.md and DECISIONS.md D-030.
namespace NoCampaign.Commander
{
    internal static class CommanderSpawnPatch
    {
        private static readonly FieldInfo AirbasesSortedField =
            typeof(FactionHQ).GetField("airbasesSorted", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo ActiveAiAircraftField =
            typeof(FactionHQ).GetField("activeAIAircraft", BindingFlags.Instance | BindingFlags.NonPublic);

        private static bool _loggedError;
        private static bool _reportedMissing;

        /// <summary>Installs the spawn-weighting hooks by name. A missing method only logs.</summary>
        public static void Apply(Harmony harmony)
        {
            try
            {
                MethodInfo sort = AccessTools.Method(typeof(FactionHQ), "SortAirbases", Type.EmptyTypes);
                if (sort == null)
                {
                    ReportMissing("FactionHQ.SortAirbases");
                }
                else
                {
                    harmony.Patch(sort, postfix: new HarmonyMethod(typeof(CommanderSpawnPatch), nameof(SortAirbasesPostfix)));
                }

                MethodInfo deploy = AccessTools.Method(typeof(FactionHQ), "DeployAIAircraft", Type.EmptyTypes);
                if (deploy == null)
                {
                    ReportMissing("FactionHQ.DeployAIAircraft");
                }
                else
                {
                    harmony.Patch(deploy, prefix: new HarmonyMethod(typeof(CommanderSpawnPatch), nameof(DeployAiAircraftPrefix)));
                }
            }
            catch (Exception exception)
            {
                LogOnce("Commander spawn weighting unavailable", exception);
            }
        }

        private static void ReportMissing(string what)
        {
            if (_reportedMissing) return;
            _reportedMissing = true;
            Debug.LogWarning("[NoCampaign] " + what + " not found: that part of spawn weighting is off.");
        }

        /// <summary>Lifts the plan's attack-line base and anchor base to the front of the deployment order.</summary>
        private static void SortAirbasesPostfix(FactionHQ __instance)
        {
            try
            {
                if (!CommanderService.Active) return;
                if (CommanderService.Config != null && !CommanderService.Config.SpawnWeighting.Value) return;
                if (AirbasesSortedField == null || __instance == null) return;

                Focus focus = CommanderService.FocusFor(__instance);
                if (focus == null || focus.Plan == null) return;
                CommanderPlan plan = focus.Plan;

                var sorted = AirbasesSortedField.GetValue(__instance) as List<(Airbase airbase, float priority)>;
                if (sorted == null || sorted.Count == 0) return;

                bool changed = false;
                for (int i = 0; i < sorted.Count; i++)
                {
                    Airbase airbase = sorted[i].airbase;
                    if (airbase == null || airbase.SavedAirbase == null) continue;

                    float boost = 1f;
                    if (NameMatches(airbase, plan.AttackFromName)) boost = 1.6f;
                    else if (NameMatches(airbase, plan.DefendName)) boost = 1.3f;
                    if (boost == 1f) continue;

                    float priority = sorted[i].priority;
                    // With no objective positions the game gives every base priority 0: give the plan bases a floor
                    // so they still lead.
                    float raised = priority > 0f ? priority * boost : 1f * boost;
                    sorted[i] = (airbase, raised);
                    changed = true;
                }

                if (changed)
                {
                    sorted.Sort((a, b) => b.priority.CompareTo(a.priority));
                }
            }
            catch (Exception exception)
            {
                LogOnce("Commander base sort weighting failed", exception);
            }
        }

        private static bool NameMatches(Airbase airbase, string planName)
        {
            if (airbase == null || airbase.SavedAirbase == null || string.IsNullOrEmpty(planName)) return false;
            return airbase.SavedAirbase.DisplayName == planName || airbase.SavedAirbase.UniqueName == planName;
        }

        /// <summary>
        /// Tries to deploy one aircraft that fits the commander's top task (its loadout picked from the aircraft's
        /// standard loadouts, falling back to its default player loadout). Returns false when it spawned one, so the
        /// game's random pick is skipped this tick; true leaves the game to deploy as usual.
        /// </summary>
        private static bool DeployAiAircraftPrefix(FactionHQ __instance)
        {
            try
            {
                if (!CommanderService.Active) return true;
                if (CommanderService.Config != null && !CommanderService.Config.SpawnWeighting.Value) return true;
                if (__instance == null || __instance.faction == null) return true;

                Focus focus = CommanderService.FocusFor(__instance);
                if (focus == null) return true;

                CommanderAirService.FlightTask task;
                if (!CommanderAirService.PickTask(focus, out task)) return true;

                if (!HasFreeAiSlot(__instance)) return true;

                if (TrySpawnForTask(__instance, task.Kind))
                {
                    if (CommanderService.DebugLogging)
                    {
                        Debug.Log("[NoCampaign] Spawn weighting: " + __instance.faction.factionName + " deployed an aircraft for " + task.Kind + ".");
                    }

                    return false;
                }

                return true;
            }
            catch (Exception exception)
            {
                LogOnce("Commander spawn weighting failed", exception);
                return true;
            }
        }

        /// <summary>The game's own AI aircraft limit, with the same arithmetic the game uses.</summary>
        private static bool HasFreeAiSlot(FactionHQ hq)
        {
            if (ActiveAiAircraftField == null) return false;
            var active = ActiveAiAircraftField.GetValue(hq) as System.Collections.ICollection;
            if (active == null) return false;

            int ownPlayers = hq.GetPlayers(false).Count;
            int enemyPlayers = 0;
            foreach (FactionHQ other in FactionRegistry.GetAllHQs())
            {
                if (other != null && other != hq) enemyPlayers += other.GetPlayers(false).Count;
            }

            float limit = hq.AIAircraftLimit + enemyPlayers * hq.addAIPerEnemyPlayer - ownPlayers * hq.reduceAIPerFriendlyPlayer;
            return active.Count < limit;
        }

        private static bool TrySpawnForTask(FactionHQ hq, FlightTaskKind kind)
        {
            List<AircraftDefinition> fleet = Encyclopedia.i != null ? Encyclopedia.i.aircraft : null;
            if (fleet == null) return false;

            var airbases = AirbasesSortedField != null
                ? AirbasesSortedField.GetValue(hq) as List<(Airbase airbase, float priority)>
                : null;
            if (airbases == null || airbases.Count == 0) return false;

            int reserve = hq.reserveAirframes + hq.GetPlayers(false).Count * hq.extraReservesPerPlayer;

            for (int a = 0; a < fleet.Count; a++)
            {
                AircraftDefinition definition = fleet[a];
                if (definition == null || definition.aircraftParameters == null || definition.unitPrefab == null) continue;
                if (!hq.AircraftSupply.TryGetValue(definition, out FactionHQ.RuntimeSupply supply) || supply.Count <= reserve) continue;

                Aircraft prefab = definition.unitPrefab.GetComponent<Aircraft>();
                if (prefab == null || prefab.weaponManager == null) continue;

                StandardLoadout standard = PickLoadout(definition, prefab.weaponManager, hq, kind);
                if (standard == null) continue;

                for (int b = 0; b < airbases.Count; b++)
                {
                    Airbase airbase = airbases[b].airbase;
                    if (airbase == null || airbase.SavedAirbase == null || !airbase.CanSpawnAircraft(definition)) continue;

                    int livery;
                    try
                    {
                        livery = definition.aircraftParameters.GetRandomLiveryForFaction(hq.faction);
                    }
                    catch (Exception)
                    {
                        return false;
                    }

                    float fuel = standard.FuelRatio > 0f ? Mathf.Clamp01(standard.FuelRatio) : definition.aircraftParameters.DefaultFuelLevel;
                    Airbase.TrySpawnResult result = airbase.TrySpawnAircraft(null, definition, new LiveryKey(livery), standard.loadout, null, fuel);
                    if (result.Allowed) return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The aircraft's standard loadout that best fits the task (never a cargo loadout, since the game's own cargo
        /// mission availability check is its own business); the default player loadout when nothing standard fits.
        /// </summary>
        private static StandardLoadout PickLoadout(AircraftDefinition definition, WeaponManager manager, FactionHQ hq, FlightTaskKind kind)
        {
            StandardLoadout[] standards = definition.aircraftParameters.StandardLoadouts;
            StandardLoadout best = null;
            float bestScore = 0f;
            if (standards != null)
            {
                for (int i = 0; i < standards.Length; i++)
                {
                    StandardLoadout standard = standards[i];
                    if (standard == null || standard.disabled || standard.loadout == null) continue;
                    if (HasCargo(standard.loadout)) continue;
                    if (!SafeAllowed(standard, manager, hq)) continue;

                    AirLoadoutOption option = CommanderAirService.Describe(standard.loadout, i, standard.Name);
                    if (!CommanderAirModel.Fits(kind, option)) continue;

                    float score = FitScore(kind, option);
                    if (best == null || score > bestScore)
                    {
                        best = standard;
                        bestScore = score;
                    }
                }
            }

            if (best != null) return best;

            // A stock aircraft whose standard loadouts do not fit (the commander's own flight probably used the
            // one fitting loadout already): use the default player loadout if it fits at all.
            Loadout fallback = definition.aircraftParameters.DefaultPlayerLoadout;
            if (fallback == null || HasCargo(fallback)) return null;
            AirLoadoutOption fallbackOption = CommanderAirService.Describe(fallback, -1, "default");
            if (!CommanderAirModel.Fits(kind, fallbackOption)) return null;
            var fallbackStandard = new StandardLoadout();
            fallbackStandard.loadout = fallback;
            fallbackStandard.FuelRatio = definition.aircraftParameters.DefaultFuelLevel;
            return fallbackStandard;
        }

        private static float FitScore(FlightTaskKind kind, AirLoadoutOption option)
        {
            switch (kind)
            {
                case FlightTaskKind.Scout: return option.ScannerCount;
                case FlightTaskKind.HuntTbm:
                case FlightTaskKind.Strike: return option.GroundAttackPower;
                case FlightTaskKind.HuntAbl:
                case FlightTaskKind.Cap:
                case FlightTaskKind.Dca: return option.A2APower + option.LongA2ACount * 0.5f;
                case FlightTaskKind.Sead: return option.AntiRadarPower + option.JammerPower;
                default: return 0f;
            }
        }

        private static bool HasCargo(Loadout loadout)
        {
            var mounts = loadout.mounts;
            for (int i = 0; i < mounts.Count; i++)
            {
                if (mounts[i].MountType == MountType.Cargo) return true;
            }

            return false;
        }

        private static bool SafeAllowed(StandardLoadout standard, WeaponManager manager, FactionHQ hq)
        {
            try
            {
                return standard.AllowedByHQ(manager, hq);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void LogOnce(string what, Exception exception)
        {
            if (_loggedError) return;
            _loggedError = true;
            Debug.LogWarning("[NoCampaign] " + what + ": " + exception.Message);
        }
    }
}
