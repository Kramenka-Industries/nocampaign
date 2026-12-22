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
            int longA2A = 0, float groundPower = 0f)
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
            return loadout;
        }
    }
}
