using System.Collections.Generic;
using NoCampaign.Commander;

namespace NoCampaign.Tests
{
    /// <summary>Which aircraft and loadout the commander sends for a flight task.</summary>
    internal static class CommanderAirTests
    {
        internal static void Run()
        {
            AScoutGoesToTheCheapestScannerCarrier();
            AScoutNeedsAScannerLoadout();
            ATbmHuntGoesToAGroundAttackAircraft();
            AnAblHuntNeedsBothShortAndLongA2A();
            TheCheapestFighterWithBothWins();
            NothingFitsMeansNoChoice();
            TiesBreakOnTheAircraftId();
            TheStandOffPointIsOnTheLineOut();
            StandOffNeedsTheAircraftAtTheRange();
            TheOverpassWaitsForThePicture();
            ASeadSortieNeedsAntiRadarAndAJammer();
            ASeadSortieNeedsBothHalves();
            AStrikeNeedsStrikeOrdnance();
            CapAndDcaGoToAnAirToAirFighter();
            CapPrefersTheLongerReach();
            AFullFleetFitsEveryTask();
            AnInStockAirframeBeatsBuyingAnything();
            AmongInStockTheCheaperAirframeFlies();
        }

        private static void AnInStockAirframeBeatsBuyingAnything()
        {
            // A cheap airframe that has to be bought versus an expensive one already in stock: using stock is free,
            // so the commander does not spend funds while an unreserved airframe can do the job.
            var cheapToBuy = Aircraft("cricket", 25f, Loadout(0, scanner: 2));
            var inStock = Aircraft("brawler", 90f, Loadout(0, scanner: 2));
            inStock.InStock = true;

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.Scout, new List<AircraftOption> { cheapToBuy, inStock });
            Program.Equal("brawler", choice.Aircraft.Id, "an in-stock airframe is flown instead of buying a cheaper one");

            // Even a stronger loadout does not make a purchase worth it while stock can fly the task.
            var strongToBuy = Aircraft("strike", 120f, Loadout(0, groundAttack: 12, groundPower: 12f));
            var weakInStock = Aircraft("brawler2", 90f, Loadout(0, groundAttack: 2, groundPower: 2f));
            weakInStock.InStock = true;
            AirChoice strike = CommanderAirModel.Choose(FlightTaskKind.Strike, new List<AircraftOption> { strongToBuy, weakInStock });
            Program.Equal("brawler2", strike.Aircraft.Id, "a weaker in-stock aircraft still beats a stronger purchase");

            // With nothing in stock the cheapest purchase is still the one bought.
            var cheaper = Aircraft("chicane", 60f, Loadout(0, groundAttack: 4, groundPower: 4f));
            AirChoice bought = CommanderAirModel.Choose(FlightTaskKind.Strike, new List<AircraftOption> { strongToBuy, cheaper });
            Program.Equal("chicane", bought.Aircraft.Id, "with nothing in stock the cheapest purchase is bought");
        }

