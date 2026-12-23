using System.Collections.Generic;
using NoCampaign.Commander;

namespace NoCampaign.Tests
{
    /// <summary>The 3D HUD callout and the debug view wording.</summary>
    internal static class CommanderHudTextTests
    {
        internal static void Run()
        {
            TheCalloutNamesThePriorityAndReason();
            TheCalloutNamesTheFactionForAnotherSide();
            AStrategicFocusSaysNuclearRelease();
            AnEmptyStateHasNoCallout();
            TheDebugViewListsTheStateAndTheRanking();
        }

        private static void TheCalloutNamesThePriorityAndReason()
        {
            CommanderFocusState state = State("Boscali", "Feldspar", "objective in reach");
            string text = CommanderHudText.Callout(state, false);
            Program.Equal("PRIORITY \u00b7 Feldspar\nobjective in reach", text, "own focus callout");
        }

        private static void TheCalloutNamesTheFactionForAnotherSide()
        {
            CommanderFocusState state = State("Boscali", "Feldspar", "objective in reach");
            string text = CommanderHudText.Callout(state, true);
            Program.Equal("PRIORITY \u00b7 Boscali \u00b7 Feldspar\nobjective in reach", text, "spectator callout names the faction");

            CommanderFocusState noReason = State("Boscali", "Feldspar", string.Empty);
            Program.Equal("PRIORITY \u00b7 Feldspar", CommanderHudText.Callout(noReason, false), "no reason line when empty");
        }

        private static void AStrategicFocusSaysNuclearRelease()
        {
            CommanderFocusState state = State("Boscali", "Feldspar", "objective in reach");
            state.StrategicReached = true;
            string text = CommanderHudText.Callout(state, false);
            Program.Check(text.StartsWith("PRIORITY \u00b7 NUCLEAR RELEASE \u00b7 Feldspar"), "strategic callout says nuclear release");
        }

        private static void AnEmptyStateHasNoCallout()
        {
            Program.Equal(string.Empty, CommanderHudText.Callout(null, false), "no state, no callout");
            Program.Equal(string.Empty, CommanderHudText.Callout(State("Boscali", string.Empty, "x"), false), "no label, no callout");
        }

        private static void TheDebugViewListsTheStateAndTheRanking()
        {
            CommanderFocusState state = State("Boscali", "Feldspar", "objective in reach");
            var subtask = new CommanderSubtaskState { Kind = SubtaskKind.Sead, Code = "SEAD", Label = "enemy AD" };
            state.Subtasks.Add(subtask);
            var prep = new CommanderPrepState { Kind = PrepKind.Tbm, Code = "TBM", Label = "HLT TBM Launcher" };
            state.Preparation.Add(prep);
            state.Plan = new CommanderPlanState { AttackFromName = "Feldspar", DefendName = "Base" };

            var states = new List<CommanderFocusState> { state };
            var ranked = new List<string> { "0.92  objective:feldspar  v=0.90" };
            List<string> lines = CommanderHudText.DebugLines(states, ranked, true);

            Program.Check(lines[0].Contains("server"), "server debug header");
            bool hasState = false, hasTasks = false, hasPrep = false, hasPlan = false, hasRanked = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (line.Contains("Boscali") && line.Contains("Feldspar") && line.Contains("rev ")) hasState = true;
                if (line.StartsWith("  tasks:") && line.Contains("SEAD enemy AD")) hasTasks = true;
                if (line.StartsWith("  prep:") && line.Contains("TBM HLT TBM Launcher")) hasPrep = true;
                if (line.StartsWith("  plan:") && line.Contains("attack from Feldspar") && line.Contains("hold Base")) hasPlan = true;
                if (line.Contains("objective:feldspar")) hasRanked = true;
            }

            Program.Check(hasState, "state line");
            Program.Check(hasTasks, "tasks line");
            Program.Check(hasPrep, "prep line");
            Program.Check(hasPlan, "plan line");
            Program.Check(hasRanked, "ranked line");

            List<string> clientLines = CommanderHudText.DebugLines(states, null, false);
            bool saysServerOnly = false;
            for (int i = 0; i < clientLines.Count; i++)
            {
                if (clientLines[i].Contains("server-side only")) saysServerOnly = true;
            }

            Program.Check(saysServerOnly, "a client says the ranking is server-side only");

            List<string> empty = CommanderHudText.DebugLines(null, null, true);
            bool saysNoFocus = false;
            for (int i = 0; i < empty.Count; i++)
            {
                if (empty[i] == "no focus") saysNoFocus = true;
            }

            Program.Check(saysNoFocus, "no focus says so");
        }

        private static CommanderFocusState State(string faction, string label, string reason)
        {
            var state = new CommanderFocusState();
            state.Protocol = CommanderFocusState.CurrentProtocol;
            state.Faction = faction;
            state.Label = label;
            state.Reason = reason;
            state.Revision = 3;
            state.Radius = 4000f;
            state.Kind = FocusKind.Objective;
            return state;
        }
    }
}
