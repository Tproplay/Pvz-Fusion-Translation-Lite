using System.IO;
using System.Windows;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Models;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.ViewModels;

public sealed record AuditBatchUndoItem(TranslationEntry Entry, TableDescriptor Table, string OldTarget, string NewTarget, NameAuditFindingItem Finding);
public sealed record AuditBatchPreview(int Count, List<string> Samples, List<(NameAuditFindingItem Item, TranslationEntry Entry)> Targets, int SkippedStale);

public sealed partial class MainViewModel
{
    public NameAuditService NameAudit { get; } = new();

    private readonly Dictionary<TranslationEntry, string> _auditHighWarningsByEntry = new(ReferenceEqualityComparer.Instance);
    private CancellationTokenSource? _nameAuditCts;
    private List<AuditBatchUndoItem>? _lastAuditBatchUndo;

    private string _nameAuditReportPath = string.Empty;
    private string _pythonExecutablePath = "python";
    private bool _nameAuditIncludeLowConfidence;
    private bool _nameAuditShowBaselined;
    private string _nameAuditCompareTo = string.Empty;
    private string _nameAuditConfidenceFilter = "All";
    private string _nameAuditKindFilter = "All";
    private string _nameAuditLocaleFilter = "All";
    private string _nameAuditSearchText = string.Empty;
    private bool _isNameAuditRunning;
    private string _nameAuditStatusMessage = "No audit report loaded. Browse for a report JSON or click Run Audit.";
    private string _nameAuditLastError = string.Empty;

    private int _auditTotalCount;
    private int _auditVisibleCount;
    private int _auditHighCount;
    private int _auditFixableCount;
    private int _auditEntitiesCount;
    private int _auditTagSplitSkippedCount;

    public BulkObservableCollection<NameAuditFindingItem> NameAuditFindings { get; } = new();
    public BulkObservableCollection<TermHintChip> ActiveEntryTermHints { get; } = new();

    public IReadOnlyList<string> NameAuditConfidenceOptions { get; } = new[] { "All", "high", "low", "info" };
    public IReadOnlyList<string> NameAuditKindOptions { get; } = new[] { "All", "alias_found", "name_missing", "case_mismatch" };
    public IReadOnlyList<string> NameAuditLocaleOptions { get; } = new[] { "All", "en", "fa", "it" };

    public string NameAuditReportPath
    {
        get => _nameAuditReportPath;
        set
        {
            if (_nameAuditReportPath == value) return;
            _nameAuditReportPath = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public string PythonExecutablePath
    {
        get => _pythonExecutablePath;
        set
        {
            if (_pythonExecutablePath == value) return;
            _pythonExecutablePath = string.IsNullOrWhiteSpace(value) ? "python" : value.Trim();
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool NameAuditIncludeLowConfidence
    {
        get => _nameAuditIncludeLowConfidence;
        set
        {
            if (_nameAuditIncludeLowConfidence == value) return;
            _nameAuditIncludeLowConfidence = value;
            OnPropertyChanged();
            PersistSettings();
            RefreshNameAuditFilteredList();
            ApplyAuditWarningsToCache();
        }
    }

    public bool NameAuditShowBaselined
    {
        get => _nameAuditShowBaselined;
        set
        {
            if (_nameAuditShowBaselined == value) return;
            _nameAuditShowBaselined = value;
            OnPropertyChanged();
            RefreshNameAuditFilteredList();
        }
    }

    public string NameAuditCompareTo
    {
        get => _nameAuditCompareTo;
        set
        {
            if (_nameAuditCompareTo == value) return;
            _nameAuditCompareTo = value;
            OnPropertyChanged();
        }
    }

    public string NameAuditConfidenceFilter
    {
        get => _nameAuditConfidenceFilter;
        set
        {
            if (_nameAuditConfidenceFilter == value) return;
            _nameAuditConfidenceFilter = value;
            OnPropertyChanged();
            RefreshNameAuditFilteredList();
        }
    }

    public string NameAuditKindFilter
    {
        get => _nameAuditKindFilter;
        set
        {
            if (_nameAuditKindFilter == value) return;
            _nameAuditKindFilter = value;
            OnPropertyChanged();
            RefreshNameAuditFilteredList();
        }
    }

    public string NameAuditLocaleFilter
    {
        get => _nameAuditLocaleFilter;
        set
        {
            if (_nameAuditLocaleFilter == value) return;
            _nameAuditLocaleFilter = value;
            OnPropertyChanged();
            RefreshNameAuditFilteredList();
        }
    }

    public string NameAuditSearchText
    {
        get => _nameAuditSearchText;
        set
        {
            if (_nameAuditSearchText == value) return;
            _nameAuditSearchText = value;
            OnPropertyChanged();
            RefreshNameAuditFilteredList();
        }
    }

    public bool IsNameAuditRunning
    {
        get => _isNameAuditRunning;
        private set
        {
            if (_isNameAuditRunning == value) return;
            _isNameAuditRunning = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanRunNameAudit));
        }
    }

    public bool CanRunNameAudit => !_isNameAuditRunning && _repo != null && SelectedLocale != null;

    public string NameAuditStatusMessage
    {
        get => _nameAuditStatusMessage;
        private set
        {
            if (_nameAuditStatusMessage == value) return;
            _nameAuditStatusMessage = value;
            OnPropertyChanged();
        }
    }

    public string NameAuditLastError
    {
        get => _nameAuditLastError;
        private set
        {
            if (_nameAuditLastError == value) return;
            _nameAuditLastError = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasNameAuditError));
        }
    }

