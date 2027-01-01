using System.Diagnostics;
using System.Text;

namespace PvzFusionLocalizer.Helpers;

/// <summary>
/// Performs surgical, minimal-diff patching on raw flat JSON object files ({ "key": "value" }).
/// Preserves exact key order, indentation, line endings, trailing newline, and original escape
/// sequences (such as lowercase \u000b) on every untouched entry.
/// </summary>
public static class MinimalJsonPatcher
{
    private readonly record struct PropSpan(string DecodedKey, int ValueStart, int ValueEnd);

    /// <summary>
    /// Patches only the keys present in <paramref name="changedKeyValues"/> inside <paramref name="rawJson"/>.
    /// Returns <c>Changed = false</c> if the input is identical after patching (avoiding pointless disk writes).
    /// Returns <c>Success = false</c> if <paramref name="rawJson"/> is not a valid flat JSON object.
    /// </summary>
    public static (bool Success, bool Changed, string Result) PatchFlatObject(
        string rawJson,
        IReadOnlyDictionary<string, string> changedKeyValues)
    {
        if (changedKeyValues.Count == 0)
        {
            return (true, false, rawJson);
        }

        if (!TryScanFlatObject(rawJson, out var props, out int openBraceIdx, out int closeBraceIdx, out string colonSep))
        {
            return (false, false, rawJson);
        }

        // Detect line ending, indentation, and trailing newline style from the original file
        string nl = rawJson.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string indent = DetectIndent(rawJson, props, openBraceIdx);

        // Map existing decoded keys -> span
        var byKey = new Dictionary<string, PropSpan>(props.Count, StringComparer.Ordinal);
        foreach (var p in props)
        {
            byKey[p.DecodedKey] = p;
        }

        var replacements = new List<(int Start, int End, string Replacement)>();
        var additions = new List<(string Key, string Value)>();

        foreach (var (key, newVal) in changedKeyValues)
        {
            if (byKey.TryGetValue(key, out var span))
            {
                string oldRawToken = rawJson[span.ValueStart..span.ValueEnd];
                string encodedNew = EncodeJsonString(newVal);

                // If the decoded value already matches, leave the raw token untouched (preserves \u000b etc.)
                if (TryDecodeJsonString(oldRawToken, out var oldDecoded)
                    && string.Equals(oldDecoded, newVal, StringComparison.Ordinal))
                {
                    continue;
                }

                replacements.Add((span.ValueStart, span.ValueEnd, encodedNew));
            }
            else
            {
                additions.Add((key, newVal));
            }
        }

        if (replacements.Count == 0 && additions.Count == 0)
        {
            return (true, false, rawJson);
        }

        // Apply value replacements in reverse offset order so earlier offsets stay valid
        var sb = new StringBuilder(rawJson);
        replacements.Sort((a, b) => b.Start.CompareTo(a.Start));
        foreach (var (start, end, replacement) in replacements)
        {
            sb.Remove(start, end - start);
            sb.Insert(start, replacement);
        }

        if (additions.Count > 0)
        {
            // Recompute closing brace index after replacements
            int delta = 0;
            foreach (var (start, end, replacement) in replacements)
            {
                delta += replacement.Length - (end - start);
            }
            int insertCloseIdx = closeBraceIdx + delta;

            // Find last non-whitespace char before '}'
            int prevNonWs = insertCloseIdx - 1;
            while (prevNonWs > openBraceIdx && char.IsWhiteSpace(sb[prevNonWs]))
            {
                prevNonWs--;
            }

            bool hasExistingProps = prevNonWs > openBraceIdx;
            var insertSb = new StringBuilder();
            if (hasExistingProps)
            {
                if (sb[prevNonWs] != ',')
                {
                    sb.Insert(prevNonWs + 1, ',');
                    insertCloseIdx++;
                }
                insertSb.Append(nl);
            }
            else
            {
                insertSb.Append(nl);
            }

            for (int i = 0; i < additions.Count; i++)
            {
                if (i > 0) insertSb.Append(',').Append(nl);
                insertSb.Append(indent)
                        .Append(EncodeJsonString(additions[i].Key))
                        .Append(colonSep)
                        .Append(EncodeJsonString(additions[i].Value));
            }
            insertSb.Append(nl);

            // Replace whitespace directly before '}' cleanly
            int wsStart = prevNonWs + 1;
            if (hasExistingProps && sb[wsStart] == ',') wsStart++;
            sb.Remove(wsStart, insertCloseIdx - wsStart);
            sb.Insert(wsStart, insertSb.ToString());
        }

        return (true, true, sb.ToString());
    }

