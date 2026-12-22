using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Mirage;
using NuclearOption;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Objectives;
using NuclearOption.SavedMission.Outcomes;
using NuclearOption.SceneLoading;
using TMPro;
using UnityEngine;

// Captures the live game state into a normal mission snapshot plus runtime DTOs and restores
// it after the mission has spawned. All restore logic is server-side; mission JSON changes
// propagate to multiplayer clients through the normal mission sync.
namespace NoCampaign
{
    /// <summary>Captures and restores savegame state around the mission lifecycle.</summary>
    public static class SaveGameManager
    {
        private static readonly BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Pending state loaded from a savegame mission, applied after StartMission.</summary>
        private static SaveGameState pendingState;
        /// <summary>Name of the pending savegame shown in logs.</summary>
        private static string pendingSaveName;

        /// <summary>
        /// Unit states whose unit was not in the scene yet when the save was restored: player-controlled aircraft are
        /// queued by the spawner and spawn only when a player takes them. Applied the moment such a unit spawns.
        /// </summary>
        private static readonly Dictionary<string, UnitState> lateUnitStates = new Dictionary<string, UnitState>();

        /// <summary>Extra offset applied in singleplayer to keep mission time continuous after loading.</summary>
        public static float SinglePlayerMissionTimeOffset;

        /// <summary>Register a mission that is about to start and preload its savegame state.</summary>
        public static void OnMissionSet(Mission mission)
        {
            pendingState = null;
            pendingSaveName = null;
            lateUnitStates.Clear();
            SinglePlayerMissionTimeOffset = 0f;
            if (mission == null) return;
            if (!mission.LoadKey.HasValue) return;
            MissionKey key = mission.LoadKey.Value;
            if (!SaveGameStore.IsSaveGameKey(mission.LoadKey)) return;

            pendingState = SaveGameStore.LoadState(key.Name);
            pendingSaveName = key.Name;
            if (pendingState != null)
            {
                Debug.Log("[NoCampaign] Loaded savegame state for mission '" + key.Name + "' (version " + pendingState.Version + ").");
            }
            else
            {
                Debug.LogWarning("[NoCampaign] Savegame mission '" + key.Name + "' had no readable runtime state.");
            }
        }

        /// <summary>Restore pending state after MissionManager.StartMission has spawned mission units.</summary>
        public static void OnMissionStarted()
        {
            if (NetworkSceneSingleton<MissionManager>.i == null) return;
            if (!NetworkSceneSingleton<MissionManager>.i.IsServer) return;

            SaveGameState state = pendingState;
            string saveName = pendingSaveName;
            if (state == null)
            {
                Mission current = MissionManager.CurrentMission;
                if (current != null && SaveGameStore.IsSaveGameKey(current.LoadKey))
                {
                    saveName = current.LoadKey.Value.Name;
                    state = SaveGameStore.LoadState(saveName);
                }
            }
            pendingState = null;
            pendingSaveName = null;
            if (state == null) return;

            try
            {
                ApplyState(state, saveName);
                Debug.Log("[NoCampaign] Restored savegame '" + (saveName ?? state.SaveName ?? "") + "': " +
                    state.Units.Count + " unit states, " + state.Objectives.Count + " objectives, " +
                    state.Factions.Count + " factions.");
            }
            catch (Exception exception)
            {
                Debug.LogError("[NoCampaign] Failed to restore savegame state: " + exception);
            }
        }

        /// <summary>Capture the running game and write a savegame mission plus runtime state.</summary>
        public static bool SaveCurrentGame(out string saveName, out string error)
        {
            saveName = null;
            error = null;
            try
            {
                if (!MissionManager.IsRunning || MissionManager.CurrentMission == null)
                {
                    error = "No mission is running.";
                    return false;
                }
                if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active)
                {
                    error = "Only the server host can save the game.";
                    return false;
                }

                Mission snapshot;
                SaveGameState state = CaptureState(out snapshot);
                if (snapshot == null)
                {
                    error = "Could not build the mission snapshot.";
                    return false;
                }

                saveName = SaveGameStore.CreateUniqueSaveName(MissionManager.CurrentMission.Name);
                state.SaveName = saveName;
                state.CreatedUtc = DateTime.UtcNow.ToString("o");

                MissionGroup.UserGroup.SaveMission(saveName, snapshot);
                SaveGameStore.SaveState(saveName, state);
                MissionSaveLoad.ClearCache();
                Debug.Log("[NoCampaign] Saved game '" + saveName + "' (" + state.Units.Count + " units).");
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                Debug.LogError("[NoCampaign] Failed to save game: " + exception);
                return false;
            }
        }

        /// <summary>Build the cloned mission snapshot and runtime DTOs from the live scene.</summary>
        public static SaveGameState CaptureState(out Mission snapshot)
        {
            Mission current = MissionManager.CurrentMission;
            snapshot = CloneMission(current);

            SaveGameState state = new SaveGameState
            {
                MissionName = current.Name,
                MapPath = current.MapKey.Path ?? "",
            };
            CaptureMissionManagerState(state);
            CaptureEnvironment(state, snapshot);
            CaptureFactions(state, snapshot);
            CaptureAirbases(state, snapshot);
            CaptureUnitsAndObjectives(state, snapshot);

            // Keep the snapshot selectable from both singleplayer and multiplayer pickers.
            snapshot.missionSettings.playerMode = PlayerMode.SingleAndMultiplayer;
            EnsureTag(snapshot.missionSettings.Tags, MissionTag.SinglePlayer);
            EnsureTag(snapshot.missionSettings.Tags, MissionTag.Multiplayer);

            return state;
        }

        private static Mission CloneMission(Mission source)
        {
            string json = NewtonsoftHelper.ToJson(source, prettyPrint: false);
            Mission clone = NewtonsoftHelper.FromJson<Mission>(json);
            clone.Name = source.Name;
            clone.LoadKey = source.LoadKey;
            if (clone.aircraft == null) clone.aircraft = new List<SavedAircraft>();
            if (clone.vehicles == null) clone.vehicles = new List<SavedVehicle>();
            if (clone.ships == null) clone.ships = new List<SavedShip>();
            if (clone.buildings == null) clone.buildings = new List<SavedBuilding>();
            if (clone.scenery == null) clone.scenery = new List<SavedScenery>();
            if (clone.containers == null) clone.containers = new List<SavedContainer>();
            if (clone.missiles == null) clone.missiles = new List<SavedMissile>();
            if (clone.pilots == null) clone.pilots = new List<SavedPilot>();
            if (clone.factions == null) clone.factions = new List<MissionFaction>();
            if (clone.airbases == null) clone.airbases = new List<SavedAirbase>();
            if (clone.unitGroups == null) clone.unitGroups = new List<SavedUnitGroup>();
            if (clone.objectives == null) clone.objectives = new List<SavedObjective>();
            if (clone.outcomes == null) clone.outcomes = new List<SavedOutcome>();
            return clone;
        }

        private static void EnsureTag(List<MissionTag> tags, MissionTag tag)
        {
            if (tags == null) return;
            for (int i = 0; i < tags.Count; i++)
            {
                if (tags[i].Tag == tag.Tag) return;
            }
            tags.Add(tag);
        }

        private static void CaptureMissionManagerState(SaveGameState state)
        {
            MissionManager manager = NetworkSceneSingleton<MissionManager>.i;
            if (manager == null) return;
            state.MissionTime = manager.MissionTime;
            state.TacticalThreshold = manager.tacticalThreshold;
            state.TacticalMinRank = manager.tacticalMinRank;
            state.StrategicThreshold = manager.strategicThreshold;
            state.StrategicMinRank = manager.strategicMinRank;
            state.CurrentEscalation = manager.currentEscalation;
            state.WrecksMaxNumber = manager.wrecksMaxNumber;
            state.WrecksDecayTime = manager.wrecksDecayTime;
            state.GameResolution = (int)GameManager.gameResolution;
        }

        private static void CaptureEnvironment(SaveGameState state, Mission snapshot)
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (level == null) return;
            EnvironmentState environment = state.Environment;
            environment.TimeOfDay = level.timeOfDay;
            environment.Conditions = level.conditions;
            environment.CloudHeight = level.cloudHeight;
            environment.WindVelocity = SaveDataConvert.ToData(level.windVelocity);
            environment.WindSpeed = level.windSpeed;
            environment.WindTurbulence = level.windTurbulence;
            environment.HasMoonPhase = level.moonPhase.HasValue;
            environment.MoonPhase = level.moonPhase ?? 0f;

