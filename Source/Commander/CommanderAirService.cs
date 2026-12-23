using System;
using System.Collections.Generic;
using NuclearOption;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

// The commander's flights: launches one AI aircraft for the top actionable task (scout a square, hunt a TBM
// launcher, hunt an airborne laser), with the aircraft and loadout chosen by CommanderAirModel, and keeps it on
// that task through the flight patches (CommanderFlightPatches). Server only.
// See docs/FLIGHT_TASKING.md and DECISIONS.md D-026.
namespace NoCampaign.Commander
{
    /// <summary>One flight the commander launched, with the task it was given.</summary>
    internal sealed class CommanderFlight
    {
        public FactionHQ Hq;
        public FlightTaskKind Kind;

        /// <summary>The area the flight works in (a map square for a scout, the target's surroundings for a hunt).</summary>
        public GlobalPosition Center;
        public float Radius;

        /// <summary>The unit the task names (the TBM launcher or laser aircraft), or 0.</summary>
        public uint TargetUnitId;

        public Aircraft Aircraft;
        public float StartedAt;
        public float NextScannerShotAt;
        public int ScannerShots;

        /// <summary>Scout: true once the stand-off shot at the area has been fired.</summary>
        public bool StandOffShotFired;

        /// <summary>Scout: when the stand-off shot was fired (for the settle wait before the overpass).</summary>
        public float StandOffShotAt;

        /// <summary>Scout: true once the stand-off picture is taken and the aircraft commits to the overpass.</summary>
        public bool Overpass;

        /// <summary>Short name of the place, for logs and chat (a grid square or the target's name).</summary>
        public string Place = string.Empty;
        public string AircraftName = string.Empty;
        public string LoadoutName = string.Empty;
        public string AirbaseName = string.Empty;

        /// <summary>True once the flight has done its job and should head home.</summary>
        public bool Returning;

        /// <summary>How far the aircraft may go from the area centre while it works the task.</summary>
        public float HoldRadius
        {
            get { return Mathf.Max(Radius, 1500f); }
        }
    }

    internal static class CommanderAirService
    {
        /// <summary>Minimum seconds between launches of the same task kind by one faction.</summary>
        public const float LaunchCooldownSeconds = 90f;

        /// <summary>How long a flight works its task before it is told to head home.</summary>
        public const float MaxFlightSeconds = 900f;

        /// <summary>How long a returning flight is still tracked before its record is dropped.</summary>
        public const float ReturnGraceSeconds = 240f;

        /// <summary>How long between recon missile shots by one scout.</summary>
        public const float ScannerShotInterval = 12f;

        /// <summary>Most flights a faction has in the air at once.</summary>
        public const int MaxFlightsPerFaction = 3;

        /// <summary>Smallest area radius a CAP or DCA flight holds in, in metres.</summary>
        public const float ScreenHoldRadius = 8000f;

        /// <summary>Smallest search radius around the task area for a hunt target, in metres.</summary>
        public const float HuntSearchRadius = 20000f;

        /// <summary>Seconds a spawn may take from the airbase to the aircraft registering before it is given up.</summary>
        public const float PendingSpawnSeconds = 45f;

        private sealed class PendingSpawn
        {
            public FactionHQ Hq;
            public AircraftDefinition Definition;
            public CommanderFlight Flight;
            public float ExpiresAt;
        }

        private sealed class LoadoutRef
        {
            public AirLoadoutOption Option;
            public Loadout Loadout;
            public float FuelRatio = 1f;
        }

        private sealed class CatalogAircraft
        {
            public AircraftDefinition Definition;
            public AircraftOption Option;
            public WeaponManager Manager;
            public List<LoadoutRef> Loadouts = new List<LoadoutRef>();
        }

        internal struct FlightTask
        {
            public FlightTaskKind Kind;
            public MapPos Position;
            public float Radius;
            public uint UnitId;
            public string Place;
            public float Score;
        }

        private static readonly List<CommanderFlight> flights = new List<CommanderFlight>();
        private static readonly List<PendingSpawn> pending = new List<PendingSpawn>();
        private static readonly Dictionary<Aircraft, CommanderFlight> byAircraft = new Dictionary<Aircraft, CommanderFlight>();
        private static readonly Dictionary<string, float> nextAllowed = new Dictionary<string, float>();
        private static readonly List<CatalogAircraft> catalog = new List<CatalogAircraft>();
        private static readonly Dictionary<Loadout, AirLoadoutOption> loadoutCache = new Dictionary<Loadout, AirLoadoutOption>();
        private static bool catalogTried;
        private static bool loggedError;

