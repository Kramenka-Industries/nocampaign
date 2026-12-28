using NoCampaign.Commander;

namespace NoCampaign.Tests
{
    /// <summary>The five pre-strategic preparations and the escalation phase that turns them on and off.</summary>
    internal static class CommanderPrepTests
    {
        private const float Now = 1000f;

        internal static void Run()
        {
            NoEscalationStillPrepares();
            PreparationsContinuePastStrategic();
            AArmedTbmLauncherIsHighlyScored();
            AFiredTbmLauncherDropsToASpentScore();
            TacticalPhaseKeepsPreparing();
            ADefencelessKeyLocationGetsAnAdTask();
            ACoveredKeyLocationNeedsNoAdTask();
            EnemyAirDefenceNearTheFocusGetsDead();
            AStaleAirDefenceContactIsNotTasked();
            UnscoutedObjectiveGetsScout();
            UnscoutedOwnAirbaseObjectiveIsNotScouted();
            LaserAircraftGetsAbl();
            TbmLauncherGetsTbm();
            ProgressToStrategicRaisesPrepScores();
            AtMostFivePreparations();
        }

        private static void NoEscalationStillPrepares()
        {
            Focus focus = Build(Base(), new EscalationInput());
            Program.Check(focus.Preparation.Count > 0, "preparations exist with no escalation data");
        }

        private static void PreparationsContinuePastStrategic()
        {
            EscalationInput escalation = new EscalationInput { Score = 100f, TacticalThreshold = 40f, StrategicThreshold = 100f };
            Focus focus = Build(Base(), escalation);
            Program.Check(focus.Preparation.Count > 0, "preparations continue past the strategic threshold");
            Program.Check(focus.Escalation != null && focus.Escalation.StrategicReached, "escalation state kept on the focus");
        }

        private static void AArmedTbmLauncherIsHighlyScored()
        {
            CommanderInputs inputs = WithTbm();
            // Strategic reached ten seconds ago: the launchers have not fired or are just firing.
            EscalationInput escalation = new EscalationInput { Score = 100f, StrategicThreshold = 100f, SecondsSinceStrategic = 10f };
            Focus focus = Build(inputs, escalation);
            PrepTask tbm = Find(focus, PrepKind.Tbm);
            Program.Check(tbm != null, "the TBM launcher is tasked while armed");
            Program.Equal("kill the TBM launchers", tbm.Reason, "armed reason");
            Program.Check(tbm.Score > 0.6f + 0.0001f, "an armed TBM launcher scores above the spent value");
        }

        private static void AFiredTbmLauncherDropsToASpentScore()
        {
            CommanderInputs inputs = WithTbm();
            // Strategic reached six minutes ago: by now they have spent their missiles.
            EscalationInput escalation = new EscalationInput { Score = 100f, StrategicThreshold = 100f, SecondsSinceStrategic = 360f };
            Focus focus = Build(inputs, escalation);
            PrepTask tbm = Find(focus, PrepKind.Tbm);
            Program.Check(tbm != null, "a spent TBM launcher is still a target");
            Program.Near(0.6f, tbm.Score, 0.0001f, "a spent TBM launcher drops to 0.6");
            Program.Equal("TBM spent", tbm.Reason, "spent reason");
        }

        private static CommanderInputs WithTbm()
        {
            CommanderInputs inputs = Base();
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 301, Position = new MapPos(9000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.TbmLauncher, Name = "HLT TBM Launcher", AgeSeconds = 20f,
            });
            return inputs;
        }

        private static void TacticalPhaseKeepsPreparing()
        {
            EscalationInput escalation = new EscalationInput { Score = 50f, TacticalThreshold = 40f, StrategicThreshold = 100f };
            Focus focus = Build(Base(), escalation);
            Program.Check(focus.Preparation.Count > 0, "preparations continue between tactical and strategic thresholds");
            Program.Check(focus.Escalation.TacticalReached && !focus.Escalation.StrategicReached, "tactical phase flags");
        }

