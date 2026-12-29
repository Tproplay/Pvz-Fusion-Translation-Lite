using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Models;

namespace PvzFusionLocalizer.Services;

public sealed record AuditProcessResult(int ExitCode, string StdOut, string StdErr);

/// <summary>
/// Loads, validates, indexes, and invokes scripts/tools/audit_names.py for the
/// frozen Name Audit JSON report contract (schema_version "1.0").
/// Does NOT reimplement Chinese longest-match masking or edit known_ok.json directly.
/// </summary>
public sealed class NameAuditService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private Dictionary<string, NameAuditEntity> _entitiesById = new(StringComparer.Ordinal);
    private Dictionary<(string File, string Key), List<NameAuditFindingItem>> _findingsByRow = new();
    private Dictionary<(string File, string Key), List<string>> _termsByRow = new();

    public NameAuditReport? CurrentReport { get; private set; }
    public string CurrentReportPath { get; private set; } = string.Empty;
    public IReadOnlyList<NameAuditFindingItem> AllFindingItems { get; private set; } = Array.Empty<NameAuditFindingItem>();

    public static string NormalizeFilePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        var norm = path.Replace('\\', '/').Trim();
        while (norm.StartsWith("./", StringComparison.Ordinal)) norm = norm[2..];
        return norm;
    }

    public static string GetDefaultReportPath(string repoRoot, string locale) =>
        Path.Combine(repoRoot, "reports", $"name_audit_{locale}.json");

    public async Task<NameAuditReport> LoadReportAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Audit report path is empty.", nameof(path));
        }
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Audit report not found: {path}", path);
        }

        var fullPath = Path.GetFullPath(path);
        var (report, entities, items, findingsByRow, termsByRow) = await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var stream = File.OpenRead(fullPath);
            var parsed = JsonSerializer.Deserialize<NameAuditReport>(stream, JsonOptions)
                         ?? throw new InvalidDataException("Audit report JSON deserialized to null.");

            if (string.IsNullOrWhiteSpace(parsed.SchemaVersion)
                || !parsed.SchemaVersion.StartsWith("1.", StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Unsupported audit report schema_version '{parsed.SchemaVersion}'. Expected '1.x'.");
            }

            ct.ThrowIfCancellationRequested();
            var entityMap = new Dictionary<string, NameAuditEntity>(StringComparer.Ordinal);
            foreach (var ent in parsed.Entities)
            {
                if (!string.IsNullOrEmpty(ent.Id))
                {
                    entityMap[ent.Id] = ent;
                }
            }

            var findingItems = new List<NameAuditFindingItem>(parsed.Findings.Count);
            var rowMap = new Dictionary<(string File, string Key), List<NameAuditFindingItem>>();

            foreach (var f in parsed.Findings)
            {
                ct.ThrowIfCancellationRequested();
                entityMap.TryGetValue(f.EntityId, out var ent);
                var normFile = NormalizeFilePath(f.File);
                var item = new NameAuditFindingItem
                {
                    Finding = f,
                    NormalizedFile = normFile,
                    EntityZh = ent?.Zh ?? string.Empty,
                    EntityCanonical = ent?.Canonical ?? f.Expected,
                    InBaseline = f.InBaseline
                };
                findingItems.Add(item);

                var rowKey = (normFile, f.Key);
                if (!rowMap.TryGetValue(rowKey, out var list))
                {
                    list = new List<NameAuditFindingItem>();
                    rowMap[rowKey] = list;
                }
                list.Add(item);
            }

            var termMap = new Dictionary<(string File, string Key), List<string>>(parsed.StringTerms.Count);
            foreach (var st in parsed.StringTerms)
            {
                ct.ThrowIfCancellationRequested();
                var normFile = NormalizeFilePath(st.File);
                termMap[(normFile, st.Key)] = st.EntityIds;
            }

            return (parsed, entityMap, findingItems, rowMap, termMap);
        }, ct);

        CurrentReport = report;
        CurrentReportPath = fullPath;
        _entitiesById = entities;
        AllFindingItems = items;
        _findingsByRow = findingsByRow;
        _termsByRow = termsByRow;
        return report;
    }

    public void Clear()
    {
        CurrentReport = null;
        CurrentReportPath = string.Empty;
        _entitiesById = new(StringComparer.Ordinal);
        AllFindingItems = Array.Empty<NameAuditFindingItem>();
        _findingsByRow = new();
        _termsByRow = new();
    }

    public NameAuditEntity? GetEntity(string entityId) =>
        _entitiesById.TryGetValue(entityId, out var ent) ? ent : null;

    public IReadOnlyList<NameAuditFindingItem> GetFindingsForRow(string relativeFile, string key)
    {
        var norm = NormalizeFilePath(relativeFile);
        return _findingsByRow.TryGetValue((norm, key), out var list)
            ? list
            : Array.Empty<NameAuditFindingItem>();
    }

    public IReadOnlyList<NameAuditEntity> GetTermEntitiesForRow(string relativeFile, string key)
    {
        var norm = NormalizeFilePath(relativeFile);
        if (!_termsByRow.TryGetValue((norm, key), out var ids) || ids.Count == 0)
        {
            return Array.Empty<NameAuditEntity>();
        }

        var result = new List<NameAuditEntity>(ids.Count);
        foreach (var id in ids)
        {
            if (_entitiesById.TryGetValue(id, out var ent) && !ent.Ignored)
            {
                result.Add(ent);
            }
        }
        return result;
    }

    /// <summary>
    /// Simple TMP-tag-stripped, case-insensitive presence check for live Term Hint Warn state.
    /// Python audit_names.py remains authoritative on re-run.
    /// </summary>
    public static bool IsTermPresentInTarget(string? targetText, NameAuditEntity entity)
    {
        if (string.IsNullOrEmpty(targetText)) return false;
        var stripped = RichTextHelper.StripTags(targetText);
        if (!string.IsNullOrEmpty(entity.Canonical)
            && stripped.Contains(entity.Canonical, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        foreach (var variant in entity.AllowedVariants)
        {
            if (!string.IsNullOrEmpty(variant)
                && stripped.Contains(variant, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public Task<AuditProcessResult> RunAuditAsync(
        string repoRoot,
        string pythonExe,
        string locale,
        string jsonOutPath,
        string? compareTo,
        CancellationToken ct = default)
    {
        var scriptPath = Path.Combine(repoRoot, "scripts", "tools", "audit_names.py");
        var args = new List<string>
        {
            scriptPath,
            "--locale", locale,
            "--json-out", jsonOutPath,
            "--quiet"
        };
        if (!string.IsNullOrWhiteSpace(compareTo))
        {
            args.Add("--compare-to");
            args.Add(compareTo.Trim());
        }
        return RunPythonAsync(repoRoot, pythonExe, args, ct);
    }

    public Task<AuditProcessResult> AddBaselineExceptionAsync(
        string repoRoot,
        string pythonExe,
        string locale,
        string file,
        string key,
        string entityId,
        string? reason,
        CancellationToken ct = default)
    {
        var scriptPath = Path.Combine(repoRoot, "scripts", "tools", "audit_names.py");
        var args = new List<string>
        {
            scriptPath,
            "--locale", locale,
            "--baseline-add", file, key, entityId,
            "--quiet"
        };
        if (!string.IsNullOrWhiteSpace(reason))
        {
            args.Add("--baseline-reason");
            args.Add(reason.Trim());
        }
        return RunPythonAsync(repoRoot, pythonExe, args, ct);
    }

    private static async Task<AuditProcessResult> RunPythonAsync(
        string repoRoot,
        string pythonExe,
        IEnumerable<string> args,
        CancellationToken ct)
    {
        var exe = string.IsNullOrWhiteSpace(pythonExe) ? "python" : pythonExe.Trim();
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = new Process { StartInfo = psi };
        proc.Start();

        var stdOutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stdErrTask = proc.StandardError.ReadToEndAsync(ct);

        try
        {
            await proc.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var stdOut = await stdOutTask;
        var stdErr = await stdErrTask;
        return new AuditProcessResult(proc.ExitCode, stdOut, stdErr);
    }
}
