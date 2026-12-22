using System.Collections.Generic;

// What the faction knows about a place. The glue fills one GridIntelInput per grid square from the tracking
// database; the model asks how old that knowledge is before trusting it. Unknown (no entry, or no contacts in
// it) reads as float.MaxValue so nothing falls back to a false "fresh" default.
namespace NoCampaign.Commander
{
    public static class CommanderIntel
    {
        /// <summary>Age in seconds of the freshest contact known in <paramref name="square"/>, or float.MaxValue when none.</summary>
        public static float Age(CommanderInputs inputs, string square)
        {
            if (inputs == null || string.IsNullOrEmpty(square) || inputs.Intel == null) return float.MaxValue;
            for (int i = 0; i < inputs.Intel.Count; i++)
            {
                GridIntelInput entry = inputs.Intel[i];
                if (entry == null || entry.Square != square) continue;
                if (entry.Contacts <= 0) return float.MaxValue;
                return entry.AgeSeconds;
            }

            return float.MaxValue;
        }

        /// <summary>Enemy contacts the faction holds in <paramref name="square"/>, any age.</summary>
        public static int Contacts(CommanderInputs inputs, string square)
        {
            if (inputs == null || string.IsNullOrEmpty(square) || inputs.Intel == null) return 0;
            for (int i = 0; i < inputs.Intel.Count; i++)
            {
                GridIntelInput entry = inputs.Intel[i];
                if (entry != null && entry.Square == square) return entry.Contacts;
            }

            return 0;
        }

        /// <summary>True when the square has a contact seen within <paramref name="maxAgeSeconds"/>.</summary>
        public static bool IsFresh(CommanderInputs inputs, string square, float maxAgeSeconds)
        {
            float age = Age(inputs, square);
            return age <= maxAgeSeconds;
        }
    }
}
