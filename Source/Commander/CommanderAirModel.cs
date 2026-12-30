using System.Collections.Generic;

// Picks the aircraft and loadout for a flight task, the way a high command picks what to send:
//   Scout   -> an aircraft that can carry a recon (scanner) missile such as the Eyeball Mk.II, as cheaply as
//              possible (a Cricket, Chicane or Brawler): fire the sensor missiles out to see a whole square.
//   HuntTbm -> a ground-attack aircraft with air-to-ground weapons (a Brawler or Chicane).
//   HuntAbl -> a jet fighter able to carry both short and long range air-to-air missiles (Revoker, Vortex, Ifrit).
//   Sead    -> an aircraft carrying both anti-radiation missiles and an active/offensive jammer (a jamming pod):
//              it blinds and then kills enemy air defence.
//   Strike  -> an aircraft with air-to-ground ordnance to hit the objective (bombs, stand-off missiles).
//   Cap     -> an air-to-air fighter to intercept enemy aircraft near the focus.
//   Dca     -> an air-to-air fighter to screen a friendly base against enemy aircraft.
// Pure arithmetic over plain data the glue builds from the game's aircraft definitions: no Unity types.
// See docs/FLIGHT_TASKING.md.
namespace NoCampaign.Commander
{
    /// <summary>The flight tasks the commander launches aircraft for in this increment.</summary>
    public enum FlightTaskKind : byte
    {
        /// <summary>Fly over a grid square and fire recon (scanner) missiles to find the enemy.</summary>
        Scout = 0,

        /// <summary>Hunt enemy tactical ballistic missile launchers.</summary>
        HuntTbm = 1,

        /// <summary>Hunt enemy airborne-laser aircraft (Mercator, Medusa).</summary>
        HuntAbl = 2,

        /// <summary>Suppress enemy air defence around the focus: anti-radiation sortie.</summary>
        Sead = 3,

        /// <summary>Strike the objective itself: OCA on an enemy base, SEIZE a neutral one, STRIKE anything else.</summary>
        Strike = 4,

        /// <summary>Combat air patrol: intercept enemy aircraft around the focus.</summary>
        Cap = 5,

        /// <summary>Defensive counter-air: screen a friendly base or force against enemy aircraft.</summary>
        Dca = 6,
    }

    /// <summary>What one standard loadout of an aircraft carries, counted by role.</summary>
    public sealed class AirLoadoutOption
    {
        /// <summary>Index into the glue's list of loadouts for the aircraft.</summary>
        public int Index;

        public string Name = string.Empty;
        public float FuelRatio = 1f;

        /// <summary>Recon/scanner missiles (Eyeball Mk.II).</summary>
        public int ScannerCount;

        /// <summary>Air-to-ground rounds (anti-surface missiles, bombs).</summary>
        public int GroundAttackCount;

        /// <summary>Air-to-air missiles with a short reach (IR).</summary>
        public int ShortA2ACount;

        /// <summary>Air-to-air missiles with a beyond-visual-range reach (radar/ARH).</summary>
        public int LongA2ACount;

        /// <summary>Anti-radiation missiles (ARAD) for a SEAD sortie.</summary>
        public int AntiRadarCount;

        /// <summary>Active/offensive jammer pods: the other half of a SEAD loadout.</summary>
        public int JammerCount;

        /// <summary>Sum of anti-surface effectiveness times rounds, for ranking ground-attack loadouts.</summary>
        public float GroundAttackPower;

        /// <summary>Sum of anti-air effectiveness times rounds, for ranking air-to-air loadouts.</summary>
        public float A2APower;

        /// <summary>Sum of anti-radar effectiveness times rounds, for ranking SEAD loadouts.</summary>
        public float AntiRadarPower;

        /// <summary>Jamming power of the loadout, for ranking SEAD loadouts.</summary>
        public float JammerPower;
    }

    /// <summary>One aircraft type the faction could launch, with its usable standard loadouts.</summary>
    public sealed class AircraftOption
    {
        public string Id = string.Empty;
        public string Name = string.Empty;

        /// <summary>List price of the airframe, paid only when the faction has to buy one.</summary>
        public float Cost;
        public int RankRequired;

