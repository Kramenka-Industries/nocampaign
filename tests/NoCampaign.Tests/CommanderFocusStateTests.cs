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
            SubtasksTravelAndAreBounded();
        }

        private static void SubtasksTravelAndAreBounded()
        {
            var focus = new Focus();
            focus.Id = "objective:alpha";
            focus.Kind = FocusKind.Objective;
            focus.Label = "Alpha";
            focus.Position = new MapPos(1000f, 0f);
            focus.Radius = 4000f;
            var strike = new Subtask();
            strike.Kind = SubtaskKind.Strike;
            strike.Code = "STRIKE";
            strike.Label = "Alpha";
            strike.Position = new MapPos(1000f, 0f);
            strike.Radius = 2000f;
            focus.Subtasks.Add(strike);
            var sead = new Subtask();
            sead.Kind = SubtaskKind.Sead;
            sead.Code = "SEAD";
            sead.Label = "enemy AD";
            sead.Position = new MapPos(1500f, 500f);
            sead.Radius = 1200f;
            sead.UnitId = 9;
            focus.Subtasks.Add(sead);

            CommanderFocusState state = CommanderFocusState.FromFocus(focus, 3, "Boscali");
            string error;
            Program.Check(CommanderFocusState.TryValidate(state, out error), "state with subtasks is valid: " + error);
            Program.Equal(2, state.Subtasks.Count, "both subtasks carried");
            Program.Equal(SubtaskKind.Sead, state.Subtasks[1].Kind, "subtask kind kept");
            Program.Equal(1500f, state.Subtasks[1].X, "subtask east kept");
            Program.Equal(1200f, state.Subtasks[1].Radius, "subtask radius kept");
            Program.Equal(9u, state.Subtasks[1].UnitId, "subtask unit kept");

            CommanderFocusState tooMany = Good();
            for (int i = 0; i < CommanderFocusState.MaxSubtasks + 1; i++)
            {
                var extra = new CommanderSubtaskState();
                extra.Kind = SubtaskKind.Cas;
                extra.Code = "CAS";
                extra.Label = "ground";
                extra.Radius = 1500f;
                tooMany.Subtasks.Add(extra);
            }

            Program.Check(!CommanderFocusState.TryValidate(tooMany, out error), "more than three subtasks rejected");

            CommanderFocusState capState = Good();
            var cap = new CommanderSubtaskState();
            cap.Kind = SubtaskKind.Cap;
            cap.Code = "CAP";
            cap.Label = "enemy air";
            cap.Radius = 1500f;
            capState.Subtasks.Add(cap);
            Program.Check(CommanderFocusState.TryValidate(capState, out error), "CAP subtask is valid: " + error);

            CommanderFocusState seizeState = Good();
            var seize = new CommanderSubtaskState();
            seize.Kind = SubtaskKind.Seize;
            seize.Code = "SEIZE";
            seize.Label = "Feldspar";
            seize.Radius = 2000f;
            seizeState.Subtasks.Add(seize);
            Program.Check(CommanderFocusState.TryValidate(seizeState, out error), "SEIZE subtask is valid: " + error);

            CommanderFocusState planState = Good();
            var plan = new CommanderPlanState();
            plan.AttackFromName = "Feldspar";
            plan.AttackFromX = 100f;
            plan.AttackFromZ = 200f;
            plan.DefendName = "Base";
            plan.DefendX = 0f;
            plan.DefendZ = 0f;
            planState.Plan = plan;
            Program.Check(CommanderFocusState.TryValidate(planState, out error), "plan state is valid: " + error);

            CommanderFocusState badPlan = Good();
            badPlan.Plan = new CommanderPlanState { AttackFromName = "X", DefendName = "Y", AttackFromX = float.NaN };
            Program.Check(!CommanderFocusState.TryValidate(badPlan, out error), "non-finite plan position rejected");

            CommanderFocusState longPlanName = Good();
            longPlanName.Plan = new CommanderPlanState
            {
                AttackFromName = new string('p', CommanderFocusState.MaxFaction + 1),
                DefendName = "B",
            };
            Program.Check(!CommanderFocusState.TryValidate(longPlanName, out error), "oversized plan name rejected");

            CommanderFocusState prepState = Good();
            var prep = new CommanderPrepState();
            prep.Kind = PrepKind.Tbm;
            prep.Code = "TBM";
            prep.Label = "HLT TBM Launcher";
            prep.Radius = 1500f;
            prep.UnitId = 7;
            prepState.Preparation.Add(prep);
            prepState.StrategicReached = false;
            Program.Check(CommanderFocusState.TryValidate(prepState, out error), "preparation is valid: " + error);

            CommanderFocusState tooManyPrep = Good();
            for (int i = 0; i < CommanderFocusState.MaxPrep + 1; i++)
            {
                var extra = new CommanderPrepState();
                extra.Kind = PrepKind.AirDefence;
                extra.Code = "AD";
                extra.Label = "Base";
                extra.Radius = 5000f;
                tooManyPrep.Preparation.Add(extra);
            }

            Program.Check(!CommanderFocusState.TryValidate(tooManyPrep, out error), "more than five preparations rejected");

            CommanderFocusState badPrep = Good();
            var brokenPrep = new CommanderPrepState();
            brokenPrep.Kind = (PrepKind)77;
            brokenPrep.Code = "X";
            brokenPrep.Label = "x";
            brokenPrep.Radius = 1500f;
            badPrep.Preparation.Add(brokenPrep);
            Program.Check(!CommanderFocusState.TryValidate(badPrep, out error), "unknown preparation kind rejected");

            CommanderFocusState farPrep = Good();
            var farPrepTask = new CommanderPrepState();
            farPrepTask.Kind = PrepKind.Scout;
            farPrepTask.Code = "SCOUT";
            farPrepTask.Label = "Aa12";
            farPrepTask.Radius = 1f;
            farPrep.Preparation.Add(farPrepTask);
            Program.Check(!CommanderFocusState.TryValidate(farPrep, out error), "preparation radius out of range rejected");

            CommanderFocusState scoutState = Good();
            var scout = new CommanderSubtaskState();
            scout.Kind = SubtaskKind.Scout;
            scout.Code = "SCOUT";
            scout.Label = "Aa12";
            scout.Radius = 1500f;
            scoutState.Subtasks.Add(scout);
            Program.Check(CommanderFocusState.TryValidate(scoutState, out error), "SCOUT subtask is valid: " + error);

            CommanderFocusState badSubtask = Good();
            var broken = new CommanderSubtaskState();
            broken.Kind = (SubtaskKind)42;
            broken.Code = "X";
            broken.Label = "x";
            broken.Radius = 1500f;
            badSubtask.Subtasks.Add(broken);
            Program.Check(!CommanderFocusState.TryValidate(badSubtask, out error), "unknown subtask kind rejected");

            CommanderFocusState farSubtask = Good();
            var far = new CommanderSubtaskState();
            far.Kind = SubtaskKind.Dca;
            far.Code = "DCA";
            far.Label = "base";
            far.Radius = 1f;
            farSubtask.Subtasks.Add(far);
            Program.Check(!CommanderFocusState.TryValidate(farSubtask, out error), "subtask radius out of range rejected");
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
