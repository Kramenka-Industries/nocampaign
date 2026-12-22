using NoCampaign.Commander;

namespace NoCampaign.Tests
{
    /// <summary>The grand plan: what is attacked first, where from and what is held, for 20 minutes at a time.</summary>
    internal static class CommanderPlanTests
    {
        private const float Now = 1000f;

        internal static void Run()
        {
            APlanIsMadeOnTheFirstEvaluation();
            ThePlanNamesTheAttackLineAndTheAnchorBase();
            ThePlanPinsTheFocusForTwentyMinutes();
            AfterTwentyMinutesThePlanIsReviewed();
            ACompletedTargetReplacesThePlanAtOnce();
            ANeutralisedLauncherSiteReplansAtOnce();
            ASuccessfulBaseCaptureReplansAtOnce();
            NoTargetsLeftClearsThePlan();
            ObjectivesBeatDefendCandidatesInThePlan();
            AThreatDoesNotChangeTheFocusWhileThePlanLives();
            TheScreenFallsBackToTheAnchorBase();
        }

        private static void APlanIsMadeOnTheFirstEvaluation()
        {
            CommanderInputs inputs = Base();
            inputs.Objectives.Add(Objective("alpha", 0f));
            FocusDecision decision = CommanderFocusModel.Evaluate(inputs, new CommanderTuning());
            Program.Check(decision.Plan != null, "a plan is made");
            Program.Equal("objective:alpha", decision.Plan.TargetId, "the plan targets the top objective");
            Program.Equal("alpha", decision.Plan.TargetLabel, "plan label");
            Program.Near(Now, decision.Plan.StartedAt, 0.001f, "plan start time");
        }

        private static void ThePlanNamesTheAttackLineAndTheAnchorBase()
        {
            CommanderInputs inputs = Base();
            inputs.Airbases.Add(new OwnAssetInput { Name = "Feldspar", Position = new MapPos(5000f, 0f), CanLaunch = true });
            inputs.Objectives.Add(Objective("alpha", 0f));
            inputs.Objectives[0].Position = new MapPos(10000f, 0f);

            // Enemies sit on Feldspar, so it is the base under pressure (the anchor to hold).
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 1, Position = new MapPos(6000f, 0f), StrategicPriority = 1f, Class = EnemyClass.Ground, AgeSeconds = 30f,
            });

