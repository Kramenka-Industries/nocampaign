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
    }

    /// <summary>One known enemy contact.</summary>
    public sealed class EnemyContactInput
    {
        public uint UnitId;
        public MapPos Position;
        public float StrategicPriority;
    }

    /// <summary>One of our own airbases.</summary>
    public sealed class OwnAssetInput
    {
        public string Name = string.Empty;
        public MapPos Position;
        public bool CanLaunch;
    }

    /// <summary>Everything one evaluation reads.</summary>
    public sealed class CommanderInputs
    {
        public float Now;
        public List<ObjectiveInput> Objectives = new List<ObjectiveInput>();
        public List<EnemyContactInput> Enemies = new List<EnemyContactInput>();
        public List<OwnAssetInput> Airbases = new List<OwnAssetInput>();

        /// <summary>AI aircraft slots the faction has free right now.</summary>
        public int FreeAiSlots;

        /// <summary>The focus chosen last time, or null on the first evaluation.</summary>
        public Focus Previous;

        /// <summary>When the current focus was chosen (the same clock as <see cref="Now"/>).</summary>
        public float PreviousSince;
    }
}
