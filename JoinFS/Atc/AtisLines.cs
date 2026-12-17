using System.Linq;
using System.Text;

namespace JoinFS
{
    /// <summary>
    /// The lines of an ATIS text (docs/ATC/atis-plan.md D6, D8): without control characters, joined with <c>\n</c>, whole
    /// lines only, at most <see cref="AtcGateway.MaxAtisTextBytes"/> bytes of UTF-8. The capture builds the local text with
    /// it, and the ATIS table passes a peer's text through it.
    /// </summary>
    sealed class AtisLines
    {
        readonly StringBuilder text = new();
        int bytes;

        /// <summary>The lines kept, empty ones included.</summary>
        public int Count { get; private set; }

        /// <summary>A line did not fit: it and every later one are left out.</summary>
        public bool Cut { get; private set; }

        /// <summary>No character was kept.</summary>
        public bool IsEmpty => text.Length == 0;

        public void Add(string line)
        {
            string clean = line.Any(char.IsControl) ? new string(line.Where(c => !char.IsControl(c)).ToArray()) : line;
            int size = Encoding.UTF8.GetByteCount(clean) + (Count > 0 ? 1 : 0);
            Cut |= bytes + size > AtcGateway.MaxAtisTextBytes;
            if (Cut) return;
            if (Count > 0) text.Append('\n');
            text.Append(clean);
            bytes += size;
            Count++;
        }

        public void Clear()
        {
            text.Clear();
            bytes = 0;
            Count = 0;
            Cut = false;
        }

        public override string ToString() => text.ToString();

        /// <summary>A whole text from elsewhere, held to the same rules.</summary>
        public static string Clean(string whole)
        {
            var lines = new AtisLines();
            foreach (string line in (whole ?? "").Split('\n')) lines.Add(line);
            return lines.ToString();
        }
    }
}
