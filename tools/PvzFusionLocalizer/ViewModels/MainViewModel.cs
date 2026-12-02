using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using PvzFusionLocalizer.Models;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private LocaleRepository? _repo;
    private readonly BuildRunnerService _builder = new();
    private CancellationTokenSource? _buildCts;

    private string _repoRoot = string.Empty;
    private LocaleManifest? _selectedLocale;
    private TableDescriptor? _selectedTable;
    private TranslationEntry? _selectedEntry;
    private string _searchText = string.Empty;
    private bool _onlyUntranslated;
    private bool _onlyWarnings;
    private string? _selectedTexture;
    private BitmapImage? _referenceTextureImage;
    private BitmapImage? _targetTextureImage;
    private string _selectedPlatform = "PC";
    private string _selectedVariant = "lite";
    private string _pcDir = @"build\PC_PVZ-Fusion-4.2";
    private string _baseApk = @"build\pvzrh4.2.apk";
    private string _statusMessage = "Ready";
    private bool _isBuilding;
    private readonly StringBuilder _logBuilder = new();

    public ObservableCollection<LocaleManifest> Locales { get; } = new();
    public ObservableCollection<TableDescriptor> Tables { get; } = new();
    public ObservableCollection<TranslationEntry> Entries { get; } = new();
    public ObservableCollection<string> Textures { get; } = new();

    public ICollectionView EntriesView { get; }

    public IReadOnlyList<string> Platforms { get; } = new[] { "PC", "Android" };
    public IReadOnlyList<string> Variants { get; } = new[] { "lite", "enhanced" };

    public MainViewModel()
    {
        EntriesView = CollectionViewSource.GetDefaultView(Entries);
        EntriesView.Filter = FilterEntry;

        var detected = LocaleRepository.FindRepoRoot(AppContext.BaseDirectory)
                       ?? LocaleRepository.FindRepoRoot(Environment.CurrentDirectory);
        if (detected != null)
        {
            LoadRepository(detected);
        }
    }

    public string RepoRoot
    {
        get => _repoRoot;
        set { _repoRoot = value; OnPropertyChanged(); }
    }

    public LocaleManifest? SelectedLocale
    {
        get => _selectedLocale;
        set
        {
            if (_selectedLocale == value) return;
            _selectedLocale = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentFontLabel));
            LoadLocaleData();
        }
    }

    public TableDescriptor? SelectedTable
    {
        get => _selectedTable;
        set
        {
            if (_selectedTable == value) return;
            _selectedTable = value;
            OnPropertyChanged();
            LoadSelectedTableEntries();
        }
    }

    public TranslationEntry? SelectedEntry
    {
        get => _selectedEntry;
        set { _selectedEntry = value; OnPropertyChanged(); }
    }

    public string SearchText
    {
        get => _searchText;
        set { _searchText = value; OnPropertyChanged(); EntriesView.Refresh(); }
    }

    public bool OnlyUntranslated
    {
        get => _onlyUntranslated;
        set { _onlyUntranslated = value; OnPropertyChanged(); EntriesView.Refresh(); }
    }

    public bool OnlyWarnings
    {
        get => _onlyWarnings;
        set { _onlyWarnings = value; OnPropertyChanged(); EntriesView.Refresh(); }
    }

    public string? SelectedTexture
    {
        get => _selectedTexture;
        set
        {
            if (_selectedTexture == value) return;
            _selectedTexture = value;
            OnPropertyChanged();
            LoadTexturePreviews();
        }
    }

    public BitmapImage? ReferenceTextureImage
    {
        get => _referenceTextureImage;
        private set { _referenceTextureImage = value; OnPropertyChanged(); }
    }

    public BitmapImage? TargetTextureImage
    {
        get => _targetTextureImage;
        private set { _targetTextureImage = value; OnPropertyChanged(); }
    }

    public string CurrentFontLabel => SelectedLocale?.Font ?? "Fonts/English.ttf";

    public string SelectedPlatform
    {
        get => _selectedPlatform;
        set { _selectedPlatform = value; OnPropertyChanged(); }
    }

    public string SelectedVariant
    {
        get => _selectedVariant;
        set { _selectedVariant = value; OnPropertyChanged(); }
    }

    public string PcDir
    {
        get => _pcDir;
        set { _pcDir = value; OnPropertyChanged(); }
    }

    public string BaseApk
    {
        get => _baseApk;
        set { _baseApk = value; OnPropertyChanged(); }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public bool IsBuilding
    {
        get => _isBuilding;
        private set { _isBuilding = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanStartBuild)); }
    }

    public bool CanStartBuild => !IsBuilding && _repo != null && SelectedLocale != null;

    public string BuildLog => _logBuilder.ToString();

    public string SummaryStats
    {
        get
        {
            int total = Entries.Count;
            int untranslated = Entries.Count(e => e.IsUntranslated);
            int warnings = Entries.Count(e => e.HasWarning);
            int modified = Entries.Count(e => e.IsModified);
            return $"{total:N0} rows | {untranslated:N0} untranslated | {warnings:N0} warnings | {modified:N0} unsaved";
        }
    }

    public void LoadRepository(string repoRoot)
    {
        _repo = new LocaleRepository(repoRoot);
        RepoRoot = _repo.RepoRoot;
        Locales.Clear();
        foreach (var loc in _repo.DiscoverLocales())
        {
            Locales.Add(loc);
        }
        SelectedLocale = Locales.FirstOrDefault(l => l.Code.Equals("en", StringComparison.OrdinalIgnoreCase))
                         ?? Locales.FirstOrDefault();
        OnPropertyChanged(nameof(CanStartBuild));
    }

    public void CreateNewLocale(string code, string name, string nativeName, bool seedFromEnglish)
    {
        if (_repo == null) return;
        var manifest = _repo.CreateLocale(code, name, nativeName, seedFromEnglish);
        Locales.Add(manifest);
        SelectedLocale = manifest;
        StatusMessage = $"Created locale '{manifest.Code}' under localization/{manifest.Code}/";
    }

    public void SaveCurrentTable()
    {
        if (_repo == null || SelectedLocale == null || SelectedTable == null) return;
        _repo.SaveTable(SelectedLocale.Code, SelectedTable, Entries);
        OnPropertyChanged(nameof(SummaryStats));
        StatusMessage = $"Saved {SelectedTable.RelativePath} ({SelectedLocale.Code})";
    }

    public void RevalidateEntry(TranslationEntry entry)
    {
        if (SelectedTable == null) return;
        entry.Warning = TranslationLinter.Validate(entry, SelectedTable.Kind);
        OnPropertyChanged(nameof(SummaryStats));
    }

    public void SetLocaleFont(string sourceTtfPath)
    {
        if (_repo == null || SelectedLocale == null) return;
        var fontsDir = Path.Combine(_repo.LocalizationRoot, SelectedLocale.Code, "Fonts");
        Directory.CreateDirectory(fontsDir);
        var fileName = Path.GetFileName(sourceTtfPath);
        var destPath = Path.Combine(fontsDir, fileName);
        if (!string.Equals(Path.GetFullPath(sourceTtfPath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceTtfPath, destPath, overwrite: true);
        }
        SelectedLocale.Font = $"Fonts/{fileName}";
        _repo.SaveManifest(SelectedLocale);
        OnPropertyChanged(nameof(CurrentFontLabel));
        StatusMessage = $"Updated font for '{SelectedLocale.Code}' to Fonts/{fileName}";
    }

    public void ReplaceSelectedTexture(string sourceImagePath)
    {
        if (_repo == null || SelectedLocale == null || string.IsNullOrEmpty(SelectedTexture)) return;
        var destPath = Path.Combine(_repo.LocalizationRoot, SelectedLocale.Code, "Textures",
            SelectedTexture.Replace('/', Path.DirectorySeparatorChar));
        var destDir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
        File.Copy(sourceImagePath, destPath, overwrite: true);
        LoadTexturePreviews();
        StatusMessage = $"Replaced texture {SelectedTexture} ({SelectedLocale.Code})";
    }

    public async Task RunBuildAsync()
    {
        if (_repo == null || SelectedLocale == null || IsBuilding) return;
        IsBuilding = true;
        _buildCts = new CancellationTokenSource();
        AppendLog($"=== Starting {SelectedPlatform} ({SelectedVariant}) build for locale '{SelectedLocale.Code}' ===");

        try
        {
            var args = new List<string>
            {
                "--locale", SelectedLocale.Code,
                "--variant", SelectedVariant
            };
            string script;
            if (SelectedPlatform == "PC")
            {
                script = "scripts/build_pc.py";
                if (!string.IsNullOrWhiteSpace(PcDir))
                {
                    args.Add("--pc-dir");
                    args.Add(PcDir);
                }
            }
            else
            {
                script = "scripts/build_android.py";
                if (!string.IsNullOrWhiteSpace(BaseApk))
                {
                    args.Add("--base-apk");
                    args.Add(BaseApk);
                }
            }

            int code = await _builder.RunScriptAsync(_repo.RepoRoot, script, args, AppendLog, _buildCts.Token);
            StatusMessage = code == 0 ? $"Build succeeded ({SelectedPlatform} / {SelectedLocale.Code})" : $"Build failed (exit code {code})";
            AppendLog($"=== Finished with exit code {code} ===");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Build cancelled.";
            AppendLog("=== Build cancelled by user ===");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Build error: {ex.Message}";
            AppendLog($"ERROR: {ex.Message}");
        }
        finally
        {
            IsBuilding = false;
            _buildCts?.Dispose();
            _buildCts = null;
        }
    }

    public async Task RunAuditAsync()
    {
        if (_repo == null || SelectedLocale == null || IsBuilding) return;
        IsBuilding = true;
        _buildCts = new CancellationTokenSource();
        var stringsDir = Path.Combine(_repo.LocalizationRoot, SelectedLocale.Code, "Strings");
        var metaOrig = Path.Combine(_repo.RepoRoot, PcDir, "PlantsVsZombiesRH_Data", "il2cpp_data", "Metadata", "global-metadata.dat.orig");
        if (!File.Exists(metaOrig))
        {
            metaOrig = Path.Combine(_repo.RepoRoot, PcDir, "PlantsVsZombiesRH_Data", "il2cpp_data", "Metadata", "global-metadata.dat");
        }
        var bundleOrig = Path.Combine(_repo.RepoRoot, PcDir, "PlantsVsZombiesRH_Data", "data.unity3d.orig");
        if (!File.Exists(bundleOrig))
        {
            bundleOrig = Path.Combine(_repo.RepoRoot, PcDir, "PlantsVsZombiesRH_Data", "data.unity3d");
        }

        AppendLog($"=== Running CJK Audit for locale '{SelectedLocale.Code}' ===");
        try
        {
            var args = new List<string>
            {
                "--metadata", metaOrig,
                "--bundle", bundleOrig,
                "--strings-dir", stringsDir
            };
            int code = await _builder.RunScriptAsync(_repo.RepoRoot, "scripts/audit_remaining_cjk.py", args, AppendLog, _buildCts.Token);
            StatusMessage = code == 0 ? "CJK audit complete." : $"Audit exited with code {code}";
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR: {ex.Message}");
        }
        finally
        {
            IsBuilding = false;
            _buildCts?.Dispose();
            _buildCts = null;
        }
    }

    public void StopBuild()
    {
        _buildCts?.Cancel();
        _builder.StopActiveProcess();
    }

    public void ClearLog()
    {
        _logBuilder.Clear();
        OnPropertyChanged(nameof(BuildLog));
    }

    private void AppendLog(string line)
    {
        App.Current?.Dispatcher.Invoke(() =>
        {
            _logBuilder.AppendLine(line);
            OnPropertyChanged(nameof(BuildLog));
        });
    }

    private void LoadLocaleData()
    {
        Tables.Clear();
        Textures.Clear();
        Entries.Clear();
        if (_repo == null || SelectedLocale == null) return;

        foreach (var table in _repo.GetTablesForLocale(SelectedLocale.Code))
        {
            Tables.Add(table);
        }
        SelectedTable = Tables.FirstOrDefault();

        foreach (var tex in _repo.ListTextures(SelectedLocale.Code))
        {
            Textures.Add(tex);
        }
        SelectedTexture = Textures.FirstOrDefault();
    }

    private void LoadSelectedTableEntries()
    {
        Entries.Clear();
        if (_repo == null || SelectedLocale == null || SelectedTable == null)
        {
            OnPropertyChanged(nameof(SummaryStats));
            return;
        }

        foreach (var entry in _repo.LoadTable(SelectedLocale.Code, SelectedTable))
        {
            entry.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TranslationEntry.TargetText))
                {
                    RevalidateEntry(entry);
                }
            };
            Entries.Add(entry);
        }

        SelectedEntry = Entries.FirstOrDefault();
        EntriesView.Refresh();
        OnPropertyChanged(nameof(SummaryStats));
        StatusMessage = $"Loaded {SelectedTable.DisplayName}";
    }

    private bool FilterEntry(object obj)
    {
        if (obj is not TranslationEntry entry) return false;
        if (OnlyUntranslated && !entry.IsUntranslated) return false;
        if (OnlyWarnings && !entry.HasWarning) return false;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            return entry.Key.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                   || entry.SourceChinese.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                   || entry.EnglishReference.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                   || entry.TargetText.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private void LoadTexturePreviews()
    {
        ReferenceTextureImage = null;
        TargetTextureImage = null;
        if (_repo == null || SelectedLocale == null || string.IsNullOrEmpty(SelectedTexture)) return;

        var rel = SelectedTexture.Replace('/', Path.DirectorySeparatorChar);
        ReferenceTextureImage = LoadBitmapUnlocked(Path.Combine(_repo.LocalizationRoot, "en", "Textures", rel));
        TargetTextureImage = LoadBitmapUnlocked(Path.Combine(_repo.LocalizationRoot, SelectedLocale.Code, "Textures", rel));
    }

    private static BitmapImage? LoadBitmapUnlocked(string path)
    {
        if (!File.Exists(path)) return null;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path, UriKind.Absolute);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