    public bool HasNameAuditError => !string.IsNullOrEmpty(_nameAuditLastError);

    public int AuditTotalCount => _auditTotalCount;
    public int AuditVisibleCount => _auditVisibleCount;
    public int AuditHighCount => _auditHighCount;
    public int AuditFixableCount => _auditFixableCount;
    public int AuditEntitiesCount => _auditEntitiesCount;
    public int AuditTagSplitSkippedCount => _auditTagSplitSkippedCount;
    public bool HasActiveEntryTermHints => ActiveEntryTermHints.Count > 0;
    public bool HasAuditReport => NameAudit.CurrentReport != null;
    public bool CanRevertLastAuditBatch => _lastAuditBatchUndo != null && _lastAuditBatchUndo.Count > 0;

    public string NameAuditLoadedMeta
    {
        get
        {
            var r = NameAudit.CurrentReport;
            if (r == null) return "No report loaded";
            var compare = string.IsNullOrEmpty(r.CompareTo) ? string.Empty : $" · compare: {r.CompareTo}";
            return $"Locale: {r.Locale} · schema v{r.SchemaVersion} · {r.GeneratedAt}{compare}";
        }
    }

    private string _nameAuditLastLocale = string.Empty;

    private void InitNameAuditSettings()
    {
        _nameAuditReportPath = _settings.NameAuditReportPath ?? string.Empty;
        _pythonExecutablePath = string.IsNullOrWhiteSpace(_settings.PythonExecutablePath) ? "python" : _settings.PythonExecutablePath;
        _nameAuditIncludeLowConfidence = _settings.NameAuditIncludeLowConfidence;
        _nameAuditLastLocale = _settings.NameAuditLastLocale ?? string.Empty;
    }

