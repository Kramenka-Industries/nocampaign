using System.Collections.Generic;

// Chooses one priority focus per faction from the mission's objectives and the enemy picture.
// Pure arithmetic over plain inputs: no Unity types, no game singletons, deterministic for the same inputs
// (candidates that tie break on their id). See docs/SLICE-01-FOCUS.md section 1.
namespace NoCampaign.Commander
{
    public static class CommanderFocusModel
    {
        public const int MaxLabel = 32;
        public const int MaxReason = 48;

        /// <summary>Chooses the focus. Never returns null; with nothing to score the focus is null and Changed says whether one was dropped.</summary>
        public static FocusDecision Evaluate(CommanderInputs inputs, CommanderTuning tuning)
        {
            if (inputs == null) inputs = new CommanderInputs();
            if (tuning == null) tuning = new CommanderTuning();

            var candidates = new List<FocusCandidate>();
            var objectives = inputs.Objectives;
            for (int i = 0; i < objectives.Count; i++)
            {
                FocusCandidate candidate = ScoreObjective(objectives[i], inputs, tuning);
                if (candidate != null)
                {
                    candidates.Add(candidate);
                }
            }

            var airbases = inputs.Airbases;
            for (int i = 0; i < airbases.Count; i++)
            {
                FocusCandidate candidate = ScoreDefend(airbases[i], inputs, tuning);
                if (candidate != null)
                {
                    candidates.Add(candidate);
                }
            }

            candidates.Sort(CompareCandidates);

            var decision = new FocusDecision();
            decision.Ranked = candidates;

            if (candidates.Count == 0)
            {
                decision.Focus = null;
                decision.Changed = inputs.Previous != null;
                return decision;
            }

            CommanderPlan plan = CommanderPlanModel.Choose(candidates, inputs, tuning,
                inputs.Previous == null ? null : inputs.Previous.Plan, inputs.Now);
            decision.Plan = plan;

            // The grand plan pins the focus: while its target is still live the commander stays on it and a
            // better-scoring objective does not pull the focus away until the plan is up for review (20 minutes).
            // Threats are answered by subtasks and preparations, not by changing the focus.
            FocusCandidate chosen = candidates[0];
            if (plan != null && !string.IsNullOrEmpty(plan.TargetId))
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i].Id == plan.TargetId)
                    {
                        chosen = candidates[i];
                        break;
                    }
                }
            }

            decision.Focus = ToFocus(chosen);
            decision.Focus.Plan = plan;
            CommanderSubtaskModel.Build(decision.Focus, inputs, tuning);
            CommanderPrepModel.Build(decision.Focus, inputs, tuning);
            decision.Changed = inputs.Previous == null || chosen.Id != inputs.Previous.Id;
            return decision;
        }

        private static FocusCandidate ScoreObjective(ObjectiveInput objective, CommanderInputs inputs, CommanderTuning tuning)
        {
            if (objective == null || !objective.HasPosition || !objective.FactionMatches)
            {
                return null;
            }

            // Our own airbase is not something to attack or capture: the commander never focuses on it.
            if (objective.TargetsOwnAirbase)
            {
                return null;
            }

            float weight = tuning.ObjectiveWeight(objective.Type);
            if (weight <= 0f)
            {
                return null;
            }

            float progress = Clamp01(objective.Progress);
            float value = weight * (1f - 0.5f * progress);
            float radius = objective.Radius > 0f ? objective.Radius : tuning.DefaultRadius;

            var candidate = new FocusCandidate();
            candidate.Id = "objective:" + (objective.Id ?? string.Empty);
            candidate.Kind = FocusKind.Objective;
            candidate.Label = CommanderText.Clamp(objective.Label, MaxLabel);
            candidate.Position = objective.Position;
            candidate.Radius = radius;
            candidate.Square = objective.Square ?? string.Empty;
            candidate.Value = value;
            Score(candidate, inputs, tuning);
            return candidate;
        }

        private static FocusCandidate ScoreDefend(OwnAssetInput asset, CommanderInputs inputs, CommanderTuning tuning)
        {
            if (asset == null)
            {
                return null;
            }

            float pressure = Pressure(asset.Position, inputs.Enemies, tuning.AlertRadius);
            if (pressure <= 0f)
            {
                return null;
            }

            var candidate = new FocusCandidate();
            candidate.Id = "airbase:" + (asset.Name ?? string.Empty);
            candidate.Kind = FocusKind.Defend;
            candidate.Label = CommanderText.Clamp(asset.Name, MaxLabel);
            candidate.Position = asset.Position;
            candidate.Radius = tuning.DefaultRadius;
            candidate.Square = asset.Square ?? string.Empty;
            candidate.Value = pressure < 2f ? pressure : 2f;
            Score(candidate, inputs, tuning);
            return candidate;
        }

        private static void Score(FocusCandidate candidate, CommanderInputs inputs, CommanderTuning tuning)
        {
            float pressure = Pressure(candidate.Position, inputs.Enemies, tuning.AlertRadius);
            float urgency = 1f + Min(tuning.UrgencyCap, pressure);
            if (urgency > tuning.UrgencyCeiling) urgency = tuning.UrgencyCeiling;

            int contacts = 0;
            for (int i = 0; i < inputs.Enemies.Count; i++)
            {
                if (MapPos.Distance(inputs.Enemies[i].Position, candidate.Position) <= tuning.AlertRadius)
                {
                    contacts++;
                }
            }

            float feasibility = inputs.FreeAiSlots / (1f + contacts);
            if (feasibility < tuning.FeasibilityFloor) feasibility = tuning.FeasibilityFloor;
            if (feasibility > tuning.FeasibilityCeiling) feasibility = tuning.FeasibilityCeiling;

            float nearest = float.MaxValue;
            for (int i = 0; i < inputs.Airbases.Count; i++)
            {
                if (!inputs.Airbases[i].CanLaunch) continue;
                float distance = MapPos.Distance(inputs.Airbases[i].Position, candidate.Position);
                if (distance < nearest) nearest = distance;
            }

            float decay = nearest == float.MaxValue
                ? 0.5f
                : 1f / (1f + nearest / tuning.DistanceFalloff);

            // Intel about the square: fresh information is trusted, missing or old information is not.
            float intelAge = CommanderIntel.Age(inputs, candidate.Square);
            float intel = tuning.IntelFactor(intelAge);

            candidate.Urgency = urgency;
            candidate.Feasibility = feasibility;
            candidate.DistanceDecay = decay;
            candidate.Intel = intel;
            candidate.IntelAgeSeconds = intelAge;
            candidate.Score = candidate.Value * urgency * feasibility * decay * intel;
        }

        private static float Pressure(MapPos at, List<EnemyContactInput> enemies, float alertRadius)
        {
            if (enemies == null || alertRadius <= 0f)
            {
                return 0f;
            }

            float pressure = 0f;
            for (int i = 0; i < enemies.Count; i++)
            {
                EnemyContactInput enemy = enemies[i];
                if (enemy == null) continue;
                float distance = MapPos.Distance(enemy.Position, at);
                if (distance > alertRadius) continue;
                float weight = enemy.StrategicPriority < 0f ? 0f : enemy.StrategicPriority;
                pressure += weight * (1f - distance / alertRadius);
            }

            return pressure;
        }

        private static Focus ToFocus(FocusCandidate candidate)
        {
            var focus = new Focus();
            focus.Id = candidate.Id;
            focus.Kind = candidate.Kind;
            focus.Label = CommanderText.Clamp(candidate.Label, MaxLabel);
            focus.Reason = CommanderText.Clamp(Reason(candidate), MaxReason);
            focus.Position = candidate.Position;
            focus.Radius = candidate.Radius;
            focus.UnitId = candidate.UnitId;
            focus.Score = candidate.Score;
            focus.Square = candidate.Square ?? string.Empty;
            focus.IntelAgeSeconds = candidate.IntelAgeSeconds;
            focus.Factors.Add(new FactorRow("value", candidate.Value));
            focus.Factors.Add(new FactorRow("urgency", candidate.Urgency));
            focus.Factors.Add(new FactorRow("feasibility", candidate.Feasibility));
            focus.Factors.Add(new FactorRow("distance", candidate.DistanceDecay));
            focus.Factors.Add(new FactorRow("intel", candidate.Intel));
            return focus;
        }

        private static string Reason(FocusCandidate candidate)
        {
            if (candidate.Kind == FocusKind.Defend)
            {
                return "enemy near " + candidate.Label;
            }

            return candidate.Urgency >= 1.15f
                ? "enemy pressure at " + candidate.Label
                : "objective in reach";
        }

        private static int CompareCandidates(FocusCandidate left, FocusCandidate right)
        {
            int byScore = right.Score.CompareTo(left.Score);
            if (byScore != 0)
            {
                return byScore;
            }

            return string.CompareOrdinal(left.Id, right.Id);
        }

        private static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }

        private static float Min(float a, float b)
        {
            return a < b ? a : b;
        }
    }
}
