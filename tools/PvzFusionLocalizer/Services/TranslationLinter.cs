using System.Text.RegularExpressions;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Services;

public sealed record LintSpan(int Start, int Length, string Message);

public sealed record TagQuickFix(string Label, int Start, int Length, string Replacement);

public sealed record TagPairSpan(
    string TagName,
    int OpenStart,
    int OpenLength,
    int CloseStart,
    int CloseLength,
    string ColorArg,
    int ArgStart,
    int ArgLength,
    int PairIndex);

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

    public static TagQuickFix? FindTagQuickFix(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;

        var tokens = new List<(bool IsClose, string Tag, int Index, int Length)>();
        foreach (Match m in OpenTagRegex().Matches(text))
        {
            var tag = m.Groups[1].Value.ToLowerInvariant();
            if (tag is "size" or "color" or "b" or "i" or "u")
                tokens.Add((false, tag, m.Index, m.Length));
        }
        foreach (Match m in CloseTagRegex().Matches(text))
        {
            var tag = m.Groups[1].Value.ToLowerInvariant();
            if (tag is "size" or "color" or "b" or "i" or "u")
                tokens.Add((true, tag, m.Index, m.Length));
        }
        tokens.Sort((a, b) => a.Index.CompareTo(b.Index));

        var stack = new Stack<(string Tag, int Index, int Length)>();
        foreach (var tok in tokens)
        {
            if (!tok.IsClose)
            {
                stack.Push((tok.Tag, tok.Index, tok.Length));
                continue;
            }

            if (stack.Any(s => s.Tag == tok.Tag))
            {
                while (stack.Count > 0)
                {
                    var popped = stack.Pop();
                    if (popped.Tag == tok.Tag) break;
                }
            }
            else
            {
                return new TagQuickFix($"Remove stray </{tok.Tag}>", tok.Index, tok.Length, string.Empty);
            }
        }

        if (stack.Count > 0)
        {
            var unclosed = stack.Pop();
            return new TagQuickFix($"Add missing </{unclosed.Tag}>", text.Length, 0, $"</{unclosed.Tag}>");
        }

        return null;
    }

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

    [GeneratedRegex(@"[\u4e00-\u9fff\u3400-\u4dbf]+")]
    private static partial Regex CjkRunRegex();

    public static IReadOnlyList<LintSpan> GetSpans(string? text, string? sourceChinese, string key, TableKind kind, string localeCode, bool isProtected = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Array.Empty<LintSpan>();
        }

        var src = sourceChinese ?? string.Empty;
        if (isProtected)
        {
            return text != src
                ? new[] { new LintSpan(0, text.Length, "Protected enum identifier: must remain identical to source.") }
                : Array.Empty<LintSpan>();
        }

        var spans = new List<LintSpan>();

        if (kind == TableKind.RegexDict)
        {
            try
            {
                var rx = new Regex(key);
                int groupCount = rx.GetGroupNumbers().Length - 1;
                foreach (Match m in FormatBraceRegex().Matches(text))
                {
                    int idx = int.Parse(m.Groups[1].Value);
                    if (idx == 0)
                        spans.Add(new LintSpan(m.Index, m.Length, "Regex replacement must use 1-based {1}, not {0}."));
                    else if (idx > groupCount)
                        spans.Add(new LintSpan(m.Index, m.Length, $"Group {{{idx}}} exceeds regex capture count ({groupCount})."));
                }
                foreach (Match m in DollarGroupRegex().Matches(text))
                {
                    int idx = int.Parse(m.Groups[1].Value);
                    if (idx == 0)
                        spans.Add(new LintSpan(m.Index, m.Length, "Regex replacement must use 1-based $1, not $0."));
                    else if (idx > groupCount)
                        spans.Add(new LintSpan(m.Index, m.Length, $"Group ${idx} exceeds regex capture count ({groupCount})."));
                }
            }
            catch (ArgumentException) { }
        }
        else
        {
            var srcArgs = FormatBraceRegex().Matches(src).Select(m => m.Groups[1].Value).ToHashSet();
            foreach (Match m in FormatBraceRegex().Matches(text))
            {
                if (!srcArgs.Contains(m.Groups[1].Value))
                {
                    spans.Add(new LintSpan(m.Index, m.Length, $"Unexpected placeholder {m.Value} not in source."));
                }
            }
        }

        var srcOpen = OpenTagRegex().Matches(src)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .Where(t => t is not ("align" or "alpha"))
            .ToList();
        var srcClose = CloseTagRegex().Matches(src)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .Where(t => t is not ("align" or "alpha"))
            .ToList();

        var events = new List<(int Index, int Length, string Tag, bool IsOpen)>();
        foreach (Match m in OpenTagRegex().Matches(text))
        {
            var tag = m.Groups[1].Value.ToLowerInvariant();
            if (tag is not ("align" or "alpha"))
                events.Add((m.Index, m.Length, tag, true));
        }
        foreach (Match m in CloseTagRegex().Matches(text))
        {
            var tag = m.Groups[1].Value.ToLowerInvariant();
            if (tag is not ("align" or "alpha"))
                events.Add((m.Index, m.Length, tag, false));
        }
        events.Sort((a, b) => a.Index.CompareTo(b.Index));

        var tagsToCheck = kind == TableKind.RegexDict
            ? new[] { "size" }
            : new[] { "size", "color", "b", "i", "u" };

        foreach (var tag in tagsToCheck)
        {
            int o = events.Count(e => e.Tag == tag && e.IsOpen);
            int c = events.Count(e => e.Tag == tag && !e.IsOpen);
            int srcDelta = srcOpen.Count(t => t == tag) - srcClose.Count(t => t == tag);
            if (tag == "size")
            {
                if (!(c > o && (o - c) != srcDelta)) continue;
            }
            else if (o == c || (o - c) == srcDelta)
            {
                continue;
            }

            var stack = new Stack<(int Index, int Length)>();
            foreach (var ev in events)
            {
                if (ev.Tag != tag) continue;
                if (ev.IsOpen)
                {
                    stack.Push((ev.Index, ev.Length));
                }
                else if (stack.Count > 0)
                {
                    stack.Pop();
                }
                else
                {
                    spans.Add(new LintSpan(ev.Index, ev.Length, $"Unmatched </{tag}> tag."));
                }
            }

            if (tag != "size")
            {
                while (stack.Count > 0)
                {
                    var unclosed = stack.Pop();
                    spans.Add(new LintSpan(unclosed.Index, unclosed.Length, $"Unclosed <{tag}> tag."));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(localeCode)
            && !IsCjkLocale(localeCode)
            && text != src)
        {
            foreach (Match m in CjkRunRegex().Matches(text))
            {
                spans.Add(new LintSpan(m.Index, m.Length, "Contains remaining CJK characters."));
            }
        }

        return spans;
    }

    public static IReadOnlyList<TagPairSpan> GetMatchedTagPairs(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Array.Empty<TagPairSpan>();
        }

        var events = new List<(int Index, int Length, string Tag, string Arg, int ArgStart, int ArgLength, bool IsOpen)>();
        foreach (Match m in OpenTagRegex().Matches(text))
        {
            var tag = m.Groups[1].Value.ToLowerInvariant();
            string arg = string.Empty;
            int argStart = 0, argLen = 0;
            int eqIdx = m.Value.IndexOf('=');
            if (eqIdx >= 0 && m.Length > eqIdx + 2)
            {
                arg = m.Value[(eqIdx + 1)..^1].Trim();
                argStart = m.Index + eqIdx + 1;
                argLen = m.Length - eqIdx - 2;
            }
            events.Add((m.Index, m.Length, tag, arg, argStart, argLen, true));
        }
        foreach (Match m in CloseTagRegex().Matches(text))
        {
            var tag = m.Groups[1].Value.ToLowerInvariant();
            events.Add((m.Index, m.Length, tag, string.Empty, 0, 0, false));
        }
        if (events.Count == 0)
        {
            return Array.Empty<TagPairSpan>();
        }
        events.Sort((a, b) => a.Index.CompareTo(b.Index));

        var stacks = new Dictionary<string, Stack<(int Index, int Length, string Arg, int ArgStart, int ArgLength)>>(StringComparer.Ordinal);
        var pairs = new List<TagPairSpan>();
        int pairIdx = 0;

        foreach (var ev in events)
        {
            if (ev.IsOpen)
            {
                if (!stacks.TryGetValue(ev.Tag, out var st))
                {
                    st = new Stack<(int, int, string, int, int)>();
                    stacks[ev.Tag] = st;
                }
                st.Push((ev.Index, ev.Length, ev.Arg, ev.ArgStart, ev.ArgLength));
            }
            else if (stacks.TryGetValue(ev.Tag, out var st) && st.Count > 0)
            {
                var open = st.Pop();
                pairs.Add(new TagPairSpan(ev.Tag, open.Index, open.Length, ev.Index, ev.Length, open.Arg, open.ArgStart, open.ArgLength, pairIdx++));
            }
        }

        // Also include unclosed <color=...> tags so color text/picker still work
        if (stacks.TryGetValue("color", out var colorStack))
        {
            while (colorStack.Count > 0)
            {
                var open = colorStack.Pop();
                pairs.Add(new TagPairSpan("color", open.Index, open.Length, -1, 0, open.Arg, open.ArgStart, open.ArgLength, pairIdx++));
            }
        }

        return pairs;
    }
}
