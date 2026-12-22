using NoCampaign.Commander;

namespace NoCampaign.Tests
{
    /// <summary>How the commander splits a focus into tasks: which tasks appear, where, and how many.</summary>
    internal static class CommanderSubtaskTests
    {
        private const float Now = 1000f;

        internal static void Run()
        {
            AnObjectiveFocusAlwaysHasAStrike();
            AnEnemyAirbaseIsTaskedAsOca();
            ANeutralAirbaseIsSeizedNotStruck();
            OurOwnAirbaseNeedsNoStrike();
            TheScreenGoesWhereThePressureIs();
            AirDefenceNearTheFocusAddsSead();
            AnAircraftIsNeverASeadTarget();
            EnemyAirAddsCap();
            HeavyBombersArePriorityCapTargets();
            GroundNearTheFocusAddsCas();
            GroundNearOurOwnTroopsAddsCas();
            ALaunchBaseGetsAnAirScreen();
            NoMoreThanThreeSubtasks();
            ADefendedBaseIsTaskedAsDcaFirst();
            NoFocusMeansNoSubtasks();
            SubtasksAreDeterministic();
            NoIntelMeansScoutNotAttack();
            StaleIntelMeansScoutNotAttack();
            FreshIntelAllowsTheAttack();
            AStaleContactIsNotATarget();
            AContactNearTheFocusCountsAsIntel();
        }

        private static void AnObjectiveFocusAlwaysHasAStrike()
        {
            Focus focus = FocusFor(Objective("alpha", 0f));
            Program.Check(focus.Subtasks.Count >= 1, "a strike task exists");
            Program.Equal(SubtaskKind.Strike, focus.Subtasks[0].Kind, "attack objective is a strike");
            Program.Equal("STRIKE", focus.Subtasks[0].Code, "strike code");
            Program.Equal("alpha", focus.Subtasks[0].Label, "strike label is the objective");
            Program.Equal(FocusKind.Objective, focus.Kind, "objective focus");
        }

        private static void AnEnemyAirbaseIsTaskedAsOca()
        {
            ObjectiveInput objective = Objective("feldspar", 0f, CommanderObjectiveTypes.CaptureAirbase);
            objective.CaptureTargetOwner = AirbaseOwnership.Enemy;
            Focus focus = FocusFor(objective);
            Program.Equal(SubtaskKind.Oca, focus.Subtasks[0].Kind, "an enemy airbase is OCA");
            Program.Equal("OCA", focus.Subtasks[0].Code, "oca code");
        }

        private static void ANeutralAirbaseIsSeizedNotStruck()
        {
            ObjectiveInput objective = Objective("feldspar", 0f, CommanderObjectiveTypes.CaptureAirbase);
            objective.CaptureTargetOwner = AirbaseOwnership.Neutral;
            Focus focus = FocusFor(objective);
            Program.Equal(SubtaskKind.Seize, focus.Subtasks[0].Kind, "a neutral airbase is seized, not struck");
            Program.Equal("SEIZE", focus.Subtasks[0].Code, "seize code");
            Program.Check(Find(focus, SubtaskKind.Oca) == null, "no OCA task on a neutral airbase");
        }

        private static void OurOwnAirbaseNeedsNoStrike()
        {
            ObjectiveInput objective = Objective("feldspar", 0f, CommanderObjectiveTypes.CaptureAirbase);
            objective.CaptureTargetOwner = AirbaseOwnership.Own;
            CommanderInputs inputs = Base(objective);
            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Program.Check(Find(focus, SubtaskKind.Oca) == null, "no OCA task on our own airbase");
            Program.Check(Find(focus, SubtaskKind.Seize) == null, "no SEIZE task on our own airbase");
            Program.Check(Find(focus, SubtaskKind.Strike) == null, "no STRIKE task on our own airbase");
        }

        private static void TheScreenGoesWhereThePressureIs()
        {
            CommanderInputs inputs = Base(Objective("alpha", 0f));
            inputs.Airbases.Add(new OwnAssetInput { Name = "Feldspar", Position = new MapPos(30000f, 0f), CanLaunch = true });
            inputs.OwnForces.Add(new OwnUnitInput { Name = "convoy", Position = new MapPos(40000f, 0f), IsGround = true });
            // Nothing is near the launch base; an enemy sits on top of our convoy, so the screen covers the convoy.
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 61, Position = new MapPos(41000f, 0f), StrategicPriority = 1f, Class = EnemyClass.Ground,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Subtask dca = Find(focus, SubtaskKind.Dca);
            Program.Check(dca != null, "a screen is tasked where the pressure is");
            Program.Equal("convoy", dca.Label, "the screen names the threatened force");
            Program.Equal(40000f, dca.Position.East, "the screen sits on the threatened force");
        }

