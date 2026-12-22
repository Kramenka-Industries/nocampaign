// String and number guards shared by the focus model and the wire state, so a label or coordinate can never
// be longer, non-ASCII or non-finite than the network and the map text can take.
namespace NoCampaign.Commander
{
    public static class CommanderText
    {
        /// <summary>Printable ASCII only, trimmed, at most <paramref name="max"/> characters. Never null.</summary>
        public static string Clamp(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || max <= 0)
            {
                return string.Empty;
            }

            var builder = new System.Text.StringBuilder(max);
            for (int i = 0; i < text.Length && builder.Length < max; i++)
            {
                char character = text[i];
                char cleaned = character >= ' ' && character <= '~' ? character : '?';
                if (character == '\n' || character == '\r' || character == '\t')
                {
                    cleaned = ' ';
                }

                builder.Append(cleaned);
            }

            return builder.ToString().Trim();
        }

        /// <summary>True when the value is neither NaN nor infinite.</summary>
        public static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        /// <summary>True for the "nothing known" sentinel these models use for an absent age.</summary>
        public static bool IsMax(float value)
        {
            return float.IsPositiveInfinity(value) || value >= float.MaxValue;
        }
    }
}
