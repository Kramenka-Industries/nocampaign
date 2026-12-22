// The weights and limits the focus model scores with. Plain fields with defaults; the config copies its
// values in. See docs/SLICE-01-FOCUS.md section 1.
namespace NoCampaign.Commander
{
    public sealed class CommanderTuning
    {
        /// <summary>Minimum time the grand plan holds before it may be reviewed and replaced, in seconds (20 minutes).</summary>
        public float PlanSeconds = 1200f;

        /// <summary>
        /// Grace period at the start of a mission, in seconds of mission time (5 minutes): the commander neither
        /// plans nor commands before it, so the battlefield can develop first.
        /// </summary>
        public float GraceSeconds = 300f;

        /// <summary>True while the mission is younger than the grace period: the commander holds (no plan, no
        /// focus, no subtasks, no preparations, no chat, no sync, no AI bias).</summary>
        public bool InGrace(float missionTimeSeconds)
        {
            return GraceSeconds > 0f && missionTimeSeconds < GraceSeconds;
        }

        /// <summary>Radius the ring shows when an objective has none of its own, in metres.</summary>
        public float DefaultRadius = 4000f;

        /// <summary>Enemy contacts closer than this add urgency and pressure, in metres.</summary>
        public float AlertRadius = 8000f;

        /// <summary>Distance at which the distance decay factor halves, in metres.</summary>
        public float DistanceFalloff = 60000f;

        /// <summary>Largest urgency bonus enemy presence can add.</summary>
        public float UrgencyCap = 1.5f;

        /// <summary>Lowest feasibility factor, so an empty air wing still leaves an objective viable.</summary>
        public float FeasibilityFloor = 0.5f;

        /// <summary>Highest urgency factor.</summary>
        public float UrgencyCeiling = 2.5f;

        /// <summary>Highest feasibility factor.</summary>
        public float FeasibilityCeiling = 1.5f;

        /// <summary>Smallest radius a subtask marker shows, in metres.</summary>
        public float MinSubtaskRadius = 1200f;

        /// <summary>Largest radius a subtask marker shows, in metres.</summary>
        public float MaxSubtaskRadius = 5000f;

        /// <summary>Radius of a defensive air-screen task, in metres.</summary>
        public float ScreenRadius = 6000f;

        /// <summary>How far from the focus or our own troops an air-defence or ground contact can be tasked, in metres.</summary>
        public float SubtaskSearchRadius = 12000f;

        /// <summary>Age at which intel counts as fully trusted, in seconds.</summary>
        public float FreshIntelSeconds = 300f;

        /// <summary>Age past which intel is worthless: no attack is tasked on it, a scout is sent instead (30 minutes).</summary>
        public float MaxIntelAgeSeconds = 1800f;

        /// <summary>Radius of a scout task on a grid square, in metres.</summary>
        public float ScoutRadius = 1500f;

        /// <summary>
        /// How much to trust an area's intel in the focus score: 1 for fresh information, falling to
        /// <see cref="IntelFloor"/> by <see cref="MaxIntelAgeSeconds"/>. Unknown intel reads the floor.
        /// </summary>
        public float IntelFloor = 0.5f;

        /// <summary>Radius within which one of our air-defence units is taken to cover a key location, in metres.</summary>
        public float AirDefenceCoverRadius = 25000f;

        /// <summary>Radius of the ring drawn for an air-defence preparation, in metres.</summary>
        public float AirDefenceRadius = 10000f;

        /// <summary>How much the approach of the strategic threshold boosts preparation task scores (0 to 1).</summary>
        public float EscalationBoost = 0.5f;

        /// <summary>
        /// How long after the strategic threshold a TBM launcher is taken to have spent its missiles, in seconds
        /// (5 minutes). It stays a target, just a less important one.
        /// </summary>
        public float TbmSpentAfterSeconds = 300f;

        /// <summary>Score of a spent TBM launcher preparation (down from the armed 0.95).</summary>
        public float TbmSpentScore = 0.6f;

        /// <summary>Intel trust for a contact age in seconds; float.MaxValue (nothing known) gives the floor.</summary>
        public float IntelFactor(float ageSeconds)
        {
            if (ageSeconds <= FreshIntelSeconds) return 1f;
            if (ageSeconds >= MaxIntelAgeSeconds || float.IsNaN(ageSeconds)) return IntelFloor;
            float span = MaxIntelAgeSeconds - FreshIntelSeconds;
            if (span <= 0f) return IntelFloor;
            float t = (ageSeconds - FreshIntelSeconds) / span;
            return 1f - (1f - IntelFloor) * t;
        }

        /// <summary>Value of an objective of the given type; 0 or below excludes it from the focus.</summary>
        public float ObjectiveWeight(int objectiveType)
        {
            switch (objectiveType)
            {
                case CommanderObjectiveTypes.CaptureAirbase: return 1.0f;
                case CommanderObjectiveTypes.DestroyUnits: return 0.9f;
                case CommanderObjectiveTypes.ReachUnits: return 0.7f;
                case CommanderObjectiveTypes.ReachWaypoints: return 0.6f;
                case CommanderObjectiveTypes.SpotUnit: return 0.5f;
                default: return 0f;
            }
        }
    }
}