            if (snapshot != null)
            {
                snapshot.environment = snapshot.environment ?? new MissionEnvironment();
                snapshot.environment.timeOfDay = level.timeOfDay;
                snapshot.environment.weatherIntensity = level.conditions;
                snapshot.environment.cloudAltitude = level.cloudHeight;
                snapshot.environment.windSpeed = level.windSpeed;
                snapshot.environment.windTurbulence = level.windTurbulence;
                snapshot.environment.windHeading = level.GetWindHeading();
                snapshot.environment.windRandom = 0f;
                snapshot.environment.moonPhase = level.moonPhase ?? -1f;
            }
        }

        private static void CaptureFactions(SaveGameState state, Mission snapshot)
        {
            FactionHQ[] hqs = FactionRegistry.GetAllHQs().ToArray();
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null || hq.faction == null) continue;
                FactionState factionState = new FactionState
                {
                    FactionName = hq.faction.factionName,
                    Funds = hq.factionFunds,
                    Score = hq.factionScore,
                    PreventJoin = hq.preventJoin,
                    PreventDonation = hq.preventDonation,
                    IgnoreCargoSupply = hq.ignoreCargoSupply,
                    RestrictedWeapons = new List<string>(hq.restrictedWeapons ?? new List<string>()),
                    RestrictedAircraft = new List<string>(hq.restrictedAircraft ?? new List<string>()),
                    WarheadsInitial = hq.warheadsInitial,
                    WarheadsReserve = hq.warheadsReserve,
                    ReserveAirframes = hq.reserveAirframes,
                    ExtraReservesPerPlayer = hq.extraReservesPerPlayer,
                    AIAircraftLimit = hq.AIAircraftLimit,
                    ReserveVehicles = hq.reserveVehicles,
                    ReduceAIPerFriendlyPlayer = hq.reduceAIPerFriendlyPlayer,
                    AddAIPerEnemyPlayer = hq.addAIPerEnemyPlayer,
                    PlayerJoinAllowance = hq.playerJoinAllowance,
                    PlayerTaxRate = hq.playerTaxRate,
                    RegularIncome = hq.regularIncome,
                    ExcessFundsThreshold = hq.excessFundsThreshold,
                    ExcessFundsDistributePercent = hq.excessFundsDistributePercent,
                    KillReward = hq.killReward,
                    AirSkillMultiplier = hq.airSkillMultiplier,
                    SurfaceSkillMultiplier = hq.surfaceSkillMultiplier,
                };

                foreach (KeyValuePair<AircraftDefinition, FactionHQ.RuntimeSupply> entry in hq.AircraftSupply)
                {
                    if (entry.Key == null) continue;
                    factionState.Supplies.Add(new SupplyState { UnitType = entry.Key.jsonKey, Count = entry.Value.Count });
                }
                foreach (KeyValuePair<VehicleDefinition, FactionHQ.RuntimeSupply> entry in hq.VehicleSupply)
                {
                    if (entry.Key == null) continue;
                    factionState.Supplies.Add(new SupplyState { UnitType = entry.Key.jsonKey, Count = entry.Value.Count });
                }
                state.Factions.Add(factionState);

                if (snapshot == null) continue;
                MissionFaction missionFaction;
                if (!snapshot.TryGetFaction(hq.faction.factionName, out missionFaction))
                {
                    missionFaction = new MissionFaction(hq.faction.factionName);
                    snapshot.factions.Add(missionFaction);
                }
                missionFaction.preventJoin = factionState.PreventJoin;
                missionFaction.preventDonation = factionState.PreventDonation;
                missionFaction.ignoreCargoSupply = factionState.IgnoreCargoSupply;
                missionFaction.startingBalance = factionState.Funds;
                missionFaction.startingWarheads = 0;
                missionFaction.reserveWarheads = factionState.WarheadsReserve;
                missionFaction.reserveAirframes = factionState.ReserveAirframes;
                missionFaction.extraReservesPerPlayer = factionState.ExtraReservesPerPlayer;
                missionFaction.AIAircraftLimit = factionState.AIAircraftLimit;
                missionFaction.reserveVehicles = factionState.ReserveVehicles;
                missionFaction.reduceAIPerFriendlyPlayer = factionState.ReduceAIPerFriendlyPlayer;
                missionFaction.addAIPerEnemyPlayer = factionState.AddAIPerEnemyPlayer;
                missionFaction.playerJoinAllowance = factionState.PlayerJoinAllowance;
                missionFaction.playerTaxRate = factionState.PlayerTaxRate;
                missionFaction.regularIncome = factionState.RegularIncome;
                missionFaction.excessFundsDistributePercent = factionState.ExcessFundsDistributePercent;
                missionFaction.killReward = factionState.KillReward;
                missionFaction.airSkillMultiplier = factionState.AirSkillMultiplier;
                missionFaction.surfaceSkillMultiplier = factionState.SurfaceSkillMultiplier;
                missionFaction.supplies = new List<UnitCount>();
                foreach (SupplyState supply in factionState.Supplies)
                {
                    missionFaction.supplies.Add(new UnitCount(supply.UnitType, supply.Count));
                }
                missionFaction.restrictions = new Restrictions
                {
                    aircraft = new List<string>(factionState.RestrictedAircraft),
                    weapons = new List<string>(factionState.RestrictedWeapons),
                };
            }
        }

        private static void CaptureAirbases(SaveGameState state, Mission snapshot)
        {
            foreach (KeyValuePair<string, Airbase> entry in FactionRegistry.airbaseLookup)
            {
                Airbase airbase = entry.Value;
                if (airbase == null || airbase.SavedAirbase == null) continue;
                if (airbase.AttachedAirbase) continue;
                SavedAirbase saved = airbase.SavedAirbase;
                string uniqueName = string.IsNullOrEmpty(saved.UniqueName) ? entry.Key : saved.UniqueName;
                if (string.IsNullOrEmpty(uniqueName)) continue;

                AirbaseState airbaseState = new AirbaseState
                {
                    UniqueName = uniqueName,
                    Faction = airbase.CurrentHQ != null ? airbase.CurrentHQ.faction.factionName : "",
                    Disabled = airbase.disabled,
                    Capturable = saved.Capturable,
                };
                CaptureControlBalance(airbase, airbaseState);
                state.Airbases.Add(airbaseState);

                if (snapshot == null) continue;
                SavedAirbase target = null;
                for (int i = 0; i < snapshot.airbases.Count; i++)
                {
                    if (snapshot.airbases[i].UniqueName == uniqueName)
                    {
                        target = snapshot.airbases[i];
                        break;
                    }
                }
                if (target == null)
                {
                    target = CloneAirbase(saved);
                    target.UniqueName = uniqueName;
                    snapshot.airbases.Add(target);
                }
                target.faction = airbaseState.Faction;
                target.Disabled = airbaseState.Disabled;
                target.Capturable = airbaseState.Capturable;
            }
        }

        private static SavedAirbase CloneAirbase(SavedAirbase source)
        {
            string json = NewtonsoftHelper.ToJson(source, prettyPrint: false);
            SavedAirbase clone = NewtonsoftHelper.FromJson<SavedAirbase>(json);
            clone.AfterLoadEditor(null, null);
            return clone;
        }

        private static void CaptureControlBalance(Airbase airbase, AirbaseState state)
        {
            if (airbase.capture == null) return;
            try
            {
                PropertyInfo property = typeof(Capture).GetProperty("controlBalance", AllInstance);
                if (property != null)
                {
                    state.ControlBalance = (float)property.GetValue(airbase.capture, null);
                    state.HasControlBalance = true;
                    return;
                }
                FieldInfo field = typeof(Capture).GetField("_003CcontrolBalance_003Ek__BackingField", AllInstance);
                if (field != null)
                {
                    state.ControlBalance = (float)field.GetValue(airbase.capture);
                    state.HasControlBalance = true;
                }
            }
            catch (Exception)
            {
            }
        }

        private static void CaptureUnitsAndObjectives(SaveGameState state, Mission snapshot)
        {
            Dictionary<string, SavedUnit> savedByName = new Dictionary<string, SavedUnit>();
            List<SavedUnit> allSaved = CollectSavedUnits(snapshot);
            for (int i = 0; i < allSaved.Count; i++)
            {
                SavedUnit saved = allSaved[i];
                if (saved == null || string.IsNullOrEmpty(saved.UniqueName)) continue;
                if (!savedByName.ContainsKey(saved.UniqueName)) savedByName.Add(saved.UniqueName, saved);
            }

            HashSet<string> liveNames = new HashSet<string>();
            int generatedNameCounter = 1;
            for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
            {
                Unit unit = UnitRegistry.allUnits[i];
                if (unit == null || unit.definition == null) continue;

                string uniqueName = GetOrAssignUniqueName(unit, ref generatedNameCounter);
                if (string.IsNullOrEmpty(uniqueName)) continue;
                liveNames.Add(uniqueName);

                SavedUnit saved = null;
                savedByName.TryGetValue(uniqueName, out saved);
                if (saved == null && !unit.BuiltIn)
                {
                    saved = CreateSavedUnitFor(snapshot, unit, uniqueName);
                    if (saved != null)
                    {
                        allSaved.Add(saved);
                        savedByName[uniqueName] = saved;
                    }
                }
                if (saved != null) UpdateSavedUnitFromLive(saved, unit);

                state.Units.Add(CaptureUnitState(unit, uniqueName));
            }

            // Disabled/destroyed units are removed from allUnits but may still be known by name.
            CaptureMissingKnownUnits(state, savedByName, liveNames);
            // Include saved custom units that were never spawned as disabled when applicable? No: keep them spawnable.
            CaptureSpawnOutcomesForSnapshot(snapshot, liveNames);

            CaptureObjectives(state);
            CapturePlayers(state);
        }

        private static string GetOrAssignUniqueName(Unit unit, ref int counter)
        {
            if (!string.IsNullOrEmpty(unit.UniqueName)) return unit.UniqueName;
            if (!string.IsNullOrEmpty(unit.MapUniqueName)) return unit.MapUniqueName;
            string name = "sg_" + unit.definition.jsonKey + "_" + counter;
            counter++;
            try
            {
                unit.NetworkUniqueName = name;
                UnitRegistry.RegisterUniqueName(name, unit);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Could not assign unique name to " + unit + ": " + exception.Message);
            }
            return name;
        }

        private static List<SavedUnit> CollectSavedUnits(Mission mission)
        {
            List<SavedUnit> result = new List<SavedUnit>();
            if (mission == null) return result;
            if (mission.aircraft != null) result.AddRange(mission.aircraft);
            if (mission.vehicles != null) result.AddRange(mission.vehicles);
            if (mission.ships != null) result.AddRange(mission.ships);
            if (mission.buildings != null) result.AddRange(mission.buildings);
            if (mission.scenery != null) result.AddRange(mission.scenery);
            if (mission.containers != null) result.AddRange(mission.containers);
            if (mission.missiles != null) result.AddRange(mission.missiles);
            if (mission.pilots != null) result.AddRange(mission.pilots);
            return result;
        }

        private static SavedUnit CreateSavedUnitFor(Mission mission, Unit unit, string uniqueName)
        {
            SavedUnit saved;
            if (unit is Aircraft)
            {
                saved = new SavedAircraft(uniqueName);
                mission.aircraft.Add((SavedAircraft)saved);
            }
            else if (unit is GroundVehicle)
            {
                saved = new SavedVehicle(uniqueName);
                mission.vehicles.Add((SavedVehicle)saved);
            }
            else if (unit is Ship)
            {
                saved = new SavedShip(uniqueName);
                mission.ships.Add((SavedShip)saved);
            }
            else if (unit is Building)
            {
                saved = new SavedBuilding(uniqueName);
                mission.buildings.Add((SavedBuilding)saved);
            }
            else if (unit is Scenery)
            {
                saved = new SavedScenery(uniqueName);
                mission.scenery.Add((SavedScenery)saved);
            }
            else if (unit is Container)
            {
                saved = new SavedContainer(uniqueName);
                mission.containers.Add((SavedContainer)saved);
            }
            else if (unit is Missile)
            {
                saved = new SavedMissile(uniqueName);
                mission.missiles.Add((SavedMissile)saved);
            }
            else if (unit is PilotDismounted)
            {
                saved = new SavedPilot(uniqueName);
                mission.pilots.Add((SavedPilot)saved);
            }
            else
            {
                return null;
            }
            saved.type = unit.definition.jsonKey;
            saved.globalPosition = unit.transform.position.ToGlobalPosition();
            saved.rotation = unit.transform.rotation;
            return saved;
        }

        private static void UpdateSavedUnitFromLive(SavedUnit saved, Unit unit)
        {
            if (saved == null || unit == null) return;
            saved.type = unit.definition.jsonKey;
            saved.faction = unit.NetworkHQ != null && unit.NetworkHQ.faction != null ? unit.NetworkHQ.faction.factionName : "";

            // A player-controlled aircraft is not spawned at mission start: it is queued and spawned when a player
            // takes it, from this snapshot. Its saved position and speed are therefore the spawn point and the
            // starting velocity, so they must be current even for a built-in (mission-placed) aircraft.
            Aircraft liveAircraft = unit as Aircraft;
            bool playerControlled = liveAircraft != null && liveAircraft.Player != null;
            if (!unit.BuiltIn || playerControlled)
            {
                saved.globalPosition = unit.transform.position.ToGlobalPosition();
                saved.rotation = unit.transform.rotation;
            }

            Aircraft aircraft = liveAircraft;
            if (aircraft != null && saved is SavedAircraft)
            {
                SavedAircraft savedAircraft = (SavedAircraft)saved;
                savedAircraft.fuel = Mathf.Clamp01(aircraft.fuelLevel);
                savedAircraft.skill = aircraft.skill;
                savedAircraft.bravery = aircraft.bravery;
                savedAircraft.playerControlled = aircraft.Player != null;
                if (savedAircraft.playerControlled && savedAircraft.playerControlledPriority <= 0)
                {
                    savedAircraft.playerControlledPriority = 100;
                }

                // The spawner sets the aircraft's initial velocity to startingSpeed along its forward axis
                // (Spawner.TrySpawnAircraft). Left at the mission's value it would spawn a mid-air aircraft at the
                // wrong speed (usually zero) and it would stall and crash.
                savedAircraft.startingSpeed = ForwardSpeed(aircraft);
                try
                {
                    savedAircraft.liveryKey = aircraft.NetworkLiveryKey;
                }
                catch (Exception)
                {
                }
                Loadout loadout = aircraft.weaponManager != null ? aircraft.weaponManager.GetCurrentLoadout() : aircraft.loadout;
                savedAircraft.savedLoadout = ConvertLoadout(loadout);
            }

            GroundVehicle vehicle = unit as GroundVehicle;
            if (vehicle != null && saved is SavedVehicle)
            {
                SavedVehicle savedVehicle = (SavedVehicle)saved;
                savedVehicle.holdPosition = vehicle.GetHoldPosition();
                savedVehicle.skill = vehicle.skill;
            }

            Ship ship = unit as Ship;
            if (ship != null && saved is SavedShip)
            {
                SavedShip savedShip = (SavedShip)saved;
                savedShip.holdPosition = ship.holdPosition;
                savedShip.skill = ship.skill;
            }

            Building building = unit as Building;
            if (building != null && saved is SavedBuilding)
            {
                SavedBuilding savedBuilding = (SavedBuilding)saved;
                savedBuilding.capturable = building.capturable;
                Factory factory = building.GetComponent<Factory>();
                if (factory != null)
                {
                    if (savedBuilding.factoryOptions == null) savedBuilding.factoryOptions = new SavedBuilding.FactoryOptions();
                    savedBuilding.factoryOptions.productionType = FactoryProductionType(factory);
                    savedBuilding.factoryOptions.productionTime = factory.ProductionInterval;
                }
            }
        }

        /// <summary>The aircraft's current forward speed, the value the spawner turns into its starting velocity.</summary>
        private static float ForwardSpeed(Aircraft aircraft)
        {
            Rigidbody body = aircraft.rb;
            if (body == null) return 0f;
            float speed = Vector3.Dot(body.linearVelocity, aircraft.transform.forward);
            return speed > 0f && speed < 100000f ? speed : 0f;
        }

        private static SavedLoadout ConvertLoadout(Loadout loadout)
        {
            SavedLoadout saved = new SavedLoadout();
            if (loadout == null || loadout.mounts == null) return saved;
            for (int i = 0; i < loadout.mounts.Count; i++)
            {
                Loadout.Mount mount = loadout.mounts[i];
                if (mount.MountType == MountType.Empty)
                {
                    saved.Selected.Add(SavedMount.Empty);
                }
                else if (mount.MountType == MountType.Cargo)
                {
                    SavedCargoMount cargo = new SavedCargoMount();
                    if (mount.CargoLoad != null && mount.CargoLoad.CarriedUnits != null)
                    {
                        cargo.Cargo = new List<string>(mount.CargoLoad.CarriedUnits);
                    }
                    saved.Selected.Add(cargo);
                }
                else
                {
                    string key = mount.WeaponMount != null ? mount.WeaponMount.jsonKey : "";
                    saved.Selected.Add(new SavedWeaponMount(key));
                }
            }
            return saved;
        }

        private static string FactoryProductionType(Factory factory)
        {
            if (factory == null) return "";
            if (factory.factoryType == Factory.FactoryType.Nukes) return "Nuclear Warhead";
            if (factory.ProductionUnit != null) return factory.ProductionUnit.jsonKey;
            return "";
        }

        private static UnitState CaptureUnitState(Unit unit, string uniqueName)
        {
            UnitState state = new UnitState
            {
                UniqueName = uniqueName,
                Type = unit.definition != null ? unit.definition.jsonKey : "",
                Faction = unit.NetworkHQ != null && unit.NetworkHQ.faction != null ? unit.NetworkHQ.faction.factionName : "",
                Position = SaveDataConvert.ToData(unit.transform.position.ToGlobalPosition().AsVector3()),
                Rotation = SaveDataConvert.ToData(unit.transform.rotation),
                Disabled = unit.disabled,
                UnitStateValue = (int)unit.unitState,
            };

            Rigidbody body = unit.rb;
            if (body != null)
            {
                state.HasPhysics = true;
                state.LinearVelocity = SaveDataConvert.ToData(body.linearVelocity);
                state.AngularVelocity = SaveDataConvert.ToData(body.angularVelocity);
            }

            CaptureDamageables(unit, state);
            CaptureWeaponStations(unit, state);

            Aircraft aircraft = unit as Aircraft;
            if (aircraft != null)
            {
                state.IsAircraft = true;
                state.FuelLevel = Mathf.Clamp01(aircraft.fuelLevel);
                state.GearDeployed = aircraft.gearDeployed;
                state.Ignition = aircraft.Ignition;
                if (aircraft.countermeasureManager != null)
                {
                    state.FlareAmmo = aircraft.countermeasureManager.GetFlareAmmoProportion();
                }
            }

            GroundVehicle vehicle = unit as GroundVehicle;
            if (vehicle != null)
            {
                state.IsVehicle = true;
                state.HoldPosition = vehicle.GetHoldPosition();
                state.Skill = vehicle.skill;
                state.HasSkill = true;
            }

            Ship ship = unit as Ship;
            if (ship != null)
            {
                state.IsShip = true;
                state.HoldPosition = ship.holdPosition;
                state.Skill = ship.skill;
                state.HasSkill = true;
            }

            Building building = unit as Building;
            if (building != null)
            {
                state.IsBuilding = true;
                state.Capturable = building.capturable;
                state.NeedsRepair = building.needsRepair;
                Factory factory = building.GetComponent<Factory>();
                if (factory != null) state.Factory = CaptureFactory(factory);
                WarheadStorage storage = building.GetComponent<WarheadStorage>();
                if (storage != null)
                {
                    state.HasWarheadStorage = true;
                    state.WarheadStorageNumber = storage.number;
                }
            }

            CaptureDestination(unit, state);
            return state;
        }

        private static void CaptureDamageables(Unit unit, UnitState state)
        {
            if (unit.damageables == null) return;
            for (int i = 0; i < unit.damageables.Count; i++)
            {
                DamageablePart part = unit.damageables[i];
                if (ReferenceEquals(part.Damageable, null)) continue;
                FieldInfo field = FindField(part.Damageable.GetType(), "hitPoints");
                if (field == null || field.FieldType != typeof(float)) continue;
                try
                {
                    state.Damageables.Add(new DamageableState
                    {
                        Index = i,
                        HitPoints = (float)field.GetValue(part.Damageable),
                        Removed = part.Removed,
                    });
                }
                catch (Exception)
                {
                }
            }
        }

        private static void CaptureWeaponStations(Unit unit, UnitState state)
        {
            if (unit.weaponStations == null) return;
            for (int i = 0; i < unit.weaponStations.Count; i++)
            {
                WeaponStation station = unit.weaponStations[i];
                if (station == null)
                {
                    state.WeaponStations.Add(new WeaponStationState());
                    continue;
                }
                state.WeaponStations.Add(new WeaponStationState
                {
                    Ammo = station.Ammo,
                    FullAmmo = station.FullAmmo,
                    Ratio = station.FullAmmo > 0 ? Mathf.Clamp01((float)station.Ammo / station.FullAmmo) : 1f,
                });
            }
        }

        private static FactoryState CaptureFactory(Factory factory)
        {
            FactoryState state = new FactoryState
            {
                ProductionType = FactoryProductionType(factory),
                ProductionInterval = factory.ProductionInterval,
                LastProductionTime = factory.lastProductionTime,
                FactoryType = (int)factory.factoryType,
                CumulatedProduction = GetFloatField(factory, "cumulatedProduction", 0f),
                IsProducing = GetBoolField(factory, "isProducing", false),
            };
            return state;
        }

        private static void CaptureDestination(Unit unit, UnitState state)
        {
            UnitCommand command = unit.GetComponent<UnitCommand>();
            if (command == null) return;
            try
            {
                UnitCommand.Command cached = command.GetCommandCached();
                if (cached.time == 0f && cached.position.x == 0f && cached.position.y == 0f && cached.position.z == 0f) return;
                state.HasDestination = true;
                state.Destination = SaveDataConvert.ToData(cached.position.AsVector3());
            }
            catch (Exception)
            {
            }
        }

        private static void CaptureMissingKnownUnits(SaveGameState state, Dictionary<string, SavedUnit> savedByName, HashSet<string> liveNames)
        {
            FieldInfo uniqueNameField = typeof(UnitRegistry).GetField("uniqueNameLookup", AllStatic);
            if (uniqueNameField == null) return;
            IDictionary lookup = uniqueNameField.GetValue(null) as IDictionary;
            if (lookup == null)
            {
                // Generic dictionary might not implement non-generic IDictionary; fall back to reflection enumeration below.
                CaptureKnownUnitsViaEnumeration(state, savedByName, liveNames, uniqueNameField.GetValue(null));
                return;
            }
            foreach (DictionaryEntry entry in lookup)
            {
                string name = entry.Key as string;
                if (string.IsNullOrEmpty(name) || liveNames.Contains(name)) continue;
                Unit unit = entry.Value as Unit;
                if (unit != null && !unit.disabled) continue;
                SavedUnit saved = null;
                savedByName.TryGetValue(name, out saved);
                UnitState unitState = new UnitState
                {
                    UniqueName = name,
                    Type = saved != null ? saved.type : "",
                    Faction = saved != null ? saved.faction : "",
                    Disabled = true,
                    UnitStateValue = (int)Unit.UnitState.Destroyed,
                };
                if (unit != null)
                {
                    unitState.Position = SaveDataConvert.ToData(unit.transform.position.ToGlobalPosition().AsVector3());
                    unitState.Rotation = SaveDataConvert.ToData(unit.transform.rotation);
                    unitState.Faction = unit.NetworkHQ != null && unit.NetworkHQ.faction != null ? unit.NetworkHQ.faction.factionName : unitState.Faction;
                }
                state.Units.Add(unitState);
                liveNames.Add(name);
            }
        }

        private static void CaptureKnownUnitsViaEnumeration(SaveGameState state, Dictionary<string, SavedUnit> savedByName, HashSet<string> liveNames, object lookup)
        {
            IEnumerable enumerable = lookup as IEnumerable;
            if (enumerable == null) return;
            foreach (object item in enumerable)
            {
                if (item == null) continue;
                object key = GetMemberValue(item, "Key");
                string name = key as string;
                if (string.IsNullOrEmpty(name) || liveNames.Contains(name)) continue;
                Unit unit = GetMemberValue(item, "Value") as Unit;
                if (unit != null && !unit.disabled) continue;
                SavedUnit saved = null;
                savedByName.TryGetValue(name, out saved);
                UnitState unitState = new UnitState
                {
                    UniqueName = name,
                    Type = saved != null ? saved.type : "",
                    Faction = saved != null ? saved.faction : "",
                    Disabled = true,
                    UnitStateValue = (int)Unit.UnitState.Destroyed,
                };
                if (unit != null)
                {
                    unitState.Position = SaveDataConvert.ToData(unit.transform.position.ToGlobalPosition().AsVector3());
                    unitState.Rotation = SaveDataConvert.ToData(unit.transform.rotation);
                    unitState.Faction = unit.NetworkHQ != null && unit.NetworkHQ.faction != null ? unit.NetworkHQ.faction.factionName : unitState.Faction;
                }
                state.Units.Add(unitState);
                liveNames.Add(name);
            }
        }

        private static void CaptureSpawnOutcomesForSnapshot(Mission snapshot, HashSet<string> liveNames)
        {
            if (snapshot == null) return;
            HashSet<string> spawnedGroupNames = new HashSet<string>();
            for (int i = 0; i < snapshot.outcomes.Count; i++)
            {
                SpawnUnitSavedOutcome spawn = snapshot.outcomes[i] as SpawnUnitSavedOutcome;
                if (spawn == null) continue;
                if (spawn.GroupsToSpawn != null)
                {
                    for (int j = 0; j < spawn.GroupsToSpawn.Count; j++)
                    {
                        string group = spawn.GroupsToSpawn[j];
                        if (!string.IsNullOrEmpty(group)) spawnedGroupNames.Add(group);
                    }
                }
            }

            List<SavedUnit> allSaved = CollectSavedUnits(snapshot);
            HashSet<string> liveSavedNames = new HashSet<string>(liveNames);
            for (int i = 0; i < allSaved.Count; i++)
            {
                SavedUnit saved = allSaved[i];
                if (saved == null || string.IsNullOrEmpty(saved.UniqueName)) continue;
                if (!liveSavedNames.Contains(saved.UniqueName)) continue;
                if (!string.IsNullOrEmpty(saved.groupUniqueName) && spawnedGroupNames.Contains(saved.groupUniqueName))
                {
                    saved.groupUniqueName = null;
                }
            }

            for (int i = 0; i < snapshot.outcomes.Count; i++)
            {
                SpawnUnitSavedOutcome spawn = snapshot.outcomes[i] as SpawnUnitSavedOutcome;
                if (spawn == null || spawn.UnitsToSpawn == null) continue;
                spawn.UnitsToSpawn.RemoveAll(name => !string.IsNullOrEmpty(name) && liveSavedNames.Contains(name));
            }
        }

        private static void CaptureObjectives(SaveGameState state)
        {
            MissionManager manager = NetworkSceneSingleton<MissionManager>.i;
            Mission mission = MissionManager.CurrentMission;
            if (manager == null || mission == null || mission.RuntimeObjectives == null) return;

            Dictionary<string, List<int>> activeData = ReadActiveObjectiveData(manager);
            List<Objective> allObjectives = mission.RuntimeObjectives.AllObjectives;
            for (int i = 0; i < allObjectives.Count; i++)
            {
                Objective objective = allObjectives[i];
                if (objective == null || objective.SavedObjective == null) continue;
                ObjectiveState objectiveState = new ObjectiveState
                {
                    UniqueName = objective.SavedObjective.UniqueName,
                    Status = (int)objective.Status,
                };
                List<int> data;
                if (objective.SavedObjective.UniqueName != null && activeData.TryGetValue(objective.SavedObjective.UniqueName, out data))
                {
                    objectiveState.NetworkData = new List<int>(data);
                }
                CaptureWaitTimer(objective, objectiveState);
                state.Objectives.Add(objectiveState);
            }
        }

        private static void CaptureWaitTimer(Objective objective, ObjectiveState state)
        {
            if (objective == null || objective.GetType().Name != "WaitTimeObjective") return;
            try
            {
                FieldInfo startField = FindField(objective.GetType(), "startTime");
                PropertyInfo timerProperty = objective.GetType().GetProperty("Timer", AllInstance);
                if (startField == null || timerProperty == null) return;
                float startTime = (float)startField.GetValue(objective);
                if (startTime == 0f) return;
                float timer = (float)timerProperty.GetValue(objective, null);
                state.HasWaitTimerElapsed = true;
                state.WaitTimerElapsed = timer - startTime;
            }
            catch (Exception)
            {
            }
        }

        private static Dictionary<string, List<int>> ReadActiveObjectiveData(MissionManager manager)
        {
            Dictionary<string, List<int>> result = new Dictionary<string, List<int>>();
            try
            {
                FieldInfo field = typeof(MissionManager).GetField("activeObjectiveData", AllInstance);
                if (field == null) return result;
                IEnumerable enumerable = field.GetValue(manager) as IEnumerable;
                if (enumerable == null) return result;
                foreach (object item in enumerable)
                {
                    if (item == null) continue;
                    string key = GetMemberValue(item, "Key") as string;
                    List<int> value = GetMemberValue(item, "Value") as List<int>;
                    if (!string.IsNullOrEmpty(key) && value != null)
                    {
                        result[key] = new List<int>(value);
                    }
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Could not read objective network data: " + exception.Message);
            }
            return result;
        }

        private static void CapturePlayers(SaveGameState state)
        {
            foreach (KeyValuePair<PlayerRef, Player> entry in UnitRegistry.playerLookup)
            {
                Player player = entry.Value;
                if (player == null) continue;
                PlayerState playerState = new PlayerState
                {
                    SteamId = player.SteamID,
                    PlayerIndex = player.PlayerIndex,
                    IsHostPlayer = player.IsHostPlayer,
                    IsLocalPlayer = GameManager.IsLocalPlayer(player),
                    Score = player.PlayerScore,
                    Rank = player.PlayerRank,
                    Allocation = player.Allocation,
                    Faction = player.HQ != null && player.HQ.faction != null ? player.HQ.faction.factionName : "",
                };
                for (int i = 0; i < player.OwnedAirframes.Count; i++)
                {
                    OwnedAirframe airframe = player.OwnedAirframes[i];
                    if (airframe.Definition == null) continue;
                    playerState.OwnedAirframes.Add(new OwnedAirframeState
                    {
                        Type = airframe.Definition.jsonKey,
                        Reserved = airframe.Reserved,
                    });
                }
                if (player.AirframeInUse.HasValue && player.AirframeInUse.Value.Definition != null)
                {
                    playerState.AirframeInUse = new OwnedAirframeState
                    {
                        Type = player.AirframeInUse.Value.Definition.jsonKey,
                        Reserved = player.AirframeInUse.Value.Reserved,
                    };
                }
                state.Players.Add(playerState);
            }
        }

        private static void ApplyState(SaveGameState state, string saveName)
        {
            if (state == null) return;
            ApplyEnvironment(state);
            ApplyFactions(state);
            ApplyAirbases(state);
            ApplyMissionManager(state);
            ApplyUnits(state);
            ApplyObjectives(state);
            ApplyPlayers(state);
            ClearPendingAfterApply(state);
        }

        private static void ClearPendingAfterApply(SaveGameState state)
        {
            // No-op marker kept so future campaign bookkeeping can hook here without changing call order.
        }

        private static void ApplyEnvironment(SaveGameState state)
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (level == null || state.Environment == null) return;
            EnvironmentState environment = state.Environment;
            try
            {
                level.SetTimeOfDay(environment.TimeOfDay);
                level.Networkconditions = environment.Conditions;
                level.NetworkcloudHeight = environment.CloudHeight;
                level.NetworkwindVelocity = SaveDataConvert.ToVector(environment.WindVelocity);
                level.NetworkwindSpeed = environment.WindSpeed;
                level.NetworkwindTurbulence = environment.WindTurbulence;
                level.NetworkmoonPhase = environment.HasMoonPhase ? (float?)environment.MoonPhase : null;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Could not restore environment: " + exception.Message);
            }
        }

        private static void ApplyMissionManager(SaveGameState state)
        {
            MissionManager manager = NetworkSceneSingleton<MissionManager>.i;
            if (manager == null) return;
            try
            {
                manager.NetworktacticalThreshold = state.TacticalThreshold;
                manager.NetworktacticalMinRank = state.TacticalMinRank;
                manager.NetworkstrategicThreshold = state.StrategicThreshold;
                manager.NetworkstrategicMinRank = state.StrategicMinRank;
                manager.NetworkcurrentEscalation = state.CurrentEscalation;
                manager.NetworkwrecksMaxNumber = state.WrecksMaxNumber;
                manager.NetworkwrecksDecayTime = state.WrecksDecayTime;

                if (GameManager.gameState == GameState.Multiplayer)
                {
                    manager.NetworkmultiplayerStartTime = manager.NetworkTime.Time - state.MissionTime;
                    SinglePlayerMissionTimeOffset = 0f;
                }
                else
                {
                    SinglePlayerMissionTimeOffset = state.MissionTime - Time.timeSinceLevelLoad;
                }

                if (state.GameResolution != (int)GameResolution.Ongoing && GameManager.gameResolution == GameResolution.Ongoing)
                {
                    GameManager.FinishGame((GameResolution)state.GameResolution);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Could not restore mission manager state: " + exception.Message);
            }
        }

        private static void ApplyFactions(SaveGameState state)
        {
            for (int i = 0; i < state.Factions.Count; i++)
            {
                FactionState factionState = state.Factions[i];
                FactionHQ hq = FactionRegistry.HqFromName(factionState.FactionName);
                if (hq == null) continue;
                try
                {
                    hq.NetworkpreventJoin = factionState.PreventJoin;
                    hq.NetworkpreventDonation = factionState.PreventDonation;
                    hq.NetworkignoreCargoSupply = factionState.IgnoreCargoSupply;
                    hq.NetworkrestrictedWeapons = new List<string>(factionState.RestrictedWeapons ?? new List<string>());
                    hq.NetworkrestrictedAircraft = new List<string>(factionState.RestrictedAircraft ?? new List<string>());
                    hq.warheadsInitial = factionState.WarheadsInitial;
                    hq.warheadsReserve = factionState.WarheadsReserve;
                    hq.reserveAirframes = factionState.ReserveAirframes;
                    hq.extraReservesPerPlayer = factionState.ExtraReservesPerPlayer;
                    hq.AIAircraftLimit = factionState.AIAircraftLimit;
                    hq.reserveVehicles = factionState.ReserveVehicles;
                    hq.reduceAIPerFriendlyPlayer = factionState.ReduceAIPerFriendlyPlayer;
                    hq.addAIPerEnemyPlayer = factionState.AddAIPerEnemyPlayer;
                    hq.playerJoinAllowance = factionState.PlayerJoinAllowance;
                    hq.playerTaxRate = factionState.PlayerTaxRate;
                    hq.regularIncome = factionState.RegularIncome;
                    hq.excessFundsThreshold = factionState.ExcessFundsThreshold;
                    hq.excessFundsDistributePercent = factionState.ExcessFundsDistributePercent;
                    hq.killReward = factionState.KillReward;
                    hq.airSkillMultiplier = factionState.AirSkillMultiplier;
                    hq.surfaceSkillMultiplier = factionState.SurfaceSkillMultiplier;
                    hq.SetFunds(factionState.Funds);

                    if (factionState.Supplies != null)
                    {
                        for (int j = 0; j < factionState.Supplies.Count; j++)
                        {
                            SupplyState supply = factionState.Supplies[j];
                            if (supply == null || string.IsNullOrEmpty(supply.UnitType)) continue;
                            UnitDefinition definition;
                            if (!Encyclopedia.Lookup.TryGetValue(supply.UnitType, out definition)) continue;
                            int current = hq.GetUnitSupply(definition);
                            int delta = supply.Count - current;
                            if (delta != 0) hq.ModifyUnitSupply(definition, delta);
                        }
                    }
                    hq.SetScore(factionState.Score);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[NoCampaign] Could not restore faction '" + factionState.FactionName + "': " + exception.Message);
                }
            }
        }

        private static void ApplyAirbases(SaveGameState state)
        {
            for (int i = 0; i < state.Airbases.Count; i++)
            {
                AirbaseState airbaseState = state.Airbases[i];
                Airbase airbase;
                if (!FactionRegistry.airbaseLookup.TryGetValue(airbaseState.UniqueName, out airbase) || airbase == null) continue;
                try
                {
                    FactionHQ hq = FactionRegistry.HqFromName(airbaseState.Faction);
                    if (hq != null && airbase.CurrentHQ != hq && airbase.capture != null)
                    {
                        airbase.capture.ForceCapture(hq);
                    }
                    if (airbase.SavedAirbase != null)
                    {
                        airbase.SavedAirbase.Disabled = airbaseState.Disabled;
                        airbase.SavedAirbase.Capturable = airbaseState.Capturable;
                    }
                    airbase.SetDisabled(airbaseState.Disabled);
                    if (airbase.capture != null)
                    {
                        airbase.capture.SetCapturable(airbaseState.Capturable);
                        if (airbaseState.HasControlBalance)
                        {
                            SetControlBalance(airbase.capture, airbaseState.ControlBalance);
                        }
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[NoCampaign] Could not restore airbase '" + airbaseState.UniqueName + "': " + exception.Message);
                }
            }
        }

        private static void SetControlBalance(Capture capture, float value)
        {
            try
            {
                PropertyInfo property = typeof(Capture).GetProperty("controlBalance", AllInstance);
                if (property != null && property.CanWrite)
                {
                    property.SetValue(capture, value, null);
                    return;
                }
                PropertyInfo networkProperty = typeof(Capture).GetProperty("Network_003CcontrolBalance_003Ek__BackingField", AllInstance);
                if (networkProperty != null && networkProperty.CanWrite)
                {
                    networkProperty.SetValue(capture, value, null);
                }
            }
            catch (Exception)
            {
            }
        }

        private static void ApplyUnits(SaveGameState state)
        {
            lateUnitStates.Clear();
            for (int i = 0; i < state.Units.Count; i++)
            {
                UnitState unitState = state.Units[i];
                Unit unit = FindUnit(unitState.UniqueName);
                if (unit == null)
                {
                    // A player-controlled aircraft is spawned later, when a player takes it. Keep its state for then.
                    if (unitState.IsAircraft && !string.IsNullOrEmpty(unitState.UniqueName))
                    {
                        lateUnitStates[unitState.UniqueName] = unitState;
                    }
                    continue;
                }
                try
                {
                    ApplyUnitState(unit, unitState);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[NoCampaign] Could not restore unit '" + unitState.UniqueName + "': " + exception.Message);
                }
            }
        }

        /// <summary>
        /// Applies a saved unit state to a unit that spawned after the restore (a player-controlled aircraft the
        /// spawner hands to a player on request). Applied once: the state is consumed.
        /// </summary>
        public static void ApplyLateSpawnedUnit(Unit unit)
        {
            if (unit == null || lateUnitStates.Count == 0) return;
            string name = unit.UniqueName;
            if (string.IsNullOrEmpty(name)) return;

            UnitState state;
            if (!lateUnitStates.TryGetValue(name, out state)) return;
            lateUnitStates.Remove(name);
            try
            {
                ApplyUnitState(unit, state);
                Debug.Log("[NoCampaign] Restored runtime state on late-spawned unit '" + name + "'.");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Could not restore late-spawned unit '" + name + "': " + exception.Message);
            }
        }

        private static Unit FindUnit(string uniqueName)
        {
            if (string.IsNullOrEmpty(uniqueName)) return null;
            Unit unit;
            if (UnitRegistry.TryGetUnit(uniqueName, out unit, includeDestroyed: true) && unit != null) return unit;
            for (int i = 0; i < UnitRegistry.allUnits.Count; i++)
            {
                Unit candidate = UnitRegistry.allUnits[i];
                if (candidate != null && (candidate.UniqueName == uniqueName || candidate.MapUniqueName == uniqueName))
                {
                    return candidate;
                }
            }
            return null;
        }

        private static void ApplyUnitState(Unit unit, UnitState state)
        {
            if (state.Faction != null)
            {
                FactionHQ hq = FactionRegistry.HqFromName(state.Faction);
                if (unit.NetworkHQ != hq && (unit.NetworkHQ == null || state.Faction.Length > 0))
                {
                    if (hq != null || state.Faction.Length == 0)
                    {
                        unit.NetworkHQ = hq;
                    }
                }
            }

            if (state.Position != null)
            {
                Vector3 position = new GlobalPosition(state.Position.X, state.Position.Y, state.Position.Z).ToLocalPosition();
                Quaternion rotation = SaveDataConvert.ToQuaternion(state.Rotation);
                unit.transform.SetPositionAndRotation(position, rotation);
                Rigidbody body = unit.rb;
                if (body != null)
                {
                    body.position = position;
                    body.rotation = rotation;
                    body.MovePosition(position);
                    body.MoveRotation(rotation);
                    if (state.HasPhysics)
                    {
                        body.linearVelocity = SaveDataConvert.ToVector(state.LinearVelocity);
                        body.angularVelocity = SaveDataConvert.ToVector(state.AngularVelocity);
                    }
                }
            }

            ApplyDamageables(unit, state);
            ApplyWeaponStations(unit, state);

            Aircraft aircraft = unit as Aircraft;
            if (aircraft != null)
            {
                aircraft.NetworkfuelLevel = Mathf.Clamp01(state.FuelLevel);
                InvokePrivate(aircraft, "SetFuelLevel", null);
                aircraft.SetGear(state.GearDeployed);
                aircraft.NetworkIgnition = state.Ignition;
                if (aircraft.countermeasureManager != null)
                {
                    float ratio = Mathf.Clamp01(state.FlareAmmo);
                    aircraft.countermeasureManager.SetFlareAmmoProportion(aircraft, ratio);
                    aircraft.RpcSetFlareAmmoProportion(ratio);
                }
            }

            GroundVehicle vehicle = unit as GroundVehicle;
            if (vehicle != null)
            {
                vehicle.skill = state.Skill;
                vehicle.SetHoldPosition(state.HoldPosition);
            }

            Ship ship = unit as Ship;
            if (ship != null)
            {
                ship.skill = state.Skill;
                ship.SetHoldPosition(state.HoldPosition);
            }

            Building building = unit as Building;
            if (building != null)
            {
                building.capturable = state.Capturable;
                building.needsRepair = state.NeedsRepair;

                // The faction keeps a server-side list of buildings needing repair, and the repair vehicle (the M12
                // Jackknife's Repairer) only looks there. Setting the flag alone never registers the building, so
                // put it back on the list (or off it) where the game's own damage handler would.
                FactionHQ buildingHq = building.NetworkHQ;
                if (buildingHq != null)
                {
                    if (state.NeedsRepair) buildingHq.NotifyNeedsRepair(building);
                    else buildingHq.NotifyRepaired(building);
                }

                if (state.NeedsRepair)
                {
                    // The building was damaged before the save, not just now: let it be repaired at once instead of
                    // waiting out the game's 30 s "recently damaged" grace (Building.IsRepairable).
                    FieldInfo damagedAt = FindField(building.GetType(), "timeLastDamaged");
                    if (damagedAt != null && damagedAt.FieldType == typeof(float))
                    {
                        try
                        {
                            damagedAt.SetValue(building, Time.timeSinceLevelLoad - 31f);
                        }
                        catch (Exception)
                        {
                        }
                    }
                }

                if (state.Factory != null)
                {
                    Factory factory = building.GetComponent<Factory>();
                    if (factory != null) ApplyFactory(factory, state.Factory);
                }
                if (state.HasWarheadStorage)
                {
                    WarheadStorage storage = building.GetComponent<WarheadStorage>();
                    if (storage != null) storage.Networknumber = state.WarheadStorageNumber;
                }
            }

            if (state.HasDestination && state.Destination != null && !unit.disabled)
            {
                UnitCommand command = unit.GetComponent<UnitCommand>();
                if (command != null)
                {
                    GlobalPosition destination = new GlobalPosition(state.Destination.X, state.Destination.Y, state.Destination.Z);
                    command.SetDestination(destination, playerCommand: false);
                }
            }

            if (state.Disabled)
            {
                if (!unit.disabled)
                {
                    unit.Networkdisabled = true;
                }
                if (unit.unitState != (Unit.UnitState)state.UnitStateValue)
                {
                    unit.NetworkunitState = (Unit.UnitState)state.UnitStateValue;
                }
            }
            else if (unit.unitState != (Unit.UnitState)state.UnitStateValue)
            {
                unit.NetworkunitState = (Unit.UnitState)state.UnitStateValue;
            }
        }

        private static void ApplyDamageables(Unit unit, UnitState state)
        {
            if (unit.damageables == null || state.Damageables == null) return;
            for (int i = 0; i < state.Damageables.Count; i++)
            {
                DamageableState damageState = state.Damageables[i];
                if (damageState.Index < 0 || damageState.Index >= unit.damageables.Count) continue;
                DamageablePart part = unit.damageables[damageState.Index];
                if (ReferenceEquals(part.Damageable, null)) continue;
                FieldInfo field = FindField(part.Damageable.GetType(), "hitPoints");
                if (field == null || field.FieldType != typeof(float)) continue;
                float current = 100f;
                try
                {
                    current = (float)field.GetValue(part.Damageable);
                }
                catch (Exception)
                {
                }
                float target = Mathf.Clamp(damageState.HitPoints, -1000f, 100f);
                float damage = current - target;
                if (damage > 0.01f)
                {
                    DamageInfo info = new DamageInfo(damage, 0f, 0f, 0f);
                    try
                    {
                        unit.RpcDamage(new DamageableIndex(damageState.Index), info);
                    }
                    catch (Exception)
                    {
                    }
                    if (!unit.IsClient)
                    {
                        try
                        {
                            part.Damageable.ApplyDamage(damage, 0f, 0f, 0f);
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                else if (damage < -0.01f)
                {
                    try
                    {
                        field.SetValue(part.Damageable, target);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        private static void ApplyWeaponStations(Unit unit, UnitState state)
        {
            if (unit.weaponStations == null || state.WeaponStations == null) return;
            for (int i = 0; i < state.WeaponStations.Count && i < unit.weaponStations.Count; i++)
            {
                WeaponStation station = unit.weaponStations[i];
                if (station == null) continue;
                WeaponStationState stationState = state.WeaponStations[i];
                if (stationState == null) continue;
                float ratio = stationState.FullAmmo > 0 ? Mathf.Clamp01((float)stationState.Ammo / stationState.FullAmmo) : Mathf.Clamp01(stationState.Ratio);
                station.SetAmmoLevel(ratio);
                unit.RpcSetStationAmmoLevel((byte)i, ratio);
            }
        }

        private static void ApplyFactory(Factory factory, FactoryState state)
        {
            try
            {
                factory.ChangeProductionType(state.ProductionType ?? "");
                factory.ChangeProductionTime(state.ProductionInterval);
                factory.NetworklastProductionTime = state.LastProductionTime;
                factory.NetworkfactoryType = (Factory.FactoryType)state.FactoryType;
                SetPrivateField(factory, "cumulatedProduction", state.CumulatedProduction);
                SetPrivateField(factory, "isProducing", state.IsProducing);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Could not restore factory: " + exception.Message);
            }
        }

        private static void ApplyObjectives(SaveGameState state)
        {
            MissionManager manager = NetworkSceneSingleton<MissionManager>.i;
            Mission mission = MissionManager.CurrentMission;
            MissionRunner runner = MissionManager.Runner;
            if (manager == null || mission == null || mission.RuntimeObjectives == null || runner == null) return;

            MethodInfo startObjective = typeof(MissionRunner).GetMethod("StartObjective", AllInstance);
            MethodInfo removeActive = typeof(MissionRunner).GetMethod("RemoveActiveObjective", AllInstance);

            for (int i = 0; i < state.Objectives.Count; i++)
            {
                ObjectiveState objectiveState = state.Objectives[i];
                Objective objective = null;
                try
                {
                    objective = mission.RuntimeObjectives.GetObjective(objectiveState.UniqueName);
                }
                catch (KeyNotFoundException)
                {
                }
                if (objective == null) continue;
                try
                {
                    bool isActive = runner.ActiveObjectives.Contains(objective);
                    ObjectiveStatus targetStatus = (ObjectiveStatus)objectiveState.Status;
                    if (targetStatus == ObjectiveStatus.Complete)
                    {
                        if (isActive && removeActive != null)
                        {
                            removeActive.Invoke(runner, new object[] { objective });
                        }
                        RemoveObjectiveFromNetwork(manager, objectiveState.UniqueName);
                        objective.Cleanup();
                        objective.Status = ObjectiveStatus.Complete;
                    }
                    else if (targetStatus == ObjectiveStatus.Running)
                    {
                        if (!isActive && startObjective != null)
                        {
                            startObjective.Invoke(runner, new object[] { objective, true });
                        }
                        if (objectiveState.NetworkData != null)
                        {
                            objective.ReceiveNetworkData(new List<int>(objectiveState.NetworkData));
                        }
                        if (objectiveState.HasWaitTimerElapsed)
                        {
                            RestoreWaitTimer(objective, objectiveState.WaitTimerElapsed);
                        }
                        else if (objectiveState.NetworkData != null)
                        {
                            manager.UpdateNetworkData(objective, new List<int>(objectiveState.NetworkData));
                        }
                        objective.Status = ObjectiveStatus.Running;
                    }
                    else
                    {
                        if (isActive && removeActive != null)
                        {
                            removeActive.Invoke(runner, new object[] { objective });
                        }
                        RemoveObjectiveFromNetwork(manager, objectiveState.UniqueName);
                        objective.Cleanup();
                        objective.Status = ObjectiveStatus.NotStarted;
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[NoCampaign] Could not restore objective '" + objectiveState.UniqueName + "': " + exception.Message);
                }
            }
        }

        private static void RemoveObjectiveFromNetwork(MissionManager manager, string uniqueName)
        {
            try
            {
                FieldInfo namesField = typeof(MissionManager).GetField("activeObjectiveNames", AllInstance);
                if (namesField != null)
                {
                    object names = namesField.GetValue(manager);
                    InvokeMethod(names, "Remove", uniqueName);
                }
                FieldInfo dataField = typeof(MissionManager).GetField("activeObjectiveData", AllInstance);
                if (dataField != null)
                {
                    object data = dataField.GetValue(manager);
                    InvokeMethod(data, "Remove", uniqueName);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Could not clear active objective network data: " + exception.Message);
            }
        }

        private static void InvokeMethod(object target, string methodName, object argument)
        {
            if (target == null) return;
            MethodInfo method = target.GetType().GetMethod(methodName, AllInstance);
            if (method == null) return;
            try
            {
                method.Invoke(target, new[] { argument });
            }
            catch (Exception)
            {
            }
        }

        private static void RestoreWaitTimer(Objective objective, float elapsed)
        {
            try
            {
                FieldInfo startField = FindField(objective.GetType(), "startTime");
                PropertyInfo timerProperty = objective.GetType().GetProperty("Timer", AllInstance);
                if (startField == null || timerProperty == null) return;
                float timer = (float)timerProperty.GetValue(objective, null);
                float startTime = timer - elapsed;
                if (startTime == 0f) startTime = 0.0001f;
                startField.SetValue(objective, startTime);
                if (NetworkSceneSingleton<MissionManager>.i != null) NetworkSceneSingleton<MissionManager>.i.UpdateNetworkData(objective, new List<int> { Mathf.Max(1, (int)(startTime * 10000f)) });
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[NoCampaign] Could not restore wait timer: " + exception.Message);
            }
        }

        private static void ApplyPlayers(SaveGameState state)
        {
            for (int i = 0; i < state.Players.Count; i++)
            {
                PlayerState playerState = state.Players[i];
                Player player = FindPlayer(playerState);
                if (player == null) continue;
                try
                {
                    if (!string.IsNullOrEmpty(playerState.Faction) && player.HQ == null)
                    {
                        FactionHQ hq = FactionRegistry.HqFromName(playerState.Faction);
                        if (hq != null)
                        {
                            player.SetFaction(hq, skipPreventJoin: true);
                        }
                    }
                    player.SetScore(playerState.Score);
                    player.SetRank(playerState.Rank, setScoreOffset: true);
                    player.SetAllocation(playerState.Allocation);

                    if (player.OwnedAirframes.Count > 0)
                    {
                        // Keep airframes granted during spawn and add any saved ones that are missing.
                    }
                    for (int j = 0; j < playerState.OwnedAirframes.Count; j++)
                    {
                        OwnedAirframeState saved = playerState.OwnedAirframes[j];
                        if (saved == null || string.IsNullOrEmpty(saved.Type)) continue;
                        UnitDefinition definition;
                        if (!Encyclopedia.Lookup.TryGetValue(saved.Type, out definition)) continue;
                        AircraftDefinition aircraftDefinition = definition as AircraftDefinition;
                        if (aircraftDefinition == null) continue;
                        if (player.OwnedAirframeTypeCount(aircraftDefinition, includeReserved: true) == 0)
                        {
                            player.CreditAirframe(aircraftDefinition, 1, saved.Reserved);
                        }
                    }
                    if (playerState.AirframeInUse != null && !string.IsNullOrEmpty(playerState.AirframeInUse.Type))
                    {
                        UnitDefinition definition;
                        if (!Encyclopedia.Lookup.TryGetValue(playerState.AirframeInUse.Type, out definition))
                        {
                            definition = null;
                        }
                        AircraftDefinition aircraftDefinition = definition as AircraftDefinition;
                        if (aircraftDefinition != null)
                        {
                            player.NetworkAirframeInUse = new OwnedAirframe(aircraftDefinition, playerState.AirframeInUse.Reserved);
                        }
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[NoCampaign] Could not restore player state: " + exception.Message);
                }
            }
        }

        private static Player FindPlayer(PlayerState state)
        {
            Player best = null;
            foreach (KeyValuePair<PlayerRef, Player> entry in UnitRegistry.playerLookup)
            {
                Player player = entry.Value;
                if (player == null) continue;
                if (state.SteamId != 0UL && player.SteamID == state.SteamId) return player;
                if (state.PlayerIndex > 0 && player.PlayerIndex == state.PlayerIndex) best = player;
            }
            if (best != null) return best;
            if (state.IsLocalPlayer || state.IsHostPlayer)
            {
                foreach (KeyValuePair<PlayerRef, Player> entry in UnitRegistry.playerLookup)
                {
                    Player player = entry.Value;
                    if (player != null && (state.IsHostPlayer ? player.IsHostPlayer : GameManager.IsLocalPlayer(player)))
                    {
                        return player;
                    }
                }
            }
            return null;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            Type current = type;
            while (current != null)
            {
                FieldInfo field = current.GetField(name, AllInstance | BindingFlags.DeclaredOnly);
                if (field != null) return field;
                current = current.BaseType;
            }
            return null;
        }

        private static float GetFloatField(object target, string name, float fallback)
        {
            FieldInfo field = FindField(target.GetType(), name);
            if (field == null || field.FieldType != typeof(float)) return fallback;
            try
            {
                return (float)field.GetValue(target);
            }
            catch (Exception)
            {
                return fallback;
            }
        }

        private static bool GetBoolField(object target, string name, bool fallback)
        {
            FieldInfo field = FindField(target.GetType(), name);
            if (field == null || field.FieldType != typeof(bool)) return fallback;
            try
            {
                return (bool)field.GetValue(target);
            }
            catch (Exception)
            {
                return fallback;
            }
        }

        private static void SetPrivateField(object target, string name, object value)
        {
            FieldInfo field = FindField(target.GetType(), name);
            if (field != null)
            {
                try
                {
                    field.SetValue(target, value);
                }
                catch (Exception)
                {
                }
            }
        }

        private static object GetMemberValue(object target, string name)
        {
            if (target == null) return null;
            Type type = target.GetType();
            PropertyInfo property = type.GetProperty(name, AllInstance);
            if (property != null)
            {
                try
                {
                    return property.GetValue(target, null);
                }
                catch (Exception)
                {
                }
            }
            FieldInfo field = FindField(type, name);
            if (field != null)
            {
                try
                {
                    return field.GetValue(target);
                }
                catch (Exception)
                {
                }
            }
            return null;
        }

        private static void InvokePrivate(object target, string methodName, object argument)
        {
            if (target == null) return;
            MethodInfo method = target.GetType().GetMethod(methodName, AllInstance, null, new[] { typeof(Unit) }, null);
            if (method == null)
            {
                method = target.GetType().GetMethod(methodName, AllInstance);
            }
            if (method == null) return;
            try
            {
                method.Invoke(target, new[] { argument });
            }
            catch (Exception)
            {
            }
        }
    }
}
