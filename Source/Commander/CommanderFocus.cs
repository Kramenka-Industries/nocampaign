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

    /// <summary>The kind of task a subtask asks for, a small vocabulary of real air-campaign tasks.</summary>
    public enum SubtaskKind : byte
    {
        /// <summary>Offensive counter-air: attack the objective's own airbase or aircraft.</summary>
        Oca = 0,

        /// <summary>Strike the objective's ground or surface targets.</summary>
        Strike = 1,

        /// <summary>Suppress enemy air defences near the focus.</summary>
        Sead = 2,

        /// <summary>Close air support against enemy ground forces near the focus or our own troops.</summary>
        Cas = 3,

        /// <summary>Defensive counter-air: an air screen over one of our own airbases.</summary>
        Dca = 4,

        /// <summary>Combat air patrol against enemy aircraft near the focus; the air-to-air task.</summary>
        Cap = 5,

        /// <summary>Seize a neutral airbase: airfield seizure, not a strike or OCA task.</summary>
        Seize = 6,

        /// <summary>Scout a grid square: go and look, because the intel there is missing or too old to attack on.</summary>
        Scout = 7,
    }

    /// <summary>The five pre-strategic preparations a high command looks after before nuclear release.</summary>
    public enum PrepKind : byte
    {
        /// <summary>Cover a key location with our own surface air defence (Boltstrike, StratoLance).</summary>
        AirDefence = 0,

        /// <summary>Destroy enemy air defence so our missiles can reach an important target.</summary>
        Dead = 1,

        /// <summary>Scout an important target location so it can be targeted.</summary>
        Scout = 2,

        /// <summary>Suppress or destroy enemy airborne-laser aircraft (Mercator, Medusa).</summary>
        AirborneLaser = 3,

        /// <summary>Locate and destroy enemy land-based tactical ballistic missile launchers.</summary>
        Tbm = 4,
    }

    /// <summary>One preparation task, set before the strategic escalation threshold.</summary>
    public sealed class PrepTask
    {
        /// <summary>Stable across ticks while the same subject stays picked.</summary>
        public string Id = string.Empty;

        public PrepKind Kind;

        /// <summary>Short code shown on the map: AD, DEAD, SCOUT, ABL, TBM.</summary>
        public string Code = string.Empty;

        /// <summary>What or where, short.</summary>
        public string Label = string.Empty;

        /// <summary>Why, for the log.</summary>
        public string Reason = string.Empty;

        public MapPos Position;
        public float Radius;
        public uint UnitId;
        public float Score;
    }

    /// <summary>
    /// The faction's grand plan, set at the start of the match and held for at least 20 minutes: which objective
    /// to take first, which airbase the attack goes from, and which of our own airbases is the anchor to hold.
    /// The focus stays on the plan's target while it lives; threats are answered by subtasks and preparations,
    /// not by changing the plan. See docs/PLAN.md and DECISIONS.md D-021.
    /// </summary>
    public sealed class CommanderPlan
    {
        /// <summary>Candidate id of the objective the plan attacks (e.g. "objective:feldspar"); empty for no plan.</summary>
        public string TargetId = string.Empty;

        public string TargetLabel = string.Empty;
        public MapPos TargetPosition;
        public float TargetRadius;

        /// <summary>Our airbase the attack goes from (the attack line's origin).</summary>
        public string AttackFromName = string.Empty;
        public MapPos AttackFromPosition;

        /// <summary>Our airbase to hold (the defensive anchor).</summary>
        public string DefendName = string.Empty;
        public MapPos DefendPosition;

        /// <summary>When the plan was chosen (the same clock as <see cref="CommanderInputs.Now"/>).</summary>
        public float StartedAt = float.NegativeInfinity;

        /// <summary>Seconds the plan has held, for the log and the map.</summary>
        public float Held(float now)
        {
            return now - StartedAt;
        }
    }

    /// <summary>One of the (at most three) tasks the commander sets to reach the focus.</summary>
    public sealed class Subtask
    {
        /// <summary>Stable across ticks while the same target stays picked, so the map can diff it.</summary>
        public string Id = string.Empty;

        public SubtaskKind Kind;

        /// <summary>Short code shown on the map: OCA, STRIKE, SEAD, CAS, DCA, CAP, SEIZE, SCOUT.</summary>
        public string Code = string.Empty;

        /// <summary>What or where, short: "enemy AD", "armour", or an airbase's name.</summary>
        public string Label = string.Empty;

        /// <summary>Why, for the log: "destroy air defence".</summary>
        public string Reason = string.Empty;

        public MapPos Position;
        public float Radius;
        public uint UnitId;
        public float Score;
    }

    /// <summary>
    /// A point on the map in metres: the game's global x (east) and z (north), plus the global altitude (up) when the
    /// glue knows it. Never a Unity world position. Distance is horizontal only.
    /// </summary>
    public struct MapPos
    {
        public float East;
        public float North;

        /// <summary>Global altitude in metres (0 when the caller did not supply it).</summary>
        public float Up;

        public MapPos(float east, float north)
        {
            East = east;
            North = north;
            Up = 0f;
        }

        public MapPos(float east, float north, float up)
        {
            East = east;
            North = north;
            Up = up;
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

        public string Square = string.Empty;

        public float Value;
        public float Urgency;
        public float Feasibility;
        public float DistanceDecay;
        public float Intel;
        public float IntelAgeSeconds;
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

        /// <summary>The grid square the focus sits in, empty when unknown.</summary>
        public string Square = string.Empty;

        /// <summary>Age in seconds of the freshest contact known in that square, float.MaxValue when none.</summary>
        public float IntelAgeSeconds = float.MaxValue;

        public List<FactorRow> Factors = new List<FactorRow>();

        /// <summary>The tasks set to reach this focus, most important first, at most three.</summary>
        public List<Subtask> Subtasks = new List<Subtask>();

        /// <summary>The pre-strategic preparations, most important first, at most five; empty once the strategic threshold is reached.</summary>
        public List<PrepTask> Preparation = new List<PrepTask>();

        /// <summary>Where the war stands on escalation, as read this evaluation.</summary>
        public EscalationInput Escalation;

        /// <summary>The faction's grand plan the focus follows, or null when there is nothing to plan.</summary>
        public CommanderPlan Plan;
    }

    /// <summary>The model's answer for one evaluation: the focus, whether it changed, and the ranking it came from.</summary>
    public sealed class FocusDecision
    {
        public Focus Focus;
        public CommanderPlan Plan;
        public bool Changed;
        public List<FocusCandidate> Ranked = new List<FocusCandidate>();
    }
}
