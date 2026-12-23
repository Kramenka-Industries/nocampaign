using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

// The game hooks that make a commander flight do its task:
//   ChooseHQTarget   - a flight attacks the TBM launcher or laser aircraft in its area (or nothing, for a scout)
//   NoTarget         - a flight without a target holds over its area instead of flying off or going home
//   RunAttackMode    - a flight's destination is kept inside its area
//   AssessHQTargets  - last-priority postfix that re-asserts a flight's own target after any other mod's
//                      override (No Pilot Plus replaces the target its own way for skilled AI, see D-033)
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

        /// <summary>
        /// Fast accessors for the fields the per-frame postfixes read: RunAttackMode and NoTarget run for every AI
        /// aircraft on every fixed step, where a FieldInfo.GetValue would cost far more than the work itself.
        /// </summary>
        private static readonly AccessTools.FieldRef<object, Aircraft> StateAircraft =
            AccessTools.FieldRefAccess<object, Aircraft>(StateAircraftField);

        private static readonly AccessTools.FieldRef<object, GlobalPosition> Destination =
            AccessTools.FieldRefAccess<object, GlobalPosition>(DestinationField);

        private static readonly AccessTools.FieldRef<object, float> TimeWithoutTarget =
            AccessTools.FieldRefAccess<object, float>(TimeWithoutTargetField);

        private static readonly FieldInfo CurrentTargetField =
            typeof(AIPilotCombatModes).GetField("currentTarget", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo CurrentWeaponInfoField =
            typeof(AIPilotCombatModes).GetField("currentWeaponInfo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo CurrentTargetTrackingField =
            typeof(AIPilotCombatModes).GetField("currentTargetTracking", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly FieldInfo TargetSearchResultsField =
            typeof(AIPilotCombatModes).GetField("targetSearchResults", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly AccessTools.FieldRef<object, Unit> CurrentTarget =
            CurrentTargetField != null ? AccessTools.FieldRefAccess<object, Unit>(CurrentTargetField) : null;

        private static readonly AccessTools.FieldRef<object, WeaponInfo> CurrentWeaponInfo =
            CurrentWeaponInfoField != null ? AccessTools.FieldRefAccess<object, WeaponInfo>(CurrentWeaponInfoField) : null;

        private static readonly AccessTools.FieldRef<object, TrackingInfo> CurrentTargetTracking =
            CurrentTargetTrackingField != null ? AccessTools.FieldRefAccess<object, TrackingInfo>(CurrentTargetTrackingField) : null;

        /// <summary>The stock combat state's missile alerts; non-empty means a defence is under way.</summary>
        private static readonly AccessTools.FieldRef<object, List<Missile>> MissileAlerts =
            AccessTools.FieldRefAccess<object, List<Missile>>(
                typeof(AIPilotCombatModes).GetField("missileAlerts", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public));

        /// <summary>The stock evade mode as an int (0 = None): non-zero means the stock AI is evading.</summary>
        private static readonly Func<AIPilotCombatModes, int> EvadeMode =
            BuildEvadeModeReader();

        private static Func<AIPilotCombatModes, int> BuildEvadeModeReader()
        {
            try
            {
                FieldInfo field = typeof(AIPilotCombatModes).GetField("evadeMode", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (field == null) return null;
                ParameterExpression instance = Expression.Parameter(typeof(AIPilotCombatModes), "state");
                Expression value = Expression.Convert(Expression.Field(instance, field), typeof(int));
                return Expression.Lambda<Func<AIPilotCombatModes, int>>(value, instance).Compile();
            }
            catch (Exception)
            {
                return null;
            }
        }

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
            Patch(harmony, typeof(AIPilotCombatModes), "AssessHQTargets", null, null,
                new HarmonyMethod(typeof(CommanderFlightPatches), nameof(AssessHqTargetsPostfix)) { priority = Priority.Last });
            Patch(harmony, typeof(AIPilotCombatModes), "RunEvadeMode", null, null,
                new HarmonyMethod(typeof(CommanderFlightPatches), nameof(RunEvadeModePostfix)) { priority = Priority.Last });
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
            // No flight in the air anywhere: nothing to hold (the common case, and this runs for every AI aircraft).
            if (!CommanderAirService.AnyFlights) return;

            try
            {
                Aircraft aircraft = AircraftOf(__instance);
                GlobalPosition point;
                if (!CommanderAirService.TryGetHoldPoint(aircraft, out point)) return;

                if (Destination != null) Destination(__instance) = point;
                if (TimeWithoutTarget != null) TimeWithoutTarget(__instance) = 0f;
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight hold failed", exception);
            }
        }

        /// <summary>Keeps a flight's destination inside its area so it does not chase a target across the map.</summary>
        private static void RunAttackModePostfix(AIPilotCombatModes __instance)
        {
            // Runs for every AI aircraft on every fixed step: bail out at once when the commander has no flights.
            if (!CommanderAirService.AnyFlights) return;

            try
            {
                if (Destination == null) return;
                Aircraft aircraft = AircraftOf(__instance);
                if (aircraft == null) return;

                GlobalPosition destination = Destination(__instance);
                if (!CommanderAirService.TryConstrainDestination(aircraft, ref destination)) return;
                Destination(__instance) = destination;
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight area constraint failed", exception);
            }
        }

        /// <summary>
        /// Re-asserts a commander flight's own target after the stock method and any other mod's target override
        /// (No Pilot Plus replaces the target for skilled AI with a mission profile in a postfix on this same method).
        /// Running with <see cref="Priority.Last"/> makes this the final word for a flight: the target its task names,
        /// or none for a scout.
        /// </summary>
        private static void AssessHqTargetsPostfix(AIPilotCombatModes __instance)
        {
            if (!CommanderAirService.AnyFlights) return;

            try
            {
                Aircraft aircraft = AircraftOf(__instance);
                if (aircraft == null) return;

                CombatAI.TargetSearchResults result;
                if (!CommanderAirService.TryChooseFlightTarget(aircraft, aircraft.weaponStations, out result)) return;

                if (TargetSearchResultsField != null)
                {
                    try
                    {
                        TargetSearchResultsField.SetValue(__instance, result);
                    }
                    catch (Exception)
                    {
                    }
                }

                if (CurrentTarget != null) CurrentTarget(__instance) = result.target;
                if (CurrentWeaponInfo != null) CurrentWeaponInfo(__instance) = result.chosenWeaponStation != null ? result.chosenWeaponStation.WeaponInfo : null;
                if (CurrentTargetTracking != null)
                {
                    CurrentTargetTracking(__instance) = result.target != null && aircraft.NetworkHQ != null
                        ? aircraft.NetworkHQ.GetTrackingData(result.target.persistentID)
                        : null;
                }

                WeaponManager manager = aircraft.weaponManager;
                if (manager == null) return;
                if (result.chosenWeaponStation != null) manager.currentWeaponStation = result.chosenWeaponStation;
                manager.ClearTargetList();
                if (result.target != null) manager.AddTargetList(result.target);
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight target re-assert failed", exception);
            }
        }

        /// <summary>
        /// A commander flight that has no target to fly to holds over its area, whatever another mod's steering put in
        /// the evade destination (No Pilot Plus steers a profiled aircraft with no target toward its own station or
        /// vector). Only in plain cruise: while the stock AI is evading (a missile alert or an evade mode) or attacking
        /// a target, the stock (or the other mod's defensive) steering stands.
        /// </summary>
        private static void RunEvadeModePostfix(AIPilotCombatModes __instance, ref GlobalPosition evadeDestination)
        {
            if (!CommanderAirService.AnyFlights) return;

            try
            {
                Aircraft aircraft = AircraftOf(__instance);
                if (aircraft == null) return;

                GlobalPosition hold;
                if (!CommanderAirService.TryGetHoldPoint(aircraft, out hold)) return;

                // Defending, or attacking a target: leave the steering alone.
                if (IsDefending(__instance)) return;
                if (CurrentTarget != null && CurrentTarget(__instance) != null) return;

                evadeDestination = hold;
                if (Destination != null) Destination(__instance) = hold;
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight hold steering failed", exception);
            }
        }

        private static bool IsDefending(AIPilotCombatModes state)
        {
            if (MissileAlerts != null)
            {
                List<Missile> alerts = MissileAlerts(state);
                if (alerts != null && alerts.Count > 0) return true;
            }

            return EvadeMode != null && EvadeMode(state) != 0;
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
            if (state == null || StateAircraft == null) return null;
            return StateAircraft(state) as Aircraft;
        }

        private static void LogOnce(string what, Exception exception)
        {
            if (_loggedError) return;
            _loggedError = true;
            Debug.LogWarning("[NoCampaign] " + what + ": " + exception.Message);
        }
    }
}
