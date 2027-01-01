using System.Text.Json;
using System.Text.RegularExpressions;

namespace TranslationLiteRuntimeText.Core;

/// <summary>
/// Pure C# matching engine with zero Unity/loader dependencies.
/// Pipeline: fast-path gate -> exact O(1) lookup -> compiled 1-based regex -> literal replace -> bounded cache.
/// </summary>
public sealed class RuntimeTextMatcher
{
    private const int MaxCacheEntries = 2048;

    private readonly Dictionary<string, string> _exact;
    private readonly KeyValuePair<string, string>[] _replacements;
    private readonly CompiledRegexRule[] _regexRules;
    private readonly string[] _excludeObjectSubstrings;
    private readonly char[] _replaceFirstChars;

    private readonly object _cacheLock = new();
    private readonly Dictionary<string, string?> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _cacheOrder = new();

    public string Locale { get; }
    public int RuleCount => _exact.Count + _replacements.Length + _regexRules.Length;

    private readonly record struct CompiledRegexRule(Regex Pattern, string Replacement);

    public RuntimeTextMatcher(
        string locale,
        Dictionary<string, string> exact,
        Dictionary<string, string> replace,
        IEnumerable<CompiledRegexRuleInfo> regexRules,
        IEnumerable<string> excludeObjects,
        Action<string>? warn = null)
    {
        Locale = locale;
        _exact = new Dictionary<string, string>(exact, StringComparer.Ordinal);

        // Longest token first so specific concatenations win over substrings.
        _replacements = replace
            .Where(kv => !string.IsNullOrEmpty(kv.Key))
            .OrderByDescending(kv => kv.Key.Length)
            .ToArray();

        _replaceFirstChars = _replacements
            .Select(kv => kv.Key[0])
            .Distinct()
            .ToArray();

        var compiled = new List<CompiledRegexRule>();
        foreach (var rule in regexRules)
        {
            if (string.IsNullOrEmpty(rule.Pattern))
                continue;
            try
            {
                var rx = new Regex(rule.Pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
                compiled.Add(new CompiledRegexRule(rx, rule.Replacement));
            }
            catch (ArgumentException ex)
            {
                warn?.Invoke($"Skipping invalid regex '{rule.Pattern}': {ex.Message}");
            }
        }
        _regexRules = compiled.ToArray();

        _excludeObjectSubstrings = excludeObjects
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToArray();
    }

    public readonly record struct CompiledRegexRuleInfo(string Pattern, string Replacement);

    public static RuntimeTextMatcher? FromJson(string json, Action<string>? warn = null)
    {
        try
        {
            var cfg = JsonSerializer.Deserialize<RuntimeTextConfig>(json);
            if (cfg is null)
            {
                warn?.Invoke("Runtime text JSON deserialized to null.");
                return null;
            }

            var regexInfos = cfg.Regex.Select(r => new CompiledRegexRuleInfo(r.Pattern, r.Replacement));
            return new RuntimeTextMatcher(
                cfg.Locale,
                cfg.Exact,
                cfg.Replace,
                regexInfos,
                cfg.ExcludeObjects,
                warn);
        }
        catch (JsonException ex)
        {
            warn?.Invoke($"Failed to parse runtime text JSON: {ex.Message}");
            return null;
        }
    }

    public bool IsExcludedObjectName(string? objectName)
    {
        if (string.IsNullOrEmpty(objectName) || _excludeObjectSubstrings.Length == 0)
            return false;

        foreach (var token in _excludeObjectSubstrings)
        {
            if (objectName.Contains(token, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Returns the translated string if a rule matched, or null when no change is needed.
    /// </summary>
    public string? TryTranslate(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return null;

        // O(1) exact lookup first (covers protected Chinese keys directly).
        if (_exact.TryGetValue(input, out var exactHit))
            return string.Equals(exactHit, input, StringComparison.Ordinal) ? null : exactHit;

        // Fast-path gate: skip strings with no CJK characters and no replacement trigger char.
        if (!ContainsCjk(input) && !ContainsAnyChar(input, _replaceFirstChars))
            return null;

        lock (_cacheLock)
        {
            if (_cache.TryGetValue(input, out var cached))
                return cached;
        }

        string current = input;
        bool changed = false;

        // 1-based capture group regex replacement ({1}, {2}, ...).
        foreach (var rule in _regexRules)
        {
            try
            {
                var updated = rule.Pattern.Replace(current, match => RenderOneBasedTemplate(rule.Replacement, match));
                if (!string.Equals(updated, current, StringComparison.Ordinal))
                {
                    current = updated;
                    changed = true;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                // Keep text untouched on pathological input.
            }
        }

        // Literal substring token replacements (e.g., CherryDamage -> Cherry Damage).
        if (_replacements.Length > 0)
        {
            foreach (var (from, to) in _replacements)
            {
                if (current.Contains(from, StringComparison.Ordinal))
                {
                    current = current.Replace(from, to, StringComparison.Ordinal);
                    changed = true;
                }
            }
        }

        string? result = changed ? current : null;
        CacheResult(input, result);
        return result;
    }

    private void CacheResult(string key, string? value)
    {
        lock (_cacheLock)
        {
            if (_cache.ContainsKey(key))
                return;

            if (_cache.Count >= MaxCacheEntries)
            {
                var oldest = _cacheOrder.Dequeue();
                _cache.Remove(oldest);
            }

            _cache[key] = value;
            _cacheOrder.Enqueue(key);
        }
    }

    private static string RenderOneBasedTemplate(string template, Match match)
    {
        if (!template.Contains('{', StringComparison.Ordinal))
            return template;

        return Regex.Replace(template, @"\{([1-9]\d*)\}", g =>
        {
            if (int.TryParse(g.Groups[1].Value, out int index) && index < match.Groups.Count)
                return match.Groups[index].Value;
            return g.Value;
        });
    }

    private static bool ContainsCjk(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if ((c >= '\u4E00' && c <= '\u9FFF') ||
                (c >= '\u3400' && c <= '\u4DBF') ||
                (c >= '\u3000' && c <= '\u303F') ||
                (c >= '\uFF00' && c <= '\uFFEF'))
                return true;
        }
        return false;
    }

    private static bool ContainsAnyChar(string value, char[] targets)
    {
        if (targets.Length == 0)
            return false;
        return value.IndexOfAny(targets) >= 0;
    }
}
