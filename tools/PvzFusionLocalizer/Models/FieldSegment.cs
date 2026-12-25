using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace PvzFusionLocalizer.Models;

/// <summary>
/// Controls how Unity rich-text tags are displayed in Zen Mode reference panels.
/// </summary>
public enum ZenTagDisplayMode
{
    Show,
    Dim,
    Hide
}

/// <summary>
/// Layout constants used to measure Almanac card text for overflow detection.
/// Overflow uses a relative baseline by default (target rendered lines vs English rendered lines).
/// Absolute max heights are only enforced when explicitly configured (&gt; 0).
/// </summary>
public static class AlmanacCardMetrics
{
    /// <summary>Card outer width at 100% scale (logical px).</summary>
    public const double CardWidth = 420.0;

    /// <summary>Inner scrollable text area width at 100% scale (CardWidth minus outer/inner padding and borders).</summary>
    public const double TextAreaWidth = 360.0;

    /// <summary>Font size used by the Info and Introduce preview blocks at 100% scale.</summary>
    public const double BodyFontSize = 13.0;

    /// <summary>Font size used by the Name preview title at 100% scale.</summary>
    public const double TitleFontSize = 18.0;

    /// <summary>Default line height used when converting rendered pixel height to approximate line counts (13px * 1.46).</summary>
    public const double ApproxLineHeight = 19.0;

    /// <summary>Minimum pixel excess before reporting a line overflow (avoids sub-pixel rounding jitter).</summary>
    public const double OverflowTolerancePx = 2.0;

    /// <summary>Optional absolute height limit (px) for the inner text area. 0 = unset (disabled).</summary>
    public const double DefaultAbsoluteTextAreaMaxHeight = 0.0;
}

/// <summary>
/// Represents a single named section (e.g. [Name], [Info], [Introduce]) inside a structured localization string.
/// </summary>
public sealed record FieldSegment(string Name, string Text)
{
    private static readonly Regex MarkerLineRegex = new(
        @"^\[(?<name>Name|Info|Introduce|[A-Za-z][A-Za-z0-9_ ]*)\]\r?$",
        RegexOptions.Multiline | RegexOptions.Compiled);

    public static readonly string[] CanonicalAlmanacOrder = { "Name", "Info", "Introduce" };

    /// <summary>
    /// Returns true if the string contains at least one recognized structured field marker on its own line.
    /// </summary>
    public static bool HasFieldMarkers(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return MarkerLineRegex.IsMatch(text);
    }

    /// <summary>
    /// Parses a structured string into ordered <see cref="FieldSegment"/> items using the same marker and newline
    /// conventions as <see cref="TranslationEntry.ParseCombinedAlmanac"/>.
    /// Preserves any extra markers if present.
    /// </summary>
    public static IReadOnlyList<FieldSegment> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<FieldSegment>();

        var matches = MarkerLineRegex.Matches(text);
        if (matches.Count == 0) return Array.Empty<FieldSegment>();

        var result = new List<FieldSegment>(matches.Count);
        for (int i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            string name = m.Groups["name"].Value;
            int contentStart = m.Index + m.Length;
            if (contentStart < text.Length && text[contentStart] == '\n') contentStart++;

            int contentEnd = (i + 1 < matches.Count) ? matches[i + 1].Index : text.Length;
            if (i + 1 < matches.Count)
            {
                // Strip the separator blank line(s) between blocks (matches TranslationEntry.ParseCombinedAlmanac)
                while (contentEnd > contentStart && (text[contentEnd - 1] == '\n' || text[contentEnd - 1] == '\r'))
                {
                    contentEnd--;
                }
            }

            string content = contentEnd >= contentStart ? text[contentStart..contentEnd] : string.Empty;
            result.Add(new FieldSegment(name, content));
        }

        return result;
    }

    /// <summary>
    /// Composes ordered <see cref="FieldSegment"/> items back into the combined string format:
    /// <c>[Name]\n...\n\n[Info]\n...\n\n[Introduce]\n...</c>.
    /// </summary>
    public static string Compose(IReadOnlyList<FieldSegment> segments)
    {
        if (segments.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        for (int i = 0; i < segments.Count; i++)
        {
            if (i > 0) sb.Append("\n\n");
            sb.Append('[').Append(segments[i].Name).Append("]\n");
            sb.Append(segments[i].Text);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Returns the union of all field names present in source, English, and target, ordered canonically
    /// (Name, Info, Introduce first, then any extra fields in first-seen order).
    /// </summary>
    public static IReadOnlyList<string> GetOrderedFieldNames(
        IReadOnlyList<FieldSegment> source,
        IReadOnlyList<FieldSegment> english,
        IReadOnlyList<FieldSegment> target)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<string>();

        bool AnyHas(string name) =>
            source.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            || english.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            || target.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        foreach (var canon in CanonicalAlmanacOrder)
        {
            if (AnyHas(canon) && seen.Add(canon))
            {
                ordered.Add(canon);
            }
        }

        foreach (var seg in source.Concat(english).Concat(target))
        {
            if (seen.Add(seg.Name))
            {
                ordered.Add(seg.Name);
            }
        }

        return ordered;
    }

    /// <summary>
    /// Returns a human-friendly sentence-case field label for display in Zen Mode Field Cards.
    /// </summary>
    public static string GetFieldDisplayLabel(string fieldName) => fieldName switch
    {
        "Name" => "Name",
        "Info" => "Info · stats & summary",
        "Introduce" => "Introduce · flavor text",
        _ => fieldName
    };

    /// <summary>
    /// Central per-field-type setting indicating whether the field supports rich-text tags.
    /// Plain-text fields (Name) return false so the formatting toolbar is hidden.
    /// </summary>
    public static bool SupportsRichText(string fieldName) =>
        !fieldName.Equals("Name", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Checks byte-for-byte round-trip fidelity (Parse -> Compose) for every structured entry.
    /// Returns a list of (Key, Reason) for any entry that fails to round-trip identically.
    /// </summary>
    public static IReadOnlyList<(string Key, string Reason)> ValidateRoundTrip(IEnumerable<TranslationEntry> entries)
    {
        var failures = new List<(string Key, string Reason)>();
        foreach (var entry in entries)
        {
            var tgt = entry.OriginalTargetText;
            if (!entry.IsCombinedAlmanac && !HasFieldMarkers(tgt)) continue;
            if (string.IsNullOrEmpty(tgt)) continue;

            var parsed = Parse(tgt);
            if (parsed.Count == 0)
            {
                failures.Add((entry.Key, "No field markers parsed from non-empty structured entry."));
                continue;
            }

            var recomposed = Compose(parsed);
            if (!string.Equals(tgt, recomposed, StringComparison.Ordinal))
            {
                int diffIdx = FindFirstDiff(tgt, recomposed);
                failures.Add((entry.Key, $"Mismatch at char {diffIdx} (orig len {tgt.Length}, recomposed len {recomposed.Length})."));
            }
        }

        if (failures.Count > 0)
        {
            Debug.WriteLine($"[FieldSegment RoundTrip] {failures.Count} failure(s):");
            foreach (var (key, reason) in failures)
            {
                Debug.WriteLine($"  - {key}: {reason}");
            }
        }
        else
        {
            Debug.WriteLine("[FieldSegment RoundTrip] All structured entries round-tripped cleanly.");
        }

        return failures;
    }

    private static int FindFirstDiff(string a, string b)
    {
        int len = Math.Min(a.Length, b.Length);
        for (int i = 0; i < len; i++)
        {
            if (a[i] != b[i]) return i;
        }
        return len;
    }
}
