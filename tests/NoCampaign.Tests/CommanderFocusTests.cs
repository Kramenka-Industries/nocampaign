using NoCampaign.Commander;

namespace NoCampaign.Tests
{
    /// <summary>Scoring, ranking and the hold/swap rules of <see cref="CommanderFocusModel"/>.</summary>
    internal static class CommanderFocusTests
    {
        private const float Now = 1000f;

        internal static void Run()
        {
            EmptyInputsGiveNoFocus();
            SingleObjectiveBecomesFocus();
            SameInputsGiveTheSameAnswer();
            TiesPreferTheIncumbent();
            HoldKeepsTheIncumbent();
            AfterTheHoldABetterChallengerWins();
            TheSwapMarginProtectsTheIncumbent();
            ACompletedIncumbentIsReplacedAtOnce();
            ObjectivesWithoutPositionOrFactionAreIgnored();
            ObjectivesWithoutWeightAreIgnored();
            ProgressLowersValue();
            EnemiesNearAnAirbaseGiveADefendFocus();
            LongLabelsAndReasonsAreClamped();
        }

        private static void EmptyInputsGiveNoFocus()
        {
            var decision = CommanderFocusModel.Evaluate(new CommanderInputs { Now = Now }, new CommanderTuning());
            Program.Check(decision.Focus == null, "no candidates means no focus");
            Program.Check(!decision.Changed, "no previous focus means nothing changed");
        }

        private static void SingleObjectiveBecomesFocus()
        {
            CommanderInputs inputs = Base();
            inputs.Objectives.Add(Objective("alpha", 500f));
            FocusDecision decision = CommanderFocusModel.Evaluate(inputs, new CommanderTuning());

            Program.Check(decision.Focus != null, "one objective is a focus");
            Program.Equal("objective:alpha", decision.Focus.Id, "focus id");
            Program.Equal(FocusKind.Objective, decision.Focus.Kind, "focus kind");
            Program.Check(decision.Changed, "first focus changed");
            Program.Equal(500f, decision.Focus.Radius, "radius follows the objective");
            Program.Equal("alpha", decision.Focus.Label, "label");
            Program.Check(decision.Focus.Factors.Count == 5, "factor breakdown kept");
        }

        private static void SameInputsGiveTheSameAnswer()
        {
            CommanderInputs first = Base();
            first.Objectives.Add(Objective("alpha", 0f));
            first.Objectives.Add(Objective("bravo", 0f, CommanderObjectiveTypes.DestroyUnits));
            FocusDecision one = CommanderFocusModel.Evaluate(first, new CommanderTuning());

            CommanderInputs second = Base();
            second.Objectives.Add(Objective("alpha", 0f));
            second.Objectives.Add(Objective("bravo", 0f, CommanderObjectiveTypes.DestroyUnits));
            FocusDecision two = CommanderFocusModel.Evaluate(second, new CommanderTuning());

            Program.Equal(one.Focus.Id, two.Focus.Id, "same inputs pick the same focus");
            Program.Near(one.Focus.Score, two.Focus.Score, 0.0001f, "same score");
            Program.Equal(one.Ranked.Count, two.Ranked.Count, "same candidate count");
        }

        private static void TiesPreferTheIncumbent()
        {
            var tuning = new CommanderTuning();
            CommanderInputs inputs = Base();
            inputs.Objectives.Add(Objective("alpha", 0f));
            inputs.Objectives.Add(Objective("bravo", 0f));
            FocusDecision first = CommanderFocusModel.Evaluate(inputs, tuning);
            Program.Equal("objective:alpha", first.Focus.Id, "ties break on id");

            inputs.Now = Now + 500f;
            inputs.Previous = first.Focus;
            inputs.PreviousSince = Now;
            FocusDecision second = CommanderFocusModel.Evaluate(inputs, tuning);
            Program.Equal("objective:alpha", second.Focus.Id, "an equal challenger never replaces the incumbent");
            Program.Check(!second.Changed, "an equal challenger is no change");
        }

