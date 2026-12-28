using System.Collections.Generic;

// What a high command looks after around nuclear release. The commander keeps up to five preparations: cover
// the key locations with our own surface air defence, destroy enemy air defence so our missiles can reach the
// target, scout the target squares, kill enemy airborne-laser aircraft, and find and kill enemy TBM launchers.
// They keep running past the strategic threshold; five minutes after it a TBM launcher is taken to have spent
// its missiles, so its score drops to TbmSpentScore instead of disappearing. Pure arithmetic over the same
// inputs the focus model scores. See docs/ESCALATION.md.
namespace NoCampaign.Commander
{
    public static class CommanderPrepModel
    {
        public const int MaxPrep = 5;
        public const int MaxCode = 8;
        public const int MaxLabel = 24;
        public const int MaxReason = 40;

        /// <summary>Fills <c>focus.Preparation</c> and <c>focus.Escalation</c>.</summary>
        public static void Build(Focus focus, CommanderInputs inputs, CommanderTuning tuning)
        {
            if (focus == null) return;
            focus.Preparation.Clear();
            if (inputs == null) return;
            if (tuning == null) tuning = new CommanderTuning();

            EscalationInput escalation = inputs.Escalation;
            focus.Escalation = escalation;

            // The escalation boost stops at the strategic threshold: the approach is over, the war is here.
            bool strategic = escalation != null && escalation.StrategicReached;
            float boost = strategic || escalation == null ? 1f : 1f + tuning.EscalationBoost * escalation.ProgressToStrategic;

            var tasks = new List<PrepTask>();
            AddAirDefence(tasks, inputs, tuning, boost);
            AddDead(tasks, focus, inputs, tuning, boost);
            AddScout(tasks, focus, inputs, tuning, boost);
            AddAirborneLaser(tasks, inputs, tuning, boost);
            AddTbm(tasks, inputs, tuning, boost);

            tasks.Sort(Compare);
            for (int i = 0; i < tasks.Count && i < MaxPrep; i++)
            {
                focus.Preparation.Add(tasks[i]);
            }
        }

        /// <summary>Cover the key location that is under pressure and has no air defence of ours nearby.</summary>
        private static void AddAirDefence(List<PrepTask> tasks, CommanderInputs inputs, CommanderTuning tuning, float boost)
        {
            OwnAssetInput worst = null;
            float worstPressure = 0f;
            float worstCoverage = float.MaxValue;

            for (int i = 0; i < inputs.Airbases.Count; i++)
            {
                OwnAssetInput asset = inputs.Airbases[i];
                if (asset == null) continue;
                float nearest = NearestDistance(inputs.OwnAirDefence, asset.Position);
                if (nearest <= tuning.AirDefenceCoverRadius) continue; // already covered

                float pressure = Pressure(inputs.Enemies, asset.Position, tuning.AlertRadius) + 0.01f;
                if (worst == null || pressure > worstPressure || (pressure == worstPressure && nearest < worstCoverage))
                {
                    worst = asset;
                    worstPressure = pressure;
                    worstCoverage = nearest;
                }
            }

            if (worst == null) return;

            PrepTask task = New(PrepKind.AirDefence, "AD", worst.Name, "no air defence",
                worst.Position, tuning.AirDefenceRadius, 0u);
            task.Id = "ad:" + worst.Name;
            task.Score = 0.8f * boost;
            tasks.Add(task);
        }

        /// <summary>Kill enemy air defence near an important target so our missiles can reach it.</summary>
        private static void AddDead(List<PrepTask> tasks, Focus focus, CommanderInputs inputs, CommanderTuning tuning, float boost)
        {
            EnemyContactInput best = null;
            float bestScore = 0f;
            for (int i = 0; i < inputs.Enemies.Count; i++)
            {
                EnemyContactInput enemy = inputs.Enemies[i];
                if (enemy == null || enemy.Class != EnemyClass.AirDefence) continue;
                if (enemy.AgeSeconds > tuning.MaxIntelAgeSeconds) continue;

                float distance = MapPos.Distance(enemy.Position, focus.Position);
                if (distance > tuning.SubtaskSearchRadius * 4f) continue;

                float score = 1f + enemy.StrategicPriority - distance / (tuning.SubtaskSearchRadius * 4f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = enemy;
                }
            }

            if (best == null) return;

            string label = string.IsNullOrEmpty(best.Name) ? "enemy AD" : best.Name;
            PrepTask task = New(PrepKind.Dead, "DEAD", label, "clear the way in",
                best.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), best.UnitId);
            task.Id = "dead:" + best.UnitId;
            task.Score = (0.85f + best.StrategicPriority * 0.02f) * boost;
            tasks.Add(task);
        }

