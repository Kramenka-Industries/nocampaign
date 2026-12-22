using NoCampaign.Commander;

namespace NoCampaign.Tests
{
    /// <summary>What the network and the overlay accept: version, bounds and finite numbers.</summary>
    internal static class CommanderFocusStateTests
    {
        internal static void Run()
        {
            AStateFromFocusIsValid();
            BadPayloadsAreRejected();
        }

        private static void AStateFromFocusIsValid()
        {
            var focus = new Focus();
            focus.Id = "objective:alpha";
            focus.Kind = FocusKind.Objective;
            focus.Label = "Alpha";
            focus.Reason = "objective in reach";
            focus.Position = new MapPos(1000f, -2000f);
            focus.Radius = 5000f;

            CommanderFocusState state = CommanderFocusState.FromFocus(focus, 7, "Boscali");
            string error;
            Program.Check(CommanderFocusState.TryValidate(state, out error), "a state made from a focus is valid: " + error);
            Program.Equal(CommanderFocusState.CurrentProtocol, state.Protocol, "protocol stamped");
            Program.Equal(7, state.Revision, "revision kept");
            Program.Equal(1000f, state.X, "east into X");
            Program.Equal(-2000f, state.Z, "north into Z");
            Program.Equal(FocusKind.Objective, state.Kind, "kind kept");
            Program.Equal("Alpha", state.Label, "label kept");
            Program.Equal("Boscali", state.Faction, "faction kept");
        }

        private static void BadPayloadsAreRejected()
        {
            string error;

            Program.Check(!CommanderFocusState.TryValidate(null, out error), "null rejected");

            CommanderFocusState wrongProtocol = Good();
            wrongProtocol.Protocol = CommanderFocusState.CurrentProtocol + 1;
            Program.Check(!CommanderFocusState.TryValidate(wrongProtocol, out error), "other protocol rejected");

            CommanderFocusState nan = Good();
            nan.X = float.NaN;
            Program.Check(!CommanderFocusState.TryValidate(nan, out error), "NaN position rejected");

            CommanderFocusState infinite = Good();
            infinite.Z = float.PositiveInfinity;
            Program.Check(!CommanderFocusState.TryValidate(infinite, out error), "infinite position rejected");

            CommanderFocusState tiny = Good();
            tiny.Radius = 10f;
            Program.Check(!CommanderFocusState.TryValidate(tiny, out error), "radius under the minimum rejected");

            CommanderFocusState huge = Good();
            huge.Radius = 1000000f;
            Program.Check(!CommanderFocusState.TryValidate(huge, out error), "radius over the maximum rejected");

            CommanderFocusState longLabel = Good();
            longLabel.Label = new string('x', CommanderFocusState.MaxLabel + 1);
            Program.Check(!CommanderFocusState.TryValidate(longLabel, out error), "oversized label rejected");

            CommanderFocusState longReason = Good();
            longReason.Reason = new string('x', CommanderFocusState.MaxReason + 1);
            Program.Check(!CommanderFocusState.TryValidate(longReason, out error), "oversized reason rejected");

            CommanderFocusState badKind = Good();
            badKind.Kind = (FocusKind)9;
            Program.Check(!CommanderFocusState.TryValidate(badKind, out error), "unknown kind rejected");

            CommanderFocusState longFaction = Good();
            longFaction.Faction = new string('f', CommanderFocusState.MaxFaction + 1);
            Program.Check(!CommanderFocusState.TryValidate(longFaction, out error), "oversized faction rejected");

            CommanderFocusState normalized = Good();
            normalized.Label = new string('y', 100);
            normalized.Radius = 5f;
            CommanderFocusState copy = CommanderFocusState.Normalize(normalized);
            Program.Check(CommanderFocusState.TryValidate(copy, out error), "normalised state is valid: " + error);
        }

        private static CommanderFocusState Good()
        {
            var state = new CommanderFocusState();
            state.Protocol = CommanderFocusState.CurrentProtocol;
            state.Kind = FocusKind.Objective;
            state.Revision = 1;
            state.X = 100f;
            state.Y = 0f;
            state.Z = 200f;
            state.Radius = 4000f;
            state.Faction = "Boscali";
            state.Label = "Alpha";
            state.Reason = "objective in reach";
            return state;
        }
    }
}