        /// <summary>
        /// True while any commander flight is in the air. The per-frame game hooks (RunAttackMode, NoTarget) check
        /// this first, so with no flights up (and none being adopted) they cost one static read per call.
        /// </summary>
        public static bool AnyFlights
        {
            get { return byAircraft.Count > 0 || pending.Count > 0; }
        }

        /// <summary>Forget every flight and the launch cooldowns. Called when the mission ends or changes.</summary>
        public static void Reset()
        {
            flights.Clear();
            pending.Clear();
            byAircraft.Clear();
            nextAllowed.Clear();
            loadoutCache.Clear();
        }

        /// <summary>The flight an aircraft is on, or false when the commander does not task it.</summary>
        public static bool TryGetFlight(Aircraft aircraft, out CommanderFlight flight)
        {
            flight = null;
            return aircraft != null && byAircraft.TryGetValue(aircraft, out flight) && flight != null;
        }

        /// <summary>The server tick: prune finished flights, fire scouts' recon missiles, then launch for the top task.</summary>
        public static void ServerTick(FactionHQ hq, Focus focus, float now)
        {
            if (hq == null || focus == null) return;
            try
            {
                Prune(hq, now);
                ExpirePending(now);
                for (int i = 0; i < flights.Count; i++)
                {
                    if (ReferenceEquals(flights[i].Hq, hq)) TickScanner(flights[i], now);
                }

                if (CountFor(hq) >= MaxFlightsPerFaction) return;

                FlightTask task;
                if (!PickTask(focus, out task)) return;
                if (HasFlight(hq, task.Kind)) return;
                if (nextAllowed.TryGetValue(Key(hq, task.Kind), out float allowed) && now < allowed) return;

                Launch(hq, task, now);
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight tick failed", exception);
            }
        }

        /// <summary>Called from the RegisterFactionUnit postfix: adopt a newly spawned AI aircraft for a pending launch.</summary>
        public static void NotifyUnitRegistered(FactionHQ hq, Unit unit)
        {
            try
            {
                var aircraft = unit as Aircraft;
                if (hq == null || aircraft == null || aircraft.Player != null) return;

                for (int i = 0; i < pending.Count; i++)
                {
                    PendingSpawn spawn = pending[i];
                    if (!ReferenceEquals(spawn.Hq, hq) || !ReferenceEquals(spawn.Definition, aircraft.definition)) continue;

                    pending.RemoveAt(i);
                    spawn.Flight.Aircraft = aircraft;
                    byAircraft[aircraft] = spawn.Flight;
                    flights.Add(spawn.Flight);
                    Debug.Log("[NoCampaign] Commander flight launched: " + spawn.Flight.AircraftName + " (" +
                        spawn.Flight.LoadoutName + ") from " + spawn.Flight.AirbaseName + " for " +
                        spawn.Flight.Kind + " at " + spawn.Flight.Place + ".");
                    CommanderService.AnnounceLine(hq, FlightLine(spawn.Flight));
                    return;
                }
            }
            catch (Exception exception)
            {
                LogOnce("Commander flight adopt failed", exception);
            }
        }

        /// <summary>Called from the Unit.DisableUnit postfix: a flight whose aircraft is gone is dropped.</summary>
        public static void NotifyUnitDisabled(Unit unit)
        {
            var aircraft = unit as Aircraft;
            if (aircraft == null) return;
            CommanderFlight flight;
            if (!byAircraft.TryGetValue(aircraft, out flight)) return;
            Remove(flight);
        }

        // ---- tasks ----------------------------------------------------------------------------------------

        /// <summary>
        /// The highest-scoring actionable task on the focus: SCOUT, TBM or ABL from the preparations, SEAD, strike,
        /// CAP or DCA from the subtasks.
        /// </summary>
        internal static bool PickTask(Focus focus, out FlightTask best)
        {
            best = default(FlightTask);
            bool found = false;

            for (int i = 0; i < focus.Preparation.Count; i++)
            {
                PrepTask prep = focus.Preparation[i];
                if (prep == null) continue;
                FlightTaskKind kind;
                switch (prep.Kind)
                {
                    case PrepKind.Scout: kind = FlightTaskKind.Scout; break;
                    case PrepKind.Tbm: kind = FlightTaskKind.HuntTbm; break;
                    case PrepKind.AirborneLaser: kind = FlightTaskKind.HuntAbl; break;
                    case PrepKind.Dead: kind = FlightTaskKind.Sead; break;
                    default: continue;
                }

                Consider(ref best, ref found, kind, prep.Position, prep.Radius, prep.UnitId, prep.Label, prep.Score);
            }

            for (int i = 0; i < focus.Subtasks.Count; i++)
            {
                Subtask subtask = focus.Subtasks[i];
                if (subtask == null) continue;
                FlightTaskKind kind;
                float radius = subtask.Radius;
                switch (subtask.Kind)
                {
                    case SubtaskKind.Scout: kind = FlightTaskKind.Scout; break;
                    case SubtaskKind.Oca:
                    case SubtaskKind.Seize:
                    case SubtaskKind.Strike: kind = FlightTaskKind.Strike; break;
                    case SubtaskKind.Sead: kind = FlightTaskKind.Sead; break;
                    case SubtaskKind.Cap: kind = FlightTaskKind.Cap; radius = Mathf.Max(radius, ScreenHoldRadius); break;
                    case SubtaskKind.Dca: kind = FlightTaskKind.Dca; radius = Mathf.Max(radius, ScreenHoldRadius); break;
                    default: continue;
                }

                Consider(ref best, ref found, kind, subtask.Position, radius, subtask.UnitId, subtask.Label, subtask.Score);
            }

            return found;
        }

