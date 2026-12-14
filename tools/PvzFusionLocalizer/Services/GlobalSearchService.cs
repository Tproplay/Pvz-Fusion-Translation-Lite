using System.Text;
using System.Text.RegularExpressions;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Services;

public sealed record TableMatchCount(TableDescriptor Table, int Count);

public sealed record GlobalSearchMatch(TableDescriptor Table, TranslationEntry Entry, bool HasTargetMatch);

public sealed record GlobalSearchBatch(
    List<GlobalSearchMatch> AllMatches,
    List<GlobalSearchResult> DisplayedResults,
    List<TableMatchCount> TableCounts,
    int TotalMatches,
    bool IsTruncated,
    string? Error);

/// <summary>
/// Off-UI-thread cross-table search, fair per-table display capping,
/// regex validation with 2-second match timeout, and safe target-only replacement.
/// </summary>
public static class GlobalSearchService
{
    public const int DisplayCap = 500;
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    public static Regex? TryBuildRegex(string pattern, bool caseSensitive, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(pattern)) return null;
        try
        {
            var opts = caseSensitive
                ? RegexOptions.Compiled
                : RegexOptions.IgnoreCase | RegexOptions.Compiled;
            return new Regex(pattern, opts, RegexTimeout);
        }
        catch (ArgumentException ex)
        {
            error = $"Invalid regex pattern: {ex.Message}";
            return null;
        }
    }

    public static bool ValidateReplacement(string? replacement, bool useRegex, out string? error)
    {
        error = null;
        if (!useRegex || string.IsNullOrEmpty(replacement)) return true;

        // Check for unclosed ${group} syntax
        for (int i = 0; i < replacement.Length; i++)
        {
            if (replacement[i] != '$') continue;
            if (i + 1 >= replacement.Length) break;
            char next = replacement[i + 1];
            if (next == '$')
            {
                i++;
                continue;
            }
            if (next == '{')
            {
                int close = replacement.IndexOf('}', i + 2);
                if (close < 0)
                {
                    error = "Invalid regex replacement: unclosed '${' group reference.";
                    return false;
                }
                if (close == i + 2)
                {
                    error = "Invalid regex replacement: empty '${}' group reference.";
                    return false;
                }
                i = close;
            }
        }
        return true;
    }

    public static GlobalSearchBatch Search(
        IReadOnlyList<(TableDescriptor Table, List<TranslationEntry> Entries)> scopedTables,
        string rawQuery,
        SearchScopeField scope,
        bool useRegex,
        bool caseSensitive,
        IReadOnlySet<TranslationEntry> excludedEntries,
        CancellationToken ct)
    {
        var minLen = useRegex ? 1 : 2;
        if (string.IsNullOrEmpty(rawQuery) || rawQuery.Trim().Length < minLen)
        {
            return new GlobalSearchBatch(new(), new(), new(), 0, false, null);
        }

        var query = useRegex ? rawQuery : rawQuery.Trim();
        Regex? rx = null;
        if (useRegex)
        {
            rx = TryBuildRegex(query, caseSensitive, out var rxError);
            if (rxError != null)
            {
                return new GlobalSearchBatch(new(), new(), new(), 0, false, rxError);
            }
        }

        var comp = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var allMatches = new List<GlobalSearchMatch>();
        var perTableMatches = new List<(TableDescriptor Table, List<GlobalSearchMatch> Matches)>();
        var tableCounts = new List<TableMatchCount>();

        try
        {
            foreach (var (table, entries) in scopedTables)
            {
                ct.ThrowIfCancellationRequested();
                List<GlobalSearchMatch>? tableBucket = null;

                foreach (var entry in entries)
                {
                    ct.ThrowIfCancellationRequested();

                    bool hasTargetMatch = rx != null
                        ? rx.IsMatch(entry.TargetText)
                        : entry.TargetText.Contains(query, comp);

                    bool matched = scope switch
                    {
                        SearchScopeField.Target => hasTargetMatch,
                        SearchScopeField.Source => rx != null
                            ? rx.IsMatch(entry.SourceChinese)
                            : entry.SourceChinese.Contains(query, comp),
                        SearchScopeField.English => rx != null
                            ? rx.IsMatch(entry.EnglishReference)
                            : entry.EnglishReference.Contains(query, comp),
                        _ => hasTargetMatch || (rx != null
                            ? rx.IsMatch(entry.Key) || rx.IsMatch(entry.SourceChinese) || rx.IsMatch(entry.EnglishReference)
                            : entry.Key.Contains(query, comp)
                              || entry.SourceChinese.Contains(query, comp)
                              || entry.EnglishReference.Contains(query, comp))
                    };

                    if (!matched) continue;

                    var m = new GlobalSearchMatch(table, entry, hasTargetMatch);
                    allMatches.Add(m);
                    tableBucket ??= new List<GlobalSearchMatch>();
                    tableBucket.Add(m);
                }

                if (tableBucket is { Count: > 0 })
                {
                    perTableMatches.Add((table, tableBucket));
                    tableCounts.Add(new TableMatchCount(table, tableBucket.Count));
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return new GlobalSearchBatch(
                new(), new(), new(), 0, false,
                "Search timed out after 2s — pattern is too complex (catastrophic backtracking).");
        }

        int totalMatches = allMatches.Count;
        bool isTruncated = totalMatches > DisplayCap;
        var displayed = BuildFairDisplayList(perTableMatches, isTruncated, excludedEntries);

        return new GlobalSearchBatch(allMatches, displayed, tableCounts, totalMatches, isTruncated, null);
    }

    private static List<GlobalSearchResult> BuildFairDisplayList(
        List<(TableDescriptor Table, List<GlobalSearchMatch> Matches)> perTableMatches,
        bool isTruncated,
        IReadOnlySet<TranslationEntry> excludedEntries)
    {
        var results = new List<GlobalSearchResult>(Math.Min(DisplayCap, 256));
        if (perTableMatches.Count == 0) return results;

        if (!isTruncated)
        {
            foreach (var (table, matches) in perTableMatches)
            {
                foreach (var m in matches)
                {
                    results.Add(ToResult(table, m.Entry, m.HasTargetMatch, !excludedEntries.Contains(m.Entry)));
                }
            }
            return results;
        }

        // Fair round-robin / proportional allocation across tables so early tables cannot starve later ones.
        int tableCount = perTableMatches.Count;
        var taken = new int[tableCount];
        int remaining = DisplayCap;

        // Pass 1: guarantee a fair baseline per table
        int baseQuota = Math.Max(1, DisplayCap / tableCount);
        for (int i = 0; i < tableCount && remaining > 0; i++)
        {
            int take = Math.Min(baseQuota, Math.Min(perTableMatches[i].Matches.Count, remaining));
            taken[i] = take;
            remaining -= take;
        }

        // Pass 2: distribute remaining slots proportionally in round-robin chunks
        bool progressed = true;
        while (remaining > 0 && progressed)
        {
            progressed = false;
            for (int i = 0; i < tableCount && remaining > 0; i++)
            {
                if (taken[i] < perTableMatches[i].Matches.Count)
                {
                    taken[i]++;
                    remaining--;
                    progressed = true;
                }
            }
        }

        for (int i = 0; i < tableCount; i++)
        {
            var (table, matches) = perTableMatches[i];
            int count = taken[i];
            for (int j = 0; j < count; j++)
            {
                var m = matches[j];
                results.Add(ToResult(table, m.Entry, m.HasTargetMatch, !excludedEntries.Contains(m.Entry)));
            }
        }

        return results;
    }

    private static GlobalSearchResult ToResult(
        TableDescriptor table,
        TranslationEntry entry,
        bool hasTargetMatch,
        bool isIncluded)
    {
        return new GlobalSearchResult
        {
            Table = table,
            Entry = entry,
            Key = entry.Key,
            SourceText = entry.SourceChinese,
            EnglishText = entry.EnglishReference,
            TargetText = entry.TargetText,
            SourceSnippet = TrimSnippet(entry.SourceChinese),
            EnglishSnippet = TrimSnippet(entry.EnglishReference),
            TargetSnippet = TrimSnippet(entry.TargetText),
            HasTargetMatch = hasTargetMatch,
            IsIncluded = isIncluded
        };
    }

    public static string TrimSnippet(string text, int maxLen = 180)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var flat = text.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
        return flat.Length > maxLen ? flat[..maxLen] + "…" : flat;
    }

    public static string ApplyReplace(
        string input,
        string find,
        string replace,
        bool useRegex,
        bool caseSensitive,
        Regex? compiledRx,
        out int hits)
    {
        hits = 0;
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(find)) return input;

        if (useRegex)
        {
            var rx = compiledRx ?? new Regex(
                find,
                caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase,
                RegexTimeout);
            hits = rx.Matches(input).Count;
            return hits > 0 ? rx.Replace(input, replace) : input;
        }

        var comp = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var sb = new StringBuilder();
        int idx = 0;
        while (true)
        {
            int next = input.IndexOf(find, idx, comp);
            if (next < 0)
            {
                sb.Append(input, idx, input.Length - idx);
                break;
            }
            sb.Append(input, idx, next - idx);
            sb.Append(replace);
            hits++;
            idx = next + find.Length;
        }
        return sb.ToString();
    }

    public static List<(int Start, int Length)> FindMatchRanges(
        string text,
        string query,
        bool useRegex,
        bool caseSensitive)
    {
        var ranges = new List<(int Start, int Length)>();
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query)) return ranges;

        var minLen = useRegex ? 1 : 2;
        var effectiveQuery = useRegex ? query : query.Trim();
        if (effectiveQuery.Length < minLen) return ranges;

        if (useRegex)
        {
            try
            {
                var rx = new Regex(
                    effectiveQuery,
                    caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase,
                    TimeSpan.FromMilliseconds(250));
                foreach (Match m in rx.Matches(text))
                {
                    if (m.Length > 0) ranges.Add((m.Index, m.Length));
                    if (ranges.Count >= 64) break;
                }
            }
            catch
            {
                // Ignore invalid or timed-out regex during highlight rendering
            }
            return ranges;
        }

        var comp = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int idx = 0;
        while (idx < text.Length && ranges.Count < 64)
        {
            int next = text.IndexOf(effectiveQuery, idx, comp);
            if (next < 0) break;
            ranges.Add((next, effectiveQuery.Length));
            idx = next + effectiveQuery.Length;
        }
        return ranges;
    }
}