    private void OnLocaleLoadedForAudit()
    {
        OnPropertyChanged(nameof(CanRunNameAudit));
        if (_repo == null || SelectedLocale == null) return;

        // Clear stale audit warnings if switching to a different locale than the loaded report
        if (NameAudit.CurrentReport != null
            && !string.Equals(NameAudit.CurrentReport.Locale, SelectedLocale.Code, StringComparison.OrdinalIgnoreCase))
        {
            _auditHighWarningsByEntry.Clear();
            RefreshActiveEntryTermHints();
            return;
        }

        // Auto-load default or persisted report if it exists for this locale
        string candidate = _nameAuditReportPath;
        if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate))
        {
            var defaultPath = NameAuditService.GetDefaultReportPath(_repo.RepoRoot, SelectedLocale.Code);
            if (File.Exists(defaultPath))
            {
                candidate = defaultPath;
            }
        }

        if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
        {
            _ = LoadNameAuditReportAsync(candidate, silentIfDifferentLocale: true);
        }
    }

    public async Task LoadNameAuditReportAsync(string? path = null, bool silentIfDifferentLocale = false)
    {
        var targetPath = string.IsNullOrWhiteSpace(path) ? _nameAuditReportPath : path;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            if (_repo != null && SelectedLocale != null)
            {
                targetPath = NameAuditService.GetDefaultReportPath(_repo.RepoRoot, SelectedLocale.Code);
            }
            else
            {
                NameAuditLastError = "Select a locale or choose a report JSON file first.";
                return;
            }
        }

        _nameAuditCts?.Cancel();
        _nameAuditCts = new CancellationTokenSource();
        var ct = _nameAuditCts.Token;

        IsNameAuditRunning = true;
        NameAuditLastError = string.Empty;
        NameAuditStatusMessage = $"Loading {Path.GetFileName(targetPath)}…";

        try
        {
            var report = await NameAudit.LoadReportAsync(targetPath, ct);
            if (silentIfDifferentLocale
                && SelectedLocale != null
                && !string.Equals(report.Locale, SelectedLocale.Code, StringComparison.OrdinalIgnoreCase))
            {
                // Still show findings on the Name Audit page, don't pollute wrong locale's rows
                NameAudit.Clear();
                IsNameAuditRunning = false;
                NameAuditStatusMessage = $"Saved report is for locale '{report.Locale}' (current: '{SelectedLocale.Code}'). Click Run Audit or Browse.";
                return;
            }

            _nameAuditReportPath = targetPath;
            _nameAuditLastLocale = report.Locale;
            OnPropertyChanged(nameof(NameAuditReportPath));
            OnPropertyChanged(nameof(HasAuditReport));
            OnPropertyChanged(nameof(NameAuditLoadedMeta));
            PersistSettings();

            UpdateAuditSummaryCounts();
            RefreshNameAuditFilteredList();
            ApplyAuditWarningsToCache();
            RefreshActiveEntryTermHints();
            BuildGlossaryFromCache();

            NameAuditStatusMessage = $"Loaded {_auditTotalCount:N0} findings ({_auditHighCount:N0} high, {_auditFixableCount:N0} fixable) from {Path.GetFileName(targetPath)}.";
            StatusMessage = NameAuditStatusMessage;
        }
        catch (OperationCanceledException)
        {
            NameAuditStatusMessage = "Audit report load cancelled.";
        }
        catch (Exception ex)
        {
            NameAuditLastError = $"Failed to load report: {ex.Message}";
            NameAuditStatusMessage = "Error loading audit report.";
        }
        finally
        {
            IsNameAuditRunning = false;
        }
    }

    public async Task RunNameAuditAsync()
    {
        if (_repo == null || SelectedLocale == null)
        {
            NameAuditLastError = "Open a repository and select a locale before running an audit.";
            return;
        }

        var outPath = string.IsNullOrWhiteSpace(_nameAuditReportPath)
            ? NameAuditService.GetDefaultReportPath(_repo.RepoRoot, SelectedLocale.Code)
            : _nameAuditReportPath;

        _nameAuditCts?.Cancel();
        _nameAuditCts = new CancellationTokenSource();
        var ct = _nameAuditCts.Token;

        IsNameAuditRunning = true;
        NameAuditLastError = string.Empty;
        NameAuditStatusMessage = $"Running scripts/tools/audit_names.py for '{SelectedLocale.Code}'…";

        try
        {
            var res = await NameAudit.RunAuditAsync(
                _repo.RepoRoot,
                _pythonExecutablePath,
                SelectedLocale.Code,
                outPath,
                string.IsNullOrWhiteSpace(_nameAuditCompareTo) ? null : _nameAuditCompareTo,
                ct);

            if (res.ExitCode == 2)
            {
                var errDetail = string.IsNullOrWhiteSpace(res.StdErr) ? res.StdOut : res.StdErr;
                NameAuditLastError = $"audit_names.py failed (exit code 2): {errDetail.Trim()}";
                NameAuditStatusMessage = "Audit failed (exit code 2).";
                return;
            }

            if (res.ExitCode != 0 && res.ExitCode != 1)
            {
                var errDetail = string.IsNullOrWhiteSpace(res.StdErr) ? res.StdOut : res.StdErr;
                NameAuditLastError = $"audit_names.py exited with code {res.ExitCode}: {errDetail.Trim()}";
                NameAuditStatusMessage = $"Audit exited with code {res.ExitCode}.";
                return;
            }

            IsNameAuditRunning = false;
            await LoadNameAuditReportAsync(outPath);
        }
        catch (OperationCanceledException)
        {
            NameAuditStatusMessage = "Audit run cancelled.";
        }
        catch (Exception ex)
        {
            NameAuditLastError = $"Failed to run audit_names.py: {ex.Message}";
            NameAuditStatusMessage = "Error running audit script.";
        }
        finally
        {
            IsNameAuditRunning = false;
        }
    }

    public void CancelNameAudit()
    {
        _nameAuditCts?.Cancel();
    }

    private void UpdateAuditSummaryCounts()
    {
        var items = NameAudit.AllFindingItems;
        _auditTotalCount = items.Count;
        _auditHighCount = items.Count(i => i.IsHigh && !i.InBaseline);
        _auditFixableCount = items.Count(i => i.CanApplyFix);
        _auditEntitiesCount = NameAudit.CurrentReport?.Summary?.EntitiesCount
                              ?? NameAudit.CurrentReport?.Entities.Count ?? 0;
        _auditTagSplitSkippedCount = NameAudit.CurrentReport?.Summary?.TagSplitSkippedCount ?? 0;

        OnPropertyChanged(nameof(AuditTotalCount));
        OnPropertyChanged(nameof(AuditHighCount));
        OnPropertyChanged(nameof(AuditFixableCount));
        OnPropertyChanged(nameof(AuditEntitiesCount));
        OnPropertyChanged(nameof(AuditTagSplitSkippedCount));
    }

    public void RefreshNameAuditFilteredList()
    {
        var report = NameAudit.CurrentReport;
        if (report == null)
        {
            NameAuditFindings.ReplaceAll(Array.Empty<NameAuditFindingItem>());
            _auditVisibleCount = 0;
            OnPropertyChanged(nameof(AuditVisibleCount));
            return;
        }

        // Locale filter
        if (!string.Equals(_nameAuditLocaleFilter, "All", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(report.Locale, _nameAuditLocaleFilter, StringComparison.OrdinalIgnoreCase))
        {
            NameAuditFindings.ReplaceAll(Array.Empty<NameAuditFindingItem>());
            _auditVisibleCount = 0;
            OnPropertyChanged(nameof(AuditVisibleCount));
            return;
        }

        var query = _nameAuditSearchText?.Trim() ?? string.Empty;
        var filtered = new List<NameAuditFindingItem>();

        foreach (var item in NameAudit.AllFindingItems)
        {
            if (item.InBaseline && !_nameAuditShowBaselined) continue;
            if (item.IsLow && !_nameAuditIncludeLowConfidence && !string.Equals(_nameAuditConfidenceFilter, "low", StringComparison.OrdinalIgnoreCase)) continue;

            if (!string.Equals(_nameAuditConfidenceFilter, "All", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(item.Confidence, _nameAuditConfidenceFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(_nameAuditKindFilter, "All", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(item.Kind, _nameAuditKindFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query))
            {
                bool hit = item.EntityId.Contains(query, StringComparison.OrdinalIgnoreCase)
                           || item.EntityZh.Contains(query, StringComparison.OrdinalIgnoreCase)
                           || item.EntityCanonical.Contains(query, StringComparison.OrdinalIgnoreCase)
                           || item.File.Contains(query, StringComparison.OrdinalIgnoreCase)
                           || item.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
                           || item.Reason.Contains(query, StringComparison.OrdinalIgnoreCase);
                if (!hit) continue;
            }

            filtered.Add(item);
        }

        // Sort by entity_id then file then key for inline virtualized grouping
        filtered.Sort((a, b) =>
        {
            int c = string.Compare(a.EntityId, b.EntityId, StringComparison.Ordinal);
            if (c != 0) return c;
            c = string.Compare(a.NormalizedFile, b.NormalizedFile, StringComparison.Ordinal);
            if (c != 0) return c;
            return string.Compare(a.Key, b.Key, StringComparison.Ordinal);
        });

        string? prevEntity = null;
        string? prevFile = null;
        foreach (var item in filtered)
        {
            bool newEntity = !string.Equals(prevEntity, item.EntityId, StringComparison.Ordinal);
            bool newFile = newEntity || !string.Equals(prevFile, item.NormalizedFile, StringComparison.Ordinal);
            item.IsFirstInEntityGroup = newEntity;
            item.IsFirstInFileGroup = newFile;
            prevEntity = item.EntityId;
            prevFile = item.NormalizedFile;
        }

        NameAuditFindings.ReplaceAll(filtered);
        _auditVisibleCount = filtered.Count;
        OnPropertyChanged(nameof(AuditVisibleCount));
    }

    private void ApplyAuditWarningsToCache()
    {
        _auditHighWarningsByEntry.Clear();
        var report = NameAudit.CurrentReport;
        bool matchingLocale = report != null
                              && SelectedLocale != null
                              && string.Equals(report.Locale, SelectedLocale.Code, StringComparison.OrdinalIgnoreCase);

        foreach (var table in Tables)
        {
            if (!_tableCache.TryGetValue(table.Id, out var entries)) continue;

            foreach (var entry in entries)
            {
                if (!matchingLocale)
                {
                    entry.AuditInfoMessage = string.Empty;
                    ApplyLintValidation(entry, table);
                    continue;
                }

                var rowFindings = NameAudit.GetFindingsForRow(table.RelativePath, entry.Key);
                var highReasons = new List<string>();
                var infoReasons = new List<string>();

                foreach (var fi in rowFindings)
                {
                    if (fi.InBaseline || fi.IsApplied) continue;
                    if (fi.IsHigh)
                    {
                        highReasons.Add(fi.Reason);
                    }
                    else if (fi.IsInfo || (fi.IsLow && _nameAuditIncludeLowConfidence))
                    {
                        infoReasons.Add(fi.Reason);
                    }
                }

                if (highReasons.Count > 0)
                {
                    _auditHighWarningsByEntry[entry] = string.Join(" | ", highReasons);
                }

                entry.AuditInfoMessage = infoReasons.Count > 0 ? string.Join(" | ", infoReasons) : string.Empty;
                ApplyLintValidation(entry, table);
            }
        }

        RecalculateOverallStats();
    }

    private TableDescriptor? FindTableByNormalizedPath(string normalizedPath) =>
        Tables.FirstOrDefault(t => string.Equals(
            NameAuditService.NormalizeFilePath(t.RelativePath),
            normalizedPath,
            StringComparison.OrdinalIgnoreCase));

    private TranslationEntry? FindEntryForFinding(NameAuditFindingItem item, out TableDescriptor? table)
    {
        table = FindTableByNormalizedPath(item.NormalizedFile);
        if (table == null || !_tableCache.TryGetValue(table.Id, out var entries)) return null;
        return entries.FirstOrDefault(e => string.Equals(e.Key, item.Key, StringComparison.Ordinal));
    }

    public bool JumpToAuditFinding(NameAuditFindingItem item)
    {
        var table = FindTableByNormalizedPath(item.NormalizedFile);
        if (table == null)
        {
            NameAuditStatusMessage = $"Table not found for '{item.File}'.";
            return false;
        }
        OpenTableInEditor(table, filterUntranslated: false, filterWarnings: false, selectKey: item.Key);
        return true;
    }

    public (bool Success, string Message) ApplyNameAuditFix(NameAuditFindingItem item)
    {
        if (item.SuggestedValue == null)
        {
            return (false, "This finding does not have a safe suggested_value.");
        }
        if (item.InBaseline)
        {
            return (false, "This finding is baselined (ignored).");
        }

        var entry = FindEntryForFinding(item, out var table);
        if (entry == null || table == null)
        {
            return (false, $"Row not found for '{item.File}' / key.");
        }

        // Staleness check: current value MUST equal original_value from report
        if (!string.Equals(entry.TargetText, item.Finding.OriginalValue, StringComparison.Ordinal))
        {
            var msg = "Skipped stale fix: row text changed since report was generated. Reload or re-run the audit.";
            NameAuditLastError = msg;
            NameAuditStatusMessage = msg;
            StatusMessage = msg;
            return (false, msg);
        }

        UndoService.EnsureInitialized(entry, 0);
        entry.TargetText = item.SuggestedValue;
        UndoService.RecordEdit(entry, entry.TargetText, 0, forceNewStep: true);
        item.IsApplied = true;

        UpdateAuditSummaryCounts();
        ApplyAuditWarningsToCache();
        RefreshNameAuditFilteredList();

        var okMsg = $"Applied fix for {item.EntityHeaderLabel} (Ctrl+Z to undo).";
        NameAuditLastError = string.Empty;
        NameAuditStatusMessage = okMsg;
        StatusMessage = okMsg;
        return (true, okMsg);
    }

    public AuditBatchPreview PrepareHighConfidenceBatchForCurrentTable()
    {
        var targets = new List<(NameAuditFindingItem, TranslationEntry)>();
        var samples = new List<string>();
        int skippedStale = 0;

        if (SelectedTable == null || !_tableCache.TryGetValue(SelectedTable.Id, out var entries))
        {
            return new AuditBatchPreview(0, samples, targets, 0);
        }

        var normTable = NameAuditService.NormalizeFilePath(SelectedTable.RelativePath);
        var byKey = entries.ToDictionary(e => e.Key, StringComparer.Ordinal);

        foreach (var item in NameAudit.AllFindingItems)
        {
            if (!item.IsHigh || !item.CanApplyFix) continue;
            if (!string.Equals(item.NormalizedFile, normTable, StringComparison.OrdinalIgnoreCase)) continue;
            if (!byKey.TryGetValue(item.Key, out var entry)) continue;

            if (!string.Equals(entry.TargetText, item.Finding.OriginalValue, StringComparison.Ordinal))
            {
                skippedStale++;
                continue;
            }

            targets.Add((item, entry));
            if (samples.Count < 5)
            {
                var before = entry.TargetText.Replace("\n", " ");
                var after = item.SuggestedValue!.Replace("\n", " ");
                if (before.Length > 70) before = before[..70] + "…";
                if (after.Length > 70) after = after[..70] + "…";
                samples.Add($"• [{item.EntityCanonical}] {before}\n   → {after}");
            }
        }

        return new AuditBatchPreview(targets.Count, samples, targets, skippedStale);
    }

    public int CommitHighConfidenceBatch(AuditBatchPreview preview)
    {
        if (preview.Count == 0 || SelectedTable == null) return 0;

        var undoBatch = new List<AuditBatchUndoItem>(preview.Count);
        foreach (var (item, entry) in preview.Targets)
        {
            if (item.SuggestedValue == null) continue;
            var oldText = entry.TargetText;
            var newText = item.SuggestedValue;
            UndoService.EnsureInitialized(entry, 0);
            entry.TargetText = newText;
            UndoService.RecordEdit(entry, newText, 0, forceNewStep: true);
            item.IsApplied = true;
            undoBatch.Add(new AuditBatchUndoItem(entry, SelectedTable, oldText, newText, item));
        }

        _lastAuditBatchUndo = undoBatch;
        OnPropertyChanged(nameof(CanRevertLastAuditBatch));

        UpdateAuditSummaryCounts();
        ApplyAuditWarningsToCache();
        RefreshNameAuditFilteredList();

        var msg = $"Applied {undoBatch.Count:N0} high-confidence fix(es) in {SelectedTable.ShortName}.";
        NameAuditStatusMessage = msg;
        StatusMessage = msg;
        return undoBatch.Count;
    }

    public void RevertLastAuditBatch()
    {
        if (_lastAuditBatchUndo == null || _lastAuditBatchUndo.Count == 0) return;
        int count = _lastAuditBatchUndo.Count;
        foreach (var b in _lastAuditBatchUndo)
        {
            b.Entry.TargetText = b.OldTarget;
            UndoService.RecordEdit(b.Entry, b.OldTarget, 0, forceNewStep: true);
            b.Finding.IsApplied = false;
        }
        _lastAuditBatchUndo = null;
        OnPropertyChanged(nameof(CanRevertLastAuditBatch));

        UpdateAuditSummaryCounts();
        ApplyAuditWarningsToCache();
        RefreshNameAuditFilteredList();

        StatusMessage = $"Reverted {count:N0} batch audit fix(es).";
        NameAuditStatusMessage = StatusMessage;
    }

    public async Task IgnoreNameAuditFindingAsync(NameAuditFindingItem item, string? reason = null)
    {
        if (_repo == null || SelectedLocale == null)
        {
            NameAuditLastError = "Select a locale before ignoring findings.";
            return;
        }

        NameAuditLastError = string.Empty;
        NameAuditStatusMessage = $"Adding baseline exception for {item.EntityId}…";

        try
        {
            var res = await NameAudit.AddBaselineExceptionAsync(
                _repo.RepoRoot,
                _pythonExecutablePath,
                SelectedLocale.Code,
                item.File,
                item.Key,
                item.EntityId,
                reason);

            if (res.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(res.StdErr) ? res.StdOut : res.StdErr;
                NameAuditLastError = $"Failed to add baseline exception (exit {res.ExitCode}): {err.Trim()}";
                NameAuditStatusMessage = "Could not update known_ok.json.";
                return;
            }

            item.InBaseline = true;
            UpdateAuditSummaryCounts();
            ApplyAuditWarningsToCache();
            RefreshNameAuditFilteredList();

            NameAuditStatusMessage = $"Ignored {item.EntityHeaderLabel} in known_ok.json.";
            StatusMessage = NameAuditStatusMessage;
        }
        catch (Exception ex)
        {
            NameAuditLastError = $"Failed to invoke audit_names.py --baseline-add: {ex.Message}";
            NameAuditStatusMessage = "Error updating baseline.";
        }
    }

    // --- Term Hint Chips (Entry Inspector + Zen Field Card) ---

    private void RefreshActiveEntryTermHints()
    {
        if (SelectedEntry == null || SelectedTable == null || NameAudit.CurrentReport == null
            || SelectedLocale == null
            || !string.Equals(NameAudit.CurrentReport.Locale, SelectedLocale.Code, StringComparison.OrdinalIgnoreCase))
        {
            ActiveEntryTermHints.ReplaceAll(Array.Empty<TermHintChip>());
            foreach (var f in ZenFields) f.TermHints = Array.Empty<TermHintChip>();
            OnPropertyChanged(nameof(HasActiveEntryTermHints));
            return;
        }

        var entities = NameAudit.GetTermEntitiesForRow(SelectedTable.RelativePath, SelectedEntry.Key);
        var chips = new List<TermHintChip>(entities.Count);
        foreach (var ent in entities)
        {
            chips.Add(new TermHintChip
            {
                EntityId = ent.Id,
                Zh = ent.Zh,
                Canonical = ent.Canonical,
                AllowedVariants = ent.AllowedVariants,
                IsMissing = !NameAuditService.IsTermPresentInTarget(SelectedEntry.TargetText, ent)
            });
        }

        ActiveEntryTermHints.ReplaceAll(chips);
        OnPropertyChanged(nameof(HasActiveEntryTermHints));

        foreach (var f in ZenFields)
        {
            f.TermHints = chips;
        }
    }

    private void UpdateTermHintsLiveState(string targetText)
    {
        if (ActiveEntryTermHints.Count == 0) return;
        foreach (var chip in ActiveEntryTermHints)
        {
            var ent = NameAudit.GetEntity(chip.EntityId);
            if (ent != null)
            {
                chip.IsMissing = !NameAuditService.IsTermPresentInTarget(targetText, ent);
            }
        }
    }

    // --- Align Glossary Drawer with audit report entities[] ---

    private void MergeNameAuditEntitiesIntoGlossary(List<GlossaryEntry> items)
    {
        var report = NameAudit.CurrentReport;
        if (report == null) return;

        var existingByZh = new HashSet<string>(
            items.Select(i => i.SourceChinese),
            StringComparer.Ordinal);

        foreach (var ent in report.Entities)
        {
            if (string.IsNullOrWhiteSpace(ent.Zh) && string.IsNullOrWhiteSpace(ent.Canonical)) continue;
            if (existingByZh.Contains(ent.Zh) && !string.Equals(ent.Kind, "extra", StringComparison.OrdinalIgnoreCase)) continue;

            var category = ent.Kind.ToLowerInvariant() switch
            {
                "plant" => "Plant",
                "zombie" => "Zombie",
                _ => "Extra"
            };

            var parts = new List<string>();
            if (ent.ZhAliases.Count > 0) parts.Add($"ZH aliases: {string.Join(", ", ent.ZhAliases)}");
            if (ent.AllowedVariants.Count > 0) parts.Add($"Allowed: {string.Join(", ", ent.AllowedVariants)}");
            if (ent.Aliases.Count > 0) parts.Add($"Bad aliases: {string.Join(", ", ent.Aliases)}");
            if (ent.Ignored && !string.IsNullOrEmpty(ent.IgnoreReason)) parts.Add($"Ignored: {ent.IgnoreReason}");

            items.Add(new GlossaryEntry
            {
                Category = category,
                SourceChinese = ent.Zh,
                EnglishReference = ent.Canonical,
                TargetName = ent.Canonical,
                EntityId = ent.Id,
                IsIgnored = ent.Ignored,
                AliasesSummary = string.Join(" · ", parts)
            });
        }
    }
}
