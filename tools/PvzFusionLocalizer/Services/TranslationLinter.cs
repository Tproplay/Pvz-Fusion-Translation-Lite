using System.Text.RegularExpressions;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Services;

public static partial class TranslationLinter
{
    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex FormatBraceRegex();

    [GeneratedRegex(@"\$(\d+)")]
    private static partial Regex DollarGroupRegex();

    [GeneratedRegex(@"<([a-zA-Z]+)(?:=[^>]*)?>")]
    private static partial Regex OpenTagRegex();

    [GeneratedRegex(@"</([a-zA-Z]+)>")]
    private static partial Regex CloseTagRegex();

    public static string Validate(TranslationEntry entry, TableKind kind)
    {
        if (entry.IsProtected && entry.TargetText != entry.SourceChinese)
        {
            return "Protected enum identifier: must remain identical to source.";
        }

        if (string.IsNullOrWhiteSpace(entry.TargetText))
        {
            return string.Empty;
        }

        var warnings = new List<string>();

        if (kind == TableKind.RegexDict)
        {
            ValidateRegexEntry(entry.Key, entry.TargetText, warnings);
        }
        else
        {
            var srcArgs = FormatBraceRegex().Matches(entry.SourceChinese).Select(m => m.Groups[1].Value).ToHashSet();
            var tgtArgs = FormatBraceRegex().Matches(entry.TargetText).Select(m => m.Groups[1].Value).ToHashSet();
            if (!srcArgs.SetEquals(tgtArgs))
            {
                warnings.Add($"Placeholder mismatch (source: {{{string.Join(",", srcArgs.Order())}}}, target: {{{string.Join(",", tgtArgs.Order())}}})");
            }
        }

        var openTags = OpenTagRegex().Matches(entry.TargetText).Select(m => m.Groups[1].Value.ToLowerInvariant()).ToList();
        var closeTags = CloseTagRegex().Matches(entry.TargetText).Select(m => m.Groups[1].Value.ToLowerInvariant()).ToList();
        if (openTags.Count != closeTags.Count)
        {
            warnings.Add($"Unbalanced rich-text tags ({openTags.Count} open, {closeTags.Count} close).");
        }

        return string.Join(" ", warnings);
    }

    private static void ValidateRegexEntry(string pattern, string replacement, List<string> warnings)
    {
        try
        {
            var rx = new Regex(pattern);
            int groupCount = rx.GetGroupNumbers().Length - 1;

            foreach (Match m in FormatBraceRegex().Matches(replacement))
            {
                int idx = int.Parse(m.Groups[1].Value);
                if (idx == 0)
                {
                    warnings.Add("Regex replacement must use 1-based {1}, not {0}.");
                }
                else if (idx > groupCount)
                {
                    warnings.Add($"Group {{{idx}}} exceeds regex capture count ({groupCount}).");
                }
            }

            foreach (Match m in DollarGroupRegex().Matches(replacement))
            {
                int idx = int.Parse(m.Groups[1].Value);
                if (idx == 0)
                {
                    warnings.Add("Regex replacement must use 1-based $1, not $0.");
                }
                else if (idx > groupCount)
                {
                    warnings.Add($"Group ${idx} exceeds regex capture count ({groupCount}).");
                }
            }
        }
        catch (ArgumentException ex)
        {
            warnings.Add($"Invalid regex pattern: {ex.Message}");
        }
    }
}
