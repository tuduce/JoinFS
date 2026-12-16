using System.Text.RegularExpressions;

namespace JoinFS
{
    /// <summary>
    /// The aircraft type in SimConnect's ATC MODEL string. MSFS often reports it as a localisation key, for example
    /// <c>TT:ATCCOM.AC_MODEL_BE35.0.text</c> or <c>TT:ATCCOM.AC_MODEL_BE35.0.tts</c>, whose prefix and
    /// <c>.&lt;index&gt;.&lt;variant&gt;</c> ending are not part of the type. Pure: no SimConnect, so every build compiles it.
    /// </summary>
    public static partial class AtcModelText
    {
        /// <summary>The type without the localisation key around it: <c>BE35</c> from <c>TT:ATCCOM.AC_MODEL_BE35.0.tts</c></summary>
        public static string Clean(string atcModel)
        {
            string text = KeyPrefix().Replace(atcModel ?? "", "").Replace("$$:", "").Trim();
            return KeyEnding().Replace(text, "").Trim();
        }

        /// <summary>TT:ATCCOM.AC_MODEL_, TTATCCOM.AC_MODEL , ATCCOM.AC_MODEL_ and the other spellings seen</summary>
        [GeneratedRegex(@"(?:TT:?)?ATCCOM\.AC_MODEL[ _]", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
        private static partial Regex KeyPrefix();

        /// <summary>
        /// .0.text, .0.tts, any index and variant; also a variant cut short by the 32-character field (.0.tex, .0.)
        /// </summary>
        [GeneratedRegex(@"\.\d+\.[A-Za-z]*$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
        private static partial Regex KeyEnding();
    }
}