        private static void HoldKeepsTheIncumbent()
        {
            var tuning = new CommanderTuning();
            CommanderInputs inputs = Base();
            inputs.Objectives.Add(Objective("weak", 0f, CommanderObjectiveTypes.ReachUnits));
            FocusDecision first = CommanderFocusModel.Evaluate(inputs, tuning);

            CommanderInputs next = Base();
            next.Objectives.Add(Objective("weak", 0f, CommanderObjectiveTypes.ReachUnits));
            next.Objectives.Add(Objective("strong", 0f));
            next.Now = Now + 10f;
            next.Previous = first.Focus;
            next.PreviousSince = Now;
            FocusDecision second = CommanderFocusModel.Evaluate(next, tuning);

            Program.Equal("objective:weak", second.Focus.Id, "hold time keeps the weaker incumbent");
            Program.Check(!second.Changed, "holding is not a change");
        }

        private static void AfterTheHoldABetterChallengerWins()
        {
            var tuning = new CommanderTuning();
            CommanderInputs inputs = Base();
            inputs.Objectives.Add(Objective("weak", 0f, CommanderObjectiveTypes.ReachUnits));
            FocusDecision first = CommanderFocusModel.Evaluate(inputs, tuning);

            CommanderInputs next = Base();
            next.Objectives.Add(Objective("weak", 0f, CommanderObjectiveTypes.ReachUnits));
            next.Objectives.Add(Objective("strong", 0f));
            next.Now = Now + 120f;
            next.Previous = first.Focus;
            next.PreviousSince = Now;
            FocusDecision second = CommanderFocusModel.Evaluate(next, tuning);

            Program.Equal("objective:strong", second.Focus.Id, "a clearly better challenger wins after the hold");
            Program.Check(second.Changed, "a new focus is a change");
        }

        private static void TheSwapMarginProtectsTheIncumbent()
        {
            var tuning = new CommanderTuning();
            CommanderInputs inputs = Base();
            inputs.Objectives.Add(Objective("reach", 0f, CommanderObjectiveTypes.ReachWaypoints));
            FocusDecision first = CommanderFocusModel.Evaluate(inputs, tuning);

            CommanderInputs next = Base();
            next.Objectives.Add(Objective("reach", 0f, CommanderObjectiveTypes.ReachWaypoints));
            next.Objectives.Add(Objective("units", 0f, CommanderObjectiveTypes.ReachUnits));
            next.Now = Now + 120f;
            next.Previous = first.Focus;
            next.PreviousSince = Now;
            FocusDecision second = CommanderFocusModel.Evaluate(next, tuning);

            Program.Equal("objective:reach", second.Focus.Id, "a challenger inside the swap margin does not replace");
            Program.Check(!second.Changed, "keeping the incumbent is no change");
        }

        private static void ACompletedIncumbentIsReplacedAtOnce()
        {
            var tuning = new CommanderTuning();
            CommanderInputs inputs = Base();
            inputs.Objectives.Add(Objective("done", 0f));
            FocusDecision first = CommanderFocusModel.Evaluate(inputs, tuning);

            CommanderInputs next = Base();
            next.Objectives.Add(Objective("other", 0f));
            next.Now = Now + 5f;
            next.Previous = first.Focus;
            next.PreviousSince = Now;
            FocusDecision second = CommanderFocusModel.Evaluate(next, tuning);

            Program.Equal("objective:other", second.Focus.Id, "a completed focus is replaced without waiting");
            Program.Check(second.Changed, "replacement is a change");
        }

        private static void ObjectivesWithoutPositionOrFactionAreIgnored()
        {
            CommanderInputs inputs = Base();
            ObjectiveInput noPosition = Objective("hidden", 0f);
            noPosition.HasPosition = false;
            inputs.Objectives.Add(noPosition);
            ObjectiveInput otherFaction = Objective("theirs", 0f);
            otherFaction.FactionMatches = false;
            inputs.Objectives.Add(otherFaction);

            FocusDecision decision = CommanderFocusModel.Evaluate(inputs, new CommanderTuning());
            Program.Check(decision.Focus == null, "objectives without a position or for another faction are skipped");
        }