        private static void Consider(ref FlightTask best, ref bool found, FlightTaskKind kind, MapPos position,
            float radius, uint unitId, string place, float score)
        {
            if (found && score <= best.Score) return;
            found = true;
            best.Kind = kind;
            best.Position = position;
            best.Radius = radius;
            best.UnitId = unitId;
            best.Place = place ?? string.Empty;
            best.Score = score;
        }

        // ---- launching -------------------------------------------------------------------------------------

        private static void Launch(FactionHQ hq, FlightTask task, float now)
        {
            EnsureCatalog();

            var options = new List<AircraftOption>();
            var byId = new Dictionary<string, CatalogAircraft>();
            for (int i = 0; i < catalog.Count; i++)
            {
                CatalogAircraft entry = catalog[i];
                if (entry.Definition == null || entry.Option == null) continue;
                if (!CanObtain(hq, entry.Definition)) continue;

                var option = new AircraftOption();
                option.Id = entry.Option.Id;
                option.Name = entry.Option.Name;
                option.Cost = entry.Option.Cost;
                option.RankRequired = entry.Option.RankRequired;
                for (int l = 0; l < entry.Loadouts.Count; l++)
                {
                    LoadoutRef reference = entry.Loadouts[l];
                    if (reference.Loadout == null || reference.Option == null) continue;
                    if (!AllowedByHq(entry, reference, hq)) continue;
                    option.Loadouts.Add(reference.Option);
                }

                if (option.Loadouts.Count == 0) continue;
                options.Add(option);
                byId[option.Id] = entry;
            }

            Airbase airbase = null;
            AirChoice choice = null;
            List<LoadoutRef> chosenLoadouts = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                choice = CommanderAirModel.Choose(task.Kind, options);
                if (choice == null) break;

                CatalogAircraft entry = byId[choice.Aircraft.Id];
                airbase = FindAirbase(hq, entry.Definition, task.Position);
                if (airbase != null)
                {
                    chosenLoadouts = entry.Loadouts;
                    break;
                }

                // No free hangar for this type: try the next-best aircraft.
                options.Remove(choice.Aircraft);
                choice = null;
            }

            if (choice == null || airbase == null || chosenLoadouts == null) return;

            CatalogAircraft chosen = byId[choice.Aircraft.Id];
            LoadoutRef loadoutRef = FindLoadout(chosenLoadouts, choice.Loadout);
            if (loadoutRef == null) return;

            bool purchased = false;
            if (hq.GetUnitSupply(chosen.Definition) <= 0)
            {
                float cost = chosen.Definition.value;
                if (hq.factionFunds < cost) return;
                hq.AddFunds(-cost);
                hq.ModifyUnitSupply(chosen.Definition, 1);
                purchased = true;
            }

            int liveryIndex = 0;
            try
            {
                liveryIndex = chosen.Definition.aircraftParameters.GetRandomLiveryForFaction(hq.faction);
            }
            catch (Exception)
            {
            }

            float fuel = loadoutRef.FuelRatio > 0f ? Mathf.Clamp01(loadoutRef.FuelRatio) : chosen.Definition.aircraftParameters.DefaultFuelLevel;
            Airbase.TrySpawnResult result;
            try
            {
                result = airbase.TrySpawnAircraft(null, chosen.Definition, new LiveryKey(liveryIndex),
                    loadoutRef.Loadout, null, fuel);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Commander flight spawn failed: " + exception.Message);
                Rollback(hq, chosen.Definition, purchased);
                return;
            }

            if (!result.Allowed)
            {
                Rollback(hq, chosen.Definition, purchased);
                return;
            }

