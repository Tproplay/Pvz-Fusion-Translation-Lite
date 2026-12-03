using System.Windows;
using System.Windows.Controls;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.Views;

public partial class ConflictResolverDialog : Window
{
    private readonly MergeConflictService _service = new();
    private readonly string _repoRoot;
    private readonly IReadOnlyList<string> _conflictedFiles;
    private readonly IReadOnlyList<MergeConflictItem> _items;
    private readonly bool _isStashPop;
    private readonly bool _isSimulated;
    private bool _suppressTextChanged;

    public RepoSyncResult? FinalResult { get; private set; }

    public ConflictResolverDialog(
        string repoRoot,
        IReadOnlyList<string> conflictedFiles,
        IReadOnlyList<MergeConflictItem> items,
        bool isStashPop,
        int autoMergedCount = 0,
        bool isSimulated = false,
        bool isDarkTheme = true)
    {
        InitializeComponent();
        _repoRoot = repoRoot;
        _conflictedFiles = conflictedFiles;
        _items = items;
        _isStashPop = isStashPop;
        _isSimulated = isSimulated;

        if (isSimulated)
        {
            SubtitleText.Text = "[DEBUG SIMULATION] Testing the Merge Conflict Resolver UI without modifying Git.";
        }
        else if (autoMergedCount > 0)
        {
            SubtitleText.Text = $"Auto-merged {autoMergedCount} non-conflicting JSON file(s). Resolve the remaining {items.Count} overlapping entry conflict(s) below.";
        }

        ConflictsList.ItemsSource = _items;
        if (_items.Count > 0)
        {
            ConflictsList.SelectedIndex = 0;
        }
        UpdateCounts();

        SourceInitialized += (_, _) => WindowChromeHelper.ApplyWindowTheme(this, isDarkTheme);
    }

    private MergeConflictItem? SelectedConflict => ConflictsList.SelectedItem as MergeConflictItem;

    private void OnConflictSelected(object sender, SelectionChangedEventArgs e)
    {
        var item = SelectedConflict;
        if (item == null) return;

        SelectedFileText.Text = item.FilePath;
        SelectedKeyText.Text = item.KeyPath;
        BaseBox.Text = item.BaseText;
        MineBox.Text = item.MineText;
        TheirBox.Text = item.TheirText;

        _suppressTextChanged = true;
        ResolvedBox.IsReadOnly = item.IsBinary;
        ResolvedBox.Text = item.IsResolved
            ? item.ResolvedText
            : string.Empty;
        _suppressTextChanged = false;
    }

    private void OnResolvedBoxChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTextChanged || SelectedConflict == null || SelectedConflict.IsBinary) return;
        SelectedConflict.ResolvedText = ResolvedBox.Text;
        UpdateCounts();
    }

    private void OnKeepMineClick(object sender, RoutedEventArgs e)
    {
        if (SelectedConflict == null) return;
        _suppressTextChanged = true;
        SelectedConflict.SelectMine();
        ResolvedBox.Text = SelectedConflict.ResolvedText;
        _suppressTextChanged = false;
        UpdateCounts();
        MoveToNextUnresolved();
    }

    private void OnUseTheirsClick(object sender, RoutedEventArgs e)
    {
        if (SelectedConflict == null) return;
        _suppressTextChanged = true;
        SelectedConflict.SelectTheirs();
        ResolvedBox.Text = SelectedConflict.ResolvedText;
        _suppressTextChanged = false;
        UpdateCounts();
        MoveToNextUnresolved();
    }

    private void OnKeepAllMineClick(object sender, RoutedEventArgs e)
    {
        _suppressTextChanged = true;
        foreach (var item in _items) item.SelectMine();
        if (SelectedConflict != null) ResolvedBox.Text = SelectedConflict.ResolvedText;
        _suppressTextChanged = false;
        UpdateCounts();
    }

    private void OnUseAllTheirsClick(object sender, RoutedEventArgs e)
    {
        _suppressTextChanged = true;
        foreach (var item in _items) item.SelectTheirs();
        if (SelectedConflict != null) ResolvedBox.Text = SelectedConflict.ResolvedText;
        _suppressTextChanged = false;
        UpdateCounts();
    }

    private void MoveToNextUnresolved()
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (!_items[i].IsResolved)
            {
                ConflictsList.SelectedIndex = i;
                return;
            }
        }
    }

    private void UpdateCounts()
    {
        int resolved = _items.Count(i => i.IsResolved);
        CountHeaderText.Text = $"{resolved} of {_items.Count} resolved";
        ApplyBtn.IsEnabled = resolved == _items.Count;
        StatusText.Text = resolved == _items.Count
            ? "All conflicts resolved. Click 'Apply Resolutions & Finish Sync' to save and complete."
            : $"{_items.Count - resolved} conflict(s) still pending.";
    }

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_isSimulated)
        {
            FinalResult = new RepoSyncResult(true, $"[DEBUG] Simulated applying {_items.Count} conflict resolution(s).");
            DialogResult = true;
            return;
        }

        ApplyBtn.IsEnabled = false;
        AbortBtn.IsEnabled = false;
        StatusText.Text = "Writing resolved files and completing Git sync...";

        var res = await _service.ApplyResolutionsAsync(_repoRoot, _conflictedFiles, _items, _isStashPop);
        FinalResult = res;
        if (!res.Success)
        {
            ApplyBtn.IsEnabled = true;
            AbortBtn.IsEnabled = true;
            StatusText.Text = res.Message;
            MessageBox.Show(this, res.Message, "Conflict Resolution Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        DialogResult = true;
    }

    private async void OnAbortClick(object sender, RoutedEventArgs e)
    {
        if (!_isSimulated)
        {
            AbortBtn.IsEnabled = false;
            ApplyBtn.IsEnabled = false;
            StatusText.Text = "Aborting sync and restoring clean repository state...";
            await _service.AbortConflictAsync(_repoRoot, _isStashPop);
        }

        FinalResult = new RepoSyncResult(false, "Sync aborted; repository kept in its previous clean state.");
        DialogResult = false;
    }
}
