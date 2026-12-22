// The focus as it is stored for display, sent over the game's connection and validated on arrival.
// Bounds are checked on both sides: a bad payload is dropped, never drawn or logged raw.
// Positions are GlobalPosition (metres relative to the planet), never Unity world positions.
// One state belongs to one faction (its short name), so a spectator can hold one per side, and carries the
// faction's up to three subtasks.
namespace NoCampaign.Commander
{
    /// <summary>One subtask as it is drawn and sent: kind, short code, a label, and where it is.</summary>
    public sealed class CommanderSubtaskState
    {
        public SubtaskKind Kind;
        public string Code = string.Empty;
        public string Label = string.Empty;
        public float X;
        public float Z;
        public float Radius;
        public uint UnitId;
    }

    public sealed class CommanderFocusState
    {
        /// <summary>6 adds the SCOUT subtask kind.</summary>
        public const byte CurrentProtocol = 6;
        public const int MaxLabel = CommanderFocusModel.MaxLabel;
        public const int MaxReason = CommanderFocusModel.MaxReason;
        public const int MaxFaction = 32;
        public const int MaxSubtasks = CommanderSubtaskModel.MaxSubtasks;
        public const int MaxCode = CommanderSubtaskModel.MaxCode;
        public const int MaxSubtaskLabel = CommanderSubtaskModel.MaxLabel;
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

        /// <summary>Up to three tasks set to reach this focus, most important first.</summary>
        public System.Collections.Generic.List<CommanderSubtaskState> Subtasks = new System.Collections.Generic.List<CommanderSubtaskState>();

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
            for (int i = 0; i < focus.Subtasks.Count && i < MaxSubtasks; i++)
            {
                Subtask task = focus.Subtasks[i];
                if (task == null) continue;
                var subtask = new CommanderSubtaskState();
                subtask.Kind = task.Kind;
                subtask.Code = CommanderText.Clamp(task.Code, MaxCode);
                subtask.Label = CommanderText.Clamp(task.Label, MaxSubtaskLabel);
                subtask.X = task.Position.East;
                subtask.Z = task.Position.North;
                subtask.Radius = ClampRadius(task.Radius);
                subtask.UnitId = task.UnitId;
                state.Subtasks.Add(subtask);
            }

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

            string subtaskError;
            if (!TryValidateSubtasks(state, out subtaskError))
            {
                error = subtaskError;
                return false;
            }

            return true;
        }

        private static bool TryValidateSubtasks(CommanderFocusState state, out string error)
        {
            error = string.Empty;
            if (state.Subtasks == null) return true;
            if (state.Subtasks.Count > MaxSubtasks)
            {
                error = "too many subtasks";
                return false;
            }

            for (int i = 0; i < state.Subtasks.Count; i++)
            {
                CommanderSubtaskState subtask = state.Subtasks[i];
                if (subtask == null)
                {
                    error = "null subtask";
                    return false;
                }

                if (subtask.Kind != SubtaskKind.Oca && subtask.Kind != SubtaskKind.Strike &&
                    subtask.Kind != SubtaskKind.Sead && subtask.Kind != SubtaskKind.Cas &&
                    subtask.Kind != SubtaskKind.Dca && subtask.Kind != SubtaskKind.Cap &&
                    subtask.Kind != SubtaskKind.Seize && subtask.Kind != SubtaskKind.Scout)
                {
                    error = "unknown subtask kind";
                    return false;
                }

                if (!CommanderText.Finite(subtask.X) || !CommanderText.Finite(subtask.Z) ||
                    !CommanderText.Finite(subtask.Radius) || subtask.Radius < MinRadius || subtask.Radius > MaxRadius)
                {
                    error = "subtask position or radius out of range";
                    return false;
                }

                if ((subtask.Code ?? string.Empty).Length > MaxCode ||
                    (subtask.Label ?? string.Empty).Length > MaxSubtaskLabel)
                {
                    error = "subtask text too long";
                    return false;
                }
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
            for (int i = 0; i < state.Subtasks.Count && i < MaxSubtasks; i++)
            {
                CommanderSubtaskState subtask = state.Subtasks[i];
                if (subtask == null) continue;
                var kept = new CommanderSubtaskState();
                kept.Kind = subtask.Kind;
                kept.Code = CommanderText.Clamp(subtask.Code, MaxCode);
                kept.Label = CommanderText.Clamp(subtask.Label, MaxSubtaskLabel);
                kept.X = subtask.X;
                kept.Z = subtask.Z;
                kept.Radius = ClampRadius(subtask.Radius);
                kept.UnitId = subtask.UnitId;
                copy.Subtasks.Add(kept);
            }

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
