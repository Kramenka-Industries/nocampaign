using System.Collections.Generic;

// Breaks a focus into at most three tasks the way a high command would: the strike itself, air-defence
// suppression on surface air defence around it, a combat air patrol against enemy aircraft, close air support
// where enemy ground forces sit near the objective or our own troops, and a defensive air screen over the
// launch base. SEAD/DEAD targets only surface air defence, never aircraft. Pure arithmetic over the same
// inputs the focus model scores: no Unity types, deterministic (ties break on the subtask id).
// See docs/SUBTASKS.md.
namespace NoCampaign.Commander
{
    public static class CommanderSubtaskModel
    {
        public const int MaxSubtasks = 3;
        public const int MaxCode = 8;
        public const int MaxLabel = 24;
        public const int MaxReason = 40;

        /// <summary>Fills <c>focus.Subtasks</c>, most important first, at most <see cref="MaxSubtasks"/>.</summary>
        public static void Build(Focus focus, CommanderInputs inputs, CommanderTuning tuning)
        {
            if (focus == null) return;
            focus.Subtasks.Clear();
            if (inputs == null) return;
            if (tuning == null) tuning = new CommanderTuning();

            var tasks = new List<Subtask>();
            if (focus.Kind == FocusKind.Defend)
            {
                BuildDefend(tasks, focus, inputs, tuning);
            }
            else
            {
                BuildAttack(tasks, focus, inputs, tuning);
            }

            tasks.Sort(Compare);
            for (int i = 0; i < tasks.Count && i < MaxSubtasks; i++)
            {
                focus.Subtasks.Add(tasks[i]);
            }
        }

        /// <summary>Attack an objective: strike it, suppress defences, support the troops, screen the base.</summary>
        private static void BuildAttack(List<Subtask> tasks, Focus focus, CommanderInputs inputs, CommanderTuning tuning)
        {
            bool airbaseObjective = IsAirbaseObjective(focus, inputs);
            Subtask strike = New(airbaseObjective ? SubtaskKind.Oca : SubtaskKind.Strike,
                airbaseObjective ? "OCA" : "STRIKE", focus.Label, "take the objective",
                focus.Position, Clamp(focus.Radius * 0.5f, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), focus.UnitId);
            strike.Id = "strike:" + focus.Id;
            strike.Score = 0.9f;
            tasks.Add(strike);

            EnemyContactInput defence = BestContact(inputs.Enemies, EnemyClass.AirDefence, focus.Position, tuning.SubtaskSearchRadius);
            if (defence != null)
            {
                Subtask sead = New(SubtaskKind.Sead, "SEAD", "enemy AD", "destroy air defence",
                    defence.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), defence.UnitId);
                sead.Id = "sead:" + defence.UnitId;
                sead.Score = 0.75f + defence.StrategicPriority * 0.05f;
                tasks.Add(sead);
            }

            EnemyContactInput air = BestContact(inputs.Enemies, EnemyClass.Air, focus.Position, tuning.SubtaskSearchRadius);
            if (air != null)
            {
                Subtask cap = New(SubtaskKind.Cap, "CAP", "enemy air", "intercept enemy air",
                    air.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), air.UnitId);
                cap.Id = "cap:" + air.UnitId;
                cap.Score = 0.7f + air.StrategicPriority * 0.05f;
                tasks.Add(cap);
            }