        private static void ObjectivesWithoutWeightAreIgnored()
        {
            CommanderInputs inputs = Base();
            inputs.Objectives.Add(Objective("timer", 0f, CommanderObjectiveTypes.WaitSeconds));
            inputs.Objectives.Add(Objective("talk", 0f, CommanderObjectiveTypes.DialogueBox));

            FocusDecision decision = CommanderFocusModel.Evaluate(inputs, new CommanderTuning());
            Program.Check(decision.Focus == null, "objectives with no combat value are skipped");
        }

        private static void ProgressLowersValue()
        {
            var tuning = new CommanderTuning();
            CommanderInputs fresh = Base();
            fresh.Objectives.Add(Objective("alpha", 0f));
            FocusDecision early = CommanderFocusModel.Evaluate(fresh, tuning);

            CommanderInputs late = Base();
            ObjectiveInput almost = Objective("alpha", 0f);
            almost.Progress = 0.9f;
            late.Objectives.Add(almost);
            FocusDecision finished = CommanderFocusModel.Evaluate(late, tuning);

            Program.Check(finished.Focus.Score < early.Focus.Score, "a nearly finished objective scores lower");
        }

        private static void EnemiesNearAnAirbaseGiveADefendFocus()
        {
            CommanderInputs inputs = Base();
            inputs.Airbases[0].Name = "Feldspar";
            inputs.Enemies.Add(new EnemyContactInput { UnitId = 7, Position = new MapPos(1000f, 0f), StrategicPriority = 1f });

            FocusDecision decision = CommanderFocusModel.Evaluate(inputs, new CommanderTuning());
            Program.Check(decision.Focus != null, "an enemy near our base is a focus");
            Program.Equal(FocusKind.Defend, decision.Focus.Kind, "defend kind");
            Program.Equal("airbase:Feldspar", decision.Focus.Id, "defend id");
            Program.Equal("enemy near Feldspar", decision.Focus.Reason, "defend reason");
            Program.Check(decision.Focus.Factors[1].Value > 1f, "pressure raises urgency");
        }

        private static void LongLabelsAndReasonsAreClamped()
        {
            CommanderInputs inputs = Base();
            inputs.Airbases[0].Name = new string('A', 80);
            inputs.Enemies.Add(new EnemyContactInput { UnitId = 1, Position = new MapPos(50f, 0f), StrategicPriority = 1f });

            FocusDecision decision = CommanderFocusModel.Evaluate(inputs, new CommanderTuning());
            Program.Check(decision.Focus.Label.Length <= CommanderFocusModel.MaxLabel, "label clamped to 32");
            Program.Check(decision.Focus.Reason.Length <= CommanderFocusModel.MaxReason, "reason clamped to 48");

            CommanderInputs odd = Base();
            ObjectiveInput weird = Objective("a\nb", 0f);
            weird.Label = "nul\u0000and\u0001ctrl\u00e9";
            odd.Objectives.Add(weird);
            FocusDecision cleaned = CommanderFocusModel.Evaluate(odd, new CommanderTuning());
            for (int i = 0; i < cleaned.Focus.Label.Length; i++)
            {
                Program.Check(cleaned.Focus.Label[i] >= ' ' && cleaned.Focus.Label[i] <= '~', "label is printable ASCII");
            }
        }

        private static CommanderInputs Base()
        {
            var inputs = new CommanderInputs();
            inputs.Now = Now;
            inputs.FreeAiSlots = 1;
            inputs.Airbases.Add(new OwnAssetInput { Name = "Base", Position = new MapPos(0f, 0f), CanLaunch = true });
            return inputs;
        }

        private static ObjectiveInput Objective(string id, float radius, int type = CommanderObjectiveTypes.CaptureAirbase)
        {
            var objective = new ObjectiveInput();
            objective.Id = id;
            objective.Label = id;
            objective.Type = type;
            objective.Position = new MapPos(0f, 0f);
            objective.Radius = radius;
            objective.HasPosition = true;
            objective.FactionMatches = true;
            return objective;
        }
    }
}
