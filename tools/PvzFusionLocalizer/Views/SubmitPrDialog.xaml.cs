using System.Diagnostics;
using System.Windows;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.Views;

public partial class SubmitPrDialog : Window
{
    private readonly GitPrService _git = new();
    private readonly string _repoRoot;
    private readonly string _localeCode;
    private readonly int _warningCount;
    private string? _prUrl;

    public SubmitPrDialog(string repoRoot, string localeCode, int warningCount)
    {
        InitializeComponent();
        _repoRoot = repoRoot;
        _localeCode = localeCode;
        _warningCount = warningCount;

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
        BranchBox.Text = $"l10n/{localeCode}-{stamp}";
        TitleBox.Text = $"Update {localeCode} localization";
        BodyBox.Text = $"Submitted via PvZ Fusion Localizer v2.0 ({localeCode} locale).";

        if (_warningCount > 0)
        {
            WarningBanner.Visibility = Visibility.Visible;
            WarningBannerText.Text = $"Warning: There are still {_warningCount} linter warning(s) in this locale. Reviewers may ask to resolve them before merging.";
        }

        Loaded += async (_, _) => await RefreshStatusAsync();
    }

    private async Task RefreshStatusAsync()
    {
        SubmitBtn.IsEnabled = false;
        var snap = await _git.InspectStatusAsync(_repoRoot, _localeCode);
        if (!snap.IsGitRepo)
        {
            StatusText.Text = snap.ErrorMessage ?? "Not a git repository.";
            return;
        }

        FilesHeaderText.Text = $"Changed Files in localization/{_localeCode}/ ({snap.ChangedFiles.Count})";
        ChangedFilesList.ItemsSource = snap.ChangedFiles;

        if (snap.ChangedFiles.Count == 0)
        {
            StatusText.Text = $"No uncommitted changes found in localization/{_localeCode}/ (on branch '{snap.CurrentBranch}'). Save your edits first.";
            return;
        }

        StatusText.Text = string.IsNullOrEmpty(snap.RemoteSlug)
            ? $"Ready to commit {snap.ChangedFiles.Count} file(s) from '{snap.CurrentBranch}'."
            : $"Ready to submit PR to {snap.RemoteSlug} ({snap.ChangedFiles.Count} file(s)).";
        SubmitBtn.IsEnabled = true;
    }

    private async void OnSubmitClick(object sender, RoutedEventArgs e)
    {
        var branch = BranchBox.Text.Trim();
        var title = TitleBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(branch) || string.IsNullOrWhiteSpace(title))
        {
            MessageBox.Show(this, "Branch name and PR title are required.", "Missing Fields", MessageBoxButton.OK, MessageBoxImage.Warning);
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
