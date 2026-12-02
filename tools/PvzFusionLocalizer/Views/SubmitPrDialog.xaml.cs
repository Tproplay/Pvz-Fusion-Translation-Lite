using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.Views;

public sealed class SelectablePrFile : INotifyPropertyChanged
{
    private bool _isSelected = true;

    public required string Path { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class SubmitPrDialog : Window
{
    private readonly GitPrService _git = new();
    private readonly string _repoRoot;
    private readonly string _localeCode;
    private readonly int _warningCount;
    private readonly ObservableCollection<SelectablePrFile> _files = new();
    private string? _prUrl;
    private string _remoteSlug = string.Empty;
    private string _currentBranch = string.Empty;

    public SubmitPrDialog(string repoRoot, string localeCode, int warningCount)
    {
        InitializeComponent();
        _repoRoot = repoRoot;
        _localeCode = localeCode;
        _warningCount = warningCount;

        ChangedFilesList.ItemsSource = _files;

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
        BranchBox.Text = $"l10n/{localeCode}-{stamp}";
        TitleBox.Text = $"Update {localeCode} localization";
        BodyBox.Text = $"Submitted via PvZ Fusion Localizer v2.0 ({localeCode} locale).";

        if (_warningCount > 0)
        {
            WarningBanner.Visibility = Visibility.Visible;
            WarningBannerText.Text = $"Warning: There are still {_warningCount} linter warning(s) in this locale. Reviewers may ask to resolve them before merging.";
        }

        SourceInitialized += (_, _) => WindowChromeHelper.ApplyWindowTheme(this, true);
        Loaded += async (_, _) => await RefreshStatusAsync();
    }

    private string CurrentScopeMode =>
        (ScopeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "locale";

    private async Task RefreshStatusAsync()
    {
        SubmitBtn.IsEnabled = false;
        var snap = await _git.InspectStatusAsync(_repoRoot, _localeCode, CurrentScopeMode);
        if (!snap.IsGitRepo)
        {
            StatusText.Text = snap.ErrorMessage ?? "Not a git repository.";
            return;
        }

        _remoteSlug = snap.RemoteSlug;
        _currentBranch = snap.CurrentBranch;
        _files.Clear();
        foreach (var path in snap.ChangedFiles)
        {
            _files.Add(new SelectablePrFile { Path = path, IsSelected = true });
        }

        UpdateSelectionSummary();
    }

    private void UpdateSelectionSummary()
    {
        int selected = _files.Count(f => f.IsSelected);
        FilesHeaderText.Text = $"Files to Include ({selected} of {_files.Count} selected)";

        if (_files.Count == 0)
        {
            StatusText.Text = $"No uncommitted changes found for this scope (on branch '{_currentBranch}'). Save your edits or switch scope above.";
            SubmitBtn.IsEnabled = false;
            return;
        }

        if (selected == 0)
        {
            StatusText.Text = "Select at least one file to include in the commit.";
            SubmitBtn.IsEnabled = false;
            return;
        }

        StatusText.Text = string.IsNullOrEmpty(_remoteSlug)
            ? $"Ready to commit {selected} selected file(s) from '{_currentBranch}'."
            : $"Ready to submit {selected} selected file(s) to {_remoteSlug}.";
        SubmitBtn.IsEnabled = true;
    }

    private async void OnScopeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        await RefreshStatusAsync();
    }

    private void OnFileCheckChanged(object sender, RoutedEventArgs e) => UpdateSelectionSummary();

    private void OnSelectAllFilesClick(object sender, RoutedEventArgs e)
    {
        foreach (var f in _files) f.IsSelected = true;
        UpdateSelectionSummary();
    }

    private void OnSelectNoneFilesClick(object sender, RoutedEventArgs e)
    {
        foreach (var f in _files) f.IsSelected = false;
        UpdateSelectionSummary();
    }

    private void OnSelectJsonOnlyClick(object sender, RoutedEventArgs e)
    {
        foreach (var f in _files)
        {
            f.IsSelected = f.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                           || f.Path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
        }
        UpdateSelectionSummary();
    }

    private void OnSelectTexturesOnlyClick(object sender, RoutedEventArgs e)
    {
        foreach (var f in _files)
        {
            f.IsSelected = f.Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                           || f.Path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);
        }
        UpdateSelectionSummary();
    }

    private async void OnSubmitClick(object sender, RoutedEventArgs e)
    {
        var branch = BranchBox.Text.Trim();
        var title = TitleBox.Text.Trim();
        var selectedFiles = _files.Where(f => f.IsSelected).Select(f => f.Path).ToList();

        if (string.IsNullOrWhiteSpace(branch) || string.IsNullOrWhiteSpace(title))
        {
            MessageBox.Show(this, "Branch name and PR title are required.", "Missing Fields", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (selectedFiles.Count == 0)
        {
            MessageBox.Show(this, "Select at least one modified file to commit.", "No Files Selected", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SubmitBtn.IsEnabled = false;
        OpenPrBtn.Visibility = Visibility.Collapsed;

        var res = await _git.SubmitPullRequestAsync(
            _repoRoot,
            _localeCode,
            branch,
            title,
            BodyBox.Text.Trim(),
            selectedFiles,
            CreatePrCheck.IsChecked == true,
            msg => Dispatcher.Invoke(() => StatusText.Text = msg));

        StatusText.Text = res.Message + (string.IsNullOrWhiteSpace(res.PullRequestUrl) ? string.Empty : $"\n{res.PullRequestUrl}");
        if (!string.IsNullOrWhiteSpace(res.PullRequestUrl))
        {
            _prUrl = res.PullRequestUrl;
            OpenPrBtn.Visibility = Visibility.Visible;
        }

        if (!res.Success)
        {
            SubmitBtn.IsEnabled = true;
            MessageBox.Show(this, res.Message, "PR Submission Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnOpenPrUrlClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_prUrl)) return;
        Process.Start(new ProcessStartInfo(_prUrl) { UseShellExecute = true });
    }
}
