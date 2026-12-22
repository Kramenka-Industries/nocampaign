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
        public readonly ConfigEntry<float> HoldSeconds;
        public readonly ConfigEntry<float> SwapMargin;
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
            HoldSeconds = config.Bind(Section, "Hold seconds", 60f,
                "Minimum time a focus holds before a better candidate may replace it.");
            SwapMargin = config.Bind(Section, "Swap margin", 1.25f,
                "How much better a challenger must score than the current focus to replace it.");
            DebugLog = config.Bind(Section, "Debug logging", false,
                "Log candidate scoring and the AI targets the commander swapped.");
        }

        /// <summary>The model's tuning with the configured hold and swap margin.</summary>
        public CommanderTuning Tuning()
        {
            var tuning = new CommanderTuning();
            float hold = HoldSeconds.Value;
            float margin = SwapMargin.Value;
            if (hold >= 0f) tuning.HoldSeconds = hold;
            if (margin >= 1f) tuning.SwapMargin = margin;
            return tuning;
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
