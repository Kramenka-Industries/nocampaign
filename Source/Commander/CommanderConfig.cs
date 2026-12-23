using BepInEx.Configuration;

// Settings for the commander slice. Defaults are the ones documented in docs/SLICE-01-FOCUS.md section 10.
namespace NoCampaign.Commander
{
    /// <summary>BepInEx config entries for the AI commander.</summary>
    internal sealed class CommanderConfig
    {
        private const string Section = "Commander";

        public readonly ConfigEntry<bool> Enabled;
        public readonly ConfigEntry<float> AiTargetBias;
        public readonly ConfigEntry<bool> AnnounceInChat;
        public readonly ConfigEntry<bool> SyncFocus;
        public readonly ConfigEntry<bool> ShowOnMap;
        public readonly ConfigEntry<bool> HudCallout;
        public readonly ConfigEntry<bool> DebugView;
        public readonly ConfigEntry<float> PlanMinutes;
        public readonly ConfigEntry<float> GraceMinutes;
        public readonly ConfigEntry<bool> SpawnWeighting;
        public readonly ConfigEntry<bool> DebugLog;

        public CommanderConfig(ConfigFile config)
        {
            Enabled = config.Bind(Section, "Enabled", true,
                "Run the AI commander: pick a priority focus, bias AI targeting toward it and tell players what it is.");
            AiTargetBias = config.Bind(Section, "AI target bias", 0.6f,
                "How strongly AI targets prefer the focus area, 0 to 1. 0 turns the AI targeting change off.");
            AnnounceInChat = config.Bind(Section, "Announce in chat", true,
                "Announce each focus change in server chat (every player sees this).");
            SyncFocus = config.Bind(Section, "Sync focus", true,
                "Send the focus to clients that run this mod, over the game's own connection.");
            ShowOnMap = config.Bind(Section, "Show on map", true,
                "Draw the focus ring and label on the map and minimap.");
            HudCallout = config.Bind(Section, "HUD callout", true,
                "Show the focus as a label in the 3D HUD, pinned over the focus point (per client).");
            DebugView = config.Bind(Section, "Debug view", false,
                "Show a small on-screen list of the commander's state and ranked candidates (per client).");
            PlanMinutes = config.Bind(Section, "Plan minutes", 20f,
                "How long the grand plan (which objective to take first, the attack line, the base held) is kept before review.");
            GraceMinutes = config.Bind(Section, "Grace minutes", 5f,
                "Mission time before the commander first plans and commands, so the battlefield develops first. 0 turns the grace period off.");
            SpawnWeighting = config.Bind(Section, "Spawn weighting", true,
                "Let the commander's plan steer the faction's own AI aircraft deployments (base order and airframe fit).");
            DebugLog = config.Bind(Section, "Debug logging", false,
                "Log candidate scoring and the AI targets the commander swapped.");
        }

        /// <summary>The model's tuning with the configured plan length and grace period.</summary>
        public CommanderTuning Tuning()
        {
            var tuning = new CommanderTuning();
            float minutes = PlanMinutes.Value;
            if (minutes >= 0f) tuning.PlanSeconds = minutes * 60f;
            float grace = GraceMinutes.Value;
            if (grace >= 0f) tuning.GraceSeconds = grace * 60f;
            return tuning;
        }

        /// <summary>The configured grace period in seconds (0 when off). Cheap enough for the per-frame tick.</summary>
        public float GraceSeconds()
        {
            float minutes = GraceMinutes.Value;
            return minutes > 0f ? minutes * 60f : 0f;
        }

        public float Bias()
        {
            float bias = AiTargetBias.Value;
            if (bias < 0f) return 0f;
            if (bias > 1f) return 1f;
            return bias;
        }
    }
}