            FocusDecision decision = CommanderFocusModel.Evaluate(inputs, new CommanderTuning());
            Program.Check(decision.Plan != null, "a plan is made");
            Program.Equal("Feldspar", decision.Plan.AttackFromName, "the attack line starts at the nearest launch base");
            Program.Equal("Feldspar", decision.Plan.DefendName, "the anchor is the base under pressure");
        }

        private static void ThePlanPinsTheFocusForTwentyMinutes()
        {
            var tuning = new CommanderTuning();
            CommanderInputs first = Base();
            first.Objectives.Add(Objective("weak", 0f, CommanderObjectiveTypes.ReachUnits));
            FocusDecision one = CommanderFocusModel.Evaluate(first, tuning);
            Program.Equal("objective:weak", one.Focus.Id, "the weak objective is the plan target first");

            // A far better objective appears a minute later: the plan still holds.
            CommanderInputs next = Base();
            next.Objectives.Add(Objective("weak", 0f, CommanderObjectiveTypes.ReachUnits));
            next.Objectives.Add(Objective("strong", 0f));
            next.Now = Now + 60f;
            next.Previous = one.Focus;
            FocusDecision two = CommanderFocusModel.Evaluate(next, tuning);
            Program.Equal("objective:weak", two.Focus.Id, "the focus stays on the plan target");
            Program.Check(!two.Changed, "the focus did not change");
            Program.Equal(one.Plan.StartedAt, two.Plan.StartedAt, "the plan start time did not move");
        }

        private static void AfterTwentyMinutesThePlanIsReviewed()
        {
            var tuning = new CommanderTuning();
            CommanderInputs first = Base();
            first.Objectives.Add(Objective("weak", 0f, CommanderObjectiveTypes.ReachUnits));
            FocusDecision one = CommanderFocusModel.Evaluate(first, tuning);

            CommanderInputs next = Base();
            next.Objectives.Add(Objective("weak", 0f, CommanderObjectiveTypes.ReachUnits));
            next.Objectives.Add(Objective("strong", 0f));
            next.Now = Now + 1300f;
            next.Previous = one.Focus;
            FocusDecision two = CommanderFocusModel.Evaluate(next, tuning);
            Program.Equal("objective:strong", two.Focus.Id, "after the plan hold a better objective is taken up");
            Program.Near(Now + 1300f, two.Plan.StartedAt, 0.001f, "the new plan starts now");
            Program.Check(two.Changed, "the focus changed");
        }

        private static void ACompletedTargetReplacesThePlanAtOnce()
        {
            var tuning = new CommanderTuning();
            CommanderInputs first = Base();
            first.Objectives.Add(Objective("done", 0f));
            FocusDecision one = CommanderFocusModel.Evaluate(first, tuning);

            CommanderInputs next = Base();
            next.Objectives.Add(Objective("other", 0f));
            next.Now = Now + 30f;
            next.Previous = one.Focus;
            FocusDecision two = CommanderFocusModel.Evaluate(next, tuning);
            Program.Equal("objective:other", two.Focus.Id, "a finished target is replaced at once");
            Program.Equal("objective:other", two.Plan.TargetId, "the plan moves to the new target");
            Program.Near(Now + 30f, two.Plan.StartedAt, 0.001f, "the new plan starts when the old target was reached");
        }

        private static void ANeutralisedLauncherSiteReplansAtOnce()
        {
            // The plan target is the destroy-units objective on the TBM launcher site. Twelve minutes in the
            // objective completes: the focus and the plan move on at once, without waiting for the 20 minutes.
            var tuning = new CommanderTuning();
            CommanderInputs first = Base();
            first.Objectives.Add(Objective("tbm-site", 0f, CommanderObjectiveTypes.DestroyUnits));
            FocusDecision one = CommanderFocusModel.Evaluate(first, tuning);

            CommanderInputs next = Base();
            next.Objectives.Add(Objective("next-target", 0f, CommanderObjectiveTypes.CaptureAirbase));
            next.Now = Now + 720f;
            next.Previous = one.Focus;
            FocusDecision two = CommanderFocusModel.Evaluate(next, tuning);

            Program.Equal("objective:next-target", two.Focus.Id, "the focus moves to the next objective");
            Program.Equal("objective:next-target", two.Plan.TargetId, "the plan moves to the next objective");
            Program.Check(two.Changed, "reaching the target is a focus change");
            Program.Near(Now + 720f, two.Plan.StartedAt, 0.001f, "the new plan starts at once");
        }

        private static void ASuccessfulBaseCaptureReplansAtOnce()
        {
            var tuning = new CommanderTuning();
            CommanderInputs first = Base();
            ObjectiveInput capture = Objective("feldspar", 0f, CommanderObjectiveTypes.CaptureAirbase);
            capture.CaptureTargetOwner = AirbaseOwnership.Enemy;
            first.Objectives.Add(capture);
            FocusDecision one = CommanderFocusModel.Evaluate(first, tuning);

            // Five minutes in the base is ours: the capture objective is gone from the live list.
            CommanderInputs next = Base();
            next.Objectives.Add(Objective("alpha", 0f, CommanderObjectiveTypes.DestroyUnits));
            next.Now = Now + 300f;
            next.Previous = one.Focus;
            FocusDecision two = CommanderFocusModel.Evaluate(next, tuning);

            Program.Equal("objective:alpha", two.Focus.Id, "a captured base moves the focus at once");
            Program.Equal("objective:alpha", two.Plan.TargetId, "a captured base moves the plan at once");
            Program.Near(Now + 300f, two.Plan.StartedAt, 0.001f, "the new plan starts at once");
        }

        private static void NoTargetsLeftClearsThePlan()
        {
            var tuning = new CommanderTuning();
            CommanderInputs first = Base();
            first.Objectives.Add(Objective("done", 0f));
            FocusDecision one = CommanderFocusModel.Evaluate(first, tuning);

            CommanderInputs next = Base();
            next.Now = Now + 30f;
            next.Previous = one.Focus;
            FocusDecision two = CommanderFocusModel.Evaluate(next, tuning);
            Program.Check(two.Focus == null, "with nothing left there is no focus");
            Program.Check(two.Plan == null, "with nothing left there is no plan");
            Program.Check(two.Changed, "losing the target is a change");
        }

        private static void ObjectivesBeatDefendCandidatesInThePlan()
        {
            CommanderInputs inputs = Base();
            inputs.Objectives.Add(Objective("alpha", 0f, CommanderObjectiveTypes.ReachUnits));
            // A base right next to an enemy is a Defend candidate that could outscore the weak objective.
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 2, Position = new MapPos(0f, -49000f), StrategicPriority = 3f, Class = EnemyClass.Ground, AgeSeconds = 10f,
            });

            FocusDecision decision = CommanderFocusModel.Evaluate(inputs, new CommanderTuning());
            Program.Check(decision.Plan != null, "a plan is made");
            Program.Equal("objective:alpha", decision.Plan.TargetId, "the grand plan attacks an objective, not a defence");
        }

        private static void AThreatDoesNotChangeTheFocusWhileThePlanLives()
        {
            var tuning = new CommanderTuning();
            CommanderInputs first = Base();
            first.Objectives.Add(Objective("alpha", 0f, CommanderObjectiveTypes.ReachUnits));
            FocusDecision one = CommanderFocusModel.Evaluate(first, tuning);

            CommanderInputs next = Base();
            next.Objectives.Add(Objective("alpha", 0f, CommanderObjectiveTypes.ReachUnits));
            next.Enemies.Add(new EnemyContactInput
            {
                UnitId = 3, Position = new MapPos(0f, -49000f), StrategicPriority = 3f, Class = EnemyClass.Ground, AgeSeconds = 10f,
            });
            next.Now = Now + 120f;
            next.Previous = one.Focus;
            FocusDecision two = CommanderFocusModel.Evaluate(next, tuning);

            Program.Equal("objective:alpha", two.Focus.Id, "an attack on our base does not change the plan");
            Program.Check(!two.Changed, "the focus did not change");
            bool countered = false;
            for (int i = 0; i < two.Focus.Subtasks.Count; i++)
            {
                if (two.Focus.Subtasks[i].Kind == SubtaskKind.Dca || two.Focus.Subtasks[i].Kind == SubtaskKind.Cas) countered = true;
            }

            Program.Check(countered, "the threat is answered by a subtask instead");
        }

        private static void TheScreenFallsBackToTheAnchorBase()
        {
            CommanderInputs inputs = Base();
            inputs.Airbases.Add(new OwnAssetInput { Name = "Feldspar", Position = new MapPos(30000f, 0f), CanLaunch = true });
            inputs.Objectives.Add(Objective("alpha", 0f));
            inputs.Objectives[0].Position = new MapPos(60000f, 0f);
            // Pressure on the home base (not on Feldspar), so the anchor is Base and nothing else is screened.
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 4, Position = new MapPos(0f, -49000f), StrategicPriority = 1f, Class = EnemyClass.Ground, AgeSeconds = 10f,
            });

            FocusDecision decision = CommanderFocusModel.Evaluate(inputs, new CommanderTuning());
            Program.Check(decision.Focus.Plan != null, "plan present");
            Program.Equal("Base", decision.Focus.Plan.DefendName, "the anchor is the base under pressure");

            Subtask dca = null;
            for (int i = 0; i < decision.Focus.Subtasks.Count; i++)
            {
                if (decision.Focus.Subtasks[i].Kind == SubtaskKind.Dca) dca = decision.Focus.Subtasks[i];
            }

            Program.Check(dca != null, "a screen is tasked");
            Program.Equal("Base", dca.Label, "the screen sits on the anchor base");
        }

        private static CommanderInputs Base()
        {
            var inputs = new CommanderInputs();
            inputs.Now = Now;
            inputs.FreeAiSlots = 1;
            inputs.Airbases.Add(new OwnAssetInput { Name = "Base", Position = new MapPos(0f, -50000f), CanLaunch = true });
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
            objective.Square = "S1";
            return objective;
        }
    }
}
