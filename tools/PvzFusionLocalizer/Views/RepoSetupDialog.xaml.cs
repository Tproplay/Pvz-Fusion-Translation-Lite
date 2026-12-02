using System.IO;
using System.Windows;
using Microsoft.Win32;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.Views;

public partial class RepoSetupDialog : Window
{
    private readonly RepoSyncService _sync = new();
    private bool _isBusy;

    public string? ResultRepoRoot { get; private set; }
    public string? ResultPcDir { get; private set; }
    public bool SkipStartupPromptRequested => DontAskCheck.IsChecked == true;

    public RepoSetupDialog(bool openedOnStartup, bool initialSkipPrompt, string? initialPcDir = null, bool isDarkTheme = true)
    {
        InitializeComponent();

        RepoUrlBox.Text = RepoSyncService.DefaultRepoUrl;
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var defaultBase = string.IsNullOrWhiteSpace(docs) ? AppContext.BaseDirectory : docs;
        TargetDirBox.Text = Path.Combine(defaultBase, "Pvz-Fusion-Translation-Lite");

        if (!string.IsNullOrWhiteSpace(initialPcDir))
        {
            PcDirBox.Text = initialPcDir;
        }

        DontAskCheck.IsChecked = initialSkipPrompt;
        DontAskCheck.Visibility = openedOnStartup ? Visibility.Visible : Visibility.Collapsed;
        SkipBtn.Content = openedOnStartup ? "Skip for Now" : "Cancel";

        SourceInitialized += (_, _) => WindowChromeHelper.ApplyWindowTheme(this, isDarkTheme);
        Loaded += async (_, _) => await DetectEnvironmentAsync();
    }

    private async Task DetectEnvironmentAsync()
    {
        bool hasGit = await _sync.IsGitAvailableAsync();
        bool hasPy = await _sync.IsPythonAvailableAsync();

        GitBadgeText.Text = hasGit ? "Git Detected" : "Git Not Found";
        if (!hasGit)
        {
            DownloadZipRadio.IsChecked = true;
            StatusText.Text = "Git was not detected on PATH. 'Download Translation Pack (ZIP)' is selected automatically, or you can install Git and clone.";
        }

        if (!hasPy)
        {
            SetupPythonCheck.Content = "Initialize Python virtual environment (.venv) — Python not detected on PATH";
        }
    }

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        bool isClone = CloneGitRadio.IsChecked == true;
        bool isExisting = ExistingFolderRadio.IsChecked == true;

        GitUrlPanel.Visibility = isClone ? Visibility.Visible : Visibility.Collapsed;
        OptionalEnvCard.Visibility = Visibility.Visible;
        TargetDirLabel.Text = isExisting ? "Existing Repository Folder" : "Destination Folder";
        StartBtn.Content = isExisting ? "Open Repository" : (isClone ? "Clone & Setup" : "Download & Setup");
    }

    private void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = ExistingFolderRadio.IsChecked == true
                ? "Select Existing PvZ Fusion Translation Repository"
                : "Select Parent or Destination Folder"
        };
        if (dlg.ShowDialog(this) == true)
        {
            if (ExistingFolderRadio.IsChecked == true)
            {
                TargetDirBox.Text = dlg.FolderName;
            }
            else
            {
                var leaf = Path.GetFileName(dlg.FolderName.TrimEnd('\\', '/'));
                TargetDirBox.Text = leaf.Equals("Pvz-Fusion-Translation-Lite", StringComparison.OrdinalIgnoreCase)
                    ? dlg.FolderName
                    : Path.Combine(dlg.FolderName, "Pvz-Fusion-Translation-Lite");
            }
        }
    }

    private void OnBrowsePcDirClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select PvZ Fusion PC Game Directory (PlantsVsZombiesRH.exe)" };
        if (dlg.ShowDialog(this) == true)
        {
            PcDirBox.Text = dlg.FolderName;
        }
    }

    private async void OnStartSetupClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        var targetDir = TargetDirBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            MessageBox.Show(this, "Please enter or browse to a folder path.", "Repository Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (ExistingFolderRadio.IsChecked == true)
        {
            var found = LocaleRepository.FindRepoRoot(targetDir);
            if (found == null)
            {
                MessageBox.Show(this,
                    $"Could not find a valid 'localization/' folder inside:\n{targetDir}",
                    "Invalid Repository Folder",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (SetupPythonCheck.IsChecked == true)
            {
                SetBusy(true, "Setting up Python virtual environment (.venv)...");
                var pyRes = await _sync.SetupPythonVenvAsync(found, msg => Dispatcher.Invoke(() => StatusText.Text = msg));
                SetBusy(false, pyRes.Message);
                if (!pyRes.Success)
                {
                    MessageBox.Show(this, pyRes.Message, "Optional Python Setup", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }

            ResultRepoRoot = found;
            ResultPcDir = string.IsNullOrWhiteSpace(PcDirBox.Text) ? null : PcDirBox.Text.Trim();
            DialogResult = true;
            return;
        }

        SetBusy(true, "Starting setup...");
        RepoSyncResult res;
        if (CloneGitRadio.IsChecked == true)
        {
            res = await _sync.CloneRepositoryAsync(
                RepoUrlBox.Text.Trim(),
                targetDir,
                AddUpstreamCheck.IsChecked == true,
                msg => Dispatcher.Invoke(() => StatusText.Text = msg));
        }
        else
        {
            res = await _sync.DownloadSnapshotToNewFolderAsync(
                targetDir,
                msg => Dispatcher.Invoke(() => StatusText.Text = msg));
        }

        if (!res.Success || string.IsNullOrWhiteSpace(res.RepoRoot))
        {
            SetBusy(false, res.Message);
            MessageBox.Show(this, res.Message, "Setup Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (SetupPythonCheck.IsChecked == true)
        {
            StatusText.Text = "Repository ready. Setting up optional Python environment (.venv)...";
            var pyRes = await _sync.SetupPythonVenvAsync(res.RepoRoot, msg => Dispatcher.Invoke(() => StatusText.Text = msg));
            if (!pyRes.Success)
            {
                MessageBox.Show(this,
                    $"Repository was downloaded successfully, but optional Python setup skipped:\n\n{pyRes.Message}",
                    "Optional Python Setup",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        SetBusy(false, res.Message);
        ResultRepoRoot = res.RepoRoot;
        ResultPcDir = string.IsNullOrWhiteSpace(PcDirBox.Text) ? null : PcDirBox.Text.Trim();
        DialogResult = true;
    }

    private void OnSkipClick(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        DialogResult = false;
    }

    private void SetBusy(bool busy, string status)
    {
        _isBusy = busy;
        StartBtn.IsEnabled = !busy;
        SkipBtn.IsEnabled = !busy;
        BrowseFolderBtn.IsEnabled = !busy;
        CloneGitRadio.IsEnabled = !busy;
        DownloadZipRadio.IsEnabled = !busy;
        ExistingFolderRadio.IsEnabled = !busy;
        ProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = status;
    }
}
