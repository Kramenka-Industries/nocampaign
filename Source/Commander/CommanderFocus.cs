using System.Collections.Generic;

// Plain data types for the commander's priority focus. No Unity types here: the model and these types are
// linked into the game-free test project. See docs/SLICE-01-FOCUS.md.
namespace NoCampaign.Commander
{
    /// <summary>What kind of thing the faction's focus is.</summary>
    public enum FocusKind : byte
    {
        /// <summary>A live mission objective to complete.</summary>
        Objective = 0,

        /// <summary>One of our own airbases with enemies nearby.</summary>
        Defend = 1,
    }

    /// <summary>A point on the map in metres: the game's global x (east) and z (north). Never a Unity world position.</summary>
    public struct MapPos
    {
        public float East;
        public float North;

        public MapPos(float east, float north)
        {
            East = east;
            North = north;
        }

        public static float Distance(MapPos a, MapPos b)
        {
            float east = a.East - b.East;
            float north = a.North - b.North;
            return (float)System.Math.Sqrt(east * east + north * north);
        }
    }

    /// <summary>One scored factor, kept so a focus change can be explained in the log and the chat line.</summary>
    public sealed class FactorRow
    {
        public FactorRow(string name, float value)
        {
            Name = name;
            Value = value;
        }

        public string Name { get; private set; }

        public float Value { get; private set; }
    }

    /// <summary>One candidate the model scored. The winner becomes the <see cref="Focus"/>.</summary>
    public sealed class FocusCandidate
    {
        public string Id = string.Empty;
        public FocusKind Kind;
        public string Label = string.Empty;
        public MapPos Position;
        public float Radius;
        public uint UnitId;

        public float Value;
        public float Urgency;
        public float Feasibility;
        public float DistanceDecay;
        public float Score;
    }

    /// <summary>The commander's chosen priority for one faction.</summary>
    public sealed class Focus
    {
        public string Id = string.Empty;
        public FocusKind Kind;
        public string Label = string.Empty;
        public string Reason = string.Empty;
        public MapPos Position;
        public float Radius;
        public uint UnitId;
        public float Score;
        public List<FactorRow> Factors = new List<FactorRow>();
    }

    /// <summary>The model's answer for one evaluation: the focus, whether it changed, and the ranking it came from.</summary>
    public sealed class FocusDecision
    {
        public Focus Focus;
        public bool Changed;
        public List<FocusCandidate> Ranked = new List<FocusCandidate>();
    }
}