    /// <summary>
    /// Encodes a string as a JSON literal with non-ASCII chars preserved verbatim (ensure_ascii=False)
    /// and lowercase hex escapes for control chars (\u000b, etc.) to match Python json.dumps output.
    /// </summary>
    public static string EncodeJsonString(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4"));
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string DetectIndent(string raw, List<PropSpan> props, int openBraceIdx)
    {
        if (props.Count == 0) return "  ";
        int searchFrom = openBraceIdx + 1;
        while (searchFrom < raw.Length && raw[searchFrom] != '"')
        {
            searchFrom++;
        }
        int lineStart = searchFrom - 1;
        while (lineStart >= 0 && (raw[lineStart] == ' ' || raw[lineStart] == '\t'))
        {
            lineStart--;
        }
        string detected = raw[(lineStart + 1)..searchFrom];
        return string.IsNullOrEmpty(detected) ? "  " : detected;
    }

    private static bool TryScanFlatObject(
        string json,
        out List<PropSpan> props,
        out int openBraceIdx,
        out int closeBraceIdx,
        out string colonSep)
    {
        props = new List<PropSpan>();
        openBraceIdx = -1;
        closeBraceIdx = -1;
        colonSep = ": ";

        int i = 0;
        int n = json.Length;
        SkipWs(json, ref i);
        if (i >= n || json[i] != '{') return false;
        openBraceIdx = i++;

        bool firstProp = true;
        while (true)
        {
            SkipWs(json, ref i);
            if (i >= n) return false;
            if (json[i] == '}')
            {
                closeBraceIdx = i;
                return true;
            }

            if (!TryScanStringEnd(json, i, out int keyEnd)) return false;
            if (!TryDecodeJsonString(json[i..keyEnd], out var decodedKey)) return false;
            i = keyEnd;

            SkipWs(json, ref i);
            if (i >= n || json[i] != ':') return false;
            int colonIdx = i++;
            int valStartSearch = i;
            SkipWs(json, ref i);
            if (firstProp)
            {
                colonSep = json[colonIdx..i];
                if (colonSep.Length == 0) colonSep = ": ";
                firstProp = false;
            }

            if (i >= n || json[i] != '"') return false; // Not a flat string dict
            int valStart = i;
            if (!TryScanStringEnd(json, i, out int valEnd)) return false;
            i = valEnd;

            props.Add(new PropSpan(decodedKey, valStart, valEnd));

            SkipWs(json, ref i);
            if (i >= n) return false;
            if (json[i] == ',')
            {
                i++;
                continue;
            }
            if (json[i] == '}')
            {
                closeBraceIdx = i;
                return true;
            }
            return false;
        }
    }

    private static void SkipWs(string s, ref int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
    }

    private static bool TryScanStringEnd(string s, int start, out int endExclusive)
    {
        endExclusive = start;
        if (start >= s.Length || s[start] != '"') return false;
        int i = start + 1;
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '\\')
            {
                i += 2;
                continue;
            }
            if (c == '"')
            {
                endExclusive = i + 1;
                return true;
            }
            i++;
        }
        return false;
    }

    private static bool TryDecodeJsonString(string rawLiteral, out string decoded)
    {
        decoded = string.Empty;
        try
        {
            decoded = System.Text.Json.JsonSerializer.Deserialize<string>(rawLiteral) ?? string.Empty;
            return true;
        }
        catch
        {
            return false;
        }
    }

#if DEBUG
    private static bool _selfChecked;
    public static void ValidateSelf()
    {
        if (_selfChecked) return;
        _selfChecked = true;

        const string sample = "{\n  \"a\": \"line1\\u000bline2\",\n  \"b\": \"old\"\n}\n";
        var (ok, changed, res) = PatchFlatObject(sample, new Dictionary<string, string> { ["b"] = "new" });
        Debug.Assert(ok && changed, "Patch should succeed and report changed");
        Debug.Assert(res.Contains("\\u000b", StringComparison.Ordinal), "Untouched lowercase \\u000b must be preserved");
        Debug.Assert(!res.Contains("\\u000B", StringComparison.Ordinal), "Must not normalize \\u000b to \\u000B");
        Debug.Assert(res.EndsWith("}\n", StringComparison.Ordinal), "Trailing newline must be preserved");
        Debug.Assert(res.Contains("\"b\": \"new\"", StringComparison.Ordinal), "Target key updated");

        var (ok2, changed2, res2) = PatchFlatObject(sample, new Dictionary<string, string> { ["a"] = "line1\u000bline2" });
        Debug.Assert(ok2 && !changed2 && res2 == sample, "Unchanged decoded value must not rewrite escape sequence");
    }
#endif
}
