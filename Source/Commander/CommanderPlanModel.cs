using System.Collections.Generic;

// The faction's grand plan. A high command does not re-argue which objective comes first every minute: it sets
// a plan at the start (what to take first, which base the attack goes from, which base is held) and sticks to it
// for at least PlanSeconds (20 minutes). While the plan's target is still a live candidate the focus follows it;
// threats are answered by subtasks and preparations instead of by changing the plan. Pure arithmetic over the
// same ranked candidates the focus model scored. See docs/PLAN.md and DECISIONS.md D-021.
namespace NoCampaign.Commander
{
    public static class CommanderPlanModel
    {
        public const int MaxName = 32;

        /// <summary>
        /// Returns the plan to follow: the previous one while it is still inside its hold and its target is still
        /// live, otherwise a newly chosen plan. Null when there is nothing to plan (no candidates).
        /// </summary>
        public static CommanderPlan Choose(List<FocusCandidate> ranked, CommanderInputs inputs, CommanderTuning tuning,
            CommanderPlan previous, float now)
        {
            if (ranked == null || ranked.Count == 0) return null;
            if (tuning == null) tuning = new CommanderTuning();
            if (inputs == null) inputs = new CommanderInputs();

            if (previous != null && !string.IsNullOrEmpty(previous.TargetId) && now - previous.StartedAt < tuning.PlanSeconds)
            {
                FocusCandidate live;
                if (TryFind(ranked, previous.TargetId, out live))
                {
                    // The incumbent target is still on the board: keep the plan as it was made.
                    return previous;
                }
            }

            return Create(ranked, inputs, tuning, now);
        }

        private static CommanderPlan Create(List<FocusCandidate> ranked, CommanderInputs inputs, CommanderTuning tuning, float now)
        {
            // Objectives come first in the grand plan: a defend focus is a reaction, not a plan.
            FocusCandidate target = null;
            for (int i = 0; i < ranked.Count; i++)
            {
                if (ranked[i].Kind == FocusKind.Objective)
                {
                    target = ranked[i];
                    break;
                }
            }

            if (target == null) target = ranked[0];

            var plan = new CommanderPlan();
            plan.TargetId = target.Id;
            plan.TargetLabel = CommanderText.Clamp(target.Label, MaxName);
            plan.TargetPosition = target.Position;
            plan.TargetRadius = target.Radius;
            plan.StartedAt = now;

            OwnAssetInput attack = NearestLaunchBase(inputs.Airbases, target.Position);
            if (attack != null)
            {
                plan.AttackFromName = CommanderText.Clamp(attack.Name, MaxName);
                plan.AttackFromPosition = attack.Position;
            }

            OwnAssetInput defend = MostPressuredBase(inputs, tuning);
            if (defend == null) defend = attack;
            if (defend != null)
            {
                plan.DefendName = CommanderText.Clamp(defend.Name, MaxName);
                plan.DefendPosition = defend.Position;
            }

            return plan;
        }

        private static bool TryFind(List<FocusCandidate> ranked, string id, out FocusCandidate found)
        {
            for (int i = 0; i < ranked.Count; i++)
            {
                if (ranked[i].Id == id)
                {
                    found = ranked[i];
                    return true;
                }
            }

            found = null;
            return false;
        }

        private static OwnAssetInput NearestLaunchBase(List<OwnAssetInput> airbases, MapPos at)
        {
            OwnAssetInput best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < airbases.Count; i++)
            {
                OwnAssetInput asset = airbases[i];
                if (asset == null || !asset.CanLaunch) continue;
                float distance = MapPos.Distance(asset.Position, at);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = asset;
                }
            }

            return best;
        }

        private static OwnAssetInput MostPressuredBase(CommanderInputs inputs, CommanderTuning tuning)
        {
            OwnAssetInput best = null;
            float bestPressure = 0f;
            float alert = tuning.AlertRadius;
            for (int i = 0; i < inputs.Airbases.Count; i++)
            {
                OwnAssetInput asset = inputs.Airbases[i];
                if (asset == null) continue;
                float pressure = 0f;
                for (int j = 0; j < inputs.Enemies.Count; j++)
                {
                    EnemyContactInput enemy = inputs.Enemies[j];
                    if (enemy == null) continue;
                    float distance = MapPos.Distance(enemy.Position, asset.Position);
                    if (distance > alert) continue;
                    float weight = enemy.StrategicPriority < 0f ? 0f : enemy.StrategicPriority;
                    pressure += weight * (1f - distance / alert);
                }

                if (pressure > bestPressure)
                {
                    bestPressure = pressure;
                    best = asset;
                }
            }

            return best;
        }
    }
}