            var flight = new CommanderFlight();
            flight.Hq = hq;
            flight.Kind = task.Kind;
            flight.Center = new GlobalPosition(task.Position.East, task.Position.Up, task.Position.North);
            flight.Radius = task.Radius > 0f ? task.Radius : 3000f;
            flight.TargetUnitId = task.UnitId;
            flight.StartedAt = now;
            flight.Place = task.Place;
            flight.AircraftName = chosen.Definition.unitName;
            flight.LoadoutName = string.IsNullOrEmpty(choice.Loadout.Name) ? "standard" : choice.Loadout.Name;
            flight.AirbaseName = airbase.SavedAirbase != null && !string.IsNullOrEmpty(airbase.SavedAirbase.DisplayName)
                ? airbase.SavedAirbase.DisplayName
                : (airbase.SavedAirbase != null ? airbase.SavedAirbase.UniqueName : "airbase");

            var spawnRecord = new PendingSpawn();
            spawnRecord.Hq = hq;
            spawnRecord.Definition = chosen.Definition;
            spawnRecord.Flight = flight;
            spawnRecord.ExpiresAt = now + PendingSpawnSeconds;
            pending.Add(spawnRecord);

            nextAllowed[Key(hq, task.Kind)] = now + LaunchCooldownSeconds;
            Debug.Log("[NoCampaign] Commander launching " + task.Kind + " flight: " + flight.AircraftName + " from " +
                flight.AirbaseName + " for " + task.Place + " (" + choice.Reason + ").");
        }

        private static void Rollback(FactionHQ hq, AircraftDefinition definition, bool purchased)
        {
            if (!purchased || hq == null || definition == null) return;
            try
            {
                hq.ModifyUnitSupply(definition, -1);
                hq.AddFunds(definition.value);
            }
            catch (Exception)
            {
            }
        }

        private static bool CanObtain(FactionHQ hq, AircraftDefinition definition)
        {
            try
            {
                return hq.GetUnitSupply(definition) > 0 || hq.factionFunds >= definition.value;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static Airbase FindAirbase(FactionHQ hq, AircraftDefinition definition, MapPos near)
        {
            Airbase best = null;
            float bestDistance = float.MaxValue;
            foreach (Airbase airbase in hq.GetAirbases())
            {
                if (airbase == null || airbase.disabled || airbase.AttachedAirbase || airbase.SavedAirbase == null) continue;
                if (!airbase.CanSpawnAircraft(definition)) continue;

                float distance = Distance(airbase, near);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = airbase;
                }
            }

            return best;
        }

        private static float Distance(Airbase airbase, MapPos near)
        {
            GlobalPosition centre = airbase.SavedAirbase != null
                ? airbase.SavedAirbase.Center
                : (airbase.center != null ? airbase.center.GlobalPosition() : default(GlobalPosition));
            float east = centre.x - near.East;
            float north = centre.z - near.North;
            return Mathf.Sqrt(east * east + north * north);
        }

        private static LoadoutRef FindLoadout(List<LoadoutRef> loadouts, AirLoadoutOption option)
        {
            for (int i = 0; i < loadouts.Count; i++)
            {
                if (loadouts[i].Option != null && loadouts[i].Option.Index == option.Index) return loadouts[i];
            }

            return null;
        }

        private static bool AllowedByHq(CatalogAircraft entry, LoadoutRef reference, FactionHQ hq)
        {
            try
            {
                return reference.Loadout.AllowedByHQ(entry.Manager, hq);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void ExpirePending(float now)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                if (pending[i] == null || now >= pending[i].ExpiresAt) pending.RemoveAt(i);
            }
        }

        // ---- pruning --------------------------------------------------------------------------------------

        private static void Prune(FactionHQ hq, float now)
        {
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                CommanderFlight flight = flights[i];
                if (!ReferenceEquals(flight.Hq, hq)) continue;

                if (flight.Aircraft == null || flight.Aircraft.disabled)
                {
                    Remove(flight);
                    continue;
                }

                float age = now - flight.StartedAt;
                if (!flight.Returning && age > MaxFlightSeconds)
                {
                    flight.Returning = true;
                    Debug.Log("[NoCampaign] Commander flight " + flight.Kind + " at " + flight.Place + " returning.");
                }

                if (flight.Returning && age > MaxFlightSeconds + ReturnGraceSeconds)
                {
                    Remove(flight);
                }
            }
        }

        private static void Remove(CommanderFlight flight)
        {
            if (flight == null) return;
            flights.Remove(flight);
            if (flight.Aircraft != null) byAircraft.Remove(flight.Aircraft);
        }

        private static int CountFor(FactionHQ hq)
        {
            int count = 0;
            for (int i = 0; i < flights.Count; i++)
            {
                if (ReferenceEquals(flights[i].Hq, hq) && !flights[i].Returning) count++;
            }

            return count;
        }

        private static bool HasFlight(FactionHQ hq, FlightTaskKind kind)
        {
            for (int i = 0; i < flights.Count; i++)
            {
                CommanderFlight flight = flights[i];
                if (ReferenceEquals(flight.Hq, hq) && flight.Kind == kind && !flight.Returning) return true;
            }

            return false;
        }

