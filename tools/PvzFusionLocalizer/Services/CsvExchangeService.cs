using System.IO;
using System.Text;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Services;

public static class CsvExchangeService
{
    private static readonly UTF8Encoding Utf8Bom = new(encoderShouldEmitUTF8Identifier: true);

    public static void Export(string filePath, IEnumerable<TranslationEntry> entries)
    {
        var sb = new StringBuilder();
        sb.Append("Key,SourceChinese,EnglishReference,TargetText,Status,Warning\r\n");
        foreach (var e in entries)
        {
            sb.Append(EscapeField(e.Key)).Append(',')
              .Append(EscapeField(e.SourceChinese)).Append(',')
              .Append(EscapeField(e.EnglishReference)).Append(',')
              .Append(EscapeField(e.TargetText)).Append(',')
              .Append(EscapeField(e.StatusLabel)).Append(',')
              .Append(EscapeField(e.Warning)).Append("\r\n");
        }
        File.WriteAllText(filePath, sb.ToString(), Utf8Bom);
    }

    public static int Import(string filePath, IList<TranslationEntry> entries, bool overwriteExisting)
    {
        var raw = File.ReadAllText(filePath, Encoding.UTF8);
        var rows = ParseCsv(raw);
        if (rows.Count <= 1) return 0;

        var header = rows[0];
        int keyCol = FindColumn(header, "Key");
        int targetCol = FindColumn(header, "TargetText", "Target", "Translation");
        if (keyCol < 0 || targetCol < 0)
        {
            throw new InvalidDataException("CSV must include 'Key' and 'TargetText' (or 'Target'/'Translation') header columns.");
        }

        var lookup = new Dictionary<string, TranslationEntry>(entries.Count, StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            lookup.TryAdd(entry.Key, entry);
        }

        int updated = 0;
        for (int i = 1; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Count <= Math.Max(keyCol, targetCol)) continue;
            var key = row[keyCol];
            var target = row[targetCol];
            if (string.IsNullOrEmpty(key) || !lookup.TryGetValue(key, out var entry)) continue;
            if (entry.IsProtected) continue;
            if (!overwriteExisting && !entry.IsUntranslated) continue;
            if (string.Equals(entry.TargetText, target, StringComparison.Ordinal)) continue;

            entry.TargetText = target;
            updated++;
        }

        return updated;
    }

    /// <summary>
    /// RFC 4180 compliant field escaper. Quotes fields containing commas, double quotes, CR, or LF
    /// and doubles internal quote characters.
    /// </summary>
    public static string EscapeField(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        bool needsQuotes = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == ',' || c == '"' || c == '\n' || c == '\r')
            {
                needsQuotes = true;
                break;
            }
        }

        if (!needsQuotes) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static int FindColumn(List<string> header, params string[] names)
    {
        for (int i = 0; i < header.Count; i++)
        {
            var cleaned = header[i].Trim().TrimStart('\uFEFF');
            foreach (var name in names)
            {
                if (cleaned.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }
        return -1;
    }

    /// <summary>
    /// Strict RFC 4180 parser handling multi-line quoted values (\n and \r\n), doubled quotes, and empty trailing columns.
    /// </summary>
    public static List<List<string>> ParseCsv(string content)
    {
        var rows = new List<List<string>>();
        if (string.IsNullOrEmpty(content)) return rows;

        var currentRow = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        bool fieldStarted = false;

        int i = 0;
        if (content[0] == '\uFEFF') i = 1;

        for (; i < content.Length; i++)
        {
            char c = content[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
            }
            else
            {
                if (c == '"' && !fieldStarted && field.Length == 0)
                {
                    inQuotes = true;
                    fieldStarted = true;
                }
                else if (c == ',')
                {
                    currentRow.Add(field.ToString());
                    field.Clear();
                    fieldStarted = false;
                }
                else if (c == '\r')
                {
                    if (i + 1 < content.Length && content[i + 1] == '\n') i++;
                    currentRow.Add(field.ToString());
                    field.Clear();
                    fieldStarted = false;
                    rows.Add(currentRow);
                    currentRow = new List<string>();
                }
                else if (c == '\n')
                {
                    currentRow.Add(field.ToString());
                    field.Clear();
                    fieldStarted = false;
                    rows.Add(currentRow);
                    currentRow = new List<string>();
                }
                else
                {
                    field.Append(c);
                    fieldStarted = true;
                }
            }
        }

        if (field.Length > 0 || currentRow.Count > 0 || fieldStarted)
        {
            currentRow.Add(field.ToString());
            rows.Add(currentRow);
        }

        return rows;
    }
}
