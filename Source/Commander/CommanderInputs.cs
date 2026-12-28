using System.Collections.Generic;

// What the game glue hands the focus model. Plain data only, so the scoring can be tested without the game.
namespace NoCampaign.Commander
{
    /// <summary>Objective type ordinals, matching the game's ObjectiveType enum order.</summary>
    public static class CommanderObjectiveTypes
    {
        public const int None = 0;
        public const int DestroyUnits = 1;
        public const int ReachUnits = 2;
        public const int ReachWaypoints = 3;
        public const int WaitSeconds = 4;
        public const int CaptureAirbase = 5;
        public const int DialogueBox = 6;
        public const int CompleteOtherObjective = 7;
        public const int SpotUnit = 8;
        public const int CrashAircraft = 9;
        public const int SuccessfulSortie = 10;
        public const int FactionScore = 11;
    }

    /// <summary>Who owns the airbase a capture objective is about, from the point of view of the faction being scored.</summary>
    public enum AirbaseOwnership : byte
    {
        /// <summary>Not known, or not a capture-airbase objective.</summary>
        Unknown = 0,

        /// <summary>No faction owns it.</summary>
        Neutral = 1,

        /// <summary>Another faction owns it.</summary>
        Enemy = 2,

        /// <summary>We already own it.</summary>
        Own = 3,
    }

    /// <summary>One live objective candidate.</summary>
    public sealed class ObjectiveInput
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public int Type;
        public float Progress;
        public MapPos Position;
        public float Radius;
        public bool HasPosition;
        public bool FactionMatches;

        /// <summary>For a capture-airbase objective: who owns the airbase at <see cref="Position"/>.</summary>
        public AirbaseOwnership CaptureTargetOwner;

        /// <summary>The map grid square the objective sits in (the game's grid label), empty when unknown.</summary>
        public string Square = string.Empty;

        /// <summary>
        /// True when this is a capture-airbase objective whose airbase we already own: it is not a target and must
        /// never be chosen as a focus, plan target, scout or attack task (we only order attacks on enemy territory).
        /// </summary>
        public bool TargetsOwnAirbase
        {
            get { return Type == CommanderObjectiveTypes.CaptureAirbase && CaptureTargetOwner == AirbaseOwnership.Own; }
        }
    }

    /// <summary>What an enemy contact is, as far as the commander cares for tasking.</summary>
    public enum EnemyClass : byte
    {
        Other = 0,

        /// <summary>A surface air-defence unit: a ground vehicle or building with an anti-air role (SAM, AAA). Never an aircraft.</summary>
        AirDefence = 1,

        /// <summary>A ground vehicle without an anti-air role.</summary>
        Ground = 2,

        /// <summary>An aircraft.</summary>
        Air = 3,

        /// <summary>A ship.</summary>
        Ship = 4,

        /// <summary>An aircraft carrying an airborne laser (energy) weapon: a Mercator or Medusa laser defence plane.</summary>
        LaserAir = 5,

        /// <summary>A ground vehicle carrying a tactical ballistic missile launcher (a Piledriver TBM launcher).</summary>
        TbmLauncher = 6,
    }

    /// <summary>One known enemy contact.</summary>
    public sealed class EnemyContactInput
    {
        public uint UnitId;
        public MapPos Position;
        public float StrategicPriority;
        public EnemyClass Class;

        /// <summary>The unit's name when the faction knows it (e.g. "T9K41 Boltstrike"), else empty.</summary>
        public string Name = string.Empty;

        /// <summary>Seconds since the contact was last seen; 0 means just seen.</summary>
        public float AgeSeconds;
    }

    /// <summary>
    /// How much the faction knows about one map grid square: the newest contact age and how many contacts the
    /// square holds. The glue builds these from the faction's tracking database, per grid square.
    /// </summary>
    public sealed class GridIntelInput
    {
        /// <summary>The game's grid square label, e.g. "Aa12".</summary>
        public string Square = string.Empty;

        /// <summary>Age in seconds of the freshest contact seen in the square; float.MaxValue when none.</summary>
        public float AgeSeconds = float.MaxValue;

        /// <summary>Enemy contacts the faction holds in this square (any age).</summary>
        public int Contacts;
    }

    /// <summary>One of our own airbases.</summary>
    public sealed class OwnAssetInput
    {
        public string Name = string.Empty;
        public MapPos Position;
        public bool CanLaunch;

        /// <summary>The map grid square the airbase sits in, empty when unknown.</summary>
        public string Square = string.Empty;
    }

    /// <summary>One of our own units that needs cover: a ground vehicle or a ship.</summary>
    public sealed class OwnUnitInput
    {
        public string Name = string.Empty;
        public MapPos Position;
        public bool IsGround;
    }

    /// <summary>One of our own surface air-defence units (a Boltstrike, a StratoLance launcher, any SAM).</summary>
    public sealed class OwnAirDefenceInput
    {
        public string Name = string.Empty;
        public MapPos Position;
    }

    /// <summary>How the war is escalating: the faction score against the mission's nuclear release thresholds.</summary>
    public sealed class EscalationInput
    {
        public float Score;
        public float TacticalThreshold;
        public float StrategicThreshold;

        public bool TacticalReached
        {
            get { return TacticalThreshold > 0f && Score >= TacticalThreshold; }
        }

        public bool StrategicReached
        {
            get { return StrategicThreshold > 0f && Score >= StrategicThreshold; }
        }

        /// <summary>
        /// Seconds since the strategic threshold was crossed; float.MaxValue while it has not been reached (or the
        /// crossing time is unknown). The TBM launchers fire when it is crossed, so after a while they are spent.
        /// </summary>
        public float SecondsSinceStrategic = float.MaxValue;

        /// <summary>True once the strategic threshold has been crossed at least <paramref name="afterSeconds"/> ago.</summary>
        public bool StrategicReachedLongerThan(float afterSeconds)
        {
            return StrategicReached && SecondsSinceStrategic >= afterSeconds;
        }

        /// <summary>0 at the start, 1 once the strategic threshold is reached; clamped.</summary>
        public float ProgressToStrategic
        {
            get
            {
                if (StrategicThreshold <= 0f) return 0f;
                float progress = Score / StrategicThreshold;
                if (progress < 0f) return 0f;
                if (progress > 1f) return 1f;
                return progress;
            }
        }
    }

    /// <summary>Everything one evaluation reads.</summary>
    public sealed class CommanderInputs
    {
        public float Now;
        public List<ObjectiveInput> Objectives = new List<ObjectiveInput>();
        public List<EnemyContactInput> Enemies = new List<EnemyContactInput>();
        public List<OwnAssetInput> Airbases = new List<OwnAssetInput>();
        public List<OwnUnitInput> OwnForces = new List<OwnUnitInput>();

        /// <summary>Per grid square intel summaries; a square not listed has no intel at all.</summary>
        public List<GridIntelInput> Intel = new List<GridIntelInput>();

        /// <summary>Our own surface air-defence units, for covering key locations.</summary>
        public List<OwnAirDefenceInput> OwnAirDefence = new List<OwnAirDefenceInput>();

        /// <summary>Escalation state; null means no escalation information (treat as pre-tactical).</summary>
        public EscalationInput Escalation;

        /// <summary>AI aircraft slots the faction has free right now.</summary>
        public int FreeAiSlots;

        /// <summary>The focus chosen last time, or null on the first evaluation.</summary>
        public Focus Previous;

        /// <summary>When the current focus was chosen (the same clock as <see cref="Now"/>).</summary>
        public float PreviousSince;
    }
}
