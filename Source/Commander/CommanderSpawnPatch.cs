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
//   DeployAIAircraft  - deploy the cheapest in-stock aircraft that fits the best task the faction can actually
//                       fly (CommanderAirModel marginal-cost choice, player reserve respected, never a purchase),
//                       and only when no task can be flown hand the tick back to the game's random pick.
// Both hooks are guarded: any error, or no plan, or a spawn we cannot safely make, leaves the game exactly as it
// was. See docs/FLIGHT_TASKING.md and DECISIONS.md D-030, D-036.
namespace NoCampaign.Commander
{
    internal static class CommanderSpawnPatch
    {
        private static readonly FieldInfo AirbasesSortedField =
            typeof(FactionHQ).GetField("airbasesSorted", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo ActiveAiAircraftField =
            typeof(FactionHQ).GetField("activeAIAircraft", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly List<CommanderAirService.FlightTask> taskBuffer = new List<CommanderAirService.FlightTask>();
        private static readonly List<CommanderAirService.InStockAircraft> choiceBuffer = new List<CommanderAirService.InStockAircraft>();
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
        /// Tries to deploy one in-stock aircraft for the best task the faction can actually fly: the cheapest
        /// airframe above the player reserve whose standard loadout fits. Tasks are tried best first, so one with
        /// no fitting airframe in stock falls through to the next. Returns false when it spawned one, so the game's
        /// random pick is skipped this tick; true leaves the game to deploy as usual.
        /// </summary>
        private static bool DeployAiAircraftPrefix(FactionHQ __instance)
        {
            try
            {
                if (!CommanderService.Active) return true;
                if (CommanderService.Config != null && !CommanderService.Config.SpawnWeighting.Value) return true;
                if (__instance == null || __instance.faction == null) return true;

                if (!HasFreeAiSlot(__instance)) return true;

                Focus focus = CommanderService.FocusFor(__instance);
                if (focus == null) return true;

                CommanderAirService.PickTasks(focus, taskBuffer);
                for (int i = 0; i < taskBuffer.Count; i++)
                {
                    FlightTaskKind kind = taskBuffer[i].Kind;
                    if (AlreadyTried(i, kind)) continue;
                    if (!TrySpawnForTask(__instance, kind)) continue;

                    if (CommanderService.DebugLogging)
                    {
                        Debug.Log("[NoCampaign] Spawn weighting: " + __instance.faction.factionName + " deployed an aircraft for " + kind + ".");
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

        /// <summary>True when an earlier, higher-scoring task is the same kind: one try per kind per tick.</summary>
        private static bool AlreadyTried(int index, FlightTaskKind kind)
        {
            for (int i = 0; i < index; i++)
            {
                if (taskBuffer[i].Kind == kind) return true;
            }

            return false;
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
            var airbases = AirbasesSortedField != null
                ? AirbasesSortedField.GetValue(hq) as List<(Airbase airbase, float priority)>
                : null;
            if (airbases == null || airbases.Count == 0) return false;

            CommanderAirService.InStockFor(hq, kind, choiceBuffer);
            for (int c = 0; c < choiceBuffer.Count; c++)
            {
                CommanderAirService.InStockAircraft pick = choiceBuffer[c];
                if (pick == null || pick.Definition == null || pick.Loadout == null) continue;
                if (pick.Definition.aircraftParameters == null) continue;

                for (int b = 0; b < airbases.Count; b++)
                {
                    Airbase airbase = airbases[b].airbase;
                    if (airbase == null || airbase.SavedAirbase == null) continue;
                    if (!airbase.CanSpawnAircraft(pick.Definition)) continue;

                    int livery;
                    try
                    {
                        livery = pick.Definition.aircraftParameters.GetRandomLiveryForFaction(hq.faction);
                    }
                    catch (Exception)
                    {
                        return false;
                    }

                    float fuel = pick.FuelRatio > 0f
                        ? Mathf.Clamp01(pick.FuelRatio)
                        : pick.Definition.aircraftParameters.DefaultFuelLevel;
                    Airbase.TrySpawnResult result = airbase.TrySpawnAircraft(null, pick.Definition,
                        new LiveryKey(livery), pick.Loadout, null, fuel);
                    if (result.Allowed) return true;
                }
            }

            return false;
        }

        private static void LogOnce(string what, Exception exception)
        {
            if (_loggedError) return;
            _loggedError = true;
            Debug.LogWarning("[NoCampaign] " + what + ": " + exception.Message);
        }
    }
}
