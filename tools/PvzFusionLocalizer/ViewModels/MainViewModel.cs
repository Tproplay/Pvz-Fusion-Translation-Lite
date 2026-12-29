using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Models;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.ViewModels;

public sealed record PageSizeOption(int Size, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class MainViewModel : INotifyPropertyChanged
{
    private readonly record struct EntryStatSnapshot(bool IsUntranslated, bool HasWarning, bool IsModified);

    private LocaleRepository? _repo;
    private readonly BuildRunnerService _builder = new();
    private readonly RepoSyncService _repoSync = new();
    private readonly AppUpdaterService _appUpdater = new();
    private CancellationTokenSource? _buildCts;
    private readonly Dictionary<string, List<TranslationEntry>> _tableCache = new(StringComparer.Ordinal);
    private readonly Dictionary<TranslationEntry, EntryStatSnapshot> _entrySnapshots = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TranslationEntry, GlossaryEntry> _glossarySyncMap = new(ReferenceEqualityComparer.Instance);
    private readonly StringBuilder _logBuilder = new();
    private readonly StringBuilder _debugLogBuilder = new();
    private readonly AppSettings _settings;

    private readonly DispatcherTimer _buildTimer;
    private readonly DispatcherTimer _entrySearchDebounce;
    private readonly DispatcherTimer _globalSearchDebounce;
    private readonly DispatcherTimer _glossarySearchDebounce;
    private readonly DispatcherTimer _tableSearchDebounce;
    private readonly DispatcherTimer _textureSearchDebounce;
    private readonly DispatcherTimer _lintDebounce;
    private (TranslationEntry Entry, TableDescriptor Table)? _pendingLintTarget;
    private DateTime _buildStartUtc;

    // Pre-compiled search regex + pagination across filtered rows
    private Regex? _compiledSearchRegex;
    private bool _searchRegexInvalid;
    private List<TranslationEntry> _filteredEntries = new();
    private PageSizeOption _selectedPageSizeOption;
    private int _currentPage = 1;
    private int _totalPages = 1;
    private bool _isZenMode;
    private bool _isMoreMenuOpen;
    private bool _isFilterMenuOpen;
    private bool _isToolsMenuOpen;
    private bool _isShortcutsOverlayOpen;

    // Column & Inspector visibility (persisted)
    private bool _showKeyColumn = true;
    private bool _showChineseColumn = true;
    private bool _showEnglishColumn = true;
    private bool _showTargetColumn = true;
    private bool _showWarningColumn = true;
    private bool _showEntryInspector = true;
    private bool _showInspectorReference = true;
    private bool _showInspectorPreview = true;
    private bool _syncZenScroll;
    private string _zenTagDisplayMode = "Dim";
    private bool _zenShowSourceByDefault;
    private string _zenSingleLayoutMode = string.Empty;
    private bool _zenFollowCaret = true;
    private string _zenEditorFont = "Mono";
    private readonly Dictionary<string, bool> _zenSourceExpandedByFieldType = new(StringComparer.OrdinalIgnoreCase);
    private string _zenActiveFieldName = string.Empty;
    private bool _isUpdatingZenFields;
    private readonly Dictionary<TranslationEntry, Dictionary<string, string>> _fieldOverflowWarnings = new();
    private string _zenPreviewOverflowMessage = string.Empty;
    private readonly DispatcherTimer _zenFieldLintDebounce;
    private ZenFieldCard? _pendingZenLintCard;

    public ObservableCollection<ZenFieldCard> ZenFields { get; } = new();
    public ObservableCollection<ZenFieldCard> ZenOverflowItems { get; } = new();
    public ZenFieldCard? SingleZenCard => ZenFields.Count > 0 && !IsStructuredZenEntry ? ZenFields[0] : null;
    public IReadOnlyList<(string Key, string Reason)> LastRoundTripFailures { get; private set; } = Array.Empty<(string, string)>();

    // O(1) cached locale-wide KPIs
    private int _overallTotalCount;
    private int _overallTranslatedCount;
    private int _overallWarningCount;
    private int _totalUnsavedCount;
    private int _localizedTextureCount;
    private int _glossaryPlantCount;
    private int _glossaryZombieCount;

    private string _activeSection = "Dashboard";
    private bool _isLightTheme;
    private bool _isSidebarCollapsed;
    private bool _autoScrollLog = true;
    private bool _autoCheckTranslationUpdates = true;
    private bool _autoCheckAppUpdates = true;
    private bool _skipRepoSetupPrompt;
    private bool _isDebugMode;
    private readonly bool _launchedWithDebugFlag;
    private bool _isCheckingUpdates;
    private bool _isDownloadingUpdates;
    private bool _hasTranslationUpdate;
    private bool _updateBannerDismissed;
    private string _translationUpdateSummary = "Check GitHub for the latest translation commits.";
    private bool _isCheckingAppUpdate;
    private bool _isUpdatingApp;
    private bool _hasAppUpdate;
    private bool _appUpdateBannerDismissed;
    private AppUpdateStatus? _latestAppUpdateStatus;
    private string _appUpdateSummary = "Check GitHub for new PvZ Fusion Localizer releases.";

    private string _repoRoot = string.Empty;
    private LocaleManifest? _selectedLocale;
    private TableDescriptor? _selectedTable;
    private TranslationEntry? _selectedEntry;

    // Table sidebar filter
    private string _tableSearchText = string.Empty;
    private string _selectedTableCategory = "All";

    // Entry filters
    private string _searchText = string.Empty;
    private bool _useRegexSearch;
    private bool _caseSensitiveSearch;
    private bool _onlyUntranslated;
    private bool _onlyWarnings;
    private bool _onlyModified;
    private bool _onlyProtected;

    // Search & Replace (Unified Cross-Table)
    private string _replaceText = string.Empty;
    private bool _findReplaceUseRegex;
    private bool _findReplaceCaseSensitive;
    private SearchScopeField _selectedSearchScope = SearchScopeField.All;
    private GlobalSearchResult? _selectedGlobalSearchResult;
    private SearchTableOption? _selectedGlobalSearchTableOption;
    private TableDescriptor? _activeTableChip;
    private string _globalSearchError = string.Empty;
    private string _globalSearchSummary = "Type at least 2 characters to search";
    private bool _isSearchingGlobal;
    private int _totalSearchMatchCount;
    private bool _isSearchTruncated;
    private bool _isRestoringSearchSettings;
    private CancellationTokenSource? _globalSearchCts;
    private List<GlobalSearchMatch> _fullSearchMatches = new();
    private readonly HashSet<TranslationEntry> _excludedEntries = new();
    private List<(TranslationEntry Entry, string PreviousTarget)>? _lastBatchReplaceUndo;
    private string _lastReplaceSummary = string.Empty;

    // Plant & Zombie Glossary Panel
    private bool _isGlossaryOpen = true;
    private string _glossarySearchText = string.Empty;
    private string _glossaryCategoryFilter = "All";
    private bool _glossaryAutoMatch;

    // Regex tester
    private string _regexTestInput = string.Empty;
    private string _regexTestResult = string.Empty;
    private bool _regexTestMatched;

    // Global search
    private string _globalSearchQuery = string.Empty;

    // Assets & Font
    private FontFamily? _previewFontFamily;
    private string _fontPreviewText = "Plants vs. Zombies Fusion — The quick brown fox jumps over 0123456789! áéíóú ñ ç ü ß ЖДФ ăâđêôơư";
    private double _fontPreviewSize = 22;
    private string _textureSearchText = string.Empty;
    private string _textureFilterMode = "All";
    private TextureItem? _selectedTextureItem;
    private BitmapImage? _referenceTextureImage;
    private BitmapImage? _targetTextureImage;
    private string _referenceTextureMeta = "No reference image";
    private string _targetTextureMeta = "Using English fallback";
    private bool _hasTextureDimensionMismatch;
    private string _textureZoomMode = "Fit";

    // Build & Audit + Editor Settings
    private string _selectedPlatform = "PC";
    private string _selectedVariant = "lite";
    private bool _buildStrings = true;
    private bool _buildTextures = true;
    private bool _buildEnhancedTextures;
    private bool _buildAudios;
    private bool _showRichTextInGrid;
    private bool _wrapGridText = true;
    private bool _colorTagRegexPatterns = true;
    private bool _enableTagAutocomplete = true;
    private string _pcDir = @"build\PC_PVZ-Fusion-4.2";
    private string _baseApk = @"build\pvzrh4.2.apk";
    private string _statusMessage = "Ready — open a PvZ Fusion localization repository to begin.";
    private bool _isBuilding;
    private string _buildElapsedText = "00:00";

    public ObservableCollection<LocaleManifest> Locales { get; } = new();
    public ObservableCollection<TableDescriptor> Tables { get; } = new();
    public BulkObservableCollection<TranslationEntry> Entries { get; } = new();
    public BulkObservableCollection<TextureItem> Textures { get; } = new();
    public BulkObservableCollection<GlossaryEntry> GlossaryEntries { get; } = new();
    public ObservableCollection<string> InsertableTokens { get; } = new();
    public BulkObservableCollection<GlobalSearchResult> GlobalSearchResults { get; } = new();
    public ObservableCollection<SearchTableOption> GlobalSearchTableOptions { get; } = new();
    public ObservableCollection<TableChipItem> GlobalSearchTableChips { get; } = new();

    public sealed record SearchTableOption(string Label, TableDescriptor? Table);
    public sealed record SearchScopeOption(string Label, SearchScopeField Scope);
    public sealed record ReplaceSample(string TableName, string Key, string OldTarget, string NewTarget);
    public sealed record ReplacePreviewInfo(int MatchCount, int TableCount, int SkippedProtected, List<ReplaceSample> Samples);

    public sealed class TableChipItem : INotifyPropertyChanged
    {
        private bool _isActive;
        public required TableDescriptor Table { get; init; }
        public required int Count { get; init; }
        public string Label => $"{Table.ShortName} ({Count:N0})";

        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (_isActive == value) return;
                _isActive = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public IReadOnlyList<SearchScopeOption> SearchScopeOptions { get; } = new[]
    {
        new SearchScopeOption("All Fields", SearchScopeField.All),
        new SearchScopeOption("Target", SearchScopeField.Target),
        new SearchScopeOption("Source (ZH)", SearchScopeField.Source),
        new SearchScopeOption("English", SearchScopeField.English)
    };

    public ICollectionView TablesView { get; }
    public ICollectionView EntriesView { get; }
    public ICollectionView TexturesView { get; }
    public ICollectionView GlossaryView { get; }
    public ICollectionView GlobalSearchResultsView { get; }

    public IReadOnlyList<string> Platforms { get; } = new[] { "PC", "Android" };
    public IReadOnlyList<string> Variants { get; } = new[] { "lite", "enhanced" };
    public IReadOnlyList<string> TableCategories { get; } = new[] { "All", "Strings", "Almanac", "Enums" };
    public IReadOnlyList<string> TextureFilterModes { get; } = new[] { "All", "Localized", "Fallback" };
    public IReadOnlyList<string> TextureZoomModes { get; } = new[] { "Fit", "100%", "200%" };
    public IReadOnlyList<string> GlossaryCategories { get; } = new[] { "All", "Plant", "Zombie", "Extra" };
    public IReadOnlyList<RichTagSuggestion> TagSuggestions { get; } = RichTextHelper.DefaultSuggestions;
    public IReadOnlyList<PageSizeOption> PageSizeOptions { get; } = new PageSizeOption[]
    {
        new(50, "50 rows"),
        new(100, "100 rows"),
        new(250, "250 rows"),
        new(500, "500 rows"),
        new(0, "All rows")
    };

    public MainViewModel(bool debugFlag = false)
    {
        _settings = SettingsService.Load();
        _launchedWithDebugFlag = debugFlag;
        _isDebugMode = _settings.IsDebugMode || debugFlag;
        _selectedPlatform = _settings.SelectedPlatform;
        _selectedVariant = _settings.SelectedVariant;
        _buildStrings = _settings.BuildStrings;
        _buildTextures = _settings.BuildTextures;
        _buildEnhancedTextures = _settings.BuildEnhancedTextures;
        _buildAudios = _settings.BuildAudios;
        _showRichTextInGrid = _settings.ShowRichTextInGrid;
        _wrapGridText = _settings.WrapGridText;
        _colorTagRegexPatterns = _settings.ColorTagRegexPatterns;
        _enableTagAutocomplete = _settings.EnableTagAutocomplete;
        _pcDir = _settings.PcDir;
        _baseApk = _settings.BaseApk;
        _isLightTheme = _settings.IsLightTheme;
        _isSidebarCollapsed = _settings.IsSidebarCollapsed;
        _autoScrollLog = _settings.AutoScrollLog;
        _autoCheckTranslationUpdates = _settings.AutoCheckTranslationUpdates;
        _autoCheckAppUpdates = _settings.AutoCheckAppUpdates;
        _skipRepoSetupPrompt = _settings.SkipRepoSetupPrompt;
        _isGlossaryOpen = _settings.IsGlossaryOpen;
        _showKeyColumn = _settings.ShowKeyColumn;
        _showChineseColumn = _settings.ShowChineseColumn;
        _showEnglishColumn = _settings.ShowEnglishColumn;
        _showTargetColumn = _settings.ShowTargetColumn;
        _showWarningColumn = _settings.ShowWarningColumn;
        _showEntryInspector = _settings.ShowEntryInspector;
        _showInspectorReference = _settings.ShowInspectorReference;
        _showInspectorPreview = _settings.ShowInspectorPreview;
        _syncZenScroll = _settings.SyncZenScroll;
        _zenTagDisplayMode = string.IsNullOrWhiteSpace(_settings.ZenTagDisplayMode) ? "Dim" : _settings.ZenTagDisplayMode;
        _zenShowSourceByDefault = _settings.ZenShowSourceByDefault;
        _zenSingleLayoutMode = _settings.ZenSingleLayoutMode is "SideBySide" or "Stacked" or "EditorOnly"
            ? _settings.ZenSingleLayoutMode
            : string.Empty;
        _zenFollowCaret = _settings.ZenFollowCaret;
        _zenEditorFont = _settings.ZenEditorFont is "Mono" or "Proportional" ? _settings.ZenEditorFont : "Mono";
        InitNameAuditSettings();

        _zenFieldLintDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _zenFieldLintDebounce.Tick += (_, _) =>
        {
            _zenFieldLintDebounce.Stop();
            var pending = _pendingZenLintCard;
            _pendingZenLintCard = null;
            if (pending != null && ZenFields.Contains(pending))
            {
                if (IsStructuredZenEntry) EvaluateZenFieldOverflow(pending);
                RefreshZenFieldLints();
                OnPropertyChanged(nameof(ZenFieldsTotalLengthSummary));
                OnPropertyChanged(nameof(ZenFieldsTotalLengthState));
            }
        };
#if DEBUG
        ParagraphMatcher.ValidateSelf();
#endif
        _selectedPageSizeOption = PageSizeOptions.FirstOrDefault(o => o.Size == _settings.PageSize) ?? PageSizeOptions[1];

        _isRestoringSearchSettings = true;
        _findReplaceUseRegex = _settings.SearchUseRegex;
        _findReplaceCaseSensitive = _settings.SearchCaseSensitive;
        _selectedSearchScope = Enum.TryParse<SearchScopeField>(_settings.SearchScope, true, out var parsedScope)
            ? parsedScope
            : SearchScopeField.All;
        _isRestoringSearchSettings = false;

        TablesView = CollectionViewSource.GetDefaultView(Tables);
        TablesView.Filter = FilterTable;
        TablesView.SortDescriptions.Add(new SortDescription(nameof(TableDescriptor.IsComplete), ListSortDirection.Ascending));
        TablesView.SortDescriptions.Add(new SortDescription(nameof(TableDescriptor.HasWarnings), ListSortDirection.Descending));

        EntriesView = CollectionViewSource.GetDefaultView(Entries);

        TexturesView = CollectionViewSource.GetDefaultView(Textures);
        TexturesView.Filter = FilterTexture;

        GlossaryView = CollectionViewSource.GetDefaultView(GlossaryEntries);
        GlossaryView.Filter = FilterGlossaryEntry;

        GlobalSearchResultsView = CollectionViewSource.GetDefaultView(GlobalSearchResults);
        GlobalSearchResultsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(GlobalSearchResult.TableName)));

        _buildTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _buildTimer.Tick += (_, _) =>
        {
            var elapsed = DateTime.UtcNow - _buildStartUtc;
            BuildElapsedText = $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
            OnPropertyChanged(nameof(SummaryStats));
        };
        BuildConsole.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(BuildLogViewModel.CountsSummary) or nameof(BuildLogViewModel.ErrorCount) or nameof(BuildLogViewModel.WarningCount))
            {
                OnPropertyChanged(nameof(SummaryStats));
            }
        };

        _entrySearchDebounce = CreateDebounceTimer(200, RefreshEntriesView);
        _globalSearchDebounce = CreateDebounceTimer(200, RunGlobalSearch);
        _glossarySearchDebounce = CreateDebounceTimer(140, () => GlossaryView.Refresh());
        _tableSearchDebounce = CreateDebounceTimer(120, () => TablesView.Refresh());
        _textureSearchDebounce = CreateDebounceTimer(140, () => TexturesView.Refresh());
        _lintDebounce = CreateDebounceTimer(150, FlushPendingLint);

        var detected = (!string.IsNullOrWhiteSpace(_settings.LastRepoRoot) && Directory.Exists(_settings.LastRepoRoot)
                           ? LocaleRepository.FindRepoRoot(_settings.LastRepoRoot)
                           : null)
                       ?? LocaleRepository.FindRepoRoot(AppContext.BaseDirectory)
                       ?? LocaleRepository.FindRepoRoot(Environment.CurrentDirectory);

        if (detected != null)
        {
            LoadRepository(detected, _settings.LastLocaleCode);
        }
        LogDebug("Startup", $"Initialized Localizer (DebugMode={_isDebugMode}, Repo={detected ?? "(none)"})");
    }

    private static DispatcherTimer CreateDebounceTimer(int milliseconds, Action callback)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            callback();
        };
        return timer;
    }

    private static void RestartTimer(DispatcherTimer timer)
    {
        timer.Stop();
        timer.Start();
    }

    // --- Navigation & Theme ---

    private static readonly Dictionary<string, string> SectionTitleMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dashboard"] = "Dashboard",
        ["Editor"] = "String Tables",
        ["Search"] = "Search & Replace",
        ["NameAudit"] = "Name Audit",
        ["Assets"] = "Textures",
        ["Build"] = "Build & Audit",
        ["Locales"] = "Locales",
        ["Help"] = "Help",
        ["Settings"] = "Settings"
    };

    public string ActiveSectionTitle =>
        SectionTitleMap.TryGetValue(_activeSection, out var title) ? title : _activeSection;

    public string ActiveSection
    {
        get => _activeSection;
        set
        {
            if (_activeSection == value) return;
            _activeSection = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ActiveSectionTitle));
            OnPropertyChanged(nameof(SummaryStats));
        }
    }

    public bool IsLightTheme
    {
        get => _isLightTheme;
        set
        {
            if (_isLightTheme == value) return;
            _isLightTheme = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThemeToggleLabel));
            (Application.Current as App)?.ApplyTheme(_isLightTheme);
            PersistSettings();
        }
    }

    public string ThemeToggleLabel => IsLightTheme ? "Switch to Dark" : "Switch to Light";

    public bool IsSidebarCollapsed
    {
        get => _isSidebarCollapsed;
        set
        {
            if (_isSidebarCollapsed == value) return;
            _isSidebarCollapsed = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SidebarWidth));
            OnPropertyChanged(nameof(SidebarCollapseToolTip));
            PersistSettings();
        }
    }

    public double SidebarWidth => IsSidebarCollapsed ? 62 : 212;
    public string SidebarCollapseToolTip => IsSidebarCollapsed ? "Expand Workspace Sidebar" : "Collapse Sidebar to Icons Only";

    public bool AutoScrollLog
    {
        get => _autoScrollLog;
        set
        {
            if (_autoScrollLog == value) return;
            _autoScrollLog = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    // --- Repository & Locale ---

    public bool HasRepo => _repo != null;
    public bool IsMissingRepo => _repo == null;

    public bool AutoCheckTranslationUpdates
    {
        get => _autoCheckTranslationUpdates;
        set
        {
            if (_autoCheckTranslationUpdates == value) return;
            _autoCheckTranslationUpdates = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool AutoCheckAppUpdates
    {
        get => _autoCheckAppUpdates;
        set
        {
            if (_autoCheckAppUpdates == value) return;
            _autoCheckAppUpdates = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool IsCheckingAppUpdate
    {
        get => _isCheckingAppUpdate;
        private set
        {
            if (_isCheckingAppUpdate == value) return;
            _isCheckingAppUpdate = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanCheckAppUpdate));
            OnPropertyChanged(nameof(CanInstallAppUpdate));
        }
    }

    public bool IsUpdatingApp
    {
        get => _isUpdatingApp;
        private set
        {
            if (_isUpdatingApp == value) return;
            _isUpdatingApp = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanCheckAppUpdate));
            OnPropertyChanged(nameof(CanInstallAppUpdate));
        }
    }

    public bool HasAppUpdate
    {
        get => _hasAppUpdate;
        private set
        {
            if (_hasAppUpdate == value) return;
            _hasAppUpdate = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowAppUpdateBanner));
            OnPropertyChanged(nameof(CanInstallAppUpdate));
        }
    }

    public bool ShowAppUpdateBanner => HasAppUpdate && !_appUpdateBannerDismissed;
    public bool CanCheckAppUpdate => !IsCheckingAppUpdate && !IsUpdatingApp;
    public bool CanInstallAppUpdate => HasAppUpdate && !IsCheckingAppUpdate && !IsUpdatingApp;

    public string AppUpdateSummary
    {
        get => _appUpdateSummary;
        private set
        {
            if (_appUpdateSummary == value) return;
            _appUpdateSummary = value;
            OnPropertyChanged();
        }
    }

    public bool SkipRepoSetupPrompt
    {
        get => _skipRepoSetupPrompt;
        set
        {
            if (_skipRepoSetupPrompt == value) return;
            _skipRepoSetupPrompt = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool IsDebugMode
    {
        get => _isDebugMode;
        set
        {
            if (_isDebugMode == value) return;
            _isDebugMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DebugEnvironmentInfo));
            OnPropertyChanged(nameof(DebugLogText));
            LogDebug("Mode", value ? "Debug Mode enabled." : "Debug Mode disabled.");
            PersistSettings();
        }
    }

    public string DebugLogText => _debugLogBuilder.ToString();

    public string DebugEnvironmentInfo
    {
        get
        {
            var (appDir, exePath, variant, isSourceDev) = AppUpdaterService.DetectInstallInfo();
            var settingsFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "PvzFusionLocalizer", "settings.json");
            return $"Process: {exePath}\n" +
                   $"AppDir: {appDir} (variant={variant}, binDevBuild={isSourceDev}, cliDebug={_launchedWithDebugFlag})\n" +
                   $"RepoRoot: {(string.IsNullOrEmpty(RepoRoot) ? "(none)" : RepoRoot)}\n" +
                   $"ActiveLocale: {SelectedLocale?.Code ?? "(none)"} | PC Dir: {PcDir} | Base APK: {BaseApk}\n" +
                   $"Settings: {settingsFile}";
        }
    }

    public void LogDebug(string category, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] [{category}] {message}";
        _debugLogBuilder.AppendLine(line);
        if (_debugLogBuilder.Length > 32000)
        {
            _debugLogBuilder.Remove(0, _debugLogBuilder.Length - 24000);
        }
        OnPropertyChanged(nameof(DebugLogText));
    }

    public void ClearDebugLog()
    {
        _debugLogBuilder.Clear();
        OnPropertyChanged(nameof(DebugLogText));
    }

    public bool IsCheckingUpdates
    {
        get => _isCheckingUpdates;
        private set
        {
            if (_isCheckingUpdates == value) return;
            _isCheckingUpdates = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanCheckUpdates));
            OnPropertyChanged(nameof(CanDownloadUpdates));
        }
    }

    public bool IsDownloadingUpdates
    {
        get => _isDownloadingUpdates;
        private set
        {
            if (_isDownloadingUpdates == value) return;
            _isDownloadingUpdates = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanCheckUpdates));
            OnPropertyChanged(nameof(CanDownloadUpdates));
        }
    }

    public bool HasTranslationUpdate
    {
        get => _hasTranslationUpdate;
        private set
        {
            if (_hasTranslationUpdate == value) return;
            _hasTranslationUpdate = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowUpdateBanner));
            OnPropertyChanged(nameof(CanDownloadUpdates));
        }
    }

    public bool ShowUpdateBanner => HasTranslationUpdate && !_updateBannerDismissed;
    public bool CanCheckUpdates => HasRepo && !IsCheckingUpdates && !IsDownloadingUpdates;
    public bool CanDownloadUpdates => HasRepo && HasTranslationUpdate && !IsCheckingUpdates && !IsDownloadingUpdates;

    public string TranslationUpdateSummary
    {
        get => _translationUpdateSummary;
        private set
        {
            if (_translationUpdateSummary == value) return;
            _translationUpdateSummary = value;
            OnPropertyChanged();
        }
    }

    public string RepoRoot
    {
        get => _repoRoot;
        set
        {
            _repoRoot = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RepoRootDisplay));
            OnPropertyChanged(nameof(HasRepo));
            OnPropertyChanged(nameof(IsMissingRepo));
            OnPropertyChanged(nameof(CanCheckUpdates));
            OnPropertyChanged(nameof(CanDownloadUpdates));
            OnPropertyChanged(nameof(McpConfigJson));
        }
    }

    public string RepoRootDisplay
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_repoRoot) || _repoRoot.Length <= 42)
            {
                return _repoRoot;
            }
            var trimmed = _repoRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var folderName = Path.GetFileName(trimmed);
            var root = Path.GetPathRoot(trimmed) ?? string.Empty;
            if (string.IsNullOrEmpty(folderName))
            {
                return _repoRoot;
            }
            var prefix = root.Length > 0 ? root : trimmed[..Math.Min(10, trimmed.Length)];
            return $"{prefix}...{Path.DirectorySeparatorChar}{folderName}";
        }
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
            OnPropertyChanged(nameof(CanStartBuild));
            LoadLocaleData();
            PersistSettings();
        }
    }

    public TableDescriptor? SelectedTable
    {
        get => _selectedTable;
        set
        {
            if (_selectedTable == value) return;
            _selectedTable = value;
            _currentPage = 1;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsRegexTableSelected));
            OnPropertyChanged(nameof(IsAlmanacTableSelected));
            OnPropertyChanged(nameof(IsZombieAlmanacSelected));
            OnPropertyChanged(nameof(IsStandardPreviewVisible));
            OnPropertyChanged(nameof(AlmanacOuterBg));
            OnPropertyChanged(nameof(AlmanacOuterBorder));
            OnPropertyChanged(nameof(AlmanacInnerBg));
            OnPropertyChanged(nameof(AlmanacInnerBorder));
            OnPropertyChanged(nameof(AlmanacTitleFg));
            OnPropertyChanged(nameof(CanAddEntry));
            LoadSelectedTableEntries();
        }
    }

    public bool IsRegexTableSelected => SelectedTable?.Kind == TableKind.RegexDict;
    public bool IsAlmanacTableSelected => SelectedTable?.Kind is TableKind.AlmanacPlants or TableKind.AlmanacZombies;
    public bool IsZombieAlmanacSelected => SelectedTable?.Kind == TableKind.AlmanacZombies;
    public bool IsStandardPreviewVisible => !IsRegexTableSelected && !IsAlmanacTableSelected;
    public bool CanAddEntry => SelectedTable?.SupportsAddEntry == true && SelectedLocale != null;

    public TranslationEntry? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (_selectedEntry == value) return;
            _selectedEntry = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ZenProgressLabel));
            OnPropertyChanged(nameof(ZenHeaderTitle));
            OnPropertyChanged(nameof(ZenEntryDisplayName));
            OnPropertyChanged(nameof(ZenEntryNumber));
            OnPropertyChanged(nameof(ZenEntryTotalCount));
            OnPropertyChanged(nameof(ZenTableProgressRatio));
            OnPropertyChanged(nameof(ZenTableProgressLabel));
            OnPropertyChanged(nameof(ZenTableProgressPercentText));
            OnPropertyChanged(nameof(IsStructuredZenEntry));
            OnPropertyChanged(nameof(IsCompactSingleZenEntry));
            OnPropertyChanged(nameof(HasMultipleZenEntries));
            OnPropertyChanged(nameof(CanZenNavigatePrev));
            OnPropertyChanged(nameof(CanZenNavigateNext));
            OnPropertyChanged(nameof(CanZenNavigateNextUntranslated));
            OnPropertyChanged(nameof(CanZenNavigateNextWarning));
            RebuildZenFields();
            OnPropertyChanged(nameof(SingleZenCard));
            RefreshActiveEntryTermHints();
            RefreshInsertableTokens();
            EvaluateRegexTest();
            NotifyAlmanacPreview();
            RefreshLintSpans();
            if (_glossaryAutoMatch)
            {
                GlossaryView.Refresh();
            }
        }
    }

    // --- Zen Mode & Column Visibility ---

    public bool IsZenMode
    {
        get => _isZenMode;
        set
        {
            if (_isZenMode == value) return;
            _isZenMode = value;
            if (value && ActiveSection != "Editor")
            {
                ActiveSection = "Editor";
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsChromeVisible));
        }
    }

    public bool IsChromeVisible => !IsZenMode;

    public bool IsMoreMenuOpen
    {
        get => _isMoreMenuOpen;
        set { _isMoreMenuOpen = value; OnPropertyChanged(); }
    }

    public bool IsFilterMenuOpen
    {
        get => _isFilterMenuOpen;
        set { _isFilterMenuOpen = value; OnPropertyChanged(); }
    }

    public bool IsToolsMenuOpen
    {
        get => _isToolsMenuOpen;
        set { _isToolsMenuOpen = value; OnPropertyChanged(); }
    }

    public bool IsShortcutsOverlayOpen
    {
        get => _isShortcutsOverlayOpen;
        set { _isShortcutsOverlayOpen = value; OnPropertyChanged(); }
    }

    public bool ShowEntryInspector
    {
        get => _showEntryInspector;
        set
        {
            if (_showEntryInspector == value) return;
            _showEntryInspector = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool ShowInspectorReference
    {
        get => _showInspectorReference;
        set
        {
            if (_showInspectorReference == value) return;
            _showInspectorReference = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(InspectorReferenceButtonLabel));
            PersistSettings();
        }
    }

    public string InspectorReferenceButtonLabel => ShowInspectorReference ? "Hide Ref" : "Show Ref";

    public bool ShowInspectorPreview
    {
        get => _showInspectorPreview;
        set
        {
            if (_showInspectorPreview == value) return;
            _showInspectorPreview = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(InspectorPreviewButtonLabel));
            PersistSettings();
        }
    }

    public string InspectorPreviewButtonLabel => ShowInspectorPreview ? "Hide Preview" : "Show Preview";

    public bool SyncZenScroll
    {
        get => _syncZenScroll;
        set
        {
            if (_syncZenScroll == value) return;
            _syncZenScroll = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public int ActiveFilterCount =>
        (OnlyUntranslated ? 1 : 0) +
        (OnlyWarnings ? 1 : 0) +
        (OnlyModified ? 1 : 0) +
        (OnlyProtected ? 1 : 0);

    public bool HasAnyActiveFilter => ActiveFilterCount > 0;
    public string FiltersButtonLabel => ActiveFilterCount > 0 ? $"Filters ({ActiveFilterCount}) ▾" : "Filters ▾";

    private void NotifyFilterBadge()
    {
        OnPropertyChanged(nameof(ActiveFilterCount));
        OnPropertyChanged(nameof(HasAnyActiveFilter));
        OnPropertyChanged(nameof(FiltersButtonLabel));
    }

    public bool ShowKeyColumn
    {
        get => _showKeyColumn;
        set { if (_showKeyColumn == value) return; _showKeyColumn = value; OnPropertyChanged(); PersistSettings(); }
    }

    public bool ShowChineseColumn
    {
        get => _showChineseColumn;
        set { if (_showChineseColumn == value) return; _showChineseColumn = value; OnPropertyChanged(); PersistSettings(); }
    }

    public bool ShowEnglishColumn
    {
        get => _showEnglishColumn;
        set { if (_showEnglishColumn == value) return; _showEnglishColumn = value; OnPropertyChanged(); PersistSettings(); }
    }

    public bool ShowTargetColumn
    {
        get => _showTargetColumn;
        set { if (_showTargetColumn == value) return; _showTargetColumn = value; OnPropertyChanged(); PersistSettings(); }
    }

    public bool ShowWarningColumn
    {
        get => _showWarningColumn;
        set { if (_showWarningColumn == value) return; _showWarningColumn = value; OnPropertyChanged(); PersistSettings(); }
    }

    // --- Pagination ---

    public PageSizeOption SelectedPageSizeOption
    {
        get => _selectedPageSizeOption;
        set
        {
            if (value == null || _selectedPageSizeOption == value) return;
            _selectedPageSizeOption = value;
            _currentPage = 1;
            OnPropertyChanged();
            ApplyPagination();
            PersistSettings();
        }
    }

    public int CurrentPage
    {
        get => _currentPage;
        set
        {
            int clamped = Math.Clamp(value, 1, Math.Max(1, _totalPages));
            if (_currentPage == clamped) return;
            _currentPage = clamped;
            OnPropertyChanged();
            ApplyPagination();
        }
    }

    public int TotalPages => _totalPages;
    public bool CanGoPrevPage => _currentPage > 1;
    public bool CanGoNextPage => _currentPage < _totalPages;

    public string PageStatusLabel
    {
        get
        {
            if (_filteredEntries.Count == 0) return "0 / 0";
            if (_selectedPageSizeOption.Size <= 0) return $"1–{_filteredEntries.Count:N0} of {_filteredEntries.Count:N0}";
            int start = (_currentPage - 1) * _selectedPageSizeOption.Size + 1;
            int end = Math.Min(_filteredEntries.Count, _currentPage * _selectedPageSizeOption.Size);
            return $"Page {_currentPage}/{_totalPages} ({start:N0}–{end:N0} of {_filteredEntries.Count:N0})";
        }
    }

    public string ZenProgressLabel
    {
        get
        {
            if (_filteredEntries.Count == 0 || SelectedEntry == null) return "0 / 0";
            int idx = _filteredEntries.IndexOf(SelectedEntry);
            return idx >= 0 ? $"Entry {idx + 1:N0} of {_filteredEntries.Count:N0}" : $"0 of {_filteredEntries.Count:N0}";
        }
    }

    public bool IsStructuredZenEntry =>
        SelectedEntry != null
        && (SelectedEntry.IsCombinedAlmanac || FieldSegment.HasFieldMarkers(SelectedEntry.TargetText) || FieldSegment.HasFieldMarkers(SelectedEntry.SourceChinese) || FieldSegment.HasFieldMarkers(SelectedEntry.EnglishReference));

    public string ZenTagDisplayMode
    {
        get => _zenTagDisplayMode;
        set
        {
            var normalized = value is "Show" or "Dim" or "Hide" ? value : "Dim";
            if (_zenTagDisplayMode == normalized) return;
            _zenTagDisplayMode = normalized;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool ZenShowSourceByDefault
    {
        get => _zenShowSourceByDefault;
        set
        {
            if (_zenShowSourceByDefault == value) return;
            _zenShowSourceByDefault = value;
            _zenSourceExpandedByFieldType.Clear();
            foreach (var card in ZenFields)
            {
                card.IsSourceExpanded = card.ShouldAutoExpandSource || value;
            }
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public string ZenSingleLayoutMode
    {
        get => _zenSingleLayoutMode;
        set
        {
            var normalized = value is "SideBySide" or "Stacked" or "EditorOnly" ? value : string.Empty;
            if (_zenSingleLayoutMode == normalized) return;
            _zenSingleLayoutMode = normalized;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool ZenFollowCaret
    {
        get => _zenFollowCaret;
        set
        {
            if (_zenFollowCaret == value) return;
            _zenFollowCaret = value;
            if (!value)
            {
                foreach (var card in ZenFields)
                {
                    card.HighlightedParagraphIndex = -1;
                }
            }
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public string ZenEditorFont
    {
        get => _zenEditorFont;
        set
        {
            var normalized = value == "Proportional" ? "Proportional" : "Mono";
            if (_zenEditorFont == normalized) return;
            _zenEditorFont = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsZenEditorMono));
            OnPropertyChanged(nameof(ZenEditorFontFamily));
            PersistSettings();
        }
    }

    public bool IsZenEditorMono => _zenEditorFont != "Proportional";

    public string ZenEditorFontFamily =>
        IsZenEditorMono ? "Cascadia Code, Consolas, monospace" : "Segoe UI, Microsoft YaHei UI, sans-serif";

    public bool IsCompactSingleZenEntry
    {
        get
        {
            if (SelectedEntry == null || IsStructuredZenEntry) return false;
            int enLines = ParagraphMatcher.CountLines(SelectedEntry.EnglishReference);
            int tgtLines = ParagraphMatcher.CountLines(SelectedEntry.TargetText);
            int maxLen = Math.Max(SelectedEntry.EnglishReference?.Length ?? 0, SelectedEntry.TargetText?.Length ?? 0);
            return enLines <= 3 && tgtLines <= 3 && maxLen <= 240;
        }
    }

    public bool HasMultipleZenEntries => _filteredEntries.Count > 1;
    public bool CanZenNavigatePrev => _filteredEntries.Count > 1;
    public bool CanZenNavigateNext => _filteredEntries.Count > 1;
    public bool CanZenNavigateNextUntranslated =>
        _filteredEntries.Count > 1 && SelectedTable != null && SelectedTable.TranslatedCount < SelectedTable.TotalCount;
    public bool CanZenNavigateNextWarning =>
        _filteredEntries.Count > 1 && SelectedTable != null && SelectedTable.WarningCount > 0;

    public void ToggleZenFieldSourceExpanded(ZenFieldCard card)
    {
        if (!card.HasSourceText) return;
        bool next = !card.IsSourceExpanded;
        card.IsSourceExpanded = next;
        _zenSourceExpandedByFieldType[card.FieldName] = next;
    }

    public void ToggleActiveZenFieldSource()
    {
        if (string.IsNullOrEmpty(_zenActiveFieldName)) return;
        var card = ZenFields.FirstOrDefault(f => f.FieldName.Equals(_zenActiveFieldName, StringComparison.OrdinalIgnoreCase));
        if (card != null)
        {
            ToggleZenFieldSourceExpanded(card);
        }
    }

    public string ZenActiveFieldName
    {
        get => _zenActiveFieldName;
        set
        {
            if (_zenActiveFieldName == value) return;
            _zenActiveFieldName = value;
            foreach (var card in ZenFields)
            {
                card.IsFocused = string.Equals(card.FieldName, value, StringComparison.OrdinalIgnoreCase);
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsPreviewNameFocused));
            OnPropertyChanged(nameof(IsPreviewInfoFocused));
            OnPropertyChanged(nameof(IsPreviewIntroduceFocused));
        }
    }

    public bool IsPreviewNameFocused => string.Equals(_zenActiveFieldName, "Name", StringComparison.OrdinalIgnoreCase);
    public bool IsPreviewInfoFocused => string.Equals(_zenActiveFieldName, "Info", StringComparison.OrdinalIgnoreCase);
    public bool IsPreviewIntroduceFocused => string.Equals(_zenActiveFieldName, "Introduce", StringComparison.OrdinalIgnoreCase);

    public string ZenEntryDisplayName
    {
        get
        {
            if (SelectedEntry == null) return string.Empty;
            if (SelectedEntry.IsCombinedAlmanac && !string.IsNullOrWhiteSpace(SelectedEntry.AlmanacEnglishName))
            {
                return RichTextHelper.StripTags(SelectedEntry.AlmanacEnglishName).Trim();
            }
            if (IsStructuredZenEntry)
            {
                var enSegs = FieldSegment.Parse(SelectedEntry.EnglishReference);
                var nameSeg = enSegs.FirstOrDefault(s => s.Name.Equals("Name", StringComparison.OrdinalIgnoreCase));
                if (nameSeg != null && !string.IsNullOrWhiteSpace(nameSeg.Text))
                {
                    return RichTextHelper.StripTags(nameSeg.Text).Trim();
                }
            }
            return SelectedEntry.EffectiveDisplayKey;
        }
    }

    public string ZenHeaderTitle
    {
        get
        {
            var tableName = SelectedTable?.ShortName ?? string.Empty;
            var entryName = ZenEntryDisplayName;
            if (string.IsNullOrEmpty(entryName)) return tableName;
            return string.IsNullOrEmpty(tableName) ? entryName : $"{tableName} · {entryName}";
        }
    }

    public int ZenEntryNumber =>
        SelectedEntry == null || _filteredEntries.Count == 0
            ? 0
            : Math.Max(0, _filteredEntries.IndexOf(SelectedEntry) + 1);

    public int ZenEntryTotalCount => _filteredEntries.Count;

    public double ZenTableProgressRatio =>
        SelectedTable == null || SelectedTable.TotalCount <= 0
            ? 0.0
            : Math.Clamp((double)SelectedTable.TranslatedCount / SelectedTable.TotalCount, 0.0, 1.0);

    public string ZenTableProgressLabel =>
        SelectedTable == null
            ? string.Empty
            : $"{SelectedTable.TranslatedCount:N0} of {SelectedTable.TotalCount:N0} translated in this table";

    public string ZenTableProgressPercentText =>
        SelectedTable == null
            ? string.Empty
            : $"{ZenTableProgressRatio * 100:0}%";

    public bool HasCurrentTableUnsaved => SelectedTable?.ModifiedCount > 0;
    public int CurrentTableUnsavedCount => SelectedTable?.ModifiedCount ?? 0;

    public string ZenPreviewOverflowMessage
    {
        get => _zenPreviewOverflowMessage;
        private set
        {
            if (_zenPreviewOverflowMessage == value) return;
            _zenPreviewOverflowMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasZenPreviewOverflow));
        }
    }

    public bool HasZenPreviewOverflow => ZenOverflowItems.Count > 0;

    public string ZenFieldsTotalLengthSummary
    {
        get
        {
            if (ZenFields.Count == 0) return SelectedEntry?.LengthSummary ?? string.Empty;
            int tgt = 0;
            int en = 0;
            foreach (var f in ZenFields)
            {
                tgt += f.VisibleLength;
                en += f.EnglishVisibleLength;
            }
            System.Diagnostics.Debug.Assert(tgt == ZenFields.Sum(f => f.VisibleLength), "Total visible chars must equal sum of per-field counts.");
            if (en == 0) return $"{tgt} chars";
            double ratio = (double)tgt / en;
            return $"{tgt} chars ({ratio:0.0}x EN)";
        }
    }

    public EntryLengthState ZenFieldsTotalLengthState
    {
        get
        {
            if (ZenFields.Count == 0) return SelectedEntry?.LengthState ?? EntryLengthState.Success;
            int tgt = ZenFields.Sum(f => f.VisibleLength);
            int en = ZenFields.Sum(f => f.EnglishVisibleLength);
            if (en <= 0 || tgt <= en) return EntryLengthState.Success;
            double ratio = (double)tgt / en;
            return ratio <= 1.2 ? EntryLengthState.Warn : EntryLengthState.Danger;
        }
    }

    public bool JumpToEntryNumber(int oneBasedNumber)
    {
        if (_filteredEntries.Count == 0) return false;
        int clamped = Math.Clamp(oneBasedNumber, 1, _filteredEntries.Count);
        SelectEntryJumpingToPage(_filteredEntries[clamped - 1]);
        return true;
    }

    // --- Live Almanac Card Preview ---

    public string AlmanacPreviewTitle => GetAlmanacField("name", fallbackField: "type", fallbackToEnglish: true);
    public string AlmanacCardHeaderText
    {
        get
        {
            if (SelectedEntry == null) return AlmanacPreviewTitle;
            int dot = SelectedEntry.Key.IndexOf('.');
            var id = dot > 0 ? SelectedEntry.Key[..dot] : SelectedEntry.Key;
            return string.IsNullOrEmpty(AlmanacPreviewTitle) ? $"({id})" : $"{AlmanacPreviewTitle}({id})";
        }
    }
    public string AlmanacCardHeaderTooltip => "Format matches in-game Almanac: Name(seedType ID)";
    public string AlmanacPreviewType => GetAlmanacField("type", fallbackField: "name", fallbackToEnglish: true);
    public string AlmanacPreviewInfo => GetAlmanacField("info", fallbackToEnglish: true);
    public string AlmanacPreviewIntroduce => GetAlmanacField("introduce", fallbackToEnglish: true);
    public string AlmanacOuterBg => IsZombieAlmanacSelected ? "#7E7C8F" : "#9C5221";
    public string AlmanacOuterBorder => IsZombieAlmanacSelected ? "#4D4B5C" : "#633110";
    public string AlmanacInnerBg => IsZombieAlmanacSelected ? "#E3DCF0" : "#F3E2BA";
    public string AlmanacInnerBorder => IsZombieAlmanacSelected ? "#5D5378" : "#6E3E1A";
    public string AlmanacTitleFg => IsZombieAlmanacSelected ? "#4ADE80" : "#FACC15";
    public string AlmanacActiveField
    {
        get
        {
            if (SelectedEntry == null || !IsAlmanacTableSelected) return string.Empty;
            if (SelectedEntry.IsCombinedAlmanac) return "Full Entry";
            int dot = SelectedEntry.Key.LastIndexOf('.');
            return dot > 0 ? SelectedEntry.Key[(dot + 1)..] : string.Empty;
        }
    }

    // --- Table Sidebar Filters ---

    public string TableSearchText
    {
        get => _tableSearchText;
        set { _tableSearchText = value; OnPropertyChanged(); RestartTimer(_tableSearchDebounce); }
    }

    public string SelectedTableCategory
    {
        get => _selectedTableCategory;
        set { _selectedTableCategory = value; OnPropertyChanged(); TablesView.Refresh(); }
    }

    // --- Entry Filters (Debounced Search + Instant Toggle Chips) ---

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value) return;
            _searchText = value;
            OnPropertyChanged();
            RestartTimer(_entrySearchDebounce);
        }
    }

    public bool UseRegexSearch
    {
        get => _useRegexSearch;
        set { _useRegexSearch = value; OnPropertyChanged(); RefreshEntriesView(); }
    }

    public bool CaseSensitiveSearch
    {
        get => _caseSensitiveSearch;
        set { _caseSensitiveSearch = value; OnPropertyChanged(); RefreshEntriesView(); }
    }

    public bool OnlyUntranslated
    {
        get => _onlyUntranslated;
        set { _onlyUntranslated = value; OnPropertyChanged(); NotifyFilterBadge(); RefreshEntriesView(); }
    }

    public bool OnlyWarnings
    {
        get => _onlyWarnings;
        set { _onlyWarnings = value; OnPropertyChanged(); NotifyFilterBadge(); RefreshEntriesView(); }
    }

    public bool OnlyModified
    {
        get => _onlyModified;
        set { _onlyModified = value; OnPropertyChanged(); NotifyFilterBadge(); RefreshEntriesView(); }
    }

    public bool OnlyProtected
    {
        get => _onlyProtected;
        set { _onlyProtected = value; OnPropertyChanged(); NotifyFilterBadge(); RefreshEntriesView(); }
    }

    // --- Search & Replace ---

    public string ReplaceText
    {
        get => _replaceText;
        set
        {
            if (_replaceText == value) return;
            _replaceText = value;
            OnPropertyChanged();
            RestartTimer(_globalSearchDebounce);
        }
    }

    public bool FindReplaceUseRegex
    {
        get => _findReplaceUseRegex;
        set
        {
            if (_findReplaceUseRegex == value) return;
            _findReplaceUseRegex = value;
            OnPropertyChanged();
            if (!_isRestoringSearchSettings) PersistSettings();
            RunGlobalSearch();
        }
    }

    public bool FindReplaceCaseSensitive
    {
        get => _findReplaceCaseSensitive;
        set
        {
            if (_findReplaceCaseSensitive == value) return;
            _findReplaceCaseSensitive = value;
            OnPropertyChanged();
            if (!_isRestoringSearchSettings) PersistSettings();
            RunGlobalSearch();
        }
    }

    public SearchScopeField SelectedSearchScope
    {
        get => _selectedSearchScope;
        set
        {
            if (_selectedSearchScope == value) return;
            _selectedSearchScope = value;
            OnPropertyChanged();
            if (!_isRestoringSearchSettings) PersistSettings();
            RunGlobalSearch();
        }
    }

    public GlobalSearchResult? SelectedGlobalSearchResult
    {
        get => _selectedGlobalSearchResult;
        set { _selectedGlobalSearchResult = value; OnPropertyChanged(); }
    }

    public SearchTableOption? SelectedGlobalSearchTableOption
    {
        get => _selectedGlobalSearchTableOption;
        set
        {
            if (Equals(_selectedGlobalSearchTableOption, value)) return;
            _selectedGlobalSearchTableOption = value;
            _activeTableChip = null;
            OnPropertyChanged();
            if (!_isRestoringSearchSettings) PersistSettings();
            RunGlobalSearch();
        }
    }

    public string GlobalSearchError
    {
        get => _globalSearchError;
        private set { _globalSearchError = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasGlobalSearchError)); NotifyReplaceButtonStates(); }
    }

    public bool HasGlobalSearchError => !string.IsNullOrEmpty(_globalSearchError);

    public string GlobalSearchSummary
    {
        get => _globalSearchSummary;
        private set { _globalSearchSummary = value; OnPropertyChanged(); }
    }

    public bool IsSearchingGlobal
    {
        get => _isSearchingGlobal;
        private set { _isSearchingGlobal = value; OnPropertyChanged(); NotifyReplaceButtonStates(); }
    }

    public bool IsSearchTruncated
    {
        get => _isSearchTruncated;
        private set { _isSearchTruncated = value; OnPropertyChanged(); }
    }

    public bool HasSearchQueryTooShort
    {
        get
        {
            var minLen = FindReplaceUseRegex ? 1 : 2;
            return string.IsNullOrEmpty(GlobalSearchQuery) || GlobalSearchQuery.Trim().Length < minLen;
        }
    }

    public bool IsGlobalSearchEmpty => !IsSearchingGlobal && !HasGlobalSearchError && GlobalSearchResults.Count == 0;

    public string GlobalSearchEmptyMessage =>
        HasSearchQueryTooShort
            ? (FindReplaceUseRegex
                ? "Type at least 1 character to search across tables"
                : "Type at least 2 characters to search across tables")
            : $"No matches for \"{GlobalSearchQuery}\"";

    public int DisplayedSearchCount => GlobalSearchResults.Count;
    public int SelectedIncludedCount => GlobalSearchResults.Count(r => r.IsIncluded);
    public string SelectionStatusText => $"Selected: {SelectedIncludedCount:N0} of {DisplayedSearchCount:N0}";

    public int ReplaceSelectedCount =>
        GlobalSearchResults.Count(r => r.IsIncluded && r.HasTargetMatch && !r.IsProtected);

    public int ReplaceAllCount =>
        _fullSearchMatches.Count(m => m.HasTargetMatch && !m.Entry.IsProtected && !_excludedEntries.Contains(m.Entry));

    public string ReplaceSelectedButtonText => $"Replace Selected ({ReplaceSelectedCount:N0})";
    public string ReplaceAllButtonText => $"Replace All ({ReplaceAllCount:N0})";
    public bool CanReplaceSelected => !HasGlobalSearchError && !IsSearchingGlobal && !string.IsNullOrEmpty(GlobalSearchQuery) && ReplaceSelectedCount > 0;
    public bool CanReplaceAll => !HasGlobalSearchError && !IsSearchingGlobal && !string.IsNullOrEmpty(GlobalSearchQuery) && ReplaceAllCount > 0;

    public bool CanRevertLastReplace => _lastBatchReplaceUndo is { Count: > 0 };
    public string LastReplaceSummary
    {
        get => _lastReplaceSummary;
        private set { _lastReplaceSummary = value; OnPropertyChanged(); }
    }

    private void NotifyReplaceButtonStates()
    {
        OnPropertyChanged(nameof(DisplayedSearchCount));
        OnPropertyChanged(nameof(SelectedIncludedCount));
        OnPropertyChanged(nameof(SelectionStatusText));
        OnPropertyChanged(nameof(ReplaceSelectedCount));
        OnPropertyChanged(nameof(ReplaceAllCount));
        OnPropertyChanged(nameof(ReplaceSelectedButtonText));
        OnPropertyChanged(nameof(ReplaceAllButtonText));
        OnPropertyChanged(nameof(CanReplaceSelected));
        OnPropertyChanged(nameof(CanReplaceAll));
        OnPropertyChanged(nameof(IsGlobalSearchEmpty));
        OnPropertyChanged(nameof(HasSearchQueryTooShort));
        OnPropertyChanged(nameof(GlobalSearchEmptyMessage));
    }

    // --- Plant & Zombie Glossary Panel ---

    public bool IsGlossaryOpen
    {
        get => _isGlossaryOpen;
        set
        {
            if (_isGlossaryOpen == value) return;
            _isGlossaryOpen = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public string GlossarySearchText
    {
        get => _glossarySearchText;
        set
        {
            if (_glossarySearchText == value) return;
            _glossarySearchText = value;
            OnPropertyChanged();
            RestartTimer(_glossarySearchDebounce);
        }
    }

    public string GlossaryCategoryFilter
    {
        get => _glossaryCategoryFilter;
        set
        {
            if (_glossaryCategoryFilter == value) return;
            _glossaryCategoryFilter = value;
            OnPropertyChanged();
            GlossaryView.Refresh();
        }
    }

    public bool GlossaryAutoMatch
    {
        get => _glossaryAutoMatch;
        set
        {
            if (_glossaryAutoMatch == value) return;
            _glossaryAutoMatch = value;
            OnPropertyChanged();
            GlossaryView.Refresh();
        }
    }

    public string GlossarySummaryLabel => $"{_glossaryPlantCount:N0} plants · {_glossaryZombieCount:N0} zombies";

    // --- Live Regex Tester ---

    public string RegexTestInput
    {
        get => _regexTestInput;
        set { _regexTestInput = value; OnPropertyChanged(); EvaluateRegexTest(); }
    }

    public string RegexTestResult
    {
        get => _regexTestResult;
        private set { _regexTestResult = value; OnPropertyChanged(); }
    }

    public bool RegexTestMatched
    {
        get => _regexTestMatched;
        private set { _regexTestMatched = value; OnPropertyChanged(); }
    }

    // --- Global Cross-Table Search (Debounced) ---

    public string GlobalSearchQuery
    {
        get => _globalSearchQuery;
        set
        {
            if (_globalSearchQuery == value) return;
            _globalSearchQuery = value;
            _excludedEntries.Clear();
            _activeTableChip = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSearchQueryTooShort));
            OnPropertyChanged(nameof(GlobalSearchEmptyMessage));
            RestartTimer(_globalSearchDebounce);
        }
    }

    // --- Assets & Font ---

    public string CurrentFontLabel => SelectedLocale?.Font ?? "Fonts/English.ttf";

    public FontFamily? PreviewFontFamily
    {
        get => _previewFontFamily;
        private set { _previewFontFamily = value; OnPropertyChanged(); }
    }

    public string FontPreviewText
    {
        get => _fontPreviewText;
        set { _fontPreviewText = value; OnPropertyChanged(); }
    }

    public double FontPreviewSize
    {
        get => _fontPreviewSize;
        set { _fontPreviewSize = value; OnPropertyChanged(); }
    }

    public string TextureSearchText
    {
        get => _textureSearchText;
        set { _textureSearchText = value; OnPropertyChanged(); RestartTimer(_textureSearchDebounce); }
    }

    public string TextureFilterMode
    {
        get => _textureFilterMode;
        set { _textureFilterMode = value; OnPropertyChanged(); TexturesView.Refresh(); }
    }

    public bool CanResetSelectedTexture =>
        SelectedTextureItem != null
        && SelectedTextureItem.IsCustomized
        && SelectedLocale != null
        && !SelectedLocale.Code.Equals("en", StringComparison.OrdinalIgnoreCase);

    public TextureItem? SelectedTextureItem
    {
        get => _selectedTextureItem;
        set
        {
            if (_selectedTextureItem == value) return;
            _selectedTextureItem = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanResetSelectedTexture));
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

    public string ReferenceTextureMeta
    {
        get => _referenceTextureMeta;
        private set { _referenceTextureMeta = value; OnPropertyChanged(); }
    }

    public string TargetTextureMeta
    {
        get => _targetTextureMeta;
        private set { _targetTextureMeta = value; OnPropertyChanged(); }
    }

    public bool HasTextureDimensionMismatch
    {
        get => _hasTextureDimensionMismatch;
        private set { _hasTextureDimensionMismatch = value; OnPropertyChanged(); }
    }

    public string TextureZoomMode
    {
        get => _textureZoomMode;
        set
        {
            if (_textureZoomMode == value) return;
            _textureZoomMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TextureStretchMode));
            OnPropertyChanged(nameof(TextureZoomScale));
        }
    }

    public Stretch TextureStretchMode => TextureZoomMode == "Fit" ? Stretch.Uniform : Stretch.None;
    public double TextureZoomScale => TextureZoomMode switch { "200%" => 2.0, _ => 1.0 };

    // --- Build & Audit + Editor Settings ---

    public bool ShowRichTextInGrid
    {
        get => _showRichTextInGrid;
        set
        {
            if (_showRichTextInGrid == value) return;
            _showRichTextInGrid = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool WrapGridText
    {
        get => _wrapGridText;
        set
        {
            if (_wrapGridText == value) return;
            _wrapGridText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GridTextWrapping));
            OnPropertyChanged(nameof(GridTextTrimming));
            PersistSettings();
        }
    }

    public TextWrapping GridTextWrapping => WrapGridText ? TextWrapping.Wrap : TextWrapping.NoWrap;
    public TextTrimming GridTextTrimming => WrapGridText ? TextTrimming.None : TextTrimming.CharacterEllipsis;

    public bool EnableTagAutocomplete
    {
        get => _enableTagAutocomplete;
        set
        {
            if (_enableTagAutocomplete == value) return;
            _enableTagAutocomplete = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool ColorTagRegexPatterns
    {
        get => _colorTagRegexPatterns;
        set
        {
            if (_colorTagRegexPatterns == value) return;
            _colorTagRegexPatterns = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool BuildStrings
    {
        get => _buildStrings;
        set
        {
            if (_buildStrings == value) return;
            _buildStrings = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStartBuild));
            PersistSettings();
        }
    }

    public bool BuildTextures
    {
        get => _buildTextures;
        set
        {
            if (_buildTextures == value) return;
            _buildTextures = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStartBuild));
            PersistSettings();
        }
    }

    public bool BuildEnhancedTextures
    {
        get => _buildEnhancedTextures;
        set
        {
            if (_buildEnhancedTextures == value) return;
            _buildEnhancedTextures = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStartBuild));
            PersistSettings();
        }
    }

    public bool BuildAudios
    {
        get => _buildAudios;
        set
        {
            if (_buildAudios == value) return;
            _buildAudios = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStartBuild));
            PersistSettings();
        }
    }

    public string SelectedPlatform
    {
        get => _selectedPlatform;
        set { _selectedPlatform = value; OnPropertyChanged(); PersistSettings(); }
    }

    public string SelectedVariant
    {
        get => _selectedVariant;
        set { _selectedVariant = value; OnPropertyChanged(); PersistSettings(); }
    }

    public string PcDir
    {
        get => _pcDir;
        set { _pcDir = value; OnPropertyChanged(); PersistSettings(); }
    }

    public string BaseApk
    {
        get => _baseApk;
        set { _baseApk = value; OnPropertyChanged(); PersistSettings(); }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); }
    }

    public bool IsBuilding
    {
        get => _isBuilding;
        private set { _isBuilding = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanStartBuild)); OnPropertyChanged(nameof(SummaryStats)); }
    }

    public bool CanStartBuild =>
        !IsBuilding && _repo != null && SelectedLocale != null
        && (BuildStrings || BuildTextures || BuildEnhancedTextures || BuildAudios);

    public string BuildElapsedText
    {
        get => _buildElapsedText;
        private set { _buildElapsedText = value; OnPropertyChanged(); }
    }

    public BuildLogViewModel BuildConsole { get; } = new();
    public EntryUndoService UndoService { get; } = new();
    public string BuildLog => BuildConsole.GetVisibleText();

    public bool IsEmptyFiltered =>
        SelectedTable != null && SelectedTable.TotalCount > 0 && _filteredEntries.Count == 0;

    public string McpConfigJson
    {
        get
        {
            var exePath = (Environment.ProcessPath ?? "PvzFusionLocalizer.exe").Replace("\\", "\\\\");
            var repoPath = (string.IsNullOrWhiteSpace(RepoRoot) ? "." : RepoRoot).Replace("\\", "\\\\");
            return "{\n" +
                   "  \"mcpServers\": {\n" +
                   "    \"pvz-fusion-localizer\": {\n" +
                   $"      \"command\": \"{exePath}\",\n" +
                   $"      \"args\": [\"--mcp\", \"--repo\", \"{repoPath}\"]\n" +
                   "    }\n" +
                   "  }\n" +
                   "}";
        }
    }

    // --- O(1) Cached KPI Properties ---

    public int OverallTotalCount => _overallTotalCount;
    public int OverallTranslatedCount => _overallTranslatedCount;
    public int OverallUntranslatedCount => Math.Max(0, _overallTotalCount - _overallTranslatedCount);
    public int OverallWarningCount => _overallWarningCount;
    public int TotalUnsavedCount => _totalUnsavedCount;
    public bool HasAnyUnsavedChanges => _totalUnsavedCount > 0;
    public double OverallProgressPercent => _overallTotalCount == 0 ? 0.0 : Math.Round(100.0 * _overallTranslatedCount / _overallTotalCount, 1);
    public string OverallProgressLabel => $"{OverallProgressPercent:0.0}%";
    public int LocalizedTextureCount => _localizedTextureCount;
    public int TotalTextureCount => Textures.Count;
    public string TextureCoverageLabel => $"{_localizedTextureCount:N0} / {Textures.Count:N0}";

    public string FilteredCountLabel
    {
        get
        {
            int total = SelectedTable != null && _tableCache.TryGetValue(SelectedTable.Id, out var all) ? all.Count : 0;
            return _filteredEntries.Count == total
                ? $"{total:N0} entries"
                : $"Matched {_filteredEntries.Count:N0} of {total:N0}";
        }
    }

    public string SummaryStats
    {
        get
        {
            return ActiveSection switch
            {
                "Editor" => SelectedTable == null
                    ? "0 rows"
                    : $"{TextFormatHelper.Plural(SelectedTable.TotalCount, "row")} · {SelectedTable.UntranslatedCount:N0} untranslated · {TextFormatHelper.Plural(SelectedTable.WarningCount, "warning")} · {SelectedTable.ModifiedCount:N0} unsaved",
                "Search" => _totalSearchMatchCount > 0
                    ? $"Search & Replace · {GlobalSearchSummary}"
                    : "Search & Replace",
                "Assets" => TextureCoverageLabel,
                "Build" => IsBuilding
                    ? $"Running ({BuildElapsedText}) · {BuildConsole.CountsSummary}"
                    : $"Ready · {BuildConsole.CountsSummary}",
                "Locales" => $"Active: {SelectedLocale?.DisplayLabel ?? "None"} · {TextFormatHelper.Plural(Locales.Count, "pack")}",
                _ => $"Overall: {OverallProgressLabel} ({OverallTranslatedCount:N0} / {OverallTotalCount:N0})"
            };
        }
    }

    // --- Core Actions ---

    public void LoadRepository(string repoRoot, string? preferredLocale = null)
    {
        _repo = new LocaleRepository(repoRoot);
        RepoRoot = _repo.RepoRoot;
        Locales.Clear();
        foreach (var loc in _repo.DiscoverLocales())
        {
            Locales.Add(loc);
        }

        LocaleManifest? target = null;
        if (!string.IsNullOrWhiteSpace(preferredLocale))
        {
            target = Locales.FirstOrDefault(l => l.Code.Equals(preferredLocale, StringComparison.OrdinalIgnoreCase));
        }
        target ??= Locales.FirstOrDefault(l => l.Code.Equals("en", StringComparison.OrdinalIgnoreCase))
                   ?? Locales.FirstOrDefault();

        _selectedLocale = null;
        SelectedLocale = target;
        OnPropertyChanged(nameof(CanStartBuild));
        OnPropertyChanged(nameof(HasRepo));
        OnPropertyChanged(nameof(IsMissingRepo));
        OnPropertyChanged(nameof(CanCheckUpdates));
        OnPropertyChanged(nameof(CanDownloadUpdates));
        HasTranslationUpdate = false;
        _updateBannerDismissed = false;
        TranslationUpdateSummary = "Check GitHub for the latest translation commits.";
        PersistSettings();
    }

    public void DismissUpdateBanner()
    {
        _updateBannerDismissed = true;
        OnPropertyChanged(nameof(ShowUpdateBanner));
    }

    public void DismissAppUpdateBanner()
    {
        _appUpdateBannerDismissed = true;
        OnPropertyChanged(nameof(ShowAppUpdateBanner));
    }

    public async Task<AppUpdateStatus> CheckForAppUpdateAsync(bool manual = false)
    {
        if (!manual && IsDebugMode)
        {
            AppUpdateSummary = "Debug Mode active — startup app self-update check skipped for local build.";
            LogDebug("AppUpdater", AppUpdateSummary);
            return new AppUpdateStatus(false, false, true, "debug", string.Empty, string.Empty, string.Empty,
                null, 0, AppUpdateSummary, null);
        }

        IsCheckingAppUpdate = true;
        if (manual) StatusMessage = "Checking GitHub for PvZ Fusion Localizer app updates...";
        LogDebug("AppUpdater", $"Checking dev-tools release (manual={manual})...");
        try
        {
            var status = await _appUpdater.CheckForAppUpdateAsync();
            _latestAppUpdateStatus = status;
            if (status.Checked)
            {
                _appUpdateBannerDismissed = false;
                HasAppUpdate = status.UpdateAvailable;
                AppUpdateSummary = status.Summary;
                OnPropertyChanged(nameof(ShowAppUpdateBanner));
                if (manual) StatusMessage = status.Summary;
            }
            else
            {
                AppUpdateSummary = string.IsNullOrEmpty(status.ErrorMessage)
                    ? status.Summary
                    : $"{status.Summary} ({status.ErrorMessage})";
                if (manual) StatusMessage = AppUpdateSummary;
            }
            return status;
        }
        finally
        {
            IsCheckingAppUpdate = false;
        }
    }

    public async Task<RepoSyncResult> InstallAppUpdateAsync()
    {
        if (_latestAppUpdateStatus == null || !_latestAppUpdateStatus.UpdateAvailable)
        {
            var checkedStatus = await CheckForAppUpdateAsync(manual: true);
            if (!checkedStatus.UpdateAvailable)
            {
                return new RepoSyncResult(false, checkedStatus.Summary);
            }
        }

        IsUpdatingApp = true;
        StatusMessage = "Downloading PvZ Fusion Localizer update...";
        try
        {
            return await _appUpdater.DownloadAndScheduleSelfUpdateAsync(
                _latestAppUpdateStatus!,
                msg => Application.Current?.Dispatcher.Invoke(() =>
                {
                    AppUpdateSummary = msg;
                    StatusMessage = msg;
                }));
        }
        finally
        {
            IsUpdatingApp = false;
        }
    }

    public async Task<TranslationUpdateStatus> CheckForTranslationUpdatesAsync(bool manual = false)
    {
        if (!HasRepo || string.IsNullOrWhiteSpace(RepoRoot))
        {
            return new TranslationUpdateStatus(false, false, false, false, string.Empty, string.Empty, 0,
                "No repository loaded.", "Open or clone a repository first.");
        }

        IsCheckingUpdates = true;
        if (manual) StatusMessage = "Checking GitHub for updated translations...";
        try
        {
            var status = await _repoSync.CheckForUpdatesAsync(RepoRoot);
            if (status.Checked)
            {
                _updateBannerDismissed = false;
                HasTranslationUpdate = status.UpdateAvailable;
                TranslationUpdateSummary = status.Summary;
                OnPropertyChanged(nameof(ShowUpdateBanner));
                if (manual) StatusMessage = status.Summary;
            }
            else
            {
                TranslationUpdateSummary = string.IsNullOrEmpty(status.ErrorMessage)
                    ? status.Summary
                    : $"{status.Summary} ({status.ErrorMessage})";
                if (manual) StatusMessage = TranslationUpdateSummary;
            }
            return status;
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    public async Task<RepoSyncResult> DownloadTranslationUpdatesAsync(bool stashIfDirty)
    {
        if (!HasRepo || string.IsNullOrWhiteSpace(RepoRoot))
        {
            return new RepoSyncResult(false, "Open or clone a repository first.");
        }

        IsDownloadingUpdates = true;
        StatusMessage = "Downloading latest translation updates...";
        try
        {
            var res = await _repoSync.DownloadUpdatesAsync(
                RepoRoot,
                stashIfDirty,
                msg => Application.Current?.Dispatcher.Invoke(() =>
                {
                    TranslationUpdateSummary = msg;
                    StatusMessage = msg;
                }));

            if (res.Success)
            {
                HasTranslationUpdate = false;
                _updateBannerDismissed = false;
                ReloadLocaleFromDisk();
                TranslationUpdateSummary = res.Message;
                StatusMessage = res.Message;
            }
            else
            {
                StatusMessage = res.Message;
            }
            return res;
        }
        finally
        {
            IsDownloadingUpdates = false;
        }
    }

    public void CreateNewLocale(string code, string name, string nativeName, bool seedFromEnglish, string gameVersion = "4.2")
    {
        if (_repo == null) return;
        var manifest = _repo.CreateLocale(code, name, nativeName, seedFromEnglish, gameVersion);
        Locales.Add(manifest);
        SelectedLocale = manifest;
        StatusMessage = $"Created locale '{manifest.Code}' under localization/{manifest.Code}/";
    }

    public void SaveLocaleManifest()
    {
        if (_repo == null || SelectedLocale == null) return;
        _repo.SaveManifest(SelectedLocale);
        StatusMessage = $"Saved locale metadata (localization/{SelectedLocale.Code}/locale.json)";
    }

    public void SaveCurrentTable()
    {
        FlushPendingLint();
        if (_repo == null || SelectedLocale == null || SelectedTable == null) return;
        if (IsZenMode && SelectedTable.ModifiedCount == 0) return;
        if (!_tableCache.TryGetValue(SelectedTable.Id, out var allEntries)) return;
        _repo.SaveTable(SelectedLocale.Code, SelectedTable, allEntries);
        RecalculateTableStats(SelectedTable, allEntries);
        RecalculateOverallStats();
        TablesView.Refresh();
        OnPropertyChanged(nameof(HasCurrentTableUnsaved));
        OnPropertyChanged(nameof(CurrentTableUnsavedCount));
        OnPropertyChanged(nameof(ZenTableProgressRatio));
        OnPropertyChanged(nameof(ZenTableProgressLabel));
        OnPropertyChanged(nameof(ZenTableProgressPercentText));
        StatusMessage = $"Saved {SelectedTable.RelativePath} ({SelectedLocale.Code})";
    }

    public void SaveAllModifiedTables()
    {
        FlushPendingLint();
        if (_repo == null || SelectedLocale == null) return;
        int savedCount = 0;
        foreach (var table in Tables)
        {
            if (table.ModifiedCount > 0 && _tableCache.TryGetValue(table.Id, out var cachedEntries))
            {
                _repo.SaveTable(SelectedLocale.Code, table, cachedEntries);
                RecalculateTableStats(table, cachedEntries);
                savedCount++;
            }
        }
        RecalculateOverallStats();
        TablesView.Refresh();
        StatusMessage = savedCount > 0
            ? $"Saved {TextFormatHelper.Plural(savedCount, "modified table")} for '{SelectedLocale.Code}'."
            : "All tables are already saved.";
    }

    public void OpenTableInEditor(TableDescriptor table, bool filterUntranslated = false, bool filterWarnings = false, string? selectKey = null)
    {
        _entrySearchDebounce.Stop();
        _onlyUntranslated = filterUntranslated;
        _onlyWarnings = filterWarnings;
        _onlyModified = false;
        _onlyProtected = false;
        _searchText = string.Empty;
        OnPropertyChanged(nameof(OnlyUntranslated));
        OnPropertyChanged(nameof(OnlyWarnings));
        OnPropertyChanged(nameof(OnlyModified));
        OnPropertyChanged(nameof(OnlyProtected));
        OnPropertyChanged(nameof(SearchText));

        SelectedTable = table;
        RefreshEntriesView();
        ActiveSection = "Editor";

        if (!string.IsNullOrEmpty(selectKey))
        {
            var match = _filteredEntries.FirstOrDefault(e => e.Key == selectKey);
            if (match != null)
            {
                SelectEntryJumpingToPage(match);
            }
        }
    }

    public void FirstPage() => CurrentPage = 1;
    public void PrevPage() => CurrentPage = _currentPage - 1;
    public void NextPage() => CurrentPage = _currentPage + 1;
    public void LastPage() => CurrentPage = _totalPages;

    public void SelectPreviousEntry()
    {
        if (_filteredEntries.Count == 0) return;
        int idx = SelectedEntry != null ? _filteredEntries.IndexOf(SelectedEntry) : 0;
        int prev = idx > 0 ? idx - 1 : _filteredEntries.Count - 1;
        SelectEntryJumpingToPage(_filteredEntries[prev]);
    }

    public void SelectNextEntry()
    {
        if (_filteredEntries.Count == 0) return;
        int idx = SelectedEntry != null ? _filteredEntries.IndexOf(SelectedEntry) : -1;
        int next = (idx + 1) % _filteredEntries.Count;
        SelectEntryJumpingToPage(_filteredEntries[next]);
    }

    // --- Productivity & Batch Actions ---

    public void SelectNextUntranslated()
    {
        if (_filteredEntries.Count == 0) return;
        int start = SelectedEntry != null ? _filteredEntries.IndexOf(SelectedEntry) : -1;
        for (int offset = 1; offset <= _filteredEntries.Count; offset++)
        {
            var candidate = _filteredEntries[(start + offset) % _filteredEntries.Count];
            if (candidate.IsUntranslated)
            {
                SelectEntryJumpingToPage(candidate);
                return;
            }
        }
        StatusMessage = "No untranslated entries in current view.";
    }

    public void SelectNextWarning()
    {
        if (_filteredEntries.Count == 0) return;
        int start = SelectedEntry != null ? _filteredEntries.IndexOf(SelectedEntry) : -1;
        for (int offset = 1; offset <= _filteredEntries.Count; offset++)
        {
            var candidate = _filteredEntries[(start + offset) % _filteredEntries.Count];
            if (candidate.HasWarning)
            {
                SelectEntryJumpingToPage(candidate);
                return;
            }
        }
        StatusMessage = "No warnings in current view.";
    }

    public void CopyEnglishToSelected()
    {
        if (SelectedEntry == null) return;
        if (SelectedEntry.IsProtected)
        {
            StatusMessage = "Cannot overwrite a protected enum identifier.";
            return;
        }
        SelectedEntry.TargetText = SelectedEntry.EnglishReference;
    }

    public void CopySourceToSelected()
    {
        if (SelectedEntry == null) return;
        SelectedEntry.TargetText = SelectedEntry.SourceChinese;
    }

    public void RevertSelectedEntry()
    {
        if (SelectedEntry == null) return;
        UndoService.Clear(SelectedEntry);
        SelectedEntry.Revert();
        SyncZenFieldsFromEntry();
        StatusMessage = $"Reverted '{SelectedEntry.Key}' to last saved value.";
    }

    public void RevertCurrentTable()
    {
        if (SelectedTable == null || !_tableCache.TryGetValue(SelectedTable.Id, out var allEntries)) return;
        int count = 0;
        foreach (var entry in allEntries)
        {
            if (entry.IsModified)
            {
                UndoService.Clear(entry);
                entry.Revert();
                count++;
            }
        }
        RefreshEntriesView();
        StatusMessage = count > 0 ? $"Reverted {count} unsaved change(s) in {SelectedTable.ShortName}." : "No unsaved changes to revert.";
    }

    public int FillEmptyVisibleFromEnglish()
    {
        int count = 0;
        foreach (var entry in _filteredEntries.ToList())
        {
            if (entry.IsProtected) continue;
            if (string.IsNullOrWhiteSpace(entry.TargetText) && !string.IsNullOrWhiteSpace(entry.EnglishReference))
            {
                entry.TargetText = entry.EnglishReference;
                count++;
            }
        }
        RefreshEntriesView();
        StatusMessage = $"Copied English reference into {count} empty row(s).";
        return count;
    }

    public int TrimVisibleWhitespace()
    {
        int count = 0;
        foreach (var entry in _filteredEntries.ToList())
        {
            if (entry.IsProtected || string.IsNullOrEmpty(entry.TargetText)) continue;
            var trimmed = entry.TargetText.Trim();
            if (trimmed != entry.TargetText)
            {
                entry.TargetText = trimmed;
                count++;
            }
        }
        RefreshEntriesView();
        StatusMessage = $"Trimmed whitespace on {count} row(s).";
        return count;
    }

    public bool AddCustomEntry(string key, string englishRef, string targetText)
    {
        if (SelectedTable == null || !SelectedTable.SupportsAddEntry || SelectedLocale == null) return false;
        if (string.IsNullOrWhiteSpace(key)) return false;
        if (!_tableCache.TryGetValue(SelectedTable.Id, out var list)) return false;
        if (list.Any(e => e.Key == key))
        {
            StatusMessage = $"Entry '{key}' already exists in {SelectedTable.ShortName}.";
            return false;
        }

        var entry = new TranslationEntry
        {
            Key = key,
            SourceChinese = key,
            EnglishReference = englishRef
        };
        entry.SetTargetSilently(string.Empty);
        entry.TargetText = targetText;
        entry.IsModified = true;
        entry.Warning = TranslationLinter.Validate(entry, SelectedTable.Kind, SelectedLocale.Code);

        var snap = new EntryStatSnapshot(entry.IsUntranslated, entry.HasWarning, entry.IsModified);
        _entrySnapshots[entry] = snap;
        AttachEntryListener(entry, SelectedTable);
        list.Add(entry);

        SelectedTable.TotalCount++;
        _overallTotalCount++;
        if (!snap.IsUntranslated) { SelectedTable.TranslatedCount++; _overallTranslatedCount++; }
        if (snap.HasWarning) { SelectedTable.WarningCount++; _overallWarningCount++; }
        if (snap.IsModified) { SelectedTable.ModifiedCount++; _totalUnsavedCount++; }

        NotifyAggregateStats();
        RefreshEntriesView();
        SelectEntryJumpingToPage(entry);
        StatusMessage = $"Added new entry '{key}' to {SelectedTable.ShortName}.";
        return true;
    }

    public void SetAllSearchResultsIncluded(bool included)
    {
        foreach (var r in GlobalSearchResults)
        {
            r.IsIncluded = included;
            if (r.Entry != null)
            {
                if (included) _excludedEntries.Remove(r.Entry);
                else _excludedEntries.Add(r.Entry);
            }
        }
        NotifyReplaceButtonStates();
    }

    public void SetSearchResultRangeIncluded(int startIndex, int endIndex, bool included)
    {
        if (GlobalSearchResults.Count == 0) return;
        int lo = Math.Clamp(Math.Min(startIndex, endIndex), 0, GlobalSearchResults.Count - 1);
        int hi = Math.Clamp(Math.Max(startIndex, endIndex), 0, GlobalSearchResults.Count - 1);
        for (int i = lo; i <= hi; i++)
        {
            var r = GlobalSearchResults[i];
            r.IsIncluded = included;
            if (r.Entry != null)
            {
                if (included) _excludedEntries.Remove(r.Entry);
                else _excludedEntries.Add(r.Entry);
            }
        }
        NotifyReplaceButtonStates();
    }

    public void ToggleTableChipFilter(TableDescriptor? table)
    {
        _activeTableChip = Equals(_activeTableChip, table) ? null : table;
        RunGlobalSearch();
    }

    public ReplacePreviewInfo BuildReplacePreview(bool selectedOnly, int maxSamples = 5)
    {
        var find = GlobalSearchQuery;
        if (string.IsNullOrEmpty(find))
            return new ReplacePreviewInfo(0, 0, 0, new());

        var effectiveFind = FindReplaceUseRegex ? find : find.Trim();
        var compiledRx = FindReplaceUseRegex
            ? GlobalSearchService.TryBuildRegex(effectiveFind, FindReplaceCaseSensitive, out _)
            : null;

        IEnumerable<GlobalSearchMatch> candidates = selectedOnly
            ? GlobalSearchResults
                .Where(r => r.IsIncluded && r.Entry != null)
                .Select(r => new GlobalSearchMatch(r.Table, r.Entry!, r.HasTargetMatch))
            : _fullSearchMatches.Where(m => !_excludedEntries.Contains(m.Entry));

        int matchCount = 0;
        int skippedProtected = 0;
        var tablesTouched = new HashSet<string>();
        var samples = new List<ReplaceSample>(maxSamples);

        foreach (var m in candidates)
        {
            if (m.Entry.IsProtected)
            {
                if (m.HasTargetMatch) skippedProtected++;
                continue;
            }
            if (!m.HasTargetMatch) continue;

            var newTarget = GlobalSearchService.ApplyReplace(
                m.Entry.TargetText, effectiveFind, ReplaceText,
                FindReplaceUseRegex, FindReplaceCaseSensitive, compiledRx, out int hits);

            if (hits <= 0) continue;

            matchCount += hits;
            tablesTouched.Add(m.Table.Id);
            if (samples.Count < maxSamples)
            {
                samples.Add(new ReplaceSample(
                    m.Table.ShortName,
                    m.Entry.Key,
                    GlobalSearchService.TrimSnippet(m.Entry.TargetText, 90),
                    GlobalSearchService.TrimSnippet(newTarget, 90)));
            }
        }

        return new ReplacePreviewInfo(matchCount, tablesTouched.Count, skippedProtected, samples);
    }

    public int ExecuteGlobalReplace(bool selectedOnly)
    {
        var find = GlobalSearchQuery;
        if (string.IsNullOrEmpty(find)) return 0;

        var effectiveFind = FindReplaceUseRegex ? find : find.Trim();
        string? rxErr = null;
        var compiledRx = FindReplaceUseRegex
            ? GlobalSearchService.TryBuildRegex(effectiveFind, FindReplaceCaseSensitive, out rxErr)
            : null;
        if (rxErr != null)
        {
            GlobalSearchError = rxErr;
            return 0;
        }
        if (!GlobalSearchService.ValidateReplacement(ReplaceText, FindReplaceUseRegex, out var repErr))
        {
            GlobalSearchError = repErr ?? "Invalid replacement.";
            return 0;
        }

        IEnumerable<GlobalSearchMatch> candidates = selectedOnly
            ? GlobalSearchResults
                .Where(r => r.IsIncluded && r.Entry != null)
                .Select(r => new GlobalSearchMatch(r.Table, r.Entry!, r.HasTargetMatch))
            : _fullSearchMatches.Where(m => !_excludedEntries.Contains(m.Entry));

        var undoBatch = new List<(TranslationEntry Entry, string PreviousTarget)>();
        var tablesTouched = new HashSet<string>();
        int totalHits = 0;
        int skippedProtected = 0;

        foreach (var m in candidates)
        {
            if (m.Entry.IsProtected)
            {
                if (m.HasTargetMatch) skippedProtected++;
                continue;
            }
            if (!m.HasTargetMatch) continue;

            string oldTarget = m.Entry.TargetText;
            string newTarget = GlobalSearchService.ApplyReplace(
                oldTarget, effectiveFind, ReplaceText,
                FindReplaceUseRegex, FindReplaceCaseSensitive, compiledRx, out int hits);

            if (hits <= 0 || newTarget == oldTarget) continue;

            undoBatch.Add((m.Entry, oldTarget));
            UndoService.EnsureInitialized(m.Entry, 0);
            m.Entry.TargetText = newTarget;
            UndoService.RecordEdit(m.Entry, newTarget, 0, forceNewStep: true);
            tablesTouched.Add(m.Table.Id);
            totalHits += hits;
        }

        if (undoBatch.Count > 0)
        {
            _lastBatchReplaceUndo = undoBatch;
            LastReplaceSummary = $"Replaced {totalHits:N0} in {TextFormatHelper.Plural(tablesTouched.Count, "table")}";
            OnPropertyChanged(nameof(CanRevertLastReplace));
            RefreshEntriesView();
            RunGlobalSearch();
        }

        StatusMessage = skippedProtected > 0
            ? $"Replaced {totalHits:N0} in {TextFormatHelper.Plural(tablesTouched.Count, "table")} · skipped {skippedProtected:N0} protected"
            : $"Replaced {totalHits:N0} in {TextFormatHelper.Plural(tablesTouched.Count, "table")}";
        return totalHits;
    }

    public void RevertLastBatchReplace()
    {
        if (_lastBatchReplaceUndo is not { Count: > 0 } batch) return;

        int restored = 0;
        foreach (var (entry, prevTarget) in batch)
        {
            if (entry.TargetText != prevTarget)
            {
                entry.TargetText = prevTarget;
                UndoService.RecordEdit(entry, prevTarget, 0, forceNewStep: true);
                restored++;
            }
        }

        _lastBatchReplaceUndo = null;
        LastReplaceSummary = string.Empty;
        OnPropertyChanged(nameof(CanRevertLastReplace));
        RefreshEntriesView();
        RunGlobalSearch();
        StatusMessage = $"Reverted last replace ({TextFormatHelper.Plural(restored, "entry", "entries")} restored).";
    }

    public void ExportCurrentTableToCsv(string filePath)
    {
        if (SelectedTable == null || !_tableCache.TryGetValue(SelectedTable.Id, out var allEntries)) return;
        CsvExchangeService.Export(filePath, allEntries);
        StatusMessage = $"Exported {allEntries.Count:N0} rows to {Path.GetFileName(filePath)}";
    }

    public int ImportCsvToCurrentTable(string filePath, bool overwriteExisting)
    {
        if (SelectedTable == null || !_tableCache.TryGetValue(SelectedTable.Id, out var allEntries)) return 0;
        int updated = CsvExchangeService.Import(filePath, allEntries, overwriteExisting);
        RefreshEntriesView();
        StatusMessage = $"Imported {updated:N0} updated translation(s) from {Path.GetFileName(filePath)}";
        return updated;
    }

    // --- Assets & Font ---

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
        LoadFontPreview();
        StatusMessage = $"Updated font for '{SelectedLocale.Code}' to Fonts/{fileName}";
    }

    public void ReplaceSelectedTexture(string sourceImagePath)
    {
        if (_repo == null || SelectedLocale == null || SelectedTextureItem == null) return;
        var destPath = Path.Combine(_repo.LocalizationRoot, SelectedLocale.Code, "Textures",
            SelectedTextureItem.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        var destDir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
        File.Copy(sourceImagePath, destPath, overwrite: true);
        if (!SelectedTextureItem.IsCustomized)
        {
            SelectedTextureItem.IsCustomized = true;
            _localizedTextureCount++;
        }
        SelectedTextureItem.ThumbnailPath = destPath;
        OnPropertyChanged(nameof(CanResetSelectedTexture));
        LoadTexturePreviews();
        NotifyTextureStats();
        StatusMessage = $"Replaced texture {SelectedTextureItem.RelativePath} ({SelectedLocale.Code})";
    }

    public void CopyEnglishTextureToLocale()
    {
        if (_repo == null || SelectedLocale == null || SelectedTextureItem == null) return;
        var rel = SelectedTextureItem.RelativePath.Replace('/', Path.DirectorySeparatorChar);
        var src = Path.Combine(_repo.LocalizationRoot, "en", "Textures", rel);
        if (!File.Exists(src))
        {
            StatusMessage = "English reference texture file not found.";
            return;
        }
        ReplaceSelectedTexture(src);
    }

    public void ResetSelectedTexture()
    {
        if (_repo == null || SelectedLocale == null || SelectedTextureItem == null) return;
        if (SelectedLocale.Code.Equals("en", StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = "Cannot delete base English reference texture.";
            return;
        }
        var rel = SelectedTextureItem.RelativePath.Replace('/', Path.DirectorySeparatorChar);
        var target = Path.Combine(_repo.LocalizationRoot, SelectedLocale.Code, "Textures", rel);
        if (File.Exists(target))
        {
            File.Delete(target);
            if (SelectedTextureItem.IsCustomized)
            {
                SelectedTextureItem.IsCustomized = false;
                _localizedTextureCount = Math.Max(0, _localizedTextureCount - 1);
            }
            var enFallback = Path.Combine(_repo.LocalizationRoot, "en", "Textures", rel);
            SelectedTextureItem.ThumbnailPath = File.Exists(enFallback) ? enFallback : null;
            SelectedTextureItem.HasSizeMismatch = false;
            OnPropertyChanged(nameof(CanResetSelectedTexture));
            LoadTexturePreviews();
            NotifyTextureStats();
            StatusMessage = $"Removed custom override for {SelectedTextureItem.RelativePath} (reverted to EN fallback).";
        }
    }

    public void OpenRepoInExplorer()
    {
        if (string.IsNullOrWhiteSpace(RepoRoot) || !Directory.Exists(RepoRoot)) return;
        Process.Start(new ProcessStartInfo { FileName = RepoRoot, UseShellExecute = true });
    }

    public void OpenSelectedTextureFolder()
    {
        if (_repo == null || SelectedLocale == null || SelectedTextureItem == null) return;
        var rel = SelectedTextureItem.RelativePath.Replace('/', Path.DirectorySeparatorChar);
        var target = Path.Combine(_repo.LocalizationRoot, SelectedLocale.Code, "Textures", rel);
        var en = Path.Combine(_repo.LocalizationRoot, "en", "Textures", rel);
        var pathToReveal = File.Exists(target) ? target : en;
        if (File.Exists(pathToReveal))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{pathToReveal}\"") { UseShellExecute = true });
        }
    }

    public void ClearEntryFilters()
    {
        _entrySearchDebounce.Stop();
        _searchText = string.Empty;
        _onlyUntranslated = false;
        _onlyWarnings = false;
        _onlyModified = false;
        _onlyProtected = false;
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(OnlyUntranslated));
        OnPropertyChanged(nameof(OnlyWarnings));
        OnPropertyChanged(nameof(OnlyModified));
        OnPropertyChanged(nameof(OnlyProtected));
        RefreshEntriesView();
        StatusMessage = "Cleared all active filters.";
    }

    public void ReloadLocaleFromDisk()
    {
        var currentTableId = SelectedTable?.Id;
        var currentKey = SelectedEntry?.Key;
        LoadLocaleData();
        if (!string.IsNullOrEmpty(currentTableId))
        {
            var matchTable = Tables.FirstOrDefault(t => t.Id == currentTableId);
            if (matchTable != null)
            {
                SelectedTable = matchTable;
                if (!string.IsNullOrEmpty(currentKey) && _tableCache.TryGetValue(matchTable.Id, out var list))
                {
                    var matchEntry = list.FirstOrDefault(e => e.Key == currentKey);
                    if (matchEntry != null) SelectEntryJumpingToPage(matchEntry);
                }
            }
        }
        StatusMessage = "Reloaded localization files from disk.";
    }

    // --- Build & Audit ---

    public async Task RunBuildAsync()
    {
        if (_repo == null || SelectedLocale == null || IsBuilding) return;
        IsBuilding = true;
        _buildStartUtc = DateTime.UtcNow;
        BuildElapsedText = "00:00";
        _buildTimer.Start();
        _buildCts = new CancellationTokenSource();
        AppendLog($"=== Starting {SelectedPlatform} build for locale '{SelectedLocale.Code}' (Strings={BuildStrings}, Textures={BuildTextures}, EnhancedTex={BuildEnhancedTextures}, Audios={BuildAudios}) ===");

        try
        {
            var args = new List<string>
            {
                "--locale", SelectedLocale.Code
            };
            if (!BuildStrings) args.Add("--skip-strings");
            if (!BuildTextures) args.Add("--skip-textures");
            if (BuildEnhancedTextures) args.Add("--enhanced-textures");
            if (BuildAudios) args.Add("--enhanced-audio");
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

            int code = await _builder.RunScriptAsync(_repo.RepoRoot, script, args, (line, isStdErr) => BuildConsole.AppendRaw(line, isStdErr), _buildCts.Token);
            StatusMessage = code == 0 ? $"Build succeeded ({SelectedPlatform} / {SelectedLocale.Code})" : $"Build failed (exit code {code})";
            AppendLog($"=== Finished with exit code {code} ({BuildElapsedText}) ===");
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
            _buildTimer.Stop();
            IsBuilding = false;
            _buildCts?.Dispose();
            _buildCts = null;
        }
    }

    public async Task RunAuditAsync()
    {
        if (_repo == null || SelectedLocale == null || IsBuilding) return;
        IsBuilding = true;
        _buildStartUtc = DateTime.UtcNow;
        BuildElapsedText = "00:00";
        _buildTimer.Start();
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
            int code = await _builder.RunScriptAsync(_repo.RepoRoot, "scripts/audit_remaining_cjk.py", args, (line, isStdErr) => BuildConsole.AppendRaw(line, isStdErr), _buildCts.Token);
            StatusMessage = code == 0 ? "CJK audit complete." : $"Audit exited with code {code}";
            AppendLog($"=== Audit finished with exit code {code} ({BuildElapsedText}) ===");
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Audit cancelled.";
            AppendLog("=== Audit cancelled by user ===");
        }
        catch (Exception ex)
        {
            AppendLog($"ERROR: {ex.Message}");
        }
        finally
        {
            _buildTimer.Stop();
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
        BuildConsole.Clear();
        OnPropertyChanged(nameof(BuildLog));
    }

    public void ExportLog(string filePath)
    {
        File.WriteAllText(filePath, BuildConsole.GetVisibleText(), Encoding.UTF8);
        StatusMessage = $"Exported visible build log to {Path.GetFileName(filePath)}";
    }

    // --- Internal Data Loading & O(1) KPI Management ---

    private void AppendLog(string line)
    {
        BuildConsole.AppendRaw(line, isStdErr: false);
    }

    private void LoadLocaleData()
    {
        _tableCache.Clear();
        _entrySnapshots.Clear();
        _glossarySyncMap.Clear();
        Tables.Clear();
        Textures.ReplaceAll(Array.Empty<TextureItem>());
        Entries.ReplaceAll(Array.Empty<TranslationEntry>());
        GlossaryEntries.ReplaceAll(Array.Empty<GlossaryEntry>());
        GlobalSearchResults.ReplaceAll(Array.Empty<GlobalSearchResult>());
        GlobalSearchTableOptions.Clear();
        GlobalSearchTableOptions.Add(new SearchTableOption("All Tables", null));
        _selectedGlobalSearchTableOption = GlobalSearchTableOptions[0];
        OnPropertyChanged(nameof(SelectedGlobalSearchTableOption));

        _overallTotalCount = 0;
        _overallTranslatedCount = 0;
        _overallWarningCount = 0;
        _totalUnsavedCount = 0;
        _localizedTextureCount = 0;
        _glossaryPlantCount = 0;
        _glossaryZombieCount = 0;

        if (_repo == null || SelectedLocale == null)
        {
            NotifyAggregateStats();
            NotifyTextureStats();
            OnPropertyChanged(nameof(GlossarySummaryLabel));
            return;
        }

        // Load protected keys once per locale load instead of once per table
        var protectedKeys = _repo.LoadProtectedKeys(SelectedLocale.Code);

        foreach (var table in _repo.GetTablesForLocale(SelectedLocale.Code))
        {
            var loaded = _repo.LoadTable(SelectedLocale.Code, table, protectedKeys);
            int translated = 0, warnings = 0, modified = 0;

            foreach (var entry in loaded)
            {
                var snap = new EntryStatSnapshot(entry.IsUntranslated, entry.HasWarning, entry.IsModified);
                _entrySnapshots[entry] = snap;
                if (!snap.IsUntranslated) translated++;
                if (snap.HasWarning) warnings++;
                if (snap.IsModified) modified++;
                AttachEntryListener(entry, table);
            }

            table.TotalCount = loaded.Count;
            table.TranslatedCount = translated;
            table.WarningCount = warnings;
            table.ModifiedCount = modified;

            _overallTotalCount += loaded.Count;
            _overallTranslatedCount += translated;
            _overallWarningCount += warnings;
            _totalUnsavedCount += modified;

            _tableCache[table.Id] = loaded;
            Tables.Add(table);
            GlobalSearchTableOptions.Add(new SearchTableOption(table.ShortName, table));
        }

        // Validate byte-for-byte round-trip fidelity of all structured entries (debug/diagnostics)
        var allLoadedStructured = _tableCache.Values.SelectMany(l => l);
        LastRoundTripFailures = FieldSegment.ValidateRoundTrip(allLoadedStructured);
        if (LastRoundTripFailures.Count > 0)
        {
            AppendLog($"WARNING: {LastRoundTripFailures.Count} structured entry round-trip mismatch(es) detected.");
        }

        BuildGlossaryFromCache();
        OnLocaleLoadedForAudit();

        var texList = _repo.ListTextureItems(SelectedLocale.Code);
        _localizedTextureCount = texList.Count(t => t.IsCustomized);
        Textures.ReplaceAll(texList);

        SelectedTable = Tables.FirstOrDefault();
        SelectedTextureItem = Textures.FirstOrDefault();

        _isRestoringSearchSettings = true;
        if (!string.IsNullOrEmpty(_settings.SearchLastTableId))
        {
            var savedOpt = GlobalSearchTableOptions.FirstOrDefault(o => o.Table?.Id == _settings.SearchLastTableId);
            if (savedOpt != null)
            {
                _selectedGlobalSearchTableOption = savedOpt;
                OnPropertyChanged(nameof(SelectedGlobalSearchTableOption));
            }
        }
        _isRestoringSearchSettings = false;
        _lastBatchReplaceUndo = null;
        OnPropertyChanged(nameof(CanRevertLastReplace));

        LoadFontPreview();
        RunGlobalSearch();
        NotifyAggregateStats();
        NotifyTextureStats();
        StatusMessage = $"Loaded locale '{SelectedLocale.DisplayLabel}' ({_overallTotalCount:N0} entries across {Tables.Count} tables)";
    }

    private void BuildGlossaryFromCache()
    {
        var items = new List<GlossaryEntry>();
        _glossaryPlantCount = 0;
        _glossaryZombieCount = 0;

        void AddGlossaryFromAlmanac(string tableId, string category, ref int counter)
        {
            if (!_tableCache.TryGetValue(tableId, out var entries)) return;
            var byId = new Dictionary<string, TranslationEntry>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry.IsCombinedAlmanac)
                {
                    byId.TryAdd(entry.Key, entry);
                }
                else if (entry.Key.EndsWith(".type", StringComparison.Ordinal))
                {
                    byId[entry.Key[..^5]] = entry;
                }
                else if (entry.Key.EndsWith(".name", StringComparison.Ordinal))
                {
                    byId.TryAdd(entry.Key[..^5], entry);
                }
            }

            foreach (var entry in byId.Values)
            {
                string srcName = entry.IsCombinedAlmanac ? entry.AlmanacSourceName : entry.SourceChinese;
                string enName = entry.IsCombinedAlmanac ? entry.AlmanacEnglishName : entry.EnglishReference;
                string tgtName = entry.IsCombinedAlmanac ? entry.AlmanacName : entry.TargetText;
                if (string.IsNullOrWhiteSpace(enName) && string.IsNullOrWhiteSpace(srcName)) continue;
                var g = new GlossaryEntry
                {
                    Category = category,
                    SourceChinese = srcName,
                    EnglishReference = enName,
                    TargetName = tgtName
                };
                _glossarySyncMap[entry] = g;
                items.Add(g);
                counter++;
            }
        }

        AddGlossaryFromAlmanac("almanac_plants", "Plant", ref _glossaryPlantCount);
        AddGlossaryFromAlmanac("almanac_zombies", "Zombie", ref _glossaryZombieCount);
        MergeNameAuditEntitiesIntoGlossary(items);

        GlossaryEntries.ReplaceAll(items);
        OnPropertyChanged(nameof(GlossarySummaryLabel));
    }

    private void FlushPendingLint()
    {
        _lintDebounce.Stop();
        if (_pendingLintTarget is not { } target) return;
        _pendingLintTarget = null;
        ApplyLintValidation(target.Entry, target.Table);
    }

    private void ApplyLintValidation(TranslationEntry entry, TableDescriptor table)
    {
        if (SelectedLocale != null)
        {
            var lintKind = entry.Key.EndsWith(".type", StringComparison.Ordinal) ? TableKind.FlatDict : table.Kind;
            var msg = TranslationLinter.Validate(entry, lintKind, SelectedLocale.Code);

            if (_fieldOverflowWarnings.TryGetValue(entry, out var overflows) && overflows.Count > 0)
            {
                var overflowMsg = string.Join(" ", overflows.Select(kv => $"[{kv.Key}] {kv.Value}"));
                msg = string.IsNullOrEmpty(msg) ? overflowMsg : $"{msg} {overflowMsg}";
            }

            if (_auditHighWarningsByEntry.TryGetValue(entry, out var auditWarn) && !string.IsNullOrEmpty(auditWarn))
            {
                msg = string.IsNullOrEmpty(msg) ? auditWarn : $"{msg} {auditWarn}";
            }

            entry.Warning = msg;
        }

        // O(1) incremental KPI update — no 13,000-row scan on keystroke
        var next = new EntryStatSnapshot(entry.IsUntranslated, entry.HasWarning, entry.IsModified);
        if (_entrySnapshots.TryGetValue(entry, out var prev))
        {
            int dTranslated = (prev.IsUntranslated ? 1 : 0) - (next.IsUntranslated ? 1 : 0);
            int dWarning = (next.HasWarning ? 1 : 0) - (prev.HasWarning ? 1 : 0);
            int dModified = (next.IsModified ? 1 : 0) - (prev.IsModified ? 1 : 0);

            if (dTranslated != 0) { table.TranslatedCount += dTranslated; _overallTranslatedCount += dTranslated; }
            if (dWarning != 0) { table.WarningCount += dWarning; _overallWarningCount += dWarning; }
            if (dModified != 0) { table.ModifiedCount += dModified; _totalUnsavedCount += dModified; }
        }
        _entrySnapshots[entry] = next;

        NotifyAggregateStats();
        OnPropertyChanged(nameof(ZenTableProgressRatio));
        OnPropertyChanged(nameof(ZenTableProgressLabel));
        OnPropertyChanged(nameof(ZenTableProgressPercentText));
        OnPropertyChanged(nameof(HasCurrentTableUnsaved));
        OnPropertyChanged(nameof(CurrentTableUnsavedCount));

        if (ReferenceEquals(entry, SelectedEntry))
        {
            RefreshLintSpans();
        }
    }

    public void EvaluateZenFieldOverflow(ZenFieldCard card)
    {
        var entry = SelectedEntry;
        var table = SelectedTable;
        if (entry == null || table == null) return;

        double fontSize = card.IsSingleLine ? AlmanacCardMetrics.TitleFontSize : AlmanacCardMetrics.BodyFontSize;
        double width = AlmanacCardMetrics.TextAreaWidth;

        // 1. Relative baseline check (default): target rendered lines vs English reference rendered lines
        int targetLines = RichTextHelper.MeasureRenderedLines(card.TargetText, width, fontSize, lightSurface: true);
        int enLines = RichTextHelper.MeasureRenderedLines(card.EnglishText, width, fontSize, lightSurface: true);
        int tolerance = Math.Max(0, _settings.OverflowToleranceLines);

        int relOver = 0;
        if (enLines > 0 && targetLines > enLines + tolerance)
        {
            relOver = targetLines - enLines;
        }

        // Debug guarantee: target equal to English must never produce a relative overflow warning
        System.Diagnostics.Debug.Assert(
            !(string.Equals(card.TargetText, card.EnglishText, StringComparison.Ordinal) && relOver > 0),
            $"Relative overflow must be 0 when target equals English ({entry.Key}.{card.FieldName}).");

        // 2. Optional independent absolute card height check (only when configured > 0)
        int absOver = 0;
        double maxAbsHeight = _settings.AbsoluteCardTextAreaMaxHeight;
        if (maxAbsHeight > 0)
        {
            double targetHeight = RichTextHelper.MeasureRenderedHeight(card.TargetText, width, fontSize, lightSurface: true);
            if (targetHeight > maxAbsHeight + AlmanacCardMetrics.OverflowTolerancePx)
            {
                absOver = Math.Max(1, (int)Math.Ceiling((targetHeight - maxAbsHeight) / AlmanacCardMetrics.ApproxLineHeight));
            }
        }

        card.RelativeOverflowLines = relOver;
        card.AbsoluteOverflowLines = absOver;

        bool changed = false;
        if (card.HasOverflow)
        {
            if (!_fieldOverflowWarnings.TryGetValue(entry, out var map))
            {
                map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _fieldOverflowWarnings[entry] = map;
            }
            var label = card.OverflowLabel;
            if (!map.TryGetValue(card.FieldName, out var prev) || prev != label)
            {
                map[card.FieldName] = label;
                changed = true;
            }
        }
        else if (_fieldOverflowWarnings.TryGetValue(entry, out var map) && map.Remove(card.FieldName))
        {
            changed = true;
        }

        RefreshZenPreviewOverflowMessage();
        if (changed)
        {
            ApplyLintValidation(entry, table);
        }
    }

    private void RefreshZenPreviewOverflowMessage()
    {
        ZenOverflowItems.Clear();
        foreach (var f in ZenFields.Where(f => f.HasOverflow))
        {
            ZenOverflowItems.Add(f);
        }
        if (ZenOverflowItems.Count == 0)
        {
            ZenPreviewOverflowMessage = string.Empty;
        }
        else
        {
            var parts = ZenOverflowItems.Select(f => $"{f.FieldName} ({f.OverflowLabel})");
            ZenPreviewOverflowMessage = $"Card overflow: {string.Join(", ", parts)}";
        }
        OnPropertyChanged(nameof(HasZenPreviewOverflow));
    }

    public void RebuildZenFields()
    {
        ZenFields.Clear();
        _zenPreviewOverflowMessage = string.Empty;
        OnPropertyChanged(nameof(ZenPreviewOverflowMessage));
        OnPropertyChanged(nameof(HasZenPreviewOverflow));

        var entry = SelectedEntry;
        if (entry == null)
        {
            ZenActiveFieldName = string.Empty;
            OnPropertyChanged(nameof(SingleZenCard));
            return;
        }

        if (!IsStructuredZenEntry)
        {
            var singleCard = new ZenFieldCard(
                entry.TargetText ?? string.Empty,
                entry.OriginalTargetText ?? string.Empty,
                isMissingTargetField: false,
                OnZenFieldTargetChanged)
            {
                FieldName = "Content",
                Label = ZenEntryDisplayName,
                SourceText = entry.SourceChinese ?? string.Empty,
                EnglishText = entry.EnglishReference ?? string.Empty,
                IsSingleFieldEntry = true,
                SupportsRichText = !IsRegexTableSelected,
                TabIndexOrder = 1
            };
            singleCard.IsSourceExpanded = singleCard.ShouldAutoExpandSource
                || (_zenSourceExpandedByFieldType.TryGetValue("Content", out bool rememberedSingle)
                    ? rememberedSingle
                    : _zenShowSourceByDefault);
            ZenFields.Add(singleCard);
            ZenActiveFieldName = singleCard.FieldName;
            RefreshZenFieldLints();
            OnPropertyChanged(nameof(SingleZenCard));
            OnPropertyChanged(nameof(IsCompactSingleZenEntry));
            OnPropertyChanged(nameof(ZenFieldsTotalLengthSummary));
            OnPropertyChanged(nameof(ZenFieldsTotalLengthState));
            return;
        }

        var srcSegs = entry.IsCombinedAlmanac
            ? new FieldSegment[]
            {
                new("Name", entry.AlmanacSourceName),
                new("Info", entry.AlmanacSourceInfo),
                new("Introduce", entry.AlmanacSourceIntroduce)
            }
            : FieldSegment.Parse(entry.SourceChinese);

        var enSegs = entry.IsCombinedAlmanac
            ? new FieldSegment[]
            {
                new("Name", entry.AlmanacEnglishName),
                new("Info", entry.AlmanacEnglishInfo),
                new("Introduce", entry.AlmanacEnglishIntroduce)
            }
            : FieldSegment.Parse(entry.EnglishReference);

        var tgtSegs = entry.IsCombinedAlmanac
            ? new FieldSegment[]
            {
                new("Name", entry.AlmanacName),
                new("Info", entry.AlmanacInfo),
                new("Introduce", entry.AlmanacIntroduce)
            }
            : FieldSegment.Parse(entry.TargetText);

        var origSegs = entry.IsCombinedAlmanac
            ? FieldSegment.Parse(entry.OriginalTargetText)
            : FieldSegment.Parse(entry.OriginalTargetText);

        var orderedNames = FieldSegment.GetOrderedFieldNames(srcSegs, enSegs, tgtSegs);
        int tabOrder = 1;
        foreach (var name in orderedNames)
        {
            var srcVal = srcSegs.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Text ?? string.Empty;
            var enVal = enSegs.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Text ?? string.Empty;
            var tgtSeg = tgtSegs.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var origSeg = origSegs.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

            bool isMissing = !entry.IsCombinedAlmanac && tgtSeg == null;
            var tgtVal = tgtSeg?.Text ?? string.Empty;
            var origVal = origSeg?.Text ?? string.Empty;

            var card = new ZenFieldCard(tgtVal, origVal, isMissing, OnZenFieldTargetChanged)
            {
                FieldName = name,
                Label = FieldSegment.GetFieldDisplayLabel(name),
                SourceText = srcVal,
                EnglishText = enVal,
                TabIndexOrder = tabOrder++
            };

            card.IsSourceExpanded = card.ShouldAutoExpandSource
                || (_zenSourceExpandedByFieldType.TryGetValue(name, out bool remembered)
                    ? remembered
                    : _zenShowSourceByDefault);

            ZenFields.Add(card);
        }

        if (ZenFields.Count > 0)
        {
            ZenActiveFieldName = ZenFields[0].FieldName;
        }
        foreach (var card in ZenFields)
        {
            EvaluateZenFieldOverflow(card);
        }
        RefreshZenFieldLints();
        RefreshZenPreviewOverflowMessage();
        OnPropertyChanged(nameof(ZenFieldsTotalLengthSummary));
        OnPropertyChanged(nameof(ZenFieldsTotalLengthState));
    }

    private void OnZenFieldTargetChanged(ZenFieldCard card, string newValue)
    {
        if (_isUpdatingZenFields || SelectedEntry == null) return;
        _isUpdatingZenFields = true;
        try
        {
            if (card.IsSingleFieldEntry)
            {
                SelectedEntry.TargetText = newValue;
                bool isLarge = newValue.Length > 1500;
                if (isLarge)
                {
                    _pendingZenLintCard = card;
                    _zenFieldLintDebounce.Stop();
                    _zenFieldLintDebounce.Start();
                }
                else
                {
                    _zenFieldLintDebounce.Stop();
                    _pendingZenLintCard = null;
                    RefreshZenFieldLints();
                    OnPropertyChanged(nameof(IsCompactSingleZenEntry));
                    OnPropertyChanged(nameof(ZenFieldsTotalLengthSummary));
                    OnPropertyChanged(nameof(ZenFieldsTotalLengthState));
                }
                return;
            }

            if (SelectedEntry.IsCombinedAlmanac)
            {
                switch (card.FieldName)
                {
                    case "Name":
                        SelectedEntry.AlmanacName = newValue;
                        break;
                    case "Info":
                        SelectedEntry.AlmanacInfo = newValue;
                        break;
                    case "Introduce":
                        SelectedEntry.AlmanacIntroduce = newValue;
                        break;
                    default:
                        var segs = ZenFields.Select(f => new FieldSegment(f.FieldName, f.TargetText)).ToList();
                        SelectedEntry.TargetText = FieldSegment.Compose(segs);
                        break;
                }
            }
            else
            {
                var segs = ZenFields.Select(f => new FieldSegment(f.FieldName, f.TargetText)).ToList();
                SelectedEntry.TargetText = FieldSegment.Compose(segs);
            }
            NotifyAlmanacPreview();
            EvaluateZenFieldOverflow(card);
            RefreshZenFieldLints();
            OnPropertyChanged(nameof(ZenFieldsTotalLengthSummary));
            OnPropertyChanged(nameof(ZenFieldsTotalLengthState));
        }
        finally
        {
            _isUpdatingZenFields = false;
        }
    }

    public void SyncZenFieldsFromEntry()
    {
        if (_isUpdatingZenFields || SelectedEntry == null || ZenFields.Count == 0) return;
        _isUpdatingZenFields = true;
        try
        {
            var entry = SelectedEntry;
            if (!IsStructuredZenEntry && ZenFields.Count > 0 && ZenFields[0].IsSingleFieldEntry)
            {
                ZenFields[0].SetTargetWithoutCallback(entry.TargetText ?? string.Empty);
                RefreshZenFieldLints();
                OnPropertyChanged(nameof(IsCompactSingleZenEntry));
                OnPropertyChanged(nameof(ZenFieldsTotalLengthSummary));
                OnPropertyChanged(nameof(ZenFieldsTotalLengthState));
                return;
            }

            var tgtSegs = entry.IsCombinedAlmanac
                ? new FieldSegment[]
                {
                    new("Name", entry.AlmanacName),
                    new("Info", entry.AlmanacInfo),
                    new("Introduce", entry.AlmanacIntroduce)
                }
                : FieldSegment.Parse(entry.TargetText);

            foreach (var card in ZenFields)
            {
                var seg = tgtSegs.FirstOrDefault(s => s.Name.Equals(card.FieldName, StringComparison.OrdinalIgnoreCase));
                card.SetTargetWithoutCallback(seg?.Text ?? string.Empty);
                EvaluateZenFieldOverflow(card);
            }
            NotifyAlmanacPreview();
            RefreshZenFieldLints();
            OnPropertyChanged(nameof(ZenFieldsTotalLengthSummary));
            OnPropertyChanged(nameof(ZenFieldsTotalLengthState));
        }
        finally
        {
            _isUpdatingZenFields = false;
        }
    }

    public void CopyZenFieldFromEnglish(ZenFieldCard card)
    {
        if (SelectedEntry == null || SelectedEntry.IsProtected) return;
        UndoService.EnsureInitialized(SelectedEntry, 0, card.FieldName);
        card.TargetText = card.EnglishText;
        UndoService.RecordEdit(SelectedEntry, SelectedEntry.TargetText, card.TargetText.Length, forceNewStep: true, fieldName: card.FieldName);
    }

    public void RevertZenField(ZenFieldCard card)
    {
        if (SelectedEntry == null || SelectedEntry.IsProtected) return;
        UndoService.EnsureInitialized(SelectedEntry, 0, card.FieldName);
        card.TargetText = card.OriginalTargetText;
        UndoService.RecordEdit(SelectedEntry, SelectedEntry.TargetText, card.TargetText.Length, forceNewStep: true, fieldName: card.FieldName);
    }

    public void ApplyZenFieldTagQuickFix(ZenFieldCard card)
    {
        var fix = card.TagQuickFix;
        if (fix == null || SelectedEntry == null || SelectedEntry.IsProtected) return;
        UndoService.EnsureInitialized(SelectedEntry, 0, card.FieldName);

        var cur = card.TargetText ?? string.Empty;
        int start = Math.Clamp(fix.Start, 0, cur.Length);
        int len = Math.Clamp(fix.Length, 0, cur.Length - start);
        var updated = cur.Remove(start, len).Insert(start, fix.Replacement);
        card.TargetText = updated;
        UndoService.RecordEdit(SelectedEntry, SelectedEntry.TargetText, start + fix.Replacement.Length, forceNewStep: true, fieldName: card.FieldName);
    }

    private void RefreshZenFieldLints()
    {
        if (SelectedEntry == null || SelectedLocale == null || ZenFields.Count == 0) return;

        if (!IsStructuredZenEntry && ZenFields[0].IsSingleFieldEntry)
        {
            var single = ZenFields[0];
            var kind = SelectedTable?.Kind ?? TableKind.FlatDict;
            single.LintSpans = TranslationLinter.GetSpans(single.TargetText, single.SourceText, SelectedEntry.Key, kind, SelectedLocale.Code);
            single.TagPairs = TranslationLinter.GetMatchedTagPairs(single.TargetText);
            single.TagQuickFix = TranslationLinter.FindTagQuickFix(single.TargetText);
            single.Warning = TranslationLinter.Validate(SelectedEntry, kind, SelectedLocale.Code);
            return;
        }

        foreach (var card in ZenFields)
        {
            var spans = TranslationLinter.GetSpans(
                card.TargetText, card.SourceText,
                $"{SelectedEntry.Key}.{card.FieldName.ToLowerInvariant()}",
                TableKind.AlmanacPlants, SelectedLocale.Code);
            card.LintSpans = spans;
            card.TagPairs = TranslationLinter.GetMatchedTagPairs(card.TargetText);
            card.TagQuickFix = TranslationLinter.FindTagQuickFix(card.TargetText);

            var tmp = new TranslationEntry
            {
                Key = $"{SelectedEntry.Key}.{card.FieldName.ToLowerInvariant()}",
                SourceChinese = card.SourceText,
                EnglishReference = card.EnglishText
            };
            tmp.SetTargetSilently(card.TargetText);
            var warn = TranslationLinter.Validate(tmp, TableKind.AlmanacPlants, SelectedLocale.Code);
            if (card.HasOverflow)
            {
                var over = $"Exceeds card area ({card.OverflowLabel}).";
                warn = string.IsNullOrEmpty(warn) ? over : $"{warn} {over}";
            }
            card.Warning = warn;
        }
    }

    private void AttachEntryListener(TranslationEntry entry, TableDescriptor table)
    {
        entry.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(TranslationEntry.TargetText)) return;

            // Live-sync PlantType / ZombieType edits into the Glossary Panel
            if (_glossarySyncMap.TryGetValue(entry, out var glossaryItem))
            {
                glossaryItem.TargetName = entry.IsCombinedAlmanac ? entry.AlmanacName : entry.TargetText;
            }

            // Immediate tag/placeholder highlighting & preview updates
            if (ReferenceEquals(entry, SelectedEntry))
            {
                EvaluateRegexTest();
                NotifyAlmanacPreview();
                RefreshLintSpans();
                UpdateTermHintsLiveState(entry.TargetText);
            }

            // Debounced lint validation (~150 ms)
            if (_pendingLintTarget is { } prev && !ReferenceEquals(prev.Entry, entry))
            {
                ApplyLintValidation(prev.Entry, prev.Table);
            }
            _pendingLintTarget = (entry, table);
            RestartTimer(_lintDebounce);
        };
    }

    private void LoadSelectedTableEntries()
    {
        if (_repo == null || SelectedLocale == null || SelectedTable == null)
        {
            _filteredEntries = new List<TranslationEntry>();
            Entries.ReplaceAll(Array.Empty<TranslationEntry>());
            _currentPage = 1;
            _totalPages = 1;
            NotifyAggregateStats();
            NotifyPaginationState();
            NotifyAlmanacPreview();
            return;
        }

        if (!_tableCache.TryGetValue(SelectedTable.Id, out var list))
        {
            list = _repo.LoadTable(SelectedLocale.Code, SelectedTable);
            foreach (var entry in list)
            {
                _entrySnapshots[entry] = new EntryStatSnapshot(entry.IsUntranslated, entry.HasWarning, entry.IsModified);
                AttachEntryListener(entry, SelectedTable);
            }
            _tableCache[SelectedTable.Id] = list;
            RecalculateTableStats(SelectedTable, list);
            RecalculateOverallStats();
        }

        RefreshEntriesView();
        SelectedEntry = _filteredEntries.FirstOrDefault();
        NotifyAlmanacPreview();
        OnPropertyChanged(nameof(SummaryStats));
        StatusMessage = $"Viewing {SelectedTable.DisplayName}";
    }

    private void RecalculateTableStats(TableDescriptor table, IEnumerable<TranslationEntry> entries)
    {
        int total = 0, translated = 0, warnings = 0, modified = 0;
        foreach (var e in entries)
        {
            total++;
            var snap = new EntryStatSnapshot(e.IsUntranslated, e.HasWarning, e.IsModified);
            _entrySnapshots[e] = snap;
            if (!snap.IsUntranslated) translated++;
            if (snap.HasWarning) warnings++;
            if (snap.IsModified) modified++;
        }
        table.TotalCount = total;
        table.TranslatedCount = translated;
        table.WarningCount = warnings;
        table.ModifiedCount = modified;
    }

    private void RecalculateOverallStats()
    {
        int total = 0, translated = 0, warnings = 0, modified = 0;
        foreach (var t in Tables)
        {
            total += t.TotalCount;
            translated += t.TranslatedCount;
            warnings += t.WarningCount;
            modified += t.ModifiedCount;
        }
        _overallTotalCount = total;
        _overallTranslatedCount = translated;
        _overallWarningCount = warnings;
        _totalUnsavedCount = modified;
        NotifyAggregateStats();
    }

    public IEnumerable<TableDescriptor> AttentionTables =>
        Tables.Where(t => t.HasWarnings || t.HasUnsaved || t.UntranslatedCount > 0)
              .OrderByDescending(t => t.WarningCount)
              .ThenByDescending(t => t.ModifiedCount)
              .ThenByDescending(t => t.UntranslatedCount);

    public bool HasAttentionTables => Tables.Any(t => t.HasWarnings || t.HasUnsaved || t.UntranslatedCount > 0);

    private void NotifyAggregateStats()
    {
        OnPropertyChanged(nameof(SummaryStats));
        OnPropertyChanged(nameof(OverallTotalCount));
        OnPropertyChanged(nameof(OverallTranslatedCount));
        OnPropertyChanged(nameof(OverallUntranslatedCount));
        OnPropertyChanged(nameof(OverallWarningCount));
        OnPropertyChanged(nameof(TotalUnsavedCount));
        OnPropertyChanged(nameof(HasAnyUnsavedChanges));
        OnPropertyChanged(nameof(OverallProgressPercent));
        OnPropertyChanged(nameof(OverallProgressLabel));
        OnPropertyChanged(nameof(AttentionTables));
        OnPropertyChanged(nameof(HasAttentionTables));
    }

    private void NotifyTextureStats()
    {
        OnPropertyChanged(nameof(LocalizedTextureCount));
        OnPropertyChanged(nameof(TotalTextureCount));
        OnPropertyChanged(nameof(TextureCoverageLabel));
    }

    private void RefreshEntriesView()
    {
        _compiledSearchRegex = null;
        _searchRegexInvalid = false;

        if (UseRegexSearch && !string.IsNullOrWhiteSpace(SearchText))
        {
            try
            {
                var opts = CaseSensitiveSearch
                    ? RegexOptions.Compiled
                    : RegexOptions.IgnoreCase | RegexOptions.Compiled;
                _compiledSearchRegex = new Regex(SearchText, opts);
            }
            catch
            {
                _searchRegexInvalid = true;
            }
        }

        if (SelectedTable != null && _tableCache.TryGetValue(SelectedTable.Id, out var sourceList))
        {
            var matched = new List<TranslationEntry>(sourceList.Count);
            foreach (var e in sourceList)
            {
                if (FilterEntry(e)) matched.Add(e);
            }
            _filteredEntries = matched;
        }
        else
        {
            _filteredEntries = new List<TranslationEntry>();
        }

        _currentPage = 1;
        ApplyPagination();
    }

    private void ApplyPagination()
    {
        int size = _selectedPageSizeOption.Size;
        if (size <= 0 || _filteredEntries.Count <= size)
        {
            _totalPages = 1;
            _currentPage = 1;
            Entries.ReplaceAll(_filteredEntries);
        }
        else
        {
            _totalPages = Math.Max(1, (_filteredEntries.Count + size - 1) / size);
            _currentPage = Math.Clamp(_currentPage, 1, _totalPages);
            int skip = (_currentPage - 1) * size;
            int take = Math.Min(size, _filteredEntries.Count - skip);
            Entries.ReplaceAll(_filteredEntries.GetRange(skip, take));
        }
        NotifyPaginationState();
    }

    private void NotifyPaginationState()
    {
        OnPropertyChanged(nameof(CurrentPage));
        OnPropertyChanged(nameof(TotalPages));
        OnPropertyChanged(nameof(CanGoPrevPage));
        OnPropertyChanged(nameof(CanGoNextPage));
        OnPropertyChanged(nameof(PageStatusLabel));
        OnPropertyChanged(nameof(FilteredCountLabel));
        OnPropertyChanged(nameof(ZenProgressLabel));
        OnPropertyChanged(nameof(IsEmptyFiltered));
    }

    private void SelectEntryJumpingToPage(TranslationEntry candidate)
    {
        int idx = _filteredEntries.IndexOf(candidate);
        if (idx >= 0 && _selectedPageSizeOption.Size > 0)
        {
            int targetPage = (idx / _selectedPageSizeOption.Size) + 1;
            if (targetPage != _currentPage)
            {
                _currentPage = targetPage;
                ApplyPagination();
            }
        }
        SelectedEntry = candidate;
    }

    public IReadOnlyList<LintSpan> TargetLintSpans { get; private set; } = Array.Empty<LintSpan>();
    public IReadOnlyList<LintSpan> AlmanacNameLintSpans { get; private set; } = Array.Empty<LintSpan>();
    public IReadOnlyList<LintSpan> AlmanacInfoLintSpans { get; private set; } = Array.Empty<LintSpan>();
    public IReadOnlyList<LintSpan> AlmanacIntroduceLintSpans { get; private set; } = Array.Empty<LintSpan>();

    public IReadOnlyList<TagPairSpan> TargetTagPairs { get; private set; } = Array.Empty<TagPairSpan>();
    public IReadOnlyList<TagPairSpan> SourceTagPairs { get; private set; } = Array.Empty<TagPairSpan>();
    public IReadOnlyList<TagPairSpan> EnglishTagPairs { get; private set; } = Array.Empty<TagPairSpan>();
    public IReadOnlyList<TagPairSpan> AlmanacNameTagPairs { get; private set; } = Array.Empty<TagPairSpan>();
    public IReadOnlyList<TagPairSpan> AlmanacInfoTagPairs { get; private set; } = Array.Empty<TagPairSpan>();
    public IReadOnlyList<TagPairSpan> AlmanacIntroduceTagPairs { get; private set; } = Array.Empty<TagPairSpan>();

    public TagQuickFix? ZenTagQuickFix { get; private set; }
    public bool HasZenTagQuickFix => ZenTagQuickFix != null;
    public string ZenTagQuickFixLabel => ZenTagQuickFix?.Label ?? string.Empty;

    private void RefreshLintSpans()
    {
        if (SelectedEntry == null || SelectedTable == null || SelectedLocale == null)
        {
            TargetLintSpans = Array.Empty<LintSpan>();
            AlmanacNameLintSpans = Array.Empty<LintSpan>();
            AlmanacInfoLintSpans = Array.Empty<LintSpan>();
            AlmanacIntroduceLintSpans = Array.Empty<LintSpan>();
            TargetTagPairs = Array.Empty<TagPairSpan>();
            SourceTagPairs = Array.Empty<TagPairSpan>();
            EnglishTagPairs = Array.Empty<TagPairSpan>();
            AlmanacNameTagPairs = Array.Empty<TagPairSpan>();
            AlmanacInfoTagPairs = Array.Empty<TagPairSpan>();
            AlmanacIntroduceTagPairs = Array.Empty<TagPairSpan>();
            ZenTagQuickFix = null;
        }
        else if (SelectedEntry.IsCombinedAlmanac)
        {
            TargetLintSpans = Array.Empty<LintSpan>();
            AlmanacNameLintSpans = TranslationLinter.GetSpans(
                SelectedEntry.AlmanacName, SelectedEntry.AlmanacSourceName,
                $"{SelectedEntry.Key}.name", TableKind.AlmanacPlants, SelectedLocale.Code);
            AlmanacInfoLintSpans = TranslationLinter.GetSpans(
                SelectedEntry.AlmanacInfo, SelectedEntry.AlmanacSourceInfo,
                $"{SelectedEntry.Key}.info", TableKind.AlmanacPlants, SelectedLocale.Code);
            AlmanacIntroduceLintSpans = TranslationLinter.GetSpans(
                SelectedEntry.AlmanacIntroduce, SelectedEntry.AlmanacSourceIntroduce,
                $"{SelectedEntry.Key}.introduce", TableKind.AlmanacPlants, SelectedLocale.Code);

            TargetTagPairs = Array.Empty<TagPairSpan>();
            SourceTagPairs = TranslationLinter.GetMatchedTagPairs(SelectedEntry.SourceChinese);
            EnglishTagPairs = TranslationLinter.GetMatchedTagPairs(SelectedEntry.EnglishReference);
            AlmanacNameTagPairs = TranslationLinter.GetMatchedTagPairs(SelectedEntry.AlmanacName);
            AlmanacInfoTagPairs = TranslationLinter.GetMatchedTagPairs(SelectedEntry.AlmanacInfo);
            AlmanacIntroduceTagPairs = TranslationLinter.GetMatchedTagPairs(SelectedEntry.AlmanacIntroduce);
            ZenTagQuickFix = null;
        }
        else
        {
            var lintKind = SelectedEntry.Key.EndsWith(".type", StringComparison.Ordinal)
                ? TableKind.FlatDict
                : SelectedTable.Kind;
            TargetLintSpans = TranslationLinter.GetSpans(
                SelectedEntry.TargetText, SelectedEntry.SourceChinese,
                SelectedEntry.Key, lintKind, SelectedLocale.Code, SelectedEntry.IsProtected);
            AlmanacNameLintSpans = Array.Empty<LintSpan>();
            AlmanacInfoLintSpans = Array.Empty<LintSpan>();
            AlmanacIntroduceLintSpans = Array.Empty<LintSpan>();

            TargetTagPairs = TranslationLinter.GetMatchedTagPairs(SelectedEntry.TargetText);
            SourceTagPairs = TranslationLinter.GetMatchedTagPairs(SelectedEntry.SourceChinese);
            EnglishTagPairs = TranslationLinter.GetMatchedTagPairs(SelectedEntry.EnglishReference);
            AlmanacNameTagPairs = Array.Empty<TagPairSpan>();
            AlmanacInfoTagPairs = Array.Empty<TagPairSpan>();
            AlmanacIntroduceTagPairs = Array.Empty<TagPairSpan>();
            ZenTagQuickFix = SelectedTable.Kind == TableKind.RegexDict
                ? null
                : TranslationLinter.FindTagQuickFix(SelectedEntry.TargetText);
        }

        OnPropertyChanged(nameof(TargetLintSpans));
        OnPropertyChanged(nameof(AlmanacNameLintSpans));
        OnPropertyChanged(nameof(AlmanacInfoLintSpans));
        OnPropertyChanged(nameof(AlmanacIntroduceLintSpans));
        OnPropertyChanged(nameof(TargetTagPairs));
        OnPropertyChanged(nameof(SourceTagPairs));
        OnPropertyChanged(nameof(EnglishTagPairs));
        OnPropertyChanged(nameof(AlmanacNameTagPairs));
        OnPropertyChanged(nameof(AlmanacInfoTagPairs));
        OnPropertyChanged(nameof(AlmanacIntroduceTagPairs));
        OnPropertyChanged(nameof(ZenTagQuickFix));
        OnPropertyChanged(nameof(HasZenTagQuickFix));
        OnPropertyChanged(nameof(ZenTagQuickFixLabel));
    }

    private void NotifyAlmanacPreview()
    {
        OnPropertyChanged(nameof(AlmanacPreviewTitle));
        OnPropertyChanged(nameof(AlmanacCardHeaderText));
        OnPropertyChanged(nameof(AlmanacPreviewType));
        OnPropertyChanged(nameof(AlmanacPreviewInfo));
        OnPropertyChanged(nameof(AlmanacPreviewIntroduce));
        OnPropertyChanged(nameof(AlmanacActiveField));
    }

    private string GetAlmanacField(string field, string? fallbackField = null, bool fallbackToEnglish = false)
    {
        if (!IsAlmanacTableSelected || SelectedTable == null || SelectedEntry == null) return string.Empty;
        if (!_tableCache.TryGetValue(SelectedTable.Id, out var list)) return string.Empty;

        if (SelectedEntry.IsCombinedAlmanac)
        {
            if (field == "type" && SelectedEntry.HasSeparateType)
            {
                var sep = list.FirstOrDefault(e => e.Key == $"{SelectedEntry.Key}.type");
                if (sep != null)
                {
                    if (!string.IsNullOrWhiteSpace(sep.TargetText)) return sep.TargetText;
                    if (fallbackToEnglish) return sep.EnglishReference;
                }
            }

            var val = field switch
            {
                "name" or "type" => SelectedEntry.AlmanacName,
                "info" => SelectedEntry.AlmanacInfo,
                "introduce" => SelectedEntry.AlmanacIntroduce,
                _ => string.Empty
            };
            if (!string.IsNullOrWhiteSpace(val)) return val;
            if (!fallbackToEnglish) return string.Empty;
            return field switch
            {
                "name" or "type" => SelectedEntry.AlmanacEnglishName,
                "info" => SelectedEntry.AlmanacEnglishInfo,
                "introduce" => SelectedEntry.AlmanacEnglishIntroduce,
                _ => string.Empty
            };
        }

        int dot = SelectedEntry.Key.LastIndexOf('.');
        if (dot <= 0) return string.Empty;
        string id = SelectedEntry.Key[..dot];

        var match = list.FirstOrDefault(e => e.Key == $"{id}.{field}");
        if (match == null && fallbackField != null)
        {
            match = list.FirstOrDefault(e => e.Key == $"{id}.{fallbackField}");
        }
        if (match == null) return string.Empty;
        if (!string.IsNullOrWhiteSpace(match.TargetText)) return match.TargetText;
        return fallbackToEnglish ? match.EnglishReference : string.Empty;
    }

    private bool FilterTable(object obj)
    {
        if (obj is not TableDescriptor t) return false;
        if (!string.Equals(SelectedTableCategory, "All", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(t.Category, SelectedTableCategory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(TableSearchText))
        {
            return t.DisplayName.Contains(TableSearchText, StringComparison.OrdinalIgnoreCase)
                   || t.ShortName.Contains(TableSearchText, StringComparison.OrdinalIgnoreCase)
                   || t.Category.Contains(TableSearchText, StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    private bool FilterEntry(object obj)
    {
        if (obj is not TranslationEntry entry) return false;
        if (OnlyUntranslated && !entry.IsUntranslated) return false;
        if (OnlyWarnings && !entry.HasWarning) return false;
        if (OnlyModified && !entry.IsModified) return false;
        if (OnlyProtected && !entry.IsProtected) return false;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            if (UseRegexSearch)
            {
                if (_searchRegexInvalid || _compiledSearchRegex == null) return false;
                bool matched = _compiledSearchRegex.IsMatch(entry.Key)
                               || _compiledSearchRegex.IsMatch(entry.SourceChinese)
                               || _compiledSearchRegex.IsMatch(entry.EnglishReference)
                               || _compiledSearchRegex.IsMatch(entry.TargetText);
                if (!matched) return false;
            }
            else
            {
                var comp = CaseSensitiveSearch ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                bool matched = entry.Key.Contains(SearchText, comp)
                               || entry.SourceChinese.Contains(SearchText, comp)
                               || entry.EnglishReference.Contains(SearchText, comp)
                               || entry.TargetText.Contains(SearchText, comp);
                if (!matched) return false;
            }
        }

        return true;
    }

    private bool FilterGlossaryEntry(object obj)
    {
        if (obj is not GlossaryEntry g) return false;

        if (!string.Equals(GlossaryCategoryFilter, "All", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(g.Category, GlossaryCategoryFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (GlossaryAutoMatch && SelectedEntry != null)
        {
            bool mentionedInZh = !string.IsNullOrEmpty(g.SourceChinese)
                                 && SelectedEntry.SourceChinese.Contains(g.SourceChinese, StringComparison.Ordinal);
            bool mentionedInEn = !string.IsNullOrEmpty(g.EnglishReference)
                                 && g.EnglishReference.Length >= 3
                                 && SelectedEntry.EnglishReference.Contains(g.EnglishReference, StringComparison.OrdinalIgnoreCase);
            if (!mentionedInZh && !mentionedInEn) return false;
        }

        if (!string.IsNullOrWhiteSpace(GlossarySearchText))
        {
            return g.SourceChinese.Contains(GlossarySearchText, StringComparison.OrdinalIgnoreCase)
                   || g.EnglishReference.Contains(GlossarySearchText, StringComparison.OrdinalIgnoreCase)
                   || g.TargetName.Contains(GlossarySearchText, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private bool FilterTexture(object obj)
    {
        if (obj is not TextureItem item) return false;
        if (TextureFilterMode == "Localized" && !item.IsCustomized) return false;
        if (TextureFilterMode == "Fallback" && item.IsCustomized) return false;
        if (!string.IsNullOrWhiteSpace(TextureSearchText))
        {
            return item.RelativePath.Contains(TextureSearchText, StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    private async void RunGlobalSearch()
    {
        _globalSearchCts?.Cancel();
        _globalSearchCts?.Dispose();
        _globalSearchCts = new CancellationTokenSource();
        var ct = _globalSearchCts.Token;

        if (!GlobalSearchService.ValidateReplacement(ReplaceText, FindReplaceUseRegex, out var repErr))
        {
            GlobalSearchError = repErr ?? "Invalid replacement.";
        }
        else
        {
            GlobalSearchError = string.Empty;
        }

        var minLen = FindReplaceUseRegex ? 1 : 2;
        if (string.IsNullOrEmpty(GlobalSearchQuery) || GlobalSearchQuery.Trim().Length < minLen)
        {
            _fullSearchMatches = new();
            _totalSearchMatchCount = 0;
            IsSearchTruncated = false;
            GlobalSearchTableChips.Clear();
            GlobalSearchResults.ReplaceAll(Array.Empty<GlobalSearchResult>());
            GlobalSearchSummary = FindReplaceUseRegex
                ? "Type at least 1 character to search"
                : "Type at least 2 characters to search";
            IsSearchingGlobal = false;
            NotifyReplaceButtonStates();
            if (ActiveSection == "Search") OnPropertyChanged(nameof(SummaryStats));
            return;
        }

        // Snapshot table lists on UI thread before offloading
        var filterTable = _activeTableChip ?? SelectedGlobalSearchTableOption?.Table;
        var scopedTables = new List<(TableDescriptor Table, List<TranslationEntry> Entries)>();
        var allScopedTables = new List<(TableDescriptor Table, List<TranslationEntry> Entries)>();
        foreach (var table in Tables)
        {
            if (!_tableCache.TryGetValue(table.Id, out var list)) continue;
            var copy = list.ToList();
            if (SelectedGlobalSearchTableOption?.Table == null || Equals(SelectedGlobalSearchTableOption.Table, table))
            {
                allScopedTables.Add((table, copy));
            }
            if (filterTable == null || Equals(filterTable, table))
            {
                scopedTables.Add((table, copy));
            }
        }

        var query = GlobalSearchQuery;
        var scope = SelectedSearchScope;
        var useRegex = FindReplaceUseRegex;
        var caseSensitive = FindReplaceCaseSensitive;
        var excludedSnapshot = new HashSet<TranslationEntry>(_excludedEntries);

        IsSearchingGlobal = true;
        try
        {
            var batch = await Task.Run(() =>
                GlobalSearchService.Search(scopedTables, query, scope, useRegex, caseSensitive, excludedSnapshot, ct), ct);

            if (ct.IsCancellationRequested) return;

            if (batch.Error != null)
            {
                _fullSearchMatches = new();
                _totalSearchMatchCount = 0;
                IsSearchTruncated = false;
                GlobalSearchTableChips.Clear();
                GlobalSearchResults.ReplaceAll(Array.Empty<GlobalSearchResult>());
                GlobalSearchError = batch.Error;
                GlobalSearchSummary = "Invalid pattern";
                return;
            }

            // Compute table chips from dropdown scope (so clicking a chip doesn't hide sibling chips)
            if (_activeTableChip == null)
            {
                GlobalSearchTableChips.Clear();
                foreach (var tc in batch.TableCounts)
                {
                    GlobalSearchTableChips.Add(new TableChipItem
                    {
                        Table = tc.Table,
                        Count = tc.Count,
                        IsActive = false
                    });
                }
            }
            else
            {
                foreach (var chip in GlobalSearchTableChips)
                {
                    chip.IsActive = Equals(chip.Table, _activeTableChip);
                }
            }

            foreach (var r in batch.DisplayedResults)
            {
                r.PropertyChanged += OnSearchResultPropertyChanged;
            }

            _fullSearchMatches = batch.AllMatches;
            _totalSearchMatchCount = batch.TotalMatches;
            IsSearchTruncated = batch.IsTruncated;
            GlobalSearchResults.ReplaceAll(batch.DisplayedResults);
            GlobalSearchSummary = batch.IsTruncated
                ? $"{batch.DisplayedResults.Count:N0} of {batch.TotalMatches:N0} matches"
                : TextFormatHelper.Plural(batch.TotalMatches, "match", "matches");
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer keystroke
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsSearchingGlobal = false;
                NotifyReplaceButtonStates();
                if (ActiveSection == "Search") OnPropertyChanged(nameof(SummaryStats));
            }
        }
    }

    private void OnSearchResultPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GlobalSearchResult.IsIncluded)) return;
        if (sender is GlobalSearchResult r && r.Entry != null)
        {
            if (r.IsIncluded) _excludedEntries.Remove(r.Entry);
            else _excludedEntries.Add(r.Entry);
            NotifyReplaceButtonStates();
        }
    }

    private static string TrimSnippet(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var flat = text.Replace("\r", " ").Replace("\n", " ");
        return flat.Length > 100 ? flat[..100] + "…" : flat;
    }

    private void RefreshInsertableTokens()
    {
        InsertableTokens.Clear();
        if (SelectedEntry == null) return;
        foreach (var tok in RichTextHelper.ExtractInsertableTokens(SelectedEntry.SourceChinese, SelectedEntry.EnglishReference))
        {
            InsertableTokens.Add(tok);
        }
    }

    private void EvaluateRegexTest()
    {
        if (!IsRegexTableSelected || SelectedEntry == null)
        {
            RegexTestResult = string.Empty;
            RegexTestMatched = false;
            return;
        }

        if (string.IsNullOrEmpty(RegexTestInput))
        {
            RegexTestResult = "Type a sample Chinese game string above to test this regex rule.";
            RegexTestMatched = false;
            return;
        }

        try
        {
            var rx = new Regex(SelectedEntry.Key);
            var match = rx.Match(RegexTestInput);
            if (!match.Success)
            {
                RegexTestMatched = false;
                RegexTestResult = "No match for sample input.";
                return;
            }

            var convertedReplacement = Regex.Replace(SelectedEntry.TargetText, @"\{(\d+)\}", "$$$1");
            RegexTestMatched = true;
            RegexTestResult = rx.Replace(RegexTestInput, convertedReplacement);
        }
        catch (Exception ex)
        {
            RegexTestMatched = false;
            RegexTestResult = $"Regex error: {ex.Message}";
        }
    }

    private static string ApplyReplace(string input, string find, string replace, bool useRegex, bool caseSensitive, out int hits)
    {
        hits = 0;
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(find)) return input;

        if (useRegex)
        {
            var opts = caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
            var rx = new Regex(find, opts);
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

    private void LoadFontPreview()
    {
        PreviewFontFamily = null;
        if (_repo == null || SelectedLocale == null) return;
        var relFont = (SelectedLocale.Font ?? "Fonts/English.ttf").Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(_repo.LocalizationRoot, SelectedLocale.Code, relFont);
        if (!File.Exists(fullPath))
        {
            fullPath = Path.Combine(_repo.LocalizationRoot, "en", relFont);
        }

        if (!File.Exists(fullPath)) return;

        try
        {
            var dirUri = new Uri(Path.GetDirectoryName(fullPath) + Path.DirectorySeparatorChar);
            var families = Fonts.GetFontFamilies(fullPath);
            PreviewFontFamily = families.FirstOrDefault() ?? new FontFamily(dirUri, "./#" + Path.GetFileNameWithoutExtension(fullPath));
        }
        catch
        {
            PreviewFontFamily = null;
        }
    }

    private void LoadTexturePreviews()
    {
        ReferenceTextureImage = null;
        TargetTextureImage = null;
        ReferenceTextureMeta = "No English reference image";
        TargetTextureMeta = "Not localized (uses English fallback)";
        HasTextureDimensionMismatch = false;

        if (_repo == null || SelectedLocale == null || SelectedTextureItem == null) return;

        var rel = SelectedTextureItem.RelativePath.Replace('/', Path.DirectorySeparatorChar);
        var enPath = Path.Combine(_repo.LocalizationRoot, "en", "Textures", rel);
        var locPath = Path.Combine(_repo.LocalizationRoot, SelectedLocale.Code, "Textures", rel);

        ReferenceTextureImage = LoadBitmapUnlocked(enPath);
        if (ReferenceTextureImage != null && File.Exists(enPath))
        {
            var kb = new FileInfo(enPath).Length / 1024.0;
            ReferenceTextureMeta = $"{ReferenceTextureImage.PixelWidth} × {ReferenceTextureImage.PixelHeight} px · {kb:0.0} KB";
        }

        TargetTextureImage = LoadBitmapUnlocked(locPath);
        if (TargetTextureImage != null && File.Exists(locPath))
        {
            var kb = new FileInfo(locPath).Length / 1024.0;
            TargetTextureMeta = $"{TargetTextureImage.PixelWidth} × {TargetTextureImage.PixelHeight} px · {kb:0.0} KB";
        }

        if (ReferenceTextureImage != null && TargetTextureImage != null)
        {
            HasTextureDimensionMismatch =
                ReferenceTextureImage.PixelWidth != TargetTextureImage.PixelWidth
                || ReferenceTextureImage.PixelHeight != TargetTextureImage.PixelHeight;
            SelectedTextureItem.HasSizeMismatch = HasTextureDimensionMismatch;
        }
        else
        {
            SelectedTextureItem.HasSizeMismatch = false;
        }
    }

    private static BitmapImage? LoadBitmapUnlocked(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private void PersistSettings()
    {
        _settings.LastRepoRoot = RepoRoot;
        _settings.LastLocaleCode = SelectedLocale?.Code ?? string.Empty;
        _settings.SelectedPlatform = SelectedPlatform;
        _settings.SelectedVariant = SelectedVariant;
        _settings.PcDir = PcDir;
        _settings.BaseApk = BaseApk;
        _settings.IsLightTheme = IsLightTheme;
        _settings.IsSidebarCollapsed = IsSidebarCollapsed;
        _settings.AutoScrollLog = AutoScrollLog;
        _settings.AutoCheckTranslationUpdates = AutoCheckTranslationUpdates;
        _settings.AutoCheckAppUpdates = AutoCheckAppUpdates;
        _settings.SkipRepoSetupPrompt = SkipRepoSetupPrompt;
        if (!_launchedWithDebugFlag)
        {
            _settings.IsDebugMode = IsDebugMode;
        }
        _settings.IsGlossaryOpen = IsGlossaryOpen;
        _settings.BuildStrings = BuildStrings;
        _settings.BuildTextures = BuildTextures;
        _settings.BuildEnhancedTextures = BuildEnhancedTextures;
        _settings.BuildAudios = BuildAudios;
        _settings.ShowRichTextInGrid = ShowRichTextInGrid;
        _settings.WrapGridText = WrapGridText;
        _settings.ColorTagRegexPatterns = ColorTagRegexPatterns;
        _settings.EnableTagAutocomplete = EnableTagAutocomplete;
        _settings.PageSize = SelectedPageSizeOption.Size;
        _settings.ShowKeyColumn = ShowKeyColumn;
        _settings.ShowChineseColumn = ShowChineseColumn;
        _settings.ShowEnglishColumn = ShowEnglishColumn;
        _settings.ShowTargetColumn = ShowTargetColumn;
        _settings.ShowWarningColumn = ShowWarningColumn;
        _settings.ShowEntryInspector = ShowEntryInspector;
        _settings.ShowInspectorReference = ShowInspectorReference;
        _settings.ShowInspectorPreview = ShowInspectorPreview;
        _settings.SyncZenScroll = SyncZenScroll;
        _settings.ZenTagDisplayMode = ZenTagDisplayMode;
        _settings.ZenShowSourceByDefault = ZenShowSourceByDefault;
        _settings.SearchScope = SelectedSearchScope.ToString();
        _settings.SearchCaseSensitive = FindReplaceCaseSensitive;
        _settings.SearchUseRegex = FindReplaceUseRegex;
        _settings.SearchLastTableId = SelectedGlobalSearchTableOption?.Table?.Id ?? string.Empty;
        _settings.NameAuditReportPath = _nameAuditReportPath;
        _settings.PythonExecutablePath = _pythonExecutablePath;
        _settings.NameAuditIncludeLowConfidence = _nameAuditIncludeLowConfidence;
        _settings.NameAuditLastLocale = _nameAuditLastLocale;
        SettingsService.Save(_settings);
    }

    public AppSettings Settings => _settings;

    public void SaveLayoutMetrics(
        double keyWidth,
        double chineseWidth,
        double englishWidth,
        double targetWidth,
        double warningWidth,
        double inspectorHeight)
    {
        if (keyWidth >= 50) _settings.KeyColumnWidth = keyWidth;
        if (chineseWidth >= 100) _settings.ChineseColumnWidth = chineseWidth;
        if (englishWidth >= 100) _settings.EnglishColumnWidth = englishWidth;
        if (targetWidth >= 100) _settings.TargetColumnWidth = targetWidth;
        if (warningWidth >= 32) _settings.WarningColumnWidth = warningWidth;
        if (inspectorHeight >= 140) _settings.InspectorRowHeight = inspectorHeight;
        SettingsService.Save(_settings);
    }

    public void SaveZenLayoutMetrics(double leftRatio, double editorRowRatio, double sourceRowRatio)
    {
        if (leftRatio is >= 0.15 and <= 0.65) _settings.ZenLeftColumnRatio = leftRatio;
        if (editorRowRatio is >= 0.25 and <= 0.85) _settings.ZenEditorRowRatio = editorRowRatio;
        if (sourceRowRatio is >= 0.20 and <= 0.75) _settings.ZenSourceRowRatio = sourceRowRatio;
        SettingsService.Save(_settings);
    }

    public void SaveZenFieldsColumnRatio(double fieldsRatio)
    {
        if (fieldsRatio is >= 0.35 and <= 0.80) _settings.ZenFieldsColumnRatio = fieldsRatio;
        SettingsService.Save(_settings);
    }

    public void SaveZenSinglePreviewRatio(double previewRatio)
    {
        if (previewRatio is >= 0.20 and <= 0.55) _settings.ZenSinglePreviewRatio = previewRatio;
        SettingsService.Save(_settings);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