        private static void AirDefenceNearTheFocusAddsSead()
        {
            CommanderInputs inputs = Base(Objective("alpha", 0f));
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 11, Position = new MapPos(2000f, 0f), StrategicPriority = 1f, Class = EnemyClass.AirDefence,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Subtask sead = Find(focus, SubtaskKind.Sead);
            Program.Check(sead != null, "SEAD task exists for an air-defence contact near the focus");
            Program.Equal("SEAD", sead.Code, "sead code");
            Program.Equal(11u, sead.UnitId, "sead targets the contact's unit");
            Program.Equal(2000f, sead.Position.East, "sead at the contact");
        }

        private static void AnAircraftIsNeverASeadTarget()
        {
            // A fighter has an anti-air role in the game data, but SEAD is for surface air defence only.
            CommanderInputs inputs = Base(Objective("alpha", 0f));
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 51, Position = new MapPos(1500f, 0f), StrategicPriority = 1f, Class = EnemyClass.Air,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Program.Check(Find(focus, SubtaskKind.Sead) == null, "no SEAD task for an aircraft");
            Subtask cap = Find(focus, SubtaskKind.Cap);
            Program.Check(cap != null, "an enemy aircraft gets a CAP task");
            Program.Equal("CAP", cap.Code, "cap code");
            Program.Equal(51u, cap.UnitId, "cap targets the aircraft");
            Program.Equal(1500f, cap.Position.East, "cap at the aircraft");
        }

        private static void HeavyBombersArePriorityCapTargets()
        {
            CommanderInputs inputs = Base(Objective("alpha", 0f));
            // A fighter sits right on the focus; a heavy bomber (high strategic value) is farther away.
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 55, Position = new MapPos(1000f, 0f), StrategicPriority = 0.2f, Class = EnemyClass.Air, AgeSeconds = 10f,
            });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 56, Position = new MapPos(8000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.Air, Name = "AB-4M Alkyon", AgeSeconds = 10f,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Subtask cap = Find(focus, SubtaskKind.Cap);
            Program.Check(cap != null, "CAP task exists");
            Program.Equal(56u, cap.UnitId, "the heavy bomber is the priority CAP target");
        }

        private static void EnemyAirAddsCap()
        {
            CommanderInputs inputs = Base(Objective("alpha", 0f));
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 52, Position = new MapPos(0f, 2500f), StrategicPriority = 0.2f, Class = EnemyClass.Air,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Subtask cap = Find(focus, SubtaskKind.Cap);
            Program.Check(cap != null, "CAP task exists for enemy air near the focus");
            Program.Equal(SubtaskKind.Strike, focus.Subtasks[0].Kind, "the strike stays the top task");
            Program.Check(focus.Subtasks.Count >= 2, "strike and CAP both fit in three");
        }

        private static void GroundNearTheFocusAddsCas()
        {
            CommanderInputs inputs = Base(Objective("alpha", 0f));
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 12, Position = new MapPos(-1500f, 500f), StrategicPriority = 1f, Class = EnemyClass.Ground,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Subtask cas = Find(focus, SubtaskKind.Cas);
            Program.Check(cas != null, "CAS task exists for ground near the focus");
            Program.Equal("CAS", cas.Code, "cas code");
            Program.Equal(12u, cas.UnitId, "cas targets the contact");
        }

        private static void GroundNearOurOwnTroopsAddsCas()
        {
            CommanderInputs inputs = Base(Objective("alpha", 0f));
            inputs.OwnForces.Add(new OwnUnitInput { Name = "convoy", Position = new MapPos(20000f, 0f), IsGround = true });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 13, Position = new MapPos(24000f, 0f), StrategicPriority = 1f, Class = EnemyClass.Ground,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Subtask cas = Find(focus, SubtaskKind.Cas);
            Program.Check(cas != null, "CAS task exists for ground next to our own troops");
            Program.Equal(13u, cas.UnitId, "cas targets the contact near our troops");
        }

