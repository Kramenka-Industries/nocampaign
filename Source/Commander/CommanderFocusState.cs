// The focus as it is stored for display, sent over the game's connection and validated on arrival.
// Bounds are checked on both sides: a bad payload is dropped, never drawn or logged raw.
// Positions are GlobalPosition (metres relative to the planet), never Unity world positions.
// One state belongs to one faction (its short name), so a spectator can hold one per side.
namespace NoCampaign.Commander
{
    public sealed class CommanderFocusState
    {
        /// <summary>2 adds the faction name, so a spectator can hold one state per faction.</summary>
        public const byte CurrentProtocol = 2;
        public const int MaxLabel = CommanderFocusModel.MaxLabel;
        public const int MaxReason = CommanderFocusModel.MaxReason;
        public const int MaxFaction = 32;
        public const float MinRadius = 100f;
        public const float MaxRadius = 200000f;

        public byte Protocol = CurrentProtocol;
        public FocusKind Kind;

        /// <summary>Revision within the faction. 0 means the faction has no focus (a clear).</summary>
        public int Revision;

        /// <summary>Global position of the focus centre (planet-relative metres).</summary>
        public float X;
        public float Y;
        public float Z;

        public float Radius;
        public uint UnitId;
        public string Faction = string.Empty;
        public string Label = string.Empty;
        public string Reason = string.Empty;

        /// <summary>Builds the display state for a decision. The state is valid: radius, text and coordinates are clamped.</summary>
        public static CommanderFocusState FromFocus(Focus focus, int revision, string faction)
        {
            var state = new CommanderFocusState();
            state.Protocol = CurrentProtocol;
            state.Kind = focus.Kind;
            state.Revision = revision;
            state.X = focus.Position.East;
            state.Y = 0f;
            state.Z = focus.Position.North;
            state.Radius = ClampRadius(focus.Radius);
            state.UnitId = focus.UnitId;
            state.Faction = CommanderText.Clamp(faction, MaxFaction);
            state.Label = CommanderText.Clamp(focus.Label, MaxLabel);
            state.Reason = CommanderText.Clamp(focus.Reason, MaxReason);
            return state;
        }

        /// <summary>True for a state this build can draw or resend: right protocol, finite values, bounded radius and text.</summary>
        public static bool TryValidate(CommanderFocusState state, out string error)
        {
            error = string.Empty;
            if (state == null)
            {
                error = "no state";
                return false;
            }

            if (state.Protocol != CurrentProtocol)
            {
                error = "protocol " + state.Protocol;
                return false;
            }

            if (!CommanderText.Finite(state.X) || !CommanderText.Finite(state.Y) || !CommanderText.Finite(state.Z))
            {
                error = "non-finite position";
                return false;
            }

            if (!CommanderText.Finite(state.Radius) || state.Radius < MinRadius || state.Radius > MaxRadius)
            {
                error = "radius out of range";
                return false;
            }

            if (state.Kind != FocusKind.Objective && state.Kind != FocusKind.Defend)
            {
                error = "unknown kind";
                return false;
            }

            string faction = state.Faction ?? string.Empty;
            string label = state.Label ?? string.Empty;
            string reason = state.Reason ?? string.Empty;
            if (faction.Length > MaxFaction)
            {
                error = "faction too long";
                return false;
            }

            if (label.Length > MaxLabel || reason.Length > MaxReason)
            {
                error = "text too long";
                return false;
            }

            return true;
        }

        /// <summary>Copies a state, clamping it into the validated shape, for a sender that trusts its own model.</summary>
        public static CommanderFocusState Normalize(CommanderFocusState state)
        {
            var copy = new CommanderFocusState();
            copy.Protocol = state.Protocol;
            copy.Kind = state.Kind;
            copy.Revision = state.Revision;
            copy.X = state.X;
            copy.Y = state.Y;
            copy.Z = state.Z;
            copy.Radius = ClampRadius(state.Radius);
            copy.UnitId = state.UnitId;
            copy.Faction = CommanderText.Clamp(state.Faction, MaxFaction);
            copy.Label = CommanderText.Clamp(state.Label, MaxLabel);
            copy.Reason = CommanderText.Clamp(state.Reason, MaxReason);
            return copy;
        }

        private static float ClampRadius(float radius)
        {
            if (!CommanderText.Finite(radius)) return MinRadius;
            if (radius < MinRadius) return MinRadius;
            if (radius > MaxRadius) return MaxRadius;
            return radius;
        }
    }
}
