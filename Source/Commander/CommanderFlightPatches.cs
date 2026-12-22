using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

// The game hooks that make a commander flight do its task:
//   ChooseHQTarget   - a flight attacks the TBM launcher or laser aircraft in its area (or nothing, for a scout)
//   NoTarget         - a flight without a target holds over its area instead of flying off or going home
//   RunAttackMode    - a flight's destination is kept inside its area
//   RegisterFactionUnit / DisableUnit - adopt a newly spawned flight and drop a lost one
// Each patch is applied by name so a game update that renames a method only logs and leaves the AI alone.
// See docs/FLIGHT_TASKING.md and DECISIONS.md D-026.
namespace NoCampaign.Commander
{
    internal static class CommanderFlightPatches
    {
        private static readonly FieldInfo StateAircraftField =
            typeof(PilotBaseState).GetField("aircraft", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo DestinationField =
            typeof(PilotBaseState).GetField("destination", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo TimeWithoutTargetField =
            typeof(AIPilotCombatModes).GetField("timeWithoutTarget", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static bool _loggedError;

        /// <summary>Installs the flight patches. A missing method is logged and leaves that part of the AI alone.</summary>
        public static void Apply(Harmony harmony)
        {
            Patch(harmony, typeof(CombatAI), "ChooseHQTarget",
                new[] { typeof(Unit), typeof(float), typeof(List<WeaponStation>) },
                new HarmonyMethod(typeof(CommanderFlightPatches), nameof(ChooseHqTargetPrefix)), null);
            Patch(harmony, typeof(AIPilotCombatModes), "NoTarget", null, null,
                new HarmonyMethod(typeof(CommanderFlightPatches), nameof(NoTargetPostfix)));
            Patch(harmony, typeof(AIPilotCombatModes), "RunAttackMode", null, null,
                new HarmonyMethod(typeof(CommanderFlightPatches), nameof(RunAttackModePostfix)));
            Patch(harmony, typeof(FactionHQ), "RegisterFactionUnit", new[] { typeof(Unit) }, null,
                new HarmonyMethod(typeof(CommanderFlightPatches), nameof(RegisterFactionUnitPostfix)));
            Patch(harmony, typeof(Unit), "DisableUnit", null, null,
                new HarmonyMethod(typeof(CommanderFlightPatches), nameof(DisableUnitPostfix)));
        }

        private static void Patch(Harmony harmony, Type type, string name, Type[] parameters, HarmonyMethod prefix, HarmonyMethod postfix)
        {
            try
            {
                MethodInfo method = parameters == null
                    ? AccessTools.Method(type, name)
                    : AccessTools.Method(type, name, parameters);
                if (method == null)
                {
                    Debug.LogWarning("[NoCampaign] Commander flight hook " + type.Name + "." + name + " not found; that part of flight tasking is off.");
                    return;
                }

                harmony.Patch(method, prefix: prefix, postfix: postfix);
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight hook " + type.Name + "." + name + " failed", exception);
            }
        }

        /// <summary>A flight picks the target its task names, inside its area, and never attacks while scouting.</summary>
        private static bool ChooseHqTargetPrefix(Unit searcher, List<WeaponStation> stationList,
            ref CombatAI.TargetSearchResults __result)
        {
            try
            {
                var aircraft = searcher as Aircraft;
                if (aircraft == null) return true;

                CombatAI.TargetSearchResults result;
                if (!CommanderAirService.TryChooseFlightTarget(aircraft, stationList, out result)) return true;
                __result = result;
                return false;
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight target choice failed", exception);
                return true;
            }
        }

        /// <summary>A flight with no target holds over its area instead of flying to the closest objective or going home.</summary>
        private static void NoTargetPostfix(AIPilotCombatModes __instance)
        {
            try
            {
                Aircraft aircraft = AircraftOf(__instance);
                GlobalPosition point;
                if (!CommanderAirService.TryGetHoldPoint(aircraft, out point)) return;

                if (DestinationField != null) DestinationField.SetValue(__instance, point);
                if (TimeWithoutTargetField != null) TimeWithoutTargetField.SetValue(__instance, 0f);
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight hold failed", exception);
            }
        }

        /// <summary>Keeps a flight's destination inside its area so it does not chase a target across the map.</summary>
        private static void RunAttackModePostfix(AIPilotCombatModes __instance)
        {
            try
            {
                if (DestinationField == null) return;
                Aircraft aircraft = AircraftOf(__instance);
                if (aircraft == null) return;

                object raw = DestinationField.GetValue(__instance);
                if (!(raw is GlobalPosition)) return;

                var destination = (GlobalPosition)raw;
                if (!CommanderAirService.TryConstrainDestination(aircraft, ref destination)) return;
                DestinationField.SetValue(__instance, destination);
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight area constraint failed", exception);
            }
        }

        private static void RegisterFactionUnitPostfix(FactionHQ __instance, Unit unit)
        {
            try
            {
                CommanderAirService.NotifyUnitRegistered(__instance, unit);
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight adopt failed", exception);
            }
        }

        private static void DisableUnitPostfix(Unit __instance)
        {
            try
            {
                CommanderAirService.NotifyUnitDisabled(__instance);
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight removal failed", exception);
            }
        }

        private static Aircraft AircraftOf(AIPilotCombatModes state)
        {
            if (state == null || StateAircraftField == null) return null;
            return StateAircraftField.GetValue(state) as Aircraft;
        }

        private static void LogOnce(string what, Exception exception)
        {
            if (_loggedError) return;
            _loggedError = true;
            Debug.LogWarning("[NoCampaign] " + what + ": " + exception.Message);
        }
    }
}
