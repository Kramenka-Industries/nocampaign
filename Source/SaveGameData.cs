using System;
using System.Collections.Generic;
using UnityEngine;

// Serializable DTOs for the runtime half of a savegame. The mission definition itself is
// stored as a normal Nuclear Option mission JSON next to these DTOs.
namespace NoCampaign
{
    /// <summary>Serializable three-component vector.</summary>
    [Serializable]
    public class Vec3Data
    {
        public float X;
        public float Y;
        public float Z;

        public Vec3Data()
        {
        }

        public Vec3Data(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    /// <summary>Serializable quaternion.</summary>
    [Serializable]
    public class QuatData
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public QuatData()
        {
        }

        public QuatData(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }
    }

    /// <summary>Health of one damageable part, indexed by the unit's damageables list.</summary>
    [Serializable]
    public class DamageableState
    {
        public int Index;
        public float HitPoints;
        public bool Removed;
    }

    /// <summary>Current ammunition level of one weapon station.</summary>
    [Serializable]
    public class WeaponStationState
    {
        public int Ammo;
        public int FullAmmo;
        public float Ratio;
    }

    /// <summary>Runtime state of a factory building.</summary>
    [Serializable]
    public class FactoryState
    {
        public string ProductionType;
        public float ProductionInterval;
        public float LastProductionTime;
        public int FactoryType;
        public float CumulatedProduction;
        public bool IsProducing;
    }

    /// <summary>Runtime state of one live unit, keyed by its unique mission name.</summary>
    [Serializable]
    public class UnitState
    {
        public string UniqueName;
        public string Type;
        public string Faction = "";

        public Vec3Data Position;
        public QuatData Rotation;
        public Vec3Data LinearVelocity;
        public Vec3Data AngularVelocity;
        public bool HasPhysics;

        public bool Disabled;
        public int UnitStateValue;

        public List<DamageableState> Damageables = new List<DamageableState>();
        public List<WeaponStationState> WeaponStations = new List<WeaponStationState>();

        public bool IsAircraft;
        public float FuelLevel;
        public bool GearDeployed;
        public bool Ignition;
        public float FlareAmmo;

        public bool IsVehicle;
        public bool IsShip;
        public bool HoldPosition;
        public float Skill;
        public bool HasSkill;

        public bool IsBuilding;
        public bool Capturable;
        public bool NeedsRepair;
        public FactoryState Factory;
        public bool HasWarheadStorage;
        public int WarheadStorageNumber;

        public bool HasDestination;
        public Vec3Data Destination;
    }

    /// <summary>Runtime state of one airbase.</summary>
    [Serializable]
    public class AirbaseState
    {
        public string UniqueName;
        public string Faction = "";
        public bool Disabled;
        public bool Capturable;
        public float ControlBalance;
        public bool HasControlBalance;
    }

    /// <summary>Runtime state of one weapon/vehicle supply entry.</summary>
    [Serializable]
    public class SupplyState
    {
        public string UnitType;
        public int Count;
    }

    /// <summary>Runtime state of one faction headquarters.</summary>
    [Serializable]
    public class FactionState
    {
        public string FactionName;
        public float Funds;
        public float Score;
        public bool PreventJoin;
        public bool PreventDonation;
        public bool IgnoreCargoSupply;
        public List<string> RestrictedWeapons = new List<string>();
        public List<string> RestrictedAircraft = new List<string>();
        public List<SupplyState> Supplies = new List<SupplyState>();

        public int WarheadsInitial;
        public int WarheadsReserve;
        public int ReserveAirframes;
        public int ExtraReservesPerPlayer;
        public int AIAircraftLimit;
        public int ReserveVehicles;
        public float ReduceAIPerFriendlyPlayer;
        public float AddAIPerEnemyPlayer;
        public float PlayerJoinAllowance;
        public float PlayerTaxRate;
        public float RegularIncome;
        public float ExcessFundsThreshold;
        public float ExcessFundsDistributePercent;
        public float KillReward;
        public float AirSkillMultiplier;
        public float SurfaceSkillMultiplier;
    }

    /// <summary>Runtime state of one objective.</summary>
    [Serializable]
    public class ObjectiveState
    {
        public string UniqueName;
        public int Status;
        public List<int> NetworkData;
        public bool HasWaitTimerElapsed;
        public float WaitTimerElapsed;
    }

    /// <summary>Runtime state of one player.</summary>
    [Serializable]
    public class OwnedAirframeState
    {
        public string Type;
        public bool Reserved;
    }

    /// <summary>Runtime state of one player.</summary>
    [Serializable]
    public class PlayerState
    {
        public ulong SteamId;
        public int PlayerIndex;
        public bool IsHostPlayer;
        public bool IsLocalPlayer;
        public float Score;
        public int Rank;
        public float Allocation;
        public string Faction = "";
        public List<OwnedAirframeState> OwnedAirframes = new List<OwnedAirframeState>();
        public OwnedAirframeState AirframeInUse;
    }

    /// <summary>Current environment values.</summary>
    [Serializable]
    public class EnvironmentState
    {
        public float TimeOfDay;
        public float Conditions;
        public float CloudHeight;
        public Vec3Data WindVelocity;
        public float WindSpeed;
        public float WindTurbulence;
        public float MoonPhase;
        public bool HasMoonPhase;
    }

    /// <summary>Complete runtime savegame state stored next to the mission JSON.</summary>
    [Serializable]
    public class SaveGameState
    {
        public const int CurrentVersion = 1;

        public int Version = CurrentVersion;
        public string CreatedUtc;
        public string SaveName;
        public string MissionName;
        public string MapPath;

        public float MissionTime;
        public float TacticalThreshold;
        public float TacticalMinRank;
        public float StrategicThreshold;
        public float StrategicMinRank;
        public float CurrentEscalation;
        public int GameResolution;
        public int WrecksMaxNumber;
        public float WrecksDecayTime;

        public EnvironmentState Environment = new EnvironmentState();
        public List<FactionState> Factions = new List<FactionState>();
        public List<AirbaseState> Airbases = new List<AirbaseState>();
        public List<UnitState> Units = new List<UnitState>();
        public List<ObjectiveState> Objectives = new List<ObjectiveState>();
        public List<PlayerState> Players = new List<PlayerState>();
    }

    /// <summary>Conversion helpers between runtime Unity vectors and serializable DTOs.</summary>
    public static class SaveDataConvert
    {
        /// <summary>Wrap a Unity vector for JSON serialization.</summary>
        public static Vec3Data ToData(Vector3 value)
        {
            return new Vec3Data(value.x, value.y, value.z);
        }

        /// <summary>Build a Unity vector from serialized components.</summary>
        public static Vector3 ToVector(Vec3Data value)
        {
            return value == null ? Vector3.zero : new Vector3(value.X, value.Y, value.Z);
        }

        /// <summary>Wrap a Unity quaternion for JSON serialization.</summary>
        public static QuatData ToData(Quaternion value)
        {
            return new QuatData(value.x, value.y, value.z, value.w);
        }

        /// <summary>Build a Unity quaternion from serialized components.</summary>
        public static Quaternion ToQuaternion(QuatData value)
        {
            if (value == null) return Quaternion.identity;
            Quaternion quaternion = new Quaternion(value.X, value.Y, value.Z, value.W);
            if (quaternion.x == 0f && quaternion.y == 0f && quaternion.z == 0f && quaternion.w == 0f)
            {
                return Quaternion.identity;
            }
            quaternion.Normalize();
            return quaternion;
        }
    }
}
