using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace JoinFS
{
    /// <summary>
    /// What <c>.atis</c> asks for (docs/ATC/atis-plan.md §4.5): which ATIS stations of the session an argument means, and
    /// which lines of a text are shown.
    /// </summary>
    static class AtisQuery
    {
        /// <summary>The most lines of one text that are shown, so that a peer cannot fill the chat.</summary>
        public const int MaxLines = 30;

        /// <summary>The argument as it is matched and named: trimmed and upper-cased; empty for every station.</summary>
        public static string Normalize(string argument) => (argument ?? "").Trim().ToUpperInvariant();

        /// <summary>An argument without <c>_</c> names an airport, with it one callsign.</summary>
        public static bool IsAirport(string argument) => !argument.Contains('_');

        /// <summary>
        /// The entries that match, in the order given: all without an argument; of an airport <c>&lt;ICAO&gt;_ATIS</c> and
        /// <c>&lt;ICAO&gt;_*_ATIS</c>; otherwise the callsign. Case does not matter.
        /// </summary>
        public static IReadOnlyList<AtcAtisEntry> Find(IReadOnlyList<AtcAtisEntry> atis, string argument)
        {
            string wanted = Normalize(argument);
            if (wanted.Length == 0) return atis;
            bool airport = IsAirport(wanted);
            return atis.Where(entry => airport
                ? entry.Callsign.StartsWith(wanted + "_", StringComparison.OrdinalIgnoreCase) && AtcGateway.IsAtisCallsign(entry.Callsign)
                : entry.Callsign.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>
        /// The lines of a text as they are shown: without format characters (U+202E would turn the line around) and line
        /// separators, and without blank lines. All of them; the caller shows at most <see cref="MaxLines"/>.
        /// </summary>
        public static IReadOnlyList<string> Lines(string text)
        {
            var lines = new List<string>();
            var shown = new StringBuilder();
            foreach (string line in (text ?? "").Split('\n'))
            {
                shown.Clear();
                foreach (Rune rune in line.EnumerateRunes())
                {
                    UnicodeCategory category = Rune.GetUnicodeCategory(rune);
                    if (category is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) continue;
                    shown.Append(rune.ToString());
                }
                string clean = shown.ToString();
                if (!string.IsNullOrWhiteSpace(clean)) lines.Add(clean);
            }
            return lines;
        }
    }
}