        /// <summary>
        /// True when the faction already holds an unreserved airframe of this type: flying it costs nothing
        /// (marginal cost 0) and the reserve is left alone, so it always beats buying anything.
        /// </summary>
        public bool InStock;

        public List<AirLoadoutOption> Loadouts = new List<AirLoadoutOption>();
    }

    /// <summary>The aircraft and loadout chosen for a task, with the score that chose it.</summary>
    public sealed class AirChoice
    {
        public AircraftOption Aircraft;
        public AirLoadoutOption Loadout;
        public float Score;
        public string Reason = string.Empty;
    }

    public static class CommanderAirModel
    {
        /// <summary>
        /// Reach of a recon missile (the Eyeball Mk.II): the scout takes its first picture from this far out,
        /// before it ever overflies the area.
        /// </summary>
        public const float ScoutStandOffMeters = 20000f;

        /// <summary>How far inside the stand-off range the scout may fire from, in metres.</summary>
        public const float ScoutStandOffMargin = 2000f;

        /// <summary>How long after the stand-off shot the scout waits before it commits to the overpass, in seconds.</summary>
        public const float ScoutStandOffSettleSeconds = 30f;

        /// <summary>
        /// The point a scout holds at for its stand-off shot: on the line from the area centre out to the aircraft,
        /// at the stand-off distance, so the aircraft flies toward the area and stops at the edge of the missile's
        /// reach instead of crossing it. Falls back to the north side when the aircraft sits on the centre.
        /// </summary>
        public static MapPos StandOffPoint(MapPos centre, MapPos from, float standoff)
        {
            float east = from.East - centre.East;
            float north = from.North - centre.North;
            float distance = (float)System.Math.Sqrt(east * east + north * north);
            if (distance < 1f)
            {
                east = 0f;
                north = 1f;
                distance = 1f;
            }

            float scale = standoff / distance;
            return new MapPos(centre.East + east * scale, centre.North + north * scale);
        }

        /// <summary>True when the aircraft is at the stand-off distance: inside the missile's reach, outside the area.</summary>
        public static bool AtStandOff(MapPos from, MapPos centre, float standoff, float margin)
        {
            float east = from.East - centre.East;
            float north = from.North - centre.North;
            float distance = (float)System.Math.Sqrt(east * east + north * north);
            return distance <= standoff + margin && distance >= standoff - margin;
        }

        /// <summary>True when the scout has fired its stand-off shot and waited long enough before the overpass.</summary>
        public static bool ShouldOverpass(bool standOffShotFired, float secondsSinceShot, float settleSeconds)
        {
            return standOffShotFired && secondsSinceShot >= settleSeconds;
        }

        /// <summary>True when the loadout has what the task needs.</summary>
        public static bool Fits(FlightTaskKind task, AirLoadoutOption loadout)
        {
            if (loadout == null) return false;
            switch (task)
            {
                case FlightTaskKind.Scout:
                    return loadout.ScannerCount > 0;
                case FlightTaskKind.HuntTbm:
                    return loadout.GroundAttackCount > 0;
                case FlightTaskKind.HuntAbl:
                    return loadout.ShortA2ACount > 0 && loadout.LongA2ACount > 0;
                case FlightTaskKind.Sead:
                    // SEAD needs both: anti-radar missiles to kill the emitter and a jammer to blind it.
                    return loadout.AntiRadarCount > 0 && loadout.JammerCount > 0;
                case FlightTaskKind.Strike:
                    return loadout.GroundAttackCount > 0;
                case FlightTaskKind.Cap:
                case FlightTaskKind.Dca:
                    return loadout.ShortA2ACount + loadout.LongA2ACount > 0;
                default:
                    return false;
            }
        }

        /// <summary>True when the aircraft has at least one loadout for the task.</summary>
        public static bool AircraftFits(FlightTaskKind task, AircraftOption aircraft)
        {
            if (aircraft == null) return false;
            for (int i = 0; i < aircraft.Loadouts.Count; i++)
            {
                if (Fits(task, aircraft.Loadouts[i])) return true;
            }

            return false;
        }