        private static string Key(FactionHQ hq, FlightTaskKind kind)
        {
            string faction = hq != null && hq.faction != null ? hq.faction.factionName : "?";
            return faction + ":" + (int)kind;
        }

        // ---- scout recon missiles ---------------------------------------------------------------------------

        /// <summary>
        /// A scout's recon missiles. First it fires one stand-off shot at the area from the edge of the missile's
        /// reach (ScoutStandOffMeters), so the faction gets a picture before it is committed to anything; after the
        /// settle wait it goes over the area and fires the rest to pre-spot whatever is there.
        /// </summary>
        private static void TickScanner(CommanderFlight flight, float now)
        {
            if (flight == null || flight.Kind != FlightTaskKind.Scout || flight.Returning) return;
            Aircraft aircraft = flight.Aircraft;
            if (aircraft == null || aircraft.disabled) return;

            WeaponStation station = ScannerStation(aircraft);
            if (station == null)
            {
                // No recon rounds left: the job is done, let the aircraft go home.
                flight.Returning = true;
                return;
            }

            if (!flight.StandOffShotFired)
            {
                // Stand-off phase: wait until the aircraft is out at the stand-off distance, then fire one at the centre.
                if (!AtStandOff(aircraft, flight)) return;
                if (!CanFire(aircraft, station)) return;
                if (!FireRecon(aircraft, station, flight, flight.Center)) return;

                flight.StandOffShotFired = true;
                flight.StandOffShotAt = now;
                flight.NextScannerShotAt = now + CommanderAirModel.ScoutStandOffSettleSeconds;
                if (CommanderService.DebugLogging)
                {
                    Debug.Log("[NoCampaign] Scout " + aircraft.unitName + " fired its stand-off picture over " + flight.Place + ".");
                }

                return;
            }

            // Overpass phase: after the settle wait, go over the area and fire the rest.
            if (!CommanderAirModel.ShouldOverpass(flight.StandOffShotFired, now - flight.StandOffShotAt,
                    CommanderAirModel.ScoutStandOffSettleSeconds))
            {
                return;
            }

            if (!flight.Overpass)
            {
                flight.Overpass = true;
                if (CommanderService.DebugLogging)
                {
                    Debug.Log("[NoCampaign] Scout " + aircraft.unitName + " committing to the overpass over " + flight.Place + ".");
                }
            }

            if (now < flight.NextScannerShotAt) return;
            if (!CanFire(aircraft, station)) return;

            GlobalPosition aim = ScannerAimpoint(flight);
            if (FireRecon(aircraft, station, flight, aim))
            {
                flight.NextScannerShotAt = now + ScannerShotInterval;
            }
        }