        private static void AmongInStockTheCheaperAirframeFlies()
        {
            var expensive = Aircraft("ifrit", 160f, Loadout(0, scanner: 2));
            expensive.InStock = true;
            var cheap = Aircraft("cricket", 25f, Loadout(0, scanner: 2));
            cheap.InStock = true;

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.Scout, new List<AircraftOption> { expensive, cheap });
            Program.Equal("cricket", choice.Aircraft.Id, "among airframes in stock the cheaper one is flown");
        }

        private static void AFullFleetFitsEveryTask()
        {
            // One aircraft type that can do everything: every task the spawn weighting asks for gets a loadout.
            var fighter = Aircraft("multirole", 120f,
                Loadout(0, scanner: 2, shortA2A: 2, longA2A: 2, groundAttack: 4, antiRadar: 2, jammer: 1));
            var options = new List<AircraftOption> { fighter };

            foreach (FlightTaskKind kind in new[]
                     {
                         FlightTaskKind.Scout, FlightTaskKind.HuntTbm, FlightTaskKind.HuntAbl,
                         FlightTaskKind.Sead, FlightTaskKind.Strike, FlightTaskKind.Cap, FlightTaskKind.Dca,
                     })
            {
                Program.Check(CommanderAirModel.AircraftFits(kind, fighter), "a multirole loadout fits " + kind);
                Program.Check(CommanderAirModel.Choose(kind, options) != null, "a choice exists for " + kind);
            }

            // The same fleet without the jammer still fits everything except SEAD.
            var noJammer = Aircraft("nojam", 100f,
                Loadout(0, scanner: 2, shortA2A: 2, longA2A: 2, groundAttack: 4, antiRadar: 2));
            Program.Check(!CommanderAirModel.AircraftFits(FlightTaskKind.Sead, noJammer), "SEAD needs the jammer too");
            Program.Check(CommanderAirModel.AircraftFits(FlightTaskKind.HuntAbl, noJammer), "ABL does not need a jammer");
        }

        private static void ASeadSortieNeedsAntiRadarAndAJammer()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("cricket", 25f, Loadout(0, scanner: 2)),
                Aircraft("brawler", 90f, Loadout(0, groundAttack: 8)),
                Aircraft("arad_only", 80f, Loadout(0, antiRadar: 2)),
                Aircraft("jam_only", 85f, Loadout(0, jammer: 1)),
                Aircraft("seadjet", 100f, Loadout(0, antiRadar: 2, jammer: 1)),
                Aircraft("ifrit", 160f, Loadout(0, antiRadar: 4, jammer: 1, shortA2A: 2)),
            };

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.Sead, options);
            Program.Check(choice != null, "a SEAD sortie is chosen");
            Program.Equal("seadjet", choice.Aircraft.Id, "the cheapest aircraft with anti-radar and a jammer flies SEAD");
            Program.Equal(2, choice.Loadout.AntiRadarCount, "it carries anti-radar missiles");
            Program.Equal(1, choice.Loadout.JammerCount, "and an active jammer");
            Program.Check(choice.Reason.Contains("jammer"), "the reason names the jammer");
        }

        private static void ASeadSortieNeedsBothHalves()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("arad_only", 80f, Loadout(0, antiRadar: 4)),
                Aircraft("jam_only", 85f, Loadout(0, jammer: 2)),
            };

            Program.Check(CommanderAirModel.Choose(FlightTaskKind.Sead, options) == null,
                "anti-radar without a jammer, or a jammer without anti-radar, does not fly SEAD");
        }

        private static void AStrikeNeedsStrikeOrdnance()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("cricket", 25f, Loadout(0, scanner: 2)),
                Aircraft("seadjet", 100f, Loadout(0, antiRadar: 2)),
                Aircraft("brawler", 90f, Loadout(0, groundAttack: 8, groundPower: 6f)),
            };

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.Strike, options);
            Program.Check(choice != null, "a strike flight is chosen");
            Program.Equal("brawler", choice.Aircraft.Id, "the cheapest aircraft with strike ordnance strikes");
            Program.Equal(8, choice.Loadout.GroundAttackCount, "it carries ground-attack rounds");
        }

        private static void CapAndDcaGoToAnAirToAirFighter()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("brawler", 90f, Loadout(0, groundAttack: 8)),
                Aircraft("interceptor", 60f, Loadout(0, shortA2A: 2, longA2A: 2)),
                Aircraft("ifrit", 160f, Loadout(0, shortA2A: 4, longA2A: 2)),
            };

            AirChoice cap = CommanderAirModel.Choose(FlightTaskKind.Cap, options);
            Program.Check(cap != null, "a CAP flight is chosen");
            Program.Equal("interceptor", cap.Aircraft.Id, "the cheapest air-to-air fighter flies CAP");

            AirChoice dca = CommanderAirModel.Choose(FlightTaskKind.Dca, options);
            Program.Check(dca != null, "a DCA screen is chosen");
            Program.Equal("interceptor", dca.Aircraft.Id, "the cheapest air-to-air fighter flies the screen");

            Program.Check(CommanderAirModel.Choose(FlightTaskKind.Cap,
                new List<AircraftOption> { Aircraft("brawler", 90f, Loadout(0, groundAttack: 8)) }) == null,
                "a ground-attack-only aircraft does not fly CAP");
        }

        private static void CapPrefersTheLongerReach()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("samecost", 80f, Loadout(0, shortA2A: 2)),
            };
            options[0].Loadouts.Add(Loadout(1, shortA2A: 2, longA2A: 2));

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.Cap, options);
            Program.Check(choice != null, "a CAP fighter is chosen");
            Program.Equal(1, choice.Loadout.Index, "equal cost: the loadout with long-range A2A wins for CAP");
        }

        private static void TheStandOffPointIsOnTheLineOut()
        {
            var centre = new MapPos(1000f, 2000f);
            var from = new MapPos(41000f, 2000f);
            MapPos point = CommanderAirModel.StandOffPoint(centre, from, CommanderAirModel.ScoutStandOffMeters);
            Program.Near(21000f, point.East, 0.01f, "the stand-off point is 20 km east of the centre");
            Program.Near(2000f, point.North, 0.01f, "on the line out from the centre");
            Program.Near(CommanderAirModel.ScoutStandOffMeters, MapPos.Distance(point, centre), 0.01f, "at the stand-off distance");

            // An aircraft inside the area backs off to the stand-off distance on the same bearing.
            var inside = new MapPos(5000f, 2000f);
            MapPos backed = CommanderAirModel.StandOffPoint(centre, inside, CommanderAirModel.ScoutStandOffMeters);
            Program.Near(21000f, backed.East, 0.01f, "backs off along the same bearing");

            // On the centre itself there is no bearing: fall back to the north side.
            MapPos fallback = CommanderAirModel.StandOffPoint(centre, centre, CommanderAirModel.ScoutStandOffMeters);
            Program.Near(centre.East, fallback.East, 0.01f, "fallback keeps the centre east");
            Program.Near(centre.North + CommanderAirModel.ScoutStandOffMeters, fallback.North, 0.01f, "fallback goes north");
        }

        private static void StandOffNeedsTheAircraftAtTheRange()
        {
            var centre = new MapPos(0f, 0f);
            Program.Check(CommanderAirModel.AtStandOff(new MapPos(20000f, 0f), centre, 20000f, 2000f), "exactly at the range");
            Program.Check(CommanderAirModel.AtStandOff(new MapPos(19000f, 0f), centre, 20000f, 2000f), "slightly inside the range");
            Program.Check(CommanderAirModel.AtStandOff(new MapPos(21500f, 0f), centre, 20000f, 2000f), "slightly beyond the range");
            Program.Check(!CommanderAirModel.AtStandOff(new MapPos(30000f, 0f), centre, 20000f, 2000f), "too far out to shoot yet");
            Program.Check(!CommanderAirModel.AtStandOff(new MapPos(5000f, 0f), centre, 20000f, 2000f), "too close, already over the area");
        }

        private static void TheOverpassWaitsForThePicture()
        {
            Program.Check(!CommanderAirModel.ShouldOverpass(false, 999f, 30f), "no overpass before the stand-off shot");
            Program.Check(!CommanderAirModel.ShouldOverpass(true, 10f, 30f), "waits for the picture to settle");
            Program.Check(CommanderAirModel.ShouldOverpass(true, 30f, 30f), "commits to the overpass after the settle wait");
            Program.Check(CommanderAirModel.ShouldOverpass(true, 45f, 30f), "and stays committed");
        }

        private static void AScoutGoesToTheCheapestScannerCarrier()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("brawler", 90f, Loadout(0, scanner: 2)),
                Aircraft("cricket", 25f, Loadout(0, scanner: 2)),
                Aircraft("revoker", 120f, Loadout(0, shortA2A: 2, longA2A: 2)),
            };

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.Scout, options);
            Program.Check(choice != null, "a scout is chosen");
            Program.Equal("cricket", choice.Aircraft.Id, "the cheapest scanner carrier scouts");
            Program.Equal(2, choice.Loadout.ScannerCount, "its scanner loadout is used");
        }

        private static void AScoutNeedsAScannerLoadout()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("fighter", 50f, Loadout(0, shortA2A: 4, longA2A: 2)),
                Aircraft("bomber", 80f, Loadout(0, groundAttack: 6)),
            };

            Program.Check(CommanderAirModel.Choose(FlightTaskKind.Scout, options) == null,
                "an aircraft without scanner missiles does not scout");
        }

        private static void ATbmHuntGoesToAGroundAttackAircraft()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("cricket", 25f, Loadout(0, scanner: 2)),
                Aircraft("brawler", 90f, Loadout(0, groundAttack: 8, groundPower: 5.6f)),
                Aircraft("chicane", 60f, Loadout(0, groundAttack: 4, groundPower: 3.2f)),
            };

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.HuntTbm, options);
            Program.Check(choice != null, "a TBM hunt is chosen");
            Program.Equal("chicane", choice.Aircraft.Id, "the cheaper ground-attack aircraft hunts the TBM");
            Program.Check(choice.Loadout.GroundAttackCount > 0, "it carries ground-attack rounds");
        }

        private static void AnAblHuntNeedsBothShortAndLongA2A()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("shortonly", 40f, Loadout(0, shortA2A: 4)),
                Aircraft("longonly", 45f, Loadout(0, longA2A: 4)),
                Aircraft("revoker", 120f, Loadout(0, shortA2A: 2, longA2A: 2)),
            };

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.HuntAbl, options);
            Program.Check(choice != null, "an ABL hunt is chosen");
            Program.Equal("revoker", choice.Aircraft.Id, "only an aircraft with both short and long A2A hunts the laser");
        }

        private static void TheCheapestFighterWithBothWins()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("ifrit", 160f, Loadout(0, shortA2A: 2, longA2A: 2)),
                Aircraft("vortex", 140f, Loadout(0, shortA2A: 2, longA2A: 2)),
                Aircraft("revoker", 120f, Loadout(0, shortA2A: 2, longA2A: 2)),
            };

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.HuntAbl, options);
            Program.Equal("revoker", choice.Aircraft.Id, "the cheapest fighter with both A2A types is sent");
        }

        private static void NothingFitsMeansNoChoice()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("cricket", 25f, Loadout(0, scanner: 2)),
            };

            Program.Check(CommanderAirModel.Choose(FlightTaskKind.HuntAbl, options) == null, "no choice when nothing fits");
            Program.Check(CommanderAirModel.Choose(FlightTaskKind.HuntTbm, options) == null, "no choice for TBM either");
            Program.Check(CommanderAirModel.Choose(FlightTaskKind.Scout, new List<AircraftOption>()) == null, "no aircraft, no choice");
        }

        private static void TiesBreakOnTheAircraftId()
        {
            var options = new List<AircraftOption>
            {
                Aircraft("zulu", 50f, Loadout(0, scanner: 2)),
                Aircraft("alpha", 50f, Loadout(0, scanner: 2)),
            };

            AirChoice choice = CommanderAirModel.Choose(FlightTaskKind.Scout, options);
            Program.Equal("alpha", choice.Aircraft.Id, "ties break on the aircraft id");
        }

        private static AircraftOption Aircraft(string id, float cost, params AirLoadoutOption[] loadouts)
        {
            var option = new AircraftOption();
            option.Id = id;
            option.Name = id;
            option.Cost = cost;
            option.Loadouts.AddRange(loadouts);
            return option;
        }

        private static AirLoadoutOption Loadout(int index, int scanner = 0, int groundAttack = 0, int shortA2A = 0,
            int longA2A = 0, float groundPower = 0f, int antiRadar = 0, int jammer = 0)
        {
            var loadout = new AirLoadoutOption();
            loadout.Index = index;
            loadout.Name = "test";
            loadout.FuelRatio = 1f;
            loadout.ScannerCount = scanner;
            loadout.GroundAttackCount = groundAttack;
            loadout.GroundAttackPower = groundPower > 0f ? groundPower : groundAttack;
            loadout.ShortA2ACount = shortA2A;
            loadout.LongA2ACount = longA2A;
            loadout.A2APower = shortA2A + longA2A;
            loadout.AntiRadarCount = antiRadar;
            loadout.AntiRadarPower = antiRadar;
            loadout.JammerCount = jammer;
            loadout.JammerPower = jammer;
            return loadout;
        }
    }
}