        /// <summary>
        /// Picks the aircraft that can do the task at the lowest marginal cost: an airframe already in stock
        /// (<see cref="AircraftOption.InStock"/>, free to use) before any purchase, the cheapest purchase otherwise.
        /// Within a group the loadout that does the task best breaks the tie; then the aircraft id and loadout
        /// index, so the same fleet always gives the same answer.
        /// </summary>
        public static AirChoice Choose(FlightTaskKind task, IList<AircraftOption> options)
        {
            if (options == null) return null;

            AirChoice best = null;
            for (int a = 0; a < options.Count; a++)
            {
                AircraftOption aircraft = options[a];
                if (aircraft == null) continue;
                for (int l = 0; l < aircraft.Loadouts.Count; l++)
                {
                    AirLoadoutOption loadout = aircraft.Loadouts[l];
                    if (!Fits(task, loadout)) continue;

                    float score = Score(task, aircraft, loadout);
                    if (best == null || score > best.Score || (score == best.Score && Before(aircraft, loadout, best)))
                    {
                        best = new AirChoice();
                        best.Aircraft = aircraft;
                        best.Loadout = loadout;
                        best.Score = score;
                        best.Reason = Reason(task, loadout);
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// Added to the cost score of an airframe already in stock. Bigger than the whole cost score range
        /// (2000 / (Cost + 200) is at most 10, for a free airframe), so an in-stock airframe always beats a
        /// purchase; among in-stock airframes the list price still orders them, cheapest airframe first.
        /// </summary>
        private const float InStockBonus = 20f;

        private static float Score(FlightTaskKind task, AircraftOption aircraft, AirLoadoutOption loadout)
        {
            // Marginal cost first: an airframe in stock is free to use, a purchase costs its list price (AI flights
            // are paid for in airframes or funds); the strength of the loadout is only a small tie-breaker.
            float cheap = 2000f / (aircraft.Cost + 200f);
            if (aircraft.InStock) cheap += InStockBonus;
            switch (task)
            {
                case FlightTaskKind.Scout:
                    return cheap + loadout.ScannerCount * 0.05f;
                case FlightTaskKind.HuntTbm:
                    return cheap + loadout.GroundAttackPower * 0.05f;
                case FlightTaskKind.HuntAbl:
                    return cheap + loadout.A2APower * 0.05f;
                case FlightTaskKind.Sead:
                    return cheap + (loadout.AntiRadarPower + loadout.JammerPower) * 0.05f;
                case FlightTaskKind.Strike:
                    return cheap + loadout.GroundAttackPower * 0.05f;
                case FlightTaskKind.Cap:
                    // A CAP fighter wants reach: longer missiles count a little more.
                    return cheap + (loadout.A2APower + loadout.LongA2ACount * 0.5f) * 0.05f;
                case FlightTaskKind.Dca:
                    return cheap + loadout.A2APower * 0.05f;
                default:
                    return cheap;
            }
        }

        private static bool Before(AircraftOption aircraft, AirLoadoutOption loadout, AirChoice best)
        {
            int byId = string.CompareOrdinal(aircraft.Id, best.Aircraft.Id);
            if (byId != 0) return byId < 0;
            return loadout.Index < best.Loadout.Index;
        }

        private static string Reason(FlightTaskKind task, AirLoadoutOption loadout)
        {
            switch (task)
            {
                case FlightTaskKind.Scout:
                    return "scanner missiles x" + loadout.ScannerCount;
                case FlightTaskKind.HuntTbm:
                    return "ground attack x" + loadout.GroundAttackCount;
                case FlightTaskKind.HuntAbl:
                    return "A2A short x" + loadout.ShortA2ACount + ", long x" + loadout.LongA2ACount;
                case FlightTaskKind.Sead:
                    return "anti-radar x" + loadout.AntiRadarCount + ", jammer x" + loadout.JammerCount;
                case FlightTaskKind.Strike:
                    return "strike ordnance x" + loadout.GroundAttackCount;
                case FlightTaskKind.Cap:
                case FlightTaskKind.Dca:
                    return "A2A x" + (loadout.ShortA2ACount + loadout.LongA2ACount);
                default:
                    return string.Empty;
            }
        }
    }
}