        private static bool CanFire(Aircraft aircraft, WeaponStation station)
        {
            try
            {
                return station.Ready() && !station.SafetyIsOn(aircraft);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool FireRecon(Aircraft aircraft, WeaponStation station, CommanderFlight flight, GlobalPosition aim)
        {
            try
            {
                station.LaunchMount(aircraft, null, aim);
            }
            catch (Exception exception)
            {
                LogOnce("Commander scout launch failed", exception);
                return false;
            }

            flight.ScannerShots++;
            if (CommanderService.DebugLogging)
            {
                Debug.Log("[NoCampaign] Scout " + aircraft.unitName + " fired recon missile #" + flight.ScannerShots +
                    " over " + flight.Place + ".");
            }

            return true;
        }

        /// <summary>True when the aircraft is out at the stand-off distance from the area centre.</summary>
        private static bool AtStandOff(Aircraft aircraft, CommanderFlight flight)
        {
            GlobalPosition position = aircraft.GlobalPosition();
            var from = new MapPos(position.x, position.z);
            var centre = new MapPos(flight.Center.x, flight.Center.z);
            return CommanderAirModel.AtStandOff(from, centre, CommanderAirModel.ScoutStandOffMeters,
                CommanderAirModel.ScoutStandOffMargin);
        }

        /// <summary>The aim point of the next recon shot: the centre first, then a ring around the area.</summary>
        private static GlobalPosition ScannerAimpoint(CommanderFlight flight)
        {
            float offset = flight.HoldRadius * 0.5f;
            switch (flight.ScannerShots % 5)
            {
                case 1: return new GlobalPosition(flight.Center.x + offset, flight.Center.y, flight.Center.z);
                case 2: return new GlobalPosition(flight.Center.x, flight.Center.y, flight.Center.z + offset);
                case 3: return new GlobalPosition(flight.Center.x - offset, flight.Center.y, flight.Center.z);
                case 4: return new GlobalPosition(flight.Center.x, flight.Center.y, flight.Center.z - offset);
                default: return flight.Center;
            }
        }

        /// <summary>The station carrying recon (scanner) rounds with ammo left, or null.</summary>
        private static WeaponStation ScannerStation(Aircraft aircraft)
        {
            List<WeaponStation> stations = aircraft.weaponStations;
            if (stations == null) return null;
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation station = stations[i];
                if (station == null || station.Ammo <= 0) continue;
                if (IsScannerStation(station)) return station;
            }

            return null;
        }

        private static bool IsScannerStation(WeaponStation station)
        {
            if (station.WeaponInfo != null && IsScannerInfo(station.WeaponInfo)) return true;
            List<Weapon> weapons = station.Weapons;
            if (weapons != null)
            {
                for (int i = 0; i < weapons.Count; i++)
                {
                    Weapon weapon = weapons[i];
                    if (weapon != null && weapon.info != null && IsScannerInfo(weapon.info)) return true;
                }
            }

            return false;
        }

        /// <summary>A recon/sensor weapon: the Eyeball Mk.II or any weapon whose name says scanner.</summary>
        public static bool IsScannerInfo(WeaponInfo info)
        {
            if (info == null) return false;
            if (Contains(info.weaponName, "eyeball")) return true;
            if (Contains(info.name, "scanner")) return true;
            return false;
        }

        private static bool Contains(string text, string fragment)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ---- catalogue ------------------------------------------------------------------------------------

        /// <summary>Builds the list of aircraft and their standard loadouts once per session from the Encyclopedia.</summary>
        private static void EnsureCatalog()
        {
            if (catalogTried) return;
            try
            {
                List<AircraftDefinition> aircraft = Encyclopedia.i != null ? Encyclopedia.i.aircraft : null;
                if (aircraft == null) return;
                for (int i = 0; i < aircraft.Count; i++)
                {
                    AircraftDefinition definition = aircraft[i];
                    // (catalogTried is only set once the Encyclopedia has answered, so a read before it is ready
                    // simply retries on the next tick.)
                    if (definition == null || definition.aircraftParameters == null || definition.unitPrefab == null) continue;
                    Aircraft prefab = definition.unitPrefab.GetComponent<Aircraft>();
                    if (prefab == null || prefab.weaponManager == null) continue;
                    StandardLoadout[] standards = definition.aircraftParameters.StandardLoadouts;
                    if (standards == null || standards.Length == 0) continue;

                    var entry = new CatalogAircraft();
                    entry.Definition = definition;
                    entry.Manager = prefab.weaponManager;
                    entry.Option = new AircraftOption();
                    entry.Option.Id = definition.jsonKey;
                    entry.Option.Name = definition.unitName;
                    entry.Option.Cost = definition.value;
                    entry.Option.RankRequired = definition.aircraftParameters.rankRequired;

                    for (int s = 0; s < standards.Length; s++)
                    {
                        StandardLoadout standard = standards[s];
                        if (standard == null || standard.disabled || standard.loadout == null) continue;
                        var reference = new LoadoutRef();
                        reference.Loadout = standard.loadout;
                        reference.FuelRatio = standard.FuelRatio;
                        reference.Option = Describe(standard.loadout, entry.Loadouts.Count, standard.Name);
                        entry.Loadouts.Add(reference);
                        entry.Option.Loadouts.Add(reference.Option);
                    }

                    if (entry.Loadouts.Count == 0) continue;
                    catalog.Add(entry);
                }

                catalogTried = catalog.Count > 0;
            }
            catch (Exception exception)
            {
                LogOnce("Commander aircraft catalogue failed", exception);
            }
        }

        /// <summary>Counts what a loadout carries by role, from the weapon mounts' own data.</summary>
        /// <summary>
        /// What a loadout carries, cached per loadout object: the spawn weighting asks for this for every airframe on
        /// every 5 s tick, and walking the mounts each time would allocate for nothing.
        /// </summary>
        internal static AirLoadoutOption DescribeCached(Loadout loadout)
        {
            if (loadout == null) return null;
            AirLoadoutOption cached;
            if (loadoutCache.TryGetValue(loadout, out cached)) return cached;
            cached = Describe(loadout, 0, string.Empty);
            loadoutCache[loadout] = cached;
            return cached;
        }

        internal static AirLoadoutOption Describe(Loadout loadout, int index, string name)
        {
            var option = new AirLoadoutOption();
            option.Index = index;
            option.Name = name ?? string.Empty;

            var mounts = loadout.mounts;
            for (int i = 0; i < mounts.Count; i++)
            {
                Loadout.Mount mount = mounts[i];
                if (mount.MountType != MountType.Weapon) continue;
                WeaponMount weaponMount = mount.WeaponMount;
                if (weaponMount == null) continue;
                WeaponInfo info = weaponMount.info;
                int rounds = Mathf.Max(weaponMount.ammo, 1);

                if (IsScannerMount(weaponMount))
                {
                    option.ScannerCount += rounds;
                    continue;
                }

                if (info == null) continue;

                if (info.jammer)
                {
                    // An active/offensive jammer pod: the other half of a SEAD loadout.
                    option.JammerCount += rounds;
                    option.JammerPower += rounds;
                    continue;
                }

                if (info.effectiveness.antiRadar >= 0.3f && info.missile)
                {
                    option.AntiRadarCount += rounds;
                    option.AntiRadarPower += info.effectiveness.antiRadar * rounds;
                    continue;
                }

                if (info.effectiveness.antiSurface >= 0.3f || info.bomb || info.glideBomb)
                {
                    option.GroundAttackCount += rounds;
                    option.GroundAttackPower += Mathf.Max(info.effectiveness.antiSurface, 0.1f) * rounds;
                }
                else if (info.effectiveness.antiAir >= 0.3f && info.missile)
                {
                    bool longRange = info.overHorizon || info.targetRequirements.maxRange >= 15000f;
                    if (longRange)
                    {
                        option.LongA2ACount += rounds;
                    }
                    else
                    {
                        option.ShortA2ACount += rounds;
                    }

                    option.A2APower += info.effectiveness.antiAir * rounds;
                }
            }

            return option;
        }

        private static bool IsScannerMount(WeaponMount weaponMount)
        {
            if (weaponMount == null) return false;
            if (Contains(weaponMount.jsonKey, "scanner")) return true;
            return weaponMount.info != null && IsScannerInfo(weaponMount.info);
        }

        // ---- flight target choice (called from the ChooseHQTarget prefix) ----------------------------------

        /// <summary>
        /// For an aircraft on a flight: its attack target (a TBM launcher or laser aircraft in its area), or no
        /// target for a scout. False when the aircraft is not on a commander flight.
        /// </summary>
        public static bool TryChooseFlightTarget(Aircraft aircraft, List<WeaponStation> stationList,
            out CombatAI.TargetSearchResults result)
        {
            result = default(CombatAI.TargetSearchResults);
            CommanderFlight flight;
            if (!TryGetFlight(aircraft, out flight)) return false;

            if (flight.Returning || flight.Kind == FlightTaskKind.Scout)
            {
                // A scout does not attack: its mission is its recon missiles (TickScanner).
                result = new CombatAI.TargetSearchResults(null, null, 0f, false, false);
                return true;
            }

            FactionHQ hq = aircraft.NetworkHQ;
            if (hq == null || stationList == null || stationList.Count == 0 || hq.trackingDatabase == null)
            {
                result = new CombatAI.TargetSearchResults(null, null, 0f, false, false);
                return true;
            }

            float radius = Mathf.Max(HuntSearchRadius, flight.HoldRadius * 3f);

            Unit bestUnit = null;
            WeaponStation bestStation = null;
            float bestOpportunity = 0f;
            float bestScore = 0f;

            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
            {
                TrackingInfo info = pair.Value;
                if (info == null) continue;

                Unit unit;
                if (!info.TryGetUnit(out unit) || unit == null || unit.disabled) continue;
                if (unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;
                if (!WantedTarget(flight.Kind, CommanderService.ClassOf(unit))) continue;

                GlobalPosition position = unit.GlobalPosition();
                float east = position.x - flight.Center.x;
                float north = position.z - flight.Center.z;
                bool named = flight.TargetUnitId != 0 && pair.Key.Id == flight.TargetUnitId;
                if (!named && Mathf.Sqrt(east * east + north * north) > radius) continue;

                float range = FastMath.Distance(position, aircraft.GlobalPosition());
                for (int i = 0; i < stationList.Count; i++)
                {
                    WeaponStation station = stationList[i];
                    if (station == null || station.Ammo <= 0 || station.Cargo) continue;
                    WeaponInfo weapon = station.WeaponInfo;
                    if (weapon == null) continue;
                    if (weapon.energy && aircraft.GetPowerSupply().GetCharge() < 0.6f) continue;

                    bool waiting;
                    OpportunityThreat threat = CombatAI.AnalyzeTarget(station, aircraft, info, out waiting, 0f, range, 100f);
                    if (threat.opportunity <= 0f) continue;

                    float score = threat.opportunity * (1f + threat.threat) / Mathf.Max(range, 1f);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestUnit = unit;
                        bestStation = station;
                        bestOpportunity = threat.opportunity;
                    }
                }
            }

            result = new CombatAI.TargetSearchResults(bestUnit, bestStation, bestOpportunity, false, false);
            return true;
        }

        /// <summary>What kind of enemy unit a flight of this task attacks.</summary>
        private static bool WantedTarget(FlightTaskKind kind, EnemyClass enemyClass)
        {
            switch (kind)
            {
                case FlightTaskKind.HuntTbm:
                    return enemyClass == EnemyClass.TbmLauncher;
                case FlightTaskKind.HuntAbl:
                    return enemyClass == EnemyClass.LaserAir;
                case FlightTaskKind.Sead:
                    return enemyClass == EnemyClass.AirDefence;
                case FlightTaskKind.Cap:
                case FlightTaskKind.Dca:
                    return enemyClass == EnemyClass.Air || enemyClass == EnemyClass.LaserAir;
                case FlightTaskKind.Strike:
                    // The objective itself: anything on the ground (or on the water) at the objective.
                    return enemyClass == EnemyClass.Ground || enemyClass == EnemyClass.AirDefence ||
                           enemyClass == EnemyClass.Ship || enemyClass == EnemyClass.TbmLauncher ||
                           enemyClass == EnemyClass.Other;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Holds a flight where its task needs it: a scout waits at the stand-off point (on the line out from the
        /// area) for its stand-off picture, then over the area; a hunt flight holds over the area.
        /// </summary>
        public static bool TryGetHoldPoint(Aircraft aircraft, out GlobalPosition point)
        {
            point = default(GlobalPosition);
            CommanderFlight flight;
            if (!TryGetFlight(aircraft, out flight) || flight.Returning) return false;

            if (flight.Kind == FlightTaskKind.Scout && !flight.Overpass)
            {
                GlobalPosition position = aircraft.GlobalPosition();
                var from = new MapPos(position.x, position.z);
                var centre = new MapPos(flight.Center.x, flight.Center.z);
                MapPos standOff = CommanderAirModel.StandOffPoint(centre, from, CommanderAirModel.ScoutStandOffMeters);
                point = new GlobalPosition(standOff.East, flight.Center.y, standOff.North);
                return true;
            }

            point = flight.Center;
            return true;
        }

        /// <summary>Keeps a flight's destination inside its area so it does not chase a target across the map.</summary>
        public static bool TryConstrainDestination(Aircraft aircraft, ref GlobalPosition destination)
        {
            CommanderFlight flight;
            if (!TryGetFlight(aircraft, out flight) || flight.Returning) return false;

            // A scout in its stand-off phase is deliberately far out from the area: do not pull it back in.
            if (flight.Kind == FlightTaskKind.Scout && !flight.Overpass) return false;

            float limit = flight.HoldRadius;
            float east = destination.x - flight.Center.x;
            float north = destination.z - flight.Center.z;
            float distance = Mathf.Sqrt(east * east + north * north);
            if (distance <= limit) return false;

            float scale = limit / distance;
            destination = new GlobalPosition(flight.Center.x + east * scale, destination.y, flight.Center.z + north * scale);
            return true;
        }

        /// <summary>The chat line announcing a launch.</summary>
        private static string FlightLine(CommanderFlight flight)
        {
            string faction = CommanderService.FactionName(flight.Hq);
            switch (flight.Kind)
            {
                case FlightTaskKind.Scout:
                    return "COMMAND (" + faction + "): scout flight " + flight.AircraftName + " from " + flight.AirbaseName + " to " + flight.Place;
                case FlightTaskKind.HuntTbm:
                    return "COMMAND (" + faction + "): TBM hunt " + flight.AircraftName + " from " + flight.AirbaseName + " on " + flight.Place;
                case FlightTaskKind.HuntAbl:
                    return "COMMAND (" + faction + "): laser hunt " + flight.AircraftName + " from " + flight.AirbaseName + " on " + flight.Place;
                case FlightTaskKind.Sead:
                    return "COMMAND (" + faction + "): SEAD flight " + flight.AircraftName + " from " + flight.AirbaseName + " on " + flight.Place;
                case FlightTaskKind.Strike:
                    return "COMMAND (" + faction + "): strike flight " + flight.AircraftName + " from " + flight.AirbaseName + " on " + flight.Place;
                case FlightTaskKind.Cap:
                    return "COMMAND (" + faction + "): CAP flight " + flight.AircraftName + " from " + flight.AirbaseName + " over " + flight.Place;
                case FlightTaskKind.Dca:
                    return "COMMAND (" + faction + "): air screen " + flight.AircraftName + " from " + flight.AirbaseName + " over " + flight.Place;
                default:
                    return "COMMAND (" + faction + "): flight " + flight.AircraftName + " launched";
            }
        }

        private static void LogOnce(string what, Exception exception)
        {
            if (loggedError) return;
            loggedError = true;
            Debug.LogWarning("[NoCampaign] " + what + ": " + exception.Message);
        }
    }
}
