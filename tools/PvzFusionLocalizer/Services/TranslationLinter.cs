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

    public static string Validate(TranslationEntry entry, TableKind kind, string localeCode = "")
    {
        if (entry.IsCombinedAlmanac)
        {
            return ValidateCombinedAlmanac(entry, localeCode);
        }

        // Protected keys (shooting_group_names.json): must remain identical to source, skip all other checks including CJK
        if (entry.IsProtected)
        {
            return entry.TargetText != entry.SourceChinese
                ? "Protected enum identifier: must remain identical to source."
                : string.Empty;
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
                warnings.Add($"Placeholder mismatch (source: {{{string.Join(",", srcArgs.Order())}}}, target: {{{string.Join(",", tgtArgs.Order())}}}).");
            }
        }

        var tgtOpen = OpenTagRegex().Matches(entry.TargetText)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .Where(t => t is not ("align" or "alpha"))
            .ToList();
        var tgtClose = CloseTagRegex().Matches(entry.TargetText)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .Where(t => t is not ("align" or "alpha"))
            .ToList();
        var srcOpen = OpenTagRegex().Matches(entry.SourceChinese)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .Where(t => t is not ("align" or "alpha"))
            .ToList();
        var srcClose = CloseTagRegex().Matches(entry.SourceChinese)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .Where(t => t is not ("align" or "alpha"))
            .ToList();

        int szOpen = tgtOpen.Count(t => t == "size");
        int szClose = tgtClose.Count(t => t == "size");
        int srcSzDelta = srcOpen.Count(t => t == "size") - srcClose.Count(t => t == "size");
        if (szClose > szOpen && (szOpen - szClose) != srcSzDelta)
        {
            warnings.Add($"Stray closing </size> tag ({szOpen} open, {szClose} close).");
        }

        if (kind != TableKind.RegexDict)
        {
            foreach (var tag in new[] { "color", "b", "i", "u" })
            {
                int o = tgtOpen.Count(t => t == tag);
                int c = tgtClose.Count(t => t == tag);
                int srcDelta = srcOpen.Count(t => t == tag) - srcClose.Count(t => t == tag);
                if (o != c && (o - c) != srcDelta)
                {
                    warnings.Add($"Unbalanced <{tag}> tags ({o} open, {c} close).");
                }
            }
        }

        // Remaining CJK check: skips protected keys (handled above) and CJK locales (ja, ko, zh-*)
        if (!string.IsNullOrWhiteSpace(localeCode)
            && !IsCjkLocale(localeCode)
            && entry.TargetText != entry.SourceChinese
            && TranslationEntry.ContainsCjk(entry.TargetText))
        {
            warnings.Add("Contains remaining CJK characters.");
        }

        return string.Join(" ", warnings);
    }

    private static string ValidateCombinedAlmanac(TranslationEntry entry, string localeCode)
    {
        if (string.IsNullOrWhiteSpace(entry.TargetText)) return string.Empty;

        var fields = new (string Label, string Src, string Tgt)[]
        {
            ("Name", entry.AlmanacSourceName, entry.AlmanacName),
            ("Info", entry.AlmanacSourceInfo, entry.AlmanacInfo),
            ("Introduce", entry.AlmanacSourceIntroduce, entry.AlmanacIntroduce)
        };

        var parts = new List<string>();
        foreach (var (label, src, tgt) in fields)
        {
            if (string.IsNullOrWhiteSpace(tgt)) continue;
            var tmp = new TranslationEntry
            {
                Key = $"{entry.Key}.{label.ToLowerInvariant()}",
                SourceChinese = src,
                EnglishReference = string.Empty
            };
            tmp.SetTargetSilently(tgt);
            var msg = Validate(tmp, TableKind.AlmanacPlants, localeCode);
            if (!string.IsNullOrEmpty(msg))
            {
                parts.Add($"[{label}] {msg}");
            }
        }
        return string.Join(" ", parts);
    }

    public static bool IsCjkLocale(string localeCode)
    {
        if (string.IsNullOrWhiteSpace(localeCode)) return false;
        var norm = localeCode.Trim();
        return norm.Equals("zh", StringComparison.OrdinalIgnoreCase)
               || norm.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)
               || norm.StartsWith("zh_", StringComparison.OrdinalIgnoreCase)
               || norm.Equals("ja", StringComparison.OrdinalIgnoreCase)
               || norm.StartsWith("ja-", StringComparison.OrdinalIgnoreCase)
               || norm.StartsWith("ja_", StringComparison.OrdinalIgnoreCase)
               || norm.Equals("ko", StringComparison.OrdinalIgnoreCase)
               || norm.StartsWith("ko-", StringComparison.OrdinalIgnoreCase)
               || norm.StartsWith("ko_", StringComparison.OrdinalIgnoreCase);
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
