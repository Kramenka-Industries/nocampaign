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
            if (!EnoughIntel(focus, inputs, tuning))
            {
                // No trustworthy picture of the target: do not attack blindly. Send a scout to the grid square,
                // and keep only the defensive screen (a screen needs no intel to be sensible).
                AddScout(tasks, focus, tuning);
                AddScreen(tasks, focus, inputs, tuning, 0.5f, "cover the base", "cover the troops");
            }
            else if (focus.Kind == FocusKind.Defend)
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
            AddPrimaryTask(tasks, focus, inputs, tuning);

            EnemyContactInput defence = BestContact(inputs.Enemies, EnemyClass.AirDefence, focus.Position, tuning.SubtaskSearchRadius, tuning);
            if (defence != null)
            {
                Subtask sead = New(SubtaskKind.Sead, "SEAD", "enemy AD", "destroy air defence",
                    defence.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), defence.UnitId);
                sead.Id = "sead:" + defence.UnitId;
                sead.Score = 0.75f + defence.StrategicPriority * 0.05f;
                tasks.Add(sead);
            }

            EnemyContactInput air = BestContact(inputs.Enemies, EnemyClass.Air, focus.Position, tuning.SubtaskSearchRadius, tuning, AirPriorityWeight);
            if (air != null)
            {
                Subtask cap = New(SubtaskKind.Cap, "CAP", "enemy air", "intercept enemy air",
                    air.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), air.UnitId);
                cap.Id = "cap:" + air.UnitId;
                cap.Score = 0.7f + air.StrategicPriority * 0.15f;
                tasks.Add(cap);
            }

            EnemyContactInput ground = BestGroundContact(inputs, focus.Position, tuning.SubtaskSearchRadius, tuning);
            if (ground != null)
            {
                Subtask cas = New(SubtaskKind.Cas, "CAS", "enemy ground", "hit ground forces",
                    ground.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), ground.UnitId);
                cas.Id = "cas:" + ground.UnitId;
                cas.Score = 0.6f + ground.StrategicPriority * 0.05f;
                tasks.Add(cas);
            }

            AddScreen(tasks, focus, inputs, tuning, 0.45f, "cover the base", "cover the troops");
        }

        /// <summary>
        /// True when there is intel fresh enough to attack on: the focus's own grid square, or any contact within
        /// the task search radius of the focus point. Nothing fresh either way means go and look first.
        /// </summary>
        private static bool EnoughIntel(Focus focus, CommanderInputs inputs, CommanderTuning tuning)
        {
            if (float.IsNaN(focus.IntelAgeSeconds)) return false;
            float age = focus.IntelAgeSeconds;
            if (age <= tuning.MaxIntelAgeSeconds) return true;

            if (inputs.Enemies != null)
            {
                for (int i = 0; i < inputs.Enemies.Count; i++)
                {
                    EnemyContactInput enemy = inputs.Enemies[i];
                    if (enemy == null) continue;
                    if (MapPos.Distance(enemy.Position, focus.Position) > tuning.SubtaskSearchRadius) continue;
                    if (enemy.AgeSeconds <= tuning.MaxIntelAgeSeconds) return true;
                }
            }

            return false;
        }

        /// <summary>Send a scout to the focus's grid square, since the picture there is missing or too old.</summary>
        private static void AddScout(List<Subtask> tasks, Focus focus, CommanderTuning tuning)
        {
            bool neverSeen = CommanderText.IsMax(focus.IntelAgeSeconds);
            string square = string.IsNullOrEmpty(focus.Square) ? focus.Label : focus.Square;
            Subtask scout = New(SubtaskKind.Scout, "SCOUT", square, neverSeen ? "no intel" : "stale intel",
                focus.Position, tuning.ScoutRadius, 0u);
            scout.Id = "scout:" + focus.Id;
            scout.Score = 0.85f;
            tasks.Add(scout);
        }

        /// <summary>
        /// The primary task on the focus point itself. An enemy airbase is offensive counter-air (OCA); a neutral
        /// airbase is an airfield seizure (SEIZE), not OCA: you cannot strike a base that is not hostile. An airbase
        /// we already own needs no primary task.
        /// </summary>
        private static void AddPrimaryTask(List<Subtask> tasks, Focus focus, CommanderInputs inputs, CommanderTuning tuning)
        {
            ObjectiveInput objective = ObjectiveFor(focus, inputs);
            bool capture = objective != null && objective.Type == CommanderObjectiveTypes.CaptureAirbase;
            float radius = Clamp(focus.Radius * 0.5f, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius);

            SubtaskKind kind;
            string code;
            string reason;
            if (capture)
            {
                switch (objective.CaptureTargetOwner)
                {
                    case AirbaseOwnership.Enemy:
                        kind = SubtaskKind.Oca;
                        code = "OCA";
                        reason = "offensive counter-air";
                        break;
                    case AirbaseOwnership.Neutral:
                        kind = SubtaskKind.Seize;
                        code = "SEIZE";
                        reason = "seize the airbase";
                        break;
                    default:
                        // Our own airbase, or ownership unknown: no primary strike task on it.
                        return;
                }
            }
            else
            {
                kind = SubtaskKind.Strike;
                code = "STRIKE";
                reason = "take the objective";
            }

            Subtask strike = New(kind, code, focus.Label, reason, focus.Position, radius, focus.UnitId);
            strike.Id = "strike:" + focus.Id;
            strike.Score = 0.9f;
            tasks.Add(strike);
        }

        /// <summary>
        /// Air-screen task (DCA) wherever a defensive shield is needed: a threatened friendly airbase, our own
        /// ground forces or ships with enemies near them; otherwise over the launch base nearest the focus.
        /// </summary>
        private static void AddScreen(List<Subtask> tasks, Focus focus, CommanderInputs inputs, CommanderTuning tuning,
            float score, string assetReason, string troopReason)
        {
            float alert = tuning.AlertRadius;
            float bestPressure = 0f;
            string bestLabel = null;
            string bestReason = null;
            MapPos bestPosition = default(MapPos);

            for (int i = 0; i < inputs.Airbases.Count; i++)
            {
                OwnAssetInput asset = inputs.Airbases[i];
                if (asset == null) continue;
                float pressure = Pressure(inputs.Enemies, asset.Position, alert);
                if (pressure > bestPressure)
                {
                    bestPressure = pressure;
                    bestLabel = asset.Name;
                    bestReason = assetReason;
                    bestPosition = asset.Position;
                }
            }

            for (int i = 0; i < inputs.OwnForces.Count; i++)
            {
                OwnUnitInput unit = inputs.OwnForces[i];
                if (unit == null) continue;
                float pressure = Pressure(inputs.Enemies, unit.Position, alert);
                if (pressure > bestPressure)
                {
                    bestPressure = pressure;
                    bestLabel = string.IsNullOrEmpty(unit.Name) ? "own forces" : unit.Name;
                    bestReason = troopReason;
                    bestPosition = unit.Position;
                }
            }

            if (bestLabel == null)
            {
                // Nothing is under pressure: screen the plan's anchor airbase if there is a plan, else the base
                // nearest the focus. The anchor stays the same for the whole plan, so the screen does not wander.
                CommanderPlan plan = focus.Plan;
                if (plan != null && !string.IsNullOrEmpty(plan.DefendName))
                {
                    bestLabel = plan.DefendName;
                    bestReason = assetReason;
                    bestPosition = plan.DefendPosition;
                }
                else
                {
                    OwnAssetInput launch = NearestAirbase(inputs.Airbases, focus.Position);
                    if (launch == null) return;
                    bestLabel = launch.Name;
                    bestReason = assetReason;
                    bestPosition = launch.Position;
                }
            }

            Subtask dca = New(SubtaskKind.Dca, "DCA", bestLabel, bestReason, bestPosition, tuning.ScreenRadius, 0u);
            dca.Id = "dca:" + bestLabel;
            dca.Score = score;
            tasks.Add(dca);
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


        /// <summary>Defend a threatened airbase: hold the screen, take out the guns and the troops on our doorstep.</summary>
        private static void BuildDefend(List<Subtask> tasks, Focus focus, CommanderInputs inputs, CommanderTuning tuning)
        {
            OwnAssetInput baseAsset = AssetNamed(inputs.Airbases, focus.Label) ?? NearestAirbase(inputs.Airbases, focus.Position);
            Subtask dca = Screen(baseAsset, tuning, "defend the base");
            dca.Id = "dca:" + focus.Id;
            dca.Score = 0.95f;
            tasks.Add(dca);

            EnemyContactInput defence = BestContact(inputs.Enemies, EnemyClass.AirDefence, focus.Position, tuning.SubtaskSearchRadius, tuning);
            if (defence != null)
            {
                Subtask sead = New(SubtaskKind.Sead, "SEAD", "enemy AD", "destroy air defence",
                    defence.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), defence.UnitId);
                sead.Id = "sead:" + defence.UnitId;
                sead.Score = 0.7f + defence.StrategicPriority * 0.05f;
                tasks.Add(sead);
            }

            EnemyContactInput air = BestContact(inputs.Enemies, EnemyClass.Air, focus.Position, tuning.SubtaskSearchRadius, tuning, AirPriorityWeight);
            if (air != null)
            {
                Subtask cap = New(SubtaskKind.Cap, "CAP", "enemy air", "intercept enemy air",
                    air.Position, Clamp(tuning.MinSubtaskRadius, tuning.MinSubtaskRadius, tuning.MaxSubtaskRadius), air.UnitId);
                cap.Id = "cap:" + air.UnitId;
                cap.Score = 0.8f + air.StrategicPriority * 0.15f;
                tasks.Add(cap);
            }

            EnemyContactInput ground = BestGroundContact(inputs, focus.Position, tuning.SubtaskSearchRadius, tuning);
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
        private static EnemyContactInput BestGroundContact(CommanderInputs inputs, MapPos focus, float radius, CommanderTuning tuning)
        {
            EnemyContactInput ground = BestContact(inputs.Enemies, EnemyClass.Ground, focus, radius, tuning);
            if (ground != null) return ground;

            // No ground enemy near the focus: look for one near our own troops instead, and support them.
            EnemyContactInput best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < inputs.Enemies.Count; i++)
            {
                EnemyContactInput enemy = inputs.Enemies[i];
                if (enemy == null || enemy.Class != EnemyClass.Ground) continue;
                if (enemy.AgeSeconds > tuning.MaxIntelAgeSeconds) continue;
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

        /// <summary>
        /// How much a target's strategic value weighs against its distance when picking an air contact: heavy
        /// bombers such as the SFB-81 Darkreach or the AB-4 Alkyon are priority CAP targets even when a fighter is
        /// closer to the focus.
        /// </summary>
        private const float AirPriorityWeight = 2f;

        private static EnemyContactInput BestContact(List<EnemyContactInput> enemies, EnemyClass wanted, MapPos centre, float radius, CommanderTuning tuning, float priorityWeight = 1f)
        {
            EnemyContactInput best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < enemies.Count; i++)
            {
                EnemyContactInput enemy = enemies[i];
                if (enemy == null || enemy.Class != wanted) continue;
                // A contact too old to trust is not a target: no blind attacks.
                if (enemy.AgeSeconds > tuning.MaxIntelAgeSeconds) continue;
                float distance = MapPos.Distance(enemy.Position, centre);
                if (distance > radius) continue;
                float score = enemy.StrategicPriority * priorityWeight + 1f - distance / radius;
                if (score > bestScore || (score == bestScore && best != null && enemy.UnitId < best.UnitId))
                {
                    bestScore = score;
                    best = enemy;
                }
            }

            return best;
        }

        private static ObjectiveInput ObjectiveFor(Focus focus, CommanderInputs inputs)
        {
            for (int i = 0; i < inputs.Objectives.Count; i++)
            {
                ObjectiveInput objective = inputs.Objectives[i];
                if (objective != null && "objective:" + objective.Id == focus.Id) return objective;
            }

            return null;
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