        private static void ALaunchBaseGetsAnAirScreen()
        {
            Focus focus = FocusFor(Objective("alpha", 0f));
            Subtask dca = Find(focus, SubtaskKind.Dca);
            Program.Check(dca != null, "an air screen is tasked over the launch base");
            Program.Equal("DCA", dca.Code, "dca code");
            Program.Equal("Base", dca.Label, "screen names the base");
        }

        private static void NoMoreThanThreeSubtasks()
        {
            CommanderInputs inputs = Base(Objective("alpha", 0f));
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 21, Position = new MapPos(1000f, 0f), StrategicPriority = 1f, Class = EnemyClass.AirDefence,
            });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 22, Position = new MapPos(-1000f, 0f), StrategicPriority = 1f, Class = EnemyClass.Ground,
            });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 23, Position = new MapPos(0f, 1000f), StrategicPriority = 1f, Class = EnemyClass.Air,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Program.Check(focus.Subtasks.Count <= CommanderSubtaskModel.MaxSubtasks, "at most three subtasks");
            Program.Equal(3, focus.Subtasks.Count, "all three tasks filled");
            Program.Check(focus.Subtasks[0].Kind == SubtaskKind.Oca || focus.Subtasks[0].Kind == SubtaskKind.Strike,
                "the strike is the top task");
        }

        private static void ADefendedBaseIsTaskedAsDcaFirst()
        {
            CommanderInputs inputs = new CommanderInputs();
            inputs.Now = Now;
            inputs.FreeAiSlots = 1;
            inputs.Airbases.Add(new OwnAssetInput { Name = "Feldspar", Position = new MapPos(0f, 0f), CanLaunch = true });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 31, Position = new MapPos(1000f, 0f), StrategicPriority = 1f, Class = EnemyClass.Ground,
            });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 32, Position = new MapPos(3000f, 0f), StrategicPriority = 1f, Class = EnemyClass.AirDefence,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Program.Equal(FocusKind.Defend, focus.Kind, "a threatened base is a defend focus");
            Program.Equal(SubtaskKind.Dca, focus.Subtasks[0].Kind, "the screen comes first when defending");
            Program.Check(Find(focus, SubtaskKind.Sead) != null, "sead against the guns near the base");
            Program.Check(Find(focus, SubtaskKind.Cas) != null, "cas against the troops near the base");
        }

        private static void NoFocusMeansNoSubtasks()
        {
            var decision = CommanderFocusModel.Evaluate(new CommanderInputs { Now = Now }, new CommanderTuning());
            Program.Check(decision.Focus == null, "no focus");
        }

        private static void SubtasksAreDeterministic()
        {
            CommanderInputs first = Base(Objective("alpha", 0f));
            first.Enemies.Add(new EnemyContactInput
            {
                UnitId = 41, Position = new MapPos(1000f, 0f), StrategicPriority = 1f, Class = EnemyClass.AirDefence,
            });
            Focus one = CommanderFocusModel.Evaluate(first, new CommanderTuning()).Focus;

            CommanderInputs second = Base(Objective("alpha", 0f));
            second.Enemies.Add(new EnemyContactInput
            {
                UnitId = 41, Position = new MapPos(1000f, 0f), StrategicPriority = 1f, Class = EnemyClass.AirDefence,
            });
            Focus two = CommanderFocusModel.Evaluate(second, new CommanderTuning()).Focus;

            Program.Equal(one.Subtasks.Count, two.Subtasks.Count, "same subtask count");
            for (int i = 0; i < one.Subtasks.Count; i++)
            {
                Program.Equal(one.Subtasks[i].Id, two.Subtasks[i].Id, "same subtask order");
                Program.Equal(one.Subtasks[i].Kind, two.Subtasks[i].Kind, "same subtask kind");
            }
        }

        private static void NoIntelMeansScoutNotAttack()
        {
            ObjectiveInput objective = Objective("feldspar", 0f);
            CommanderInputs inputs = Base(objective);
            inputs.Intel.Clear();

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Subtask scout = Find(focus, SubtaskKind.Scout);
            Program.Check(scout != null, "no intel sends a scout");
            Program.Equal("SCOUT", scout.Code, "scout code");
            Program.Equal("S1", scout.Label, "scout names the grid square");
            Program.Equal("no intel", scout.Reason, "scout reason is missing intel");
            Program.Check(Find(focus, SubtaskKind.Strike) == null, "no blind strike without intel");
            Program.Check(Find(focus, SubtaskKind.Oca) == null, "no blind OCA without intel");
            Program.Check(Find(focus, SubtaskKind.Sead) == null, "no blind SEAD without intel");
        }

        private static void StaleIntelMeansScoutNotAttack()
        {
            ObjectiveInput objective = Objective("feldspar", 0f);
            CommanderInputs inputs = Base(objective);
            inputs.Intel.Clear();
            inputs.Intel.Add(new GridIntelInput { Square = objective.Square, AgeSeconds = 2400f, Contacts = 2 });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 71, Position = new MapPos(500f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.AirDefence, AgeSeconds = 2400f,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Subtask scout = Find(focus, SubtaskKind.Scout);
            Program.Check(scout != null, "stale intel sends a scout");
            Program.Equal("stale intel", scout.Reason, "scout reason is staleness");
            Program.Check(Find(focus, SubtaskKind.Strike) == null, "no strike on 40 minute old intel");
            Program.Check(Find(focus, SubtaskKind.Sead) == null, "no SEAD on a stale contact");
        }

        private static void FreshIntelAllowsTheAttack()
        {
            ObjectiveInput objective = Objective("feldspar", 0f);
            CommanderInputs inputs = Base(objective);
            inputs.Intel.Clear();
            inputs.Intel.Add(new GridIntelInput { Square = objective.Square, AgeSeconds = 60f, Contacts = 1 });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Program.Check(Find(focus, SubtaskKind.Scout) == null, "fresh intel needs no scout");
            Program.Check(Find(focus, SubtaskKind.Strike) != null, "fresh intel allows the strike");
        }

        private static void AStaleContactIsNotATarget()
        {
            CommanderInputs inputs = Base(Objective("alpha", 0f));
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 81, Position = new MapPos(1000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.AirDefence, AgeSeconds = 10f,
            });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 82, Position = new MapPos(1200f, 0f), StrategicPriority = 5f,
                Class = EnemyClass.AirDefence, AgeSeconds = 2400f,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Subtask sead = Find(focus, SubtaskKind.Sead);
            Program.Check(sead != null, "a fresh contact is tasked");
            Program.Equal(81u, sead.UnitId, "the fresh contact is picked over the stale one");
        }

        private static void AContactNearTheFocusCountsAsIntel()
        {
            ObjectiveInput objective = Objective("feldspar", 0f);
            CommanderInputs inputs = Base(objective);
            // The square itself has no recorded intel, but a contact 2 km away was seen a minute ago.
            inputs.Intel.Clear();
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 91, Position = new MapPos(2000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.AirDefence, AgeSeconds = 60f,
            });

            Focus focus = CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
            Program.Check(Find(focus, SubtaskKind.Scout) == null, "a fresh contact near the focus is enough intel");
            Program.Check(Find(focus, SubtaskKind.Sead) != null, "and it is tasked");
        }

        private static Focus FocusFor(ObjectiveInput objective)
        {
            CommanderInputs inputs = Base(objective);
            return CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
        }

        private static CommanderInputs Base(ObjectiveInput objective)
        {
            var inputs = new CommanderInputs();
            inputs.Now = Now;
            inputs.FreeAiSlots = 1;
            // The launch base sits far off so an objective focus is the one under test, not a defence of the base.
            inputs.Airbases.Add(new OwnAssetInput { Name = "Base", Position = new MapPos(0f, -50000f), CanLaunch = true });
            inputs.Objectives.Add(objective);
            inputs.Intel.Add(new GridIntelInput { Square = objective.Square, AgeSeconds = 5f, Contacts = 1 });
            return inputs;
        }

        private static ObjectiveInput Objective(string id, float radius, int type = CommanderObjectiveTypes.DestroyUnits)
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

        private static Subtask Find(Focus focus, SubtaskKind kind)
        {
            for (int i = 0; i < focus.Subtasks.Count; i++)
            {
                if (focus.Subtasks[i].Kind == kind) return focus.Subtasks[i];
            }

            return null;
        }
    }
}