            EnemyContactInput ground = BestGroundContact(inputs, focus.Position, tuning.SubtaskSearchRadius);
            if (ground != null)
            {
                Subtask cas = New(SubtaskKind.Cas, "CAS", "enemy ground", "hit ground forces",
                    ground.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), ground.UnitId);
                cas.Id = "cas:" + ground.UnitId;
                cas.Score = 0.6f + ground.StrategicPriority * 0.05f;
                tasks.Add(cas);
            }

            OwnAssetInput baseAsset = NearestAirbase(inputs.Airbases, focus.Position);
            if (baseAsset != null)
            {
                Subtask dca = Screen(baseAsset, tuning, "cover the base");
                dca.Id = "dca:" + baseAsset.Name;
                dca.Score = 0.45f;
                tasks.Add(dca);
            }
        }

        /// <summary>Defend a threatened airbase: hold the screen, take out the guns and the troops on our doorstep.</summary>
        private static void BuildDefend(List<Subtask> tasks, Focus focus, CommanderInputs inputs, CommanderTuning tuning)
        {
            OwnAssetInput baseAsset = AssetNamed(inputs.Airbases, focus.Label) ?? NearestAirbase(inputs.Airbases, focus.Position);
            Subtask dca = Screen(baseAsset, tuning, "defend the base");
            dca.Id = "dca:" + focus.Id;
            dca.Score = 0.95f;
            tasks.Add(dca);

            EnemyContactInput defence = BestContact(inputs.Enemies, EnemyClass.AirDefence, focus.Position, tuning.SubtaskSearchRadius);
            if (defence != null)
            {
                Subtask sead = New(SubtaskKind.Sead, "SEAD", "enemy AD", "destroy air defence",
                    defence.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), defence.UnitId);
                sead.Id = "sead:" + defence.UnitId;
                sead.Score = 0.7f + defence.StrategicPriority * 0.05f;
                tasks.Add(sead);
            }

            EnemyContactInput air = BestContact(inputs.Enemies, EnemyClass.Air, focus.Position, tuning.SubtaskSearchRadius);
            if (air != null)
            {
                Subtask cap = New(SubtaskKind.Cap, "CAP", "enemy air", "intercept enemy air",
                    air.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), air.UnitId);
                cap.Id = "cap:" + air.UnitId;
                cap.Score = 0.8f + air.StrategicPriority * 0.05f;
                tasks.Add(cap);
            }

            EnemyContactInput ground = BestGroundContact(inputs, focus.Position, tuning.SubtaskSearchRadius);
            if (ground != null)
            {
                Subtask cas = New(SubtaskKind.Cas, "CAS", "enemy ground", "hit ground forces",
                    ground.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), ground.UnitId);
                cas.Id = "cas:" + ground.UnitId;
                cas.Score = 0.6f + ground.StrategicPriority * 0.05f;
                tasks.Add(cas);
            }
        }

        private static Subtask Screen(OwnAssetInput asset, CommanderTuning tuning, string reason)
        {
            MapPos at = asset != null ? asset.Position : new MapPos(0f, 0f);
            string label = asset != null ? asset.Name : "base";
            Subtask dca = New(SubtaskKind.Dca, "DCA", label, reason, at, tuning.ScreenRadius, 0u);
            return dca;
        }

        /// <summary>The best ground target: closest to the focus, or close to one of our own ground units or ships.</summary>
        private static EnemyContactInput BestGroundContact(CommanderInputs inputs, MapPos focus, float radius)
        {
            EnemyContactInput ground = BestContact(inputs.Enemies, EnemyClass.Ground, focus, radius);
            if (ground != null) return ground;

            // No ground enemy near the focus: look for one near our own troops instead, and support them.
            EnemyContactInput best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < inputs.Enemies.Count; i++)
            {
                EnemyContactInput enemy = inputs.Enemies[i];
                if (enemy == null || enemy.Class != EnemyClass.Ground) continue;
                float own = NearestOwnDistance(inputs.OwnForces, enemy.Position);
                if (own > radius) continue;
                float score = enemy.StrategicPriority + 1f - own / radius;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = enemy;
                }
            }

            return best;
        }

        private static float NearestOwnDistance(List<OwnUnitInput> forces, MapPos at)
        {
            float nearest = float.MaxValue;
            for (int i = 0; i < forces.Count; i++)
            {
                OwnUnitInput unit = forces[i];
                if (unit == null) continue;
                float distance = MapPos.Distance(unit.Position, at);
                if (distance < nearest) nearest = distance;
            }

            return nearest;
        }

        private static EnemyContactInput BestContact(List<EnemyContactInput> enemies, EnemyClass wanted, MapPos centre, float radius)
        {
            EnemyContactInput best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < enemies.Count; i++)
            {
                EnemyContactInput enemy = enemies[i];
                if (enemy == null || enemy.Class != wanted) continue;
                float distance = MapPos.Distance(enemy.Position, centre);
                if (distance > radius) continue;
                float score = enemy.StrategicPriority + 1f - distance / radius;
                if (score > bestScore || (score == bestScore && best != null && enemy.UnitId < best.UnitId))
                {
                    bestScore = score;
                    best = enemy;
                }
            }

            return best;
        }

        private static bool IsAirbaseObjective(Focus focus, CommanderInputs inputs)
        {
            for (int i = 0; i < inputs.Objectives.Count; i++)
            {
                ObjectiveInput objective = inputs.Objectives[i];
                if (objective != null && "objective:" + objective.Id == focus.Id)
                {
                    return objective.Type == CommanderObjectiveTypes.CaptureAirbase;
                }
            }

            return false;
        }

        private static OwnAssetInput NearestAirbase(List<OwnAssetInput> airbases, MapPos at)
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

        private static OwnAssetInput AssetNamed(List<OwnAssetInput> airbases, string name)
        {
            for (int i = 0; i < airbases.Count; i++)
            {
                OwnAssetInput asset = airbases[i];
                if (asset != null && asset.Name == name) return asset;
            }

            return null;
        }

        private static Subtask New(SubtaskKind kind, string code, string label, string reason, MapPos position, float radius, uint unitId)
        {
            var task = new Subtask();
            task.Kind = kind;
            task.Code = CommanderText.Clamp(code, MaxCode);
            task.Label = CommanderText.Clamp(label, MaxLabel);
            task.Reason = CommanderText.Clamp(reason, MaxReason);
            task.Position = position;
            task.Radius = radius;
            task.UnitId = unitId;
            return task;
        }

        private static int Compare(Subtask left, Subtask right)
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
