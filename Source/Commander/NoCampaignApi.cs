using System;
using UnityEngine;

// Stable API for other mods that also drive the game's AI. No Pilot Plus (ki.nopilotplus) discovers this class by
// reflection and defers to the commander for what aircraft are tasked to do, while its own tactics fly them.
// See DECISIONS.md D-033 and INTEROP.md.
namespace NoCampaign
{
    /// <summary>
    /// Read-only view of the commander's tasking for other mods. Everything is server-side state published by
    /// NoCampaign.Commander; nothing here changes the plan. Callers must treat a missing member as "no commander"
    /// and carry on with their own behaviour.
    /// </summary>
    public static class NoCampaignApi
    {
        /// <summary>Bumped when an incompatible change is made to these members.</summary>
        public const int Version = 1;

        /// <summary>True when the commander is enabled and a mission is running.</summary>
        public static bool CommanderActive
        {
            get
            {
                try { return NoCampaign.Commander.CommanderService.Active && MissionManager.IsRunning; }
                catch (Exception) { return false; }
            }
        }

        /// <summary>True while any commander flight is in the air. Cheap: a static read.</summary>
        public static bool AnyFlight
        {
            get
            {
                try { return NoCampaign.Commander.CommanderAirService.AnyFlights; }
                catch (Exception) { return false; }
            }
        }

        /// <summary>True when the commander launched this aircraft and gave it a task.</summary>
        public static bool IsFlight(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            try
            {
                NoCampaign.Commander.CommanderFlight flight;
                return NoCampaign.Commander.CommanderAirService.TryGetFlight(aircraft, out flight);
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The area a commander flight is working in: the task's centre (GlobalPosition) and its radius in metres.
        /// False for an aircraft the commander did not launch, or one it has already told to go home (its task is
        /// over, so there is no area it is working in any more).
        /// </summary>
        public static bool TryGetTaskArea(Aircraft aircraft, out GlobalPosition centre, out float radius)
        {
            centre = default(GlobalPosition);
            radius = 0f;
            if (aircraft == null) return false;
            try
            {
                NoCampaign.Commander.CommanderFlight flight;
                if (!NoCampaign.Commander.CommanderAirService.TryGetFlight(aircraft, out flight) || flight == null) return false;
                if (flight.Returning) return false;
                centre = flight.Center;
                radius = flight.HoldRadius;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The faction's current priority focus area for the aircraft's side: the focus point (GlobalPosition) and
        /// its radius in metres. False when the commander has no focus for that side yet (grace period, commander off,
        /// no mission).
        /// </summary>
        public static bool TryGetFocusArea(Unit unit, out GlobalPosition centre, out float radius)
        {
            centre = default(GlobalPosition);
            radius = 0f;
            if (unit == null) return false;
            try
            {
                if (unit.NetworkHQ == null) return false;
                NoCampaign.Commander.Focus focus = NoCampaign.Commander.CommanderService.FocusFor(unit.NetworkHQ);
                if (focus == null || focus.Radius <= 0f) return false;
                centre = new GlobalPosition(focus.Position.East, focus.Position.Up, focus.Position.North);
                radius = focus.Radius;
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