        /// <summary>Scout an important target square that has no fresh intel.</summary>
        private static void AddScout(List<PrepTask> tasks, Focus focus, CommanderInputs inputs, CommanderTuning tuning, float boost)
        {
            ObjectiveInput target = null;
            for (int i = 0; i < inputs.Objectives.Count; i++)
            {
                ObjectiveInput objective = inputs.Objectives[i];
                if (objective == null || !objective.HasPosition || !objective.FactionMatches) continue;
                // Never scout our own airbase: it is not a target and its square is ours already.
                if (objective.TargetsOwnAirbase) continue;
                if (CommanderIntel.IsFresh(inputs, objective.Square, tuning.MaxIntelAgeSeconds)) continue;
                target = objective;
                break;
            }

            if (target == null) return;

            string square = string.IsNullOrEmpty(target.Square) ? target.Id : target.Square;
            PrepTask task = New(PrepKind.Scout, "SCOUT", square, "no target intel",
                target.Position, tuning.ScoutRadius, 0u);
            task.Id = "scout:" + target.Id;
            task.Score = 0.7f * boost;
            tasks.Add(task);
        }

        /// <summary>Kill enemy airborne-laser aircraft (Mercator, Medusa) before they burn our missiles down.</summary>
        private static void AddAirborneLaser(List<PrepTask> tasks, CommanderInputs inputs, CommanderTuning tuning, float boost)
        {
            EnemyContactInput best = null;
            float bestScore = 0f;
            for (int i = 0; i < inputs.Enemies.Count; i++)
            {
                EnemyContactInput enemy = inputs.Enemies[i];
                if (enemy == null || enemy.Class != EnemyClass.LaserAir) continue;
                if (enemy.AgeSeconds > tuning.MaxIntelAgeSeconds) continue;
                float score = 1f + enemy.StrategicPriority;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = enemy;
                }
            }

            if (best == null) return;

            string label = string.IsNullOrEmpty(best.Name) ? "laser air" : best.Name;
            PrepTask task = New(PrepKind.AirborneLaser, "ABL", label, "kill the laser aircraft",
                best.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), best.UnitId);
            task.Id = "abl:" + best.UnitId;
            task.Score = (0.9f + best.StrategicPriority * 0.02f) * boost;
            tasks.Add(task);
        }

        /// <summary>Find and kill enemy tactical ballistic missile launchers, which fire at the strategic threshold.</summary>
        private static void AddTbm(List<PrepTask> tasks, CommanderInputs inputs, CommanderTuning tuning, float boost)
        {
            EnemyContactInput best = null;
            float bestScore = 0f;
            for (int i = 0; i < inputs.Enemies.Count; i++)
            {
                EnemyContactInput enemy = inputs.Enemies[i];
                if (enemy == null || enemy.Class != EnemyClass.TbmLauncher) continue;
                if (enemy.AgeSeconds > tuning.MaxIntelAgeSeconds) continue;
                float score = 2f + enemy.StrategicPriority;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = enemy;
                }
            }

            if (best == null) return;

            string label = string.IsNullOrEmpty(best.Name) ? "TBM launcher" : best.Name;
            // Once the strategic threshold is well past, the launchers have fired their missiles and are no
            // longer worth much: they stay a target, at the spent score.
            bool spent = inputs.Escalation != null && inputs.Escalation.StrategicReachedLongerThan(tuning.TbmSpentAfterSeconds);
            PrepTask task = New(PrepKind.Tbm, "TBM", label, spent ? "TBM spent" : "kill the TBM launchers",
                best.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), best.UnitId);
            task.Id = "tbm:" + best.UnitId;
            task.Score = spent ? tuning.TbmSpentScore : (0.95f + best.StrategicPriority * 0.02f) * boost;
            tasks.Add(task);
        }

        private static float Pressure(List<EnemyContactInput> enemies, MapPos at, float alertRadius)
        {
            if (enemies == null || alertRadius <= 0f) return 0f;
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

        private static float NearestDistance(List<OwnAirDefenceInput> own, MapPos at)
        {
            float nearest = float.MaxValue;
            for (int i = 0; i < own.Count; i++)
            {
                OwnAirDefenceInput unit = own[i];
                if (unit == null) continue;
                float distance = MapPos.Distance(unit.Position, at);
                if (distance < nearest) nearest = distance;
            }

            return nearest;
        }

        private static PrepTask New(PrepKind kind, string code, string label, string reason, MapPos position, float radius, uint unitId)
        {
            var task = new PrepTask();
            task.Kind = kind;
            task.Code = CommanderText.Clamp(code, MaxCode);
            task.Label = CommanderText.Clamp(label, MaxLabel);
            task.Reason = CommanderText.Clamp(reason, MaxReason);
            task.Position = position;
            task.Radius = radius;
            task.UnitId = unitId;
            return task;
        }

        private static int Compare(PrepTask left, PrepTask right)
        {
            int byScore = right.Score.CompareTo(left.Score);
            if (byScore != 0) return byScore;
            return string.CompareOrdinal(left.Id, right.Id);
        }

        private static float Clamp(float value, float minimum, float maximum)
        {
            if (value < minimum) return minimum;
            if (value > maximum) return maximum;
            return value;
        }
    }
}