        private static void ADefencelessKeyLocationGetsAnAdTask()
        {
            CommanderInputs inputs = Base();
            Focus focus = Build(inputs, new EscalationInput());
            PrepTask ad = Find(focus, PrepKind.AirDefence);
            Program.Check(ad != null, "a key location without air defence gets an AD task");
            Program.Equal("AD", ad.Code, "ad code");
            Program.Equal("Base", ad.Label, "ad names the key location");
            Program.Equal("no air defence", ad.Reason, "ad reason");
        }

        private static void ACoveredKeyLocationNeedsNoAdTask()
        {
            CommanderInputs inputs = Base();
            inputs.OwnAirDefence.Add(new OwnAirDefenceInput { Name = "T9K41 Boltstrike", Position = new MapPos(0f, -49000f) });
            Focus focus = Build(inputs, new EscalationInput());
            Program.Check(Find(focus, PrepKind.AirDefence) == null, "a covered key location needs no AD task");
        }

        private static void EnemyAirDefenceNearTheFocusGetsDead()
        {
            CommanderInputs inputs = Base();
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 101, Position = new MapPos(2000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.AirDefence, Name = "T9K41 Boltstrike", AgeSeconds = 30f,
            });

            Focus focus = Build(inputs, new EscalationInput());
            PrepTask dead = Find(focus, PrepKind.Dead);
            Program.Check(dead != null, "enemy air defence near the focus gets a DEAD task");
            Program.Equal("DEAD", dead.Code, "dead code");
            Program.Equal("T9K41 Boltstrike", dead.Label, "dead names the contact");
            Program.Equal(101u, dead.UnitId, "dead targets the contact");
        }

        private static void AStaleAirDefenceContactIsNotTasked()
        {
            CommanderInputs inputs = Base();
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 102, Position = new MapPos(2000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.AirDefence, Name = "T9K41 Boltstrike", AgeSeconds = 2400f,
            });

            Focus focus = Build(inputs, new EscalationInput());
            Program.Check(Find(focus, PrepKind.Dead) == null, "a stale contact is not a DEAD target");
        }

        private static void UnscoutedObjectiveGetsScout()
        {
            CommanderInputs inputs = Base();
            inputs.Intel.Clear();
            Focus focus = Build(inputs, new EscalationInput());
            PrepTask scout = Find(focus, PrepKind.Scout);
            Program.Check(scout != null, "an unscouted objective gets a SCOUT preparation");
            Program.Equal("SCOUT", scout.Code, "scout code");
            Program.Equal("S1", scout.Label, "scout names the square");
        }

        private static void UnscoutedOwnAirbaseObjectiveIsNotScouted()
        {
            CommanderInputs inputs = Base();
            inputs.Intel.Clear();
            var own = new ObjectiveInput();
            own.Id = "our-field";
            own.Label = "our-field";
            own.Type = CommanderObjectiveTypes.CaptureAirbase;
            own.CaptureTargetOwner = AirbaseOwnership.Own;
            own.Position = new MapPos(40000f, 0f);
            own.Radius = 3000f;
            own.HasPosition = true;
            own.FactionMatches = true;
            own.Square = "S0";
            inputs.Objectives.Insert(0, own);

            Focus focus = Build(inputs, new EscalationInput());
            PrepTask scout = Find(focus, PrepKind.Scout);
            Program.Check(scout != null, "the enemy objective still gets a SCOUT preparation");
            Program.Equal("S1", scout.Label, "the scout goes to the enemy objective's square, not our own base");
        }

        private static void LaserAircraftGetsAbl()
        {
            CommanderInputs inputs = Base();
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 103, Position = new MapPos(5000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.LaserAir, Name = "C-75 Mercator", AgeSeconds = 20f,
            });

            Focus focus = Build(inputs, new EscalationInput());
            PrepTask abl = Find(focus, PrepKind.AirborneLaser);
            Program.Check(abl != null, "an enemy laser aircraft gets an ABL task");
            Program.Equal("ABL", abl.Code, "abl code");
            Program.Equal("C-75 Mercator", abl.Label, "abl names the aircraft");
        }

        private static void TbmLauncherGetsTbm()
        {
            CommanderInputs inputs = Base();
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 104, Position = new MapPos(9000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.TbmLauncher, Name = "HLT TBM Launcher", AgeSeconds = 20f,
            });

            Focus focus = Build(inputs, new EscalationInput());
            PrepTask tbm = Find(focus, PrepKind.Tbm);
            Program.Check(tbm != null, "an enemy TBM launcher gets a TBM task");
            Program.Equal("TBM", tbm.Code, "tbm code");
            Program.Equal("HLT TBM Launcher", tbm.Label, "tbm names the launcher");
            Program.Equal(104u, tbm.UnitId, "tbm targets the launcher");
        }

        private static void ProgressToStrategicRaisesPrepScores()
        {
            Focus early = Build(Base(), new EscalationInput { Score = 0f, StrategicThreshold = 100f });
            Focus late = Build(Base(), new EscalationInput { Score = 90f, StrategicThreshold = 100f });
            PrepTask earlyAd = Find(early, PrepKind.AirDefence);
            PrepTask lateAd = Find(late, PrepKind.AirDefence);
            Program.Check(earlyAd != null && lateAd != null, "both have an AD task");
            Program.Check(lateAd.Score > earlyAd.Score, "approaching the strategic threshold raises preparation priority");
        }

        private static void AtMostFivePreparations()
        {
            CommanderInputs inputs = Base();
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 201, Position = new MapPos(2000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.AirDefence, Name = "Boltstrike", AgeSeconds = 20f,
            });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 202, Position = new MapPos(3000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.LaserAir, Name = "Mercator", AgeSeconds = 20f,
            });
            inputs.Enemies.Add(new EnemyContactInput
            {
                UnitId = 203, Position = new MapPos(4000f, 0f), StrategicPriority = 1f,
                Class = EnemyClass.TbmLauncher, Name = "TBM launcher", AgeSeconds = 20f,
            });
            inputs.Intel.Clear();

            Focus focus = Build(inputs, new EscalationInput());
            Program.Check(focus.Preparation.Count <= CommanderPrepModel.MaxPrep, "at most five preparations");
            Program.Check(Find(focus, PrepKind.AirDefence) != null, "ad present");
            Program.Check(Find(focus, PrepKind.Dead) != null, "dead present");
            Program.Check(Find(focus, PrepKind.Scout) != null, "scout present");
            Program.Check(Find(focus, PrepKind.AirborneLaser) != null, "abl present");
            Program.Check(Find(focus, PrepKind.Tbm) != null, "tbm present");
        }

        private static Focus Build(CommanderInputs inputs, EscalationInput escalation)
        {
            inputs.Escalation = escalation;
            return CommanderFocusModel.Evaluate(inputs, new CommanderTuning()).Focus;
        }

        private static CommanderInputs Base()
        {
            var inputs = new CommanderInputs();
            inputs.Now = Now;
            inputs.FreeAiSlots = 1;
            inputs.Airbases.Add(new OwnAssetInput { Name = "Base", Position = new MapPos(0f, -50000f), CanLaunch = true });

            var objective = new ObjectiveInput();
            objective.Id = "alpha";
            objective.Label = "alpha";
            objective.Type = CommanderObjectiveTypes.DestroyUnits;
            objective.Position = new MapPos(0f, 0f);
            objective.Radius = 3000f;
            objective.HasPosition = true;
            objective.FactionMatches = true;
            objective.Square = "S1";
            inputs.Objectives.Add(objective);

            inputs.Intel.Add(new GridIntelInput { Square = "S1", AgeSeconds = 30f, Contacts = 1 });
            return inputs;
        }

        private static PrepTask Find(Focus focus, PrepKind kind)
        {
            for (int i = 0; i < focus.Preparation.Count; i++)
            {
                if (focus.Preparation[i].Kind == kind) return focus.Preparation[i];
            }

            return null;
        }
    }
}
