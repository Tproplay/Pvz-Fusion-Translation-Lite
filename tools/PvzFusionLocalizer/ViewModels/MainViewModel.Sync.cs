using System.IO;
using System.Windows;
using System.Windows.Threading;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Models;
using PvzFusionLocalizer.Services;
using PvzFusionLocalizer.Views;

namespace PvzFusionLocalizer.ViewModels;

public enum SyncStatusKind
{
    Saved,
    Unsaved,
    ReloadedFromDisk,
    Conflict
}

public sealed partial class MainViewModel
{
    private readonly Dictionary<string, FileStateSnapshot> _tableFileStates = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _autoSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(1000) };
    private readonly DispatcherTimer _watcherDebounceTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly HashSet<string> _pendingExternalPaths = new(StringComparer.OrdinalIgnoreCase);

    private FileSystemWatcher? _localeWatcher;
    private DateTime _suppressWatcherUntilUtc = DateTime.MinValue;
    private bool _isSavingOrMerging;
    private bool _autoSaveEnabled = true;
    private SyncStatusKind _syncStatus = SyncStatusKind.Saved;
    private string _syncStatusTooltip = "All loaded files match disk.";

    /// <summary>
    /// Host callback (wired by MainWindow) to prompt the user when the same key was changed both locally and on disk.
    /// Returns true if user pressed Apply, false if cancelled.
    /// </summary>
    public Func<string, IReadOnlyList<ExternalKeyConflict>, bool>? PromptDiskConflict { get; set; }

    public bool AutoSaveEnabled
    {
        get => _autoSaveEnabled;
        set
        {
            if (_autoSaveEnabled == value) return;
            _autoSaveEnabled = value;
            if (!value) _autoSaveTimer.Stop();
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public SyncStatusKind SyncStatus
    {
        get => _syncStatus;
        private set
        {
            if (_syncStatus == value) return;
            _syncStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SyncStatusLabel));
            OnPropertyChanged(nameof(IsSyncSaved));
            OnPropertyChanged(nameof(IsSyncUnsaved));
            OnPropertyChanged(nameof(IsSyncReloaded));
            OnPropertyChanged(nameof(IsSyncConflict));
        }
    }

    public string SyncStatusLabel => _syncStatus switch
    {
        SyncStatusKind.Unsaved => "Unsaved",
        SyncStatusKind.ReloadedFromDisk => "Reloaded from disk",
        SyncStatusKind.Conflict => "Conflict",
        _ => "Saved"
    };

    public bool IsSyncSaved => _syncStatus == SyncStatusKind.Saved;
    public bool IsSyncUnsaved => _syncStatus == SyncStatusKind.Unsaved;
    public bool IsSyncReloaded => _syncStatus == SyncStatusKind.ReloadedFromDisk;
    public bool IsSyncConflict => _syncStatus == SyncStatusKind.Conflict;

    public string SyncStatusTooltip
    {
        get => _syncStatusTooltip;
        private set
        {
            if (_syncStatusTooltip == value) return;
            _syncStatusTooltip = value;
            OnPropertyChanged();
        }
    }

    private void InitSyncAndAutoSave()
    {
        _autoSaveEnabled = _settings.AutoSaveEnabled;
        _autoSaveTimer.Tick += (_, _) =>
        {
            _autoSaveTimer.Stop();
            if (_autoSaveEnabled && !_isSavingOrMerging)
            {
                FlushAutoSave();
            }
        };
        _watcherDebounceTimer.Tick += (_, _) =>
        {
            _watcherDebounceTimer.Stop();
            ProcessPendingExternalChanges();
        };
#if DEBUG
        MinimalJsonPatcher.ValidateSelf();
#endif
    }

    private void RecordTableFileState(TableDescriptor table)
    {
        if (_repo == null || SelectedLocale == null) return;
        var path = _repo.GetTableFilePath(SelectedLocale.Code, table);
        var state = LocaleRepository.ComputeFileState(path);
        if (state != null)
        {
            _tableFileStates[table.Id] = state;
        }
        else
        {
            _tableFileStates.Remove(table.Id);
        }
    }

    private void StartLocaleFileWatcher()
    {
        StopLocaleFileWatcher();
        if (_repo == null || SelectedLocale == null) return;

        var dir = Path.Combine(_repo.RepoRoot, "localization", SelectedLocale.Code);
        if (!Directory.Exists(dir)) return;

        try
        {
            var watcher = new FileSystemWatcher(dir)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime
            };
            watcher.Changed += OnWatcherEvent;
            watcher.Created += OnWatcherEvent;
            watcher.Renamed += OnWatcherRenamed;
            watcher.EnableRaisingEvents = true;
            _localeWatcher = watcher;
        }
        catch
        {
            // Watcher optional — focus/pre-write checks still protect every file
        }
    }

    private void StopLocaleFileWatcher()
    {
        if (_localeWatcher != null)
        {
            _localeWatcher.EnableRaisingEvents = false;
            _localeWatcher.Dispose();
            _localeWatcher = null;
        }
        _watcherDebounceTimer.Stop();
        lock (_pendingExternalPaths)
        {
            _pendingExternalPaths.Clear();
        }
    }

    private void OnWatcherEvent(object sender, FileSystemEventArgs e)
    {
        if (DateTime.UtcNow < _suppressWatcherUntilUtc) return;
        if (!e.FullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            && !e.FullPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        lock (_pendingExternalPaths)
        {
            _pendingExternalPaths.Add(Path.GetFullPath(e.FullPath));
        }
        Application.Current?.Dispatcher.BeginInvoke(() => RestartTimer(_watcherDebounceTimer));
    }

    private void OnWatcherRenamed(object sender, RenamedEventArgs e) => OnWatcherEvent(sender, e);

    private void NotifyEntryEditedForSync(TranslationEntry entry, TableDescriptor table)
    {
        if (_isSavingOrMerging) return;
        if (entry.IsModified)
        {
            SyncStatus = SyncStatusKind.Unsaved;
            SyncStatusTooltip = _autoSaveEnabled
                ? "Unsaved edits — auto-save runs 1s after typing stops."
                : "Unsaved edits — press Ctrl+S to save.";
            if (_autoSaveEnabled)
            {
                RestartTimer(_autoSaveTimer);
            }
        }
    }

    public void FlushAutoSave()
    {
        _autoSaveTimer.Stop();
        if (_repo == null || SelectedLocale == null || _isSavingOrMerging) return;
        if (TotalUnsavedCount == 0) return;

        foreach (var table in Tables.ToList())
        {
            if (table.ModifiedCount > 0)
            {
                SaveTableWithConflictCheck(table, isAutoSave: true);
            }
        }
    }

    public void CheckAllTablesForExternalChanges()
    {
        if (_repo == null || SelectedLocale == null || _isSavingOrMerging) return;
        foreach (var table in Tables.ToList())
        {
            if (!_tableCache.ContainsKey(table.Id)) continue;
            if (HasDiskFileChanged(table, out _))
            {
                HandleExternalChangeForTable(table, isBeforeWrite: false);
            }
        }
    }

    private void ProcessPendingExternalChanges()
    {
        if (_repo == null || SelectedLocale == null || _isSavingOrMerging) return;

        List<string> paths;
        lock (_pendingExternalPaths)
        {
            if (_pendingExternalPaths.Count == 0) return;
            paths = _pendingExternalPaths.ToList();
            _pendingExternalPaths.Clear();
        }

        foreach (var table in Tables.ToList())
        {
            if (!_tableCache.ContainsKey(table.Id)) continue;
            var tablePath = Path.GetFullPath(_repo.GetTableFilePath(SelectedLocale.Code, table));
            if (!paths.Any(p => string.Equals(p, tablePath, StringComparison.OrdinalIgnoreCase))) continue;

            if (HasDiskFileChanged(table, out _))
            {
                HandleExternalChangeForTable(table, isBeforeWrite: false);
            }
        }
    }

    private bool HasDiskFileChanged(TableDescriptor table, out FileStateSnapshot? diskState)
    {
        diskState = null;
        if (_repo == null || SelectedLocale == null) return false;
        var path = _repo.GetTableFilePath(SelectedLocale.Code, table);
        diskState = LocaleRepository.ComputeFileState(path);
        if (diskState == null) return false;

        if (!_tableFileStates.TryGetValue(table.Id, out var recorded))
        {
            return false;
        }

        if (diskState.LastWriteTimeUtc == recorded.LastWriteTimeUtc
            && string.Equals(diskState.Sha256Hex, recorded.Sha256Hex, StringComparison.Ordinal))
        {
            return false;
        }

        // Only treat as changed if the actual SHA-256 content differs
        return !string.Equals(diskState.Sha256Hex, recorded.Sha256Hex, StringComparison.Ordinal);
    }

    private void HandleExternalChangeForTable(TableDescriptor table, bool isBeforeWrite)
    {
        if (_repo == null || SelectedLocale == null) return;
        if (!_tableCache.TryGetValue(table.Id, out var entries)) return;

        var prevSelectedKey = ReferenceEquals(SelectedTable, table) ? SelectedEntry?.Key : null;

        // Clean state: silently reload from disk without overwriting anything
        if (table.ModifiedCount == 0)
        {
            _isSavingOrMerging = true;
            try
            {
                var protectedKeys = _repo.LoadProtectedKeys(SelectedLocale.Code);
                var reloaded = _repo.LoadTable(SelectedLocale.Code, table, protectedKeys);
                foreach (var e in reloaded)
                {
                    _entrySnapshots[e] = new EntryStatSnapshot(e.IsUntranslated, e.HasWarning, e.IsModified);
                    AttachEntryListener(e, table);
                }
                _tableCache[table.Id] = reloaded;
                RecalculateTableStats(table, reloaded);
                RecalculateOverallStats();
                RecordTableFileState(table);

                if (ReferenceEquals(SelectedTable, table))
                {
                    RefreshEntriesView();
                    if (prevSelectedKey != null)
                    {
                        var match = _filteredEntries.FirstOrDefault(e => e.Key == prevSelectedKey);
                        SelectedEntry = match ?? _filteredEntries.FirstOrDefault();
                    }
                    else
                    {
                        SelectedEntry = _filteredEntries.FirstOrDefault();
                    }
                    RebuildZenFields();
                }

                SyncStatus = SyncStatusKind.ReloadedFromDisk;
                SyncStatusTooltip = $"Reloaded {table.RelativePath} after external change on disk.";
                StatusMessage = $"Reloaded {table.ShortName} from disk (external change detected).";
            }
            finally
            {
                _isSavingOrMerging = false;
            }
            return;
        }

        // Dirty state: 3-way merge flat JSON dicts so we never silently overwrite external edits
        if (table.Kind is TableKind.FlatDict or TableKind.RegexDict or TableKind.DetailStrings)
        {
            ThreeWayMergeFlatTable(table, entries, isBeforeWrite);
        }
        else
        {
            SyncStatus = SyncStatusKind.Conflict;
            SyncStatusTooltip = $"External change detected in {table.RelativePath} while you have unsaved edits.";
            StatusMessage = $"Conflict: {table.ShortName} changed on disk while modified locally. Resolve before saving.";
        }
    }

    private bool ThreeWayMergeFlatTable(TableDescriptor table, List<TranslationEntry> entries, bool writeAfterMerge)
    {
        if (_repo == null || SelectedLocale == null) return false;
        var path = _repo.GetTableFilePath(SelectedLocale.Code, table);
        var diskDict = _repo.ReadFlatDictSafe(path);

        var localChangedOnly = new Dictionary<string, string>(StringComparer.Ordinal);
        var conflicts = new List<ExternalKeyConflict>();
        var byKey = new Dictionary<string, TranslationEntry>(entries.Count, StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            byKey[entry.Key] = entry;
            bool hasDisk = diskDict.TryGetValue(entry.Key, out var diskVal);
            string diskText = hasDisk ? diskVal! : string.Empty;
            string baseText = entry.OriginalTargetText;
            string localText = entry.TargetText;

            bool localChanged = entry.IsModified;
            bool diskChanged = hasDisk && !string.Equals(diskText, baseText, StringComparison.Ordinal);

            if (!localChanged && diskChanged)
            {
                // Changed only on disk -> take disk silently
                entry.SetTargetSilently(diskText);
            }
            else if (localChanged && !diskChanged)
            {
                // Changed only locally -> keep local edit for patch write
                localChangedOnly[entry.Key] = localText;
            }
            else if (localChanged && diskChanged)
            {
                if (string.Equals(localText, diskText, StringComparison.Ordinal))
                {
                    // Both sides converged on the exact same value
                    entry.SetTargetSilently(diskText);
                }
                else
                {
                    conflicts.Add(new ExternalKeyConflict
                    {
                        Key = entry.Key,
                        BaseValue = baseText,
                        LocalValue = localText,
                        DiskValue = diskText,
                        Choice = DiskConflictChoice.KeepDisk
                    });
                }
            }
        }

        if (conflicts.Count > 0)
        {
            SyncStatus = SyncStatusKind.Conflict;
            SyncStatusTooltip = $"{conflicts.Count} conflicting key(s) in {table.RelativePath}.";

            bool applied = PromptDiskConflict?.Invoke(table.RelativePath, conflicts) ?? false;
            if (!applied)
            {
                StatusMessage = $"Paused save for {table.ShortName}: {conflicts.Count} conflict(s) unresolved.";
                return false;
            }

            foreach (var c in conflicts)
            {
                if (!byKey.TryGetValue(c.Key, out var entry)) continue;
                if (c.Choice == DiskConflictChoice.KeepLocal)
                {
                    localChangedOnly[c.Key] = c.LocalValue;
                }
                else
                {
                    entry.SetTargetSilently(c.DiskValue);
                }
            }
        }

        // Write ONLY local winning keys onto the latest disk file using MinimalJsonPatcher
        _isSavingOrMerging = true;
        try
        {
            if (writeAfterMerge && localChangedOnly.Count > 0)
            {
                _suppressWatcherUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
                _repo.SaveFlatDictPatch(SelectedLocale.Code, table, localChangedOnly);
                foreach (var key in localChangedOnly.Keys)
                {
                    if (byKey.TryGetValue(key, out var e)) e.MarkSaved();
                }
            }

            RecordTableFileState(table);
            RecalculateTableStats(table, entries);
            RecalculateOverallStats();
            TablesView.Refresh();
            RebuildZenFields();

            SyncStatus = table.ModifiedCount > 0 ? SyncStatusKind.Unsaved : SyncStatusKind.Saved;
            SyncStatusTooltip = conflicts.Count > 0
                ? $"Merged {table.RelativePath} ({conflicts.Count} conflict(s) resolved)."
                : $"3-way merged {table.RelativePath} with external disk edits.";
            StatusMessage = SyncStatusTooltip;
            return true;
        }
        finally
        {
            _isSavingOrMerging = false;
        }
    }

    private void SaveTableWithConflictCheck(TableDescriptor table, bool isAutoSave)
    {
        if (_repo == null || SelectedLocale == null || _isSavingOrMerging) return;
        if (!_tableCache.TryGetValue(table.Id, out var entries)) return;
        if (table.ModifiedCount == 0)
        {
            SyncStatus = TotalUnsavedCount > 0 ? SyncStatusKind.Unsaved : SyncStatusKind.Saved;
            return;
        }

        if (HasDiskFileChanged(table, out _))
        {
            if (table.Kind is TableKind.FlatDict or TableKind.RegexDict or TableKind.DetailStrings)
            {
                ThreeWayMergeFlatTable(table, entries, writeAfterMerge: true);
                return;
            }
            SyncStatus = SyncStatusKind.Conflict;
            SyncStatusTooltip = $"Cannot overwrite {table.RelativePath}: file changed externally.";
            StatusMessage = SyncStatusTooltip;
            return;
        }

        _isSavingOrMerging = true;
        try
        {
            _suppressWatcherUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
            _repo.SaveTable(SelectedLocale.Code, table, entries);
            RecordTableFileState(table);
            RecalculateTableStats(table, entries);
            RecalculateOverallStats();
            TablesView.Refresh();

            OnPropertyChanged(nameof(HasCurrentTableUnsaved));
            OnPropertyChanged(nameof(CurrentTableUnsavedCount));
            OnPropertyChanged(nameof(ZenTableProgressRatio));
            OnPropertyChanged(nameof(ZenTableProgressLabel));
            OnPropertyChanged(nameof(ZenTableProgressPercentText));

            SyncStatus = TotalUnsavedCount > 0 ? SyncStatusKind.Unsaved : SyncStatusKind.Saved;
            SyncStatusTooltip = isAutoSave
                ? $"Auto-saved {table.RelativePath} at {DateTime.Now:HH:mm:ss}."
                : $"Saved {table.RelativePath} at {DateTime.Now:HH:mm:ss}.";
            StatusMessage = isAutoSave
                ? $"Auto-saved {table.RelativePath} ({SelectedLocale.Code})"
                : $"Saved {table.RelativePath} ({SelectedLocale.Code})";
        }
        finally
        {
            _isSavingOrMerging = false;
        }
    }
}
