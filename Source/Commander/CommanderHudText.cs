using System.Collections.Generic;
using System.Text;

// The wording of the 3D HUD focus callout and the debug view, kept free of Unity types so it can be unit-tested.
// The callout reads like the map label: "PRIORITY · <label>" and the reason under it, with the faction name in
// front when the focus is not the player's own (a spectator, or the other side's focus for a spectator).
namespace NoCampaign.Commander
{
    public static class CommanderHudText
    {
        /// <summary>The callout text for one focus state, or empty when there is nothing to show.</summary>
        public static string Callout(CommanderFocusState state, bool withFaction)
        {
            if (state == null || string.IsNullOrEmpty(state.Label)) return string.Empty;

            string title = withFaction && !string.IsNullOrEmpty(state.Faction)
                ? state.Faction + " \u00b7 " + state.Label
                : state.Label;
            if (state.StrategicReached) title = "NUCLEAR RELEASE \u00b7 " + title;

            string text = "PRIORITY \u00b7 " + title;
            if (!string.IsNullOrEmpty(state.Reason)) text += "\n" + state.Reason;
            return text;
        }

        /// <summary>The debug view's lines for the displayed states and, when the server scored them, the ranking.</summary>
        public static List<string> DebugLines(IReadOnlyList<CommanderFocusState> states, IReadOnlyList<string> ranked,
            bool server)
        {
            var lines = new List<string>();
            FillDebugLines(lines, states, ranked, server);
            return lines;
        }

        /// <summary>Appends the debug view's lines to <paramref name="lines"/>, so a caller can reuse its list.</summary>
        public static void FillDebugLines(List<string> lines, IReadOnlyList<CommanderFocusState> states,
            IReadOnlyList<string> ranked, bool server)
        {
            lines.Add("[NoCampaign] commander debug (" + (server ? "server" : "client") + ")");
            if (states == null || states.Count == 0)
            {
                lines.Add("no focus");
            }
            else
            {
                for (int i = 0; i < states.Count; i++)
                {
                    CommanderFocusState state = states[i];
                    if (state == null) continue;
                    lines.Add(state.Faction + "  rev " + state.Revision + "  " + state.Kind + "  " + state.Label +
                              "  r=" + state.Radius.ToString("0") + (state.StrategicReached ? "  STRATEGIC" : string.Empty));
                    if (state.Subtasks != null && state.Subtasks.Count > 0)
                    {
                        lines.Add("  tasks: " + JoinSubtasks(state.Subtasks));
                    }

                    if (state.Preparation != null && state.Preparation.Count > 0)
                    {
                        lines.Add("  prep:  " + JoinPrep(state.Preparation));
                    }

                    if (state.Plan != null)
                    {
                        lines.Add("  plan:  attack from " + state.Plan.AttackFromName + ", hold " + state.Plan.DefendName);
                    }
                }
            }

            if (ranked != null && ranked.Count > 0)
            {
                lines.Add("ranked:");
                for (int i = 0; i < ranked.Count; i++)
                {
                    lines.Add("  " + ranked[i]);
                }
            }
            else if (!server)
            {
                lines.Add("(ranking is server-side only)");
            }
        }

        private static string JoinSubtasks(List<CommanderSubtaskState> subtasks)
        {
            var builder = new StringBuilder();
            for (int i = 0; i < subtasks.Count; i++)
            {
                if (i > 0) builder.Append("; ");
                CommanderSubtaskState subtask = subtasks[i];
                if (subtask == null) continue;
                builder.Append(subtask.Code).Append(' ').Append(subtask.Label);
            }

            return builder.ToString();
        }

        private static string JoinPrep(List<CommanderPrepState> prep)
        {
            var builder = new StringBuilder();
            for (int i = 0; i < prep.Count; i++)
            {
                if (i > 0) builder.Append("; ");
                CommanderPrepState task = prep[i];
                if (task == null) continue;
                builder.Append(task.Code).Append(' ').Append(task.Label);
            }

            return builder.ToString();
        }
    }
}
