using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Models;
using PvzFusionLocalizer.Services;
using PvzFusionLocalizer.ViewModels;

namespace PvzFusionLocalizer.Views;

public partial class MainWindow : Window
{
    private MainViewModel Vm => (MainViewModel)DataContext;
    private bool _isFullscreen;
    private WindowStyle _savedWindowStyle = WindowStyle.SingleBorderWindow;
    private ResizeMode _savedResizeMode = ResizeMode.CanResize;
    private WindowState _savedWindowState = WindowState.Normal;

    private double _texZoom = 1.0;
    private bool _isPanningTexture;
    private Point _panStartPoint;
    private double _panOriginX;
    private double _panOriginY;
    private TextBox? _activeTagEditor;
    private bool _isApplyingUndoRedo;
    private int _lastSearchCheckIndex = -1;
    private string _lastNonEditorOnlyLayout = "SideBySide";
    private System.Windows.Threading.DispatcherTimer? _followCaretDebounce;
    private TextBox? _pendingFollowCaretEditor;
    private PvzFusionLocalizer.Models.ZenFieldCard? _pendingFollowCaretCard;
    private readonly List<(int Start, int Length)> _zenFindMatches = new();
    private int _zenFindMatchIndex = -1;
    private Border? _activeFindBar;
    private TextBox? _activeFindTextBox;
    private TextBlock? _activeFindCountText;
    private CheckBox? _activeFindIncludeEnCheck;

    public MainWindow(bool debugMode = false)
    {
        InitializeComponent();
        var vm = new MainViewModel(debugMode);
        DataContext = vm;

        if (vm.IsLightTheme && Application.Current is App app)
        {
            app.ApplyTheme(true);
        }

        SourceInitialized += (_, _) =>
        {
            WindowChromeHelper.ApplyWindowTheme(this, !vm.IsLightTheme);
            ClampWindowToWorkArea();
        };

        Loaded += OnMainWindowLoaded;

        TargetEditorBox.TextChanged += OnTargetEditorTextChanged;

        _followCaretDebounce = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _followCaretDebounce.Tick += (_, _) =>
        {
            _followCaretDebounce.Stop();
            ApplyFollowCaretHighlight();
        };

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedEntry))
            {
                vm.UndoService.EnsureInitialized(vm.SelectedEntry, 0);
                if (vm.SelectedEntry != null)
                {
                    EntriesGrid.ScrollIntoView(vm.SelectedEntry);
                }
                CloseZenFindBar(returnFocus: false);
                if (vm.IsZenMode)
                {
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
                    {
                        UpdateZenWorkspaceLayout();
                        ZenFieldsScrollViewer?.ScrollToHome();
                    });
                }
            }
            else if (e.PropertyName is nameof(MainViewModel.IsStructuredZenEntry)
                     or nameof(MainViewModel.ZenSingleLayoutMode)
                     or nameof(MainViewModel.IsCompactSingleZenEntry))
            {
                SyncZenTagModeButtons();
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, UpdateZenWorkspaceLayout);
            }
            else if (e.PropertyName == nameof(MainViewModel.SelectedTextureItem))
            {
                ResetTextureZoom();
            }
            else if (e.PropertyName == nameof(MainViewModel.ShowEntryInspector))
            {
                EntryInspectorRow.Height = vm.ShowEntryInspector
                    ? new GridLength(Math.Max(140, vm.Settings.InspectorRowHeight))
                    : new GridLength(0);
            }
        };

        RestoreLayoutMetrics();

        vm.PromptDiskConflict = (tablePath, conflicts) =>
        {
            var dlg = new DiskConflictDialog(tablePath, conflicts, !vm.IsLightTheme) { Owner = this };
            SetModalScrim(true);
            try
            {
                return dlg.ShowDialog() == true;
            }
            finally
            {
                SetModalScrim(false);
            }
        };

        Activated += (_, _) => Vm.CheckAllTablesForExternalChanges();
        Deactivated += (_, _) => Vm.FlushAutoSave();
        Closing += (_, _) => Vm.FlushAutoSave();
    }

    private void RestoreLayoutMetrics()
    {
        var s = Vm.Settings;
        if (s.KeyColumnWidth >= 50) ColKey.Width = new DataGridLength(s.KeyColumnWidth);
        if (s.ChineseColumnWidth >= 100) ColChinese.Width = new DataGridLength(s.ChineseColumnWidth, DataGridLengthUnitType.Star);
        if (s.EnglishColumnWidth >= 100) ColEnglish.Width = new DataGridLength(s.EnglishColumnWidth, DataGridLengthUnitType.Star);
        if (s.TargetColumnWidth >= 100) ColTarget.Width = new DataGridLength(s.TargetColumnWidth, DataGridLengthUnitType.Star);
        EntryInspectorRow.Height = Vm.ShowEntryInspector
            ? new GridLength(Math.Max(140, s.InspectorRowHeight))
            : new GridLength(0);

        double fieldsRatio = Math.Clamp(s.ZenFieldsColumnRatio, 0.38, 0.78);
        ZenFieldsCol.Width = new GridLength(fieldsRatio, GridUnitType.Star);
        ZenStructuredPreviewCol.Width = new GridLength(1.0 - fieldsRatio, GridUnitType.Star);
        SyncZenTagModeButtons();
    }

    private string ResolveEffectiveSingleLayoutMode()
    {
        if (!string.IsNullOrEmpty(Vm.ZenSingleLayoutMode))
        {
            return Vm.ZenSingleLayoutMode;
        }
        double width = ZenStructuredGrid?.ActualWidth ?? ActualWidth;
        return width > 1400 ? "SideBySide" : "Stacked";
    }

    private void SyncZenTagModeButtons()
    {
        var mode = Vm.ZenTagDisplayMode;
        if (TagModeShowBtn != null) TagModeShowBtn.IsChecked = mode == "Show";
        if (TagModeDimBtn != null) TagModeDimBtn.IsChecked = mode == "Dim";
        if (TagModeHideBtn != null) TagModeHideBtn.IsChecked = mode == "Hide";
        if (ZhShowBtn != null) ZhShowBtn.IsChecked = Vm.ZenShowSourceByDefault;
        if (ZhHideBtn != null) ZhHideBtn.IsChecked = !Vm.ZenShowSourceByDefault;

        var singleMode = ResolveEffectiveSingleLayoutMode();
        if (LayoutSideBySideBtn != null) LayoutSideBySideBtn.IsChecked = singleMode == "SideBySide";
        if (LayoutStackedBtn != null) LayoutStackedBtn.IsChecked = singleMode == "Stacked";
        if (LayoutEditorOnlyBtn != null) LayoutEditorOnlyBtn.IsChecked = singleMode == "EditorOnly";
    }

    private void SaveCurrentLayoutMetrics()
    {
        Vm.SaveLayoutMetrics(
            ColKey.ActualWidth,
            ColChinese.ActualWidth,
            ColEnglish.ActualWidth,
            ColTarget.ActualWidth,
            Vm.Settings.WarningColumnWidth,
            Vm.ShowEntryInspector && EntryInspectorRow.ActualHeight >= 140 ? EntryInspectorRow.ActualHeight : Vm.Settings.InspectorRowHeight);
    }

    private void OnInspectorSplitterDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        SaveCurrentLayoutMetrics();
    }

    private static ScrollViewer? FindDescendantScrollViewer(DependencyObject? root)
    {
        if (root == null) return null;
        if (root is ScrollViewer sv) return sv;
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            var found = FindDescendantScrollViewer(child);
            if (found != null) return found;
        }
        return null;
    }

    private void ClampWindowToWorkArea()
    {
        var work = SystemParameters.WorkArea;
        if (work.Width <= 0 || work.Height <= 0) return;

        if (Width > work.Width - 16) Width = Math.Max(MinWidth, work.Width - 16);
        if (Height > work.Height - 16) Height = Math.Max(MinHeight, work.Height - 16);

        Left = Math.Clamp(Left, work.Left, Math.Max(work.Left, work.Right - Width));
        Top = Math.Clamp(Top, work.Top, Math.Max(work.Top, work.Bottom - Height));
    }

    public void SetModalScrim(bool visible) =>
        ModalScrim.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        SaveCurrentLayoutMetrics();
        if (!Vm.HasAnyUnsavedChanges) return;

        var result = MessageBox.Show(
            this,
            $"You have {Vm.TotalUnsavedCount} unsaved change(s) across your localization tables.\n\nSave all changes before exiting?",
            "Unsaved Changes",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.Cancel)
        {
            e.Cancel = true;
        }
        else if (result == MessageBoxResult.Yes)
        {
            Vm.SaveAllModifiedTables();
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.F11)
        {
            ToggleFullscreen();
            e.Handled = true;
        }
        else if (key == Key.F1 || (mods == ModifierKeys.Shift && key == Key.OemQuestion && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase))
        {
            Vm.IsShortcutsOverlayOpen = !Vm.IsShortcutsOverlayOpen;
            e.Handled = true;
        }
        else if (key == Key.F10 || (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z))
        {
            Vm.IsZenMode = !Vm.IsZenMode;
            if (Vm.IsZenMode)
            {
                Dispatcher.BeginInvoke(() => FocusActiveOrFirstZenEditor());
            }
            e.Handled = true;
        }
        else if (key == Key.Escape)
        {
            if (Vm.IsShortcutsOverlayOpen)
            {
                Vm.IsShortcutsOverlayOpen = false;
                e.Handled = true;
            }
            else if (Vm.IsMoreMenuOpen)
            {
                Vm.IsMoreMenuOpen = false;
                e.Handled = true;
            }
            else if (Vm.IsZenMode && _activeFindBar?.Visibility == Visibility.Visible)
            {
                CloseZenFindBar(returnFocus: true);
                e.Handled = true;
            }
            else if (Vm.IsZenMode)
            {
                Vm.IsZenMode = false;
                e.Handled = true;
            }
            else if (_isFullscreen)
            {
                ToggleFullscreen();
                e.Handled = true;
            }
        }
        else if (mods == ModifierKeys.Control && (key == Key.D1 || key == Key.NumPad1))
        {
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Dashboard";
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && (key == Key.D2 || key == Key.NumPad2))
        {
            Vm.ActiveSection = "Editor";
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && (key == Key.D3 || key == Key.NumPad3))
        {
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Search";
            Dispatcher.BeginInvoke(() => { GlobalSearchBox.Focus(); GlobalSearchBox.SelectAll(); });
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && (key == Key.D4 || key == Key.NumPad4))
        {
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Assets";
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && (key == Key.D5 || key == Key.NumPad5))
        {
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Build";
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && (key == Key.D6 || key == Key.NumPad6))
        {
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Locales";
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && (key == Key.D7 || key == Key.NumPad7))
        {
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Help";
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && (key == Key.D8 || key == Key.NumPad8))
        {
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Settings";
            e.Handled = true;
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.S)
        {
            Vm.SaveAllModifiedTables();
            e.Handled = true;
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.F)
        {
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Search";
            Dispatcher.BeginInvoke(() => { GlobalSearchBox.Focus(); GlobalSearchBox.SelectAll(); });
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && key == Key.F)
        {
            if (Vm.IsZenMode)
            {
                OpenZenFindBar();
                e.Handled = true;
                return;
            }
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Editor";
            EntrySearchBox.Focus();
            EntrySearchBox.SelectAll();
            e.Handled = true;
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.P)
        {
            if (Vm.IsZenMode && !Vm.IsStructuredZenEntry)
            {
                ToggleSingleZenPreview();
                e.Handled = true;
            }
        }
        else if (mods == ModifierKeys.Control && key == Key.H)
        {
            Vm.IsZenMode = false;
            Vm.ActiveSection = "Search";
            Dispatcher.BeginInvoke(() => { GlobalSearchBox.Focus(); GlobalSearchBox.SelectAll(); });
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && key == Key.G)
        {
            if (Vm.IsZenMode && Vm.ZenEntryTotalCount > 0)
            {
                OpenZenJumpInput();
                e.Handled = true;
                return;
            }
            Vm.ActiveSection = "Editor";
            Vm.IsGlossaryOpen = !Vm.IsGlossaryOpen;
            if (Vm.IsGlossaryOpen)
            {
                Dispatcher.BeginInvoke(() => { GlossarySearchBox.Focus(); GlossarySearchBox.SelectAll(); });
            }
            e.Handled = true;
        }
        else if ((mods == ModifierKeys.Alt && key == Key.Down) || key == Key.F3)
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.SelectNextUntranslated();
                e.Handled = true;
            }
        }
        else if (mods == ModifierKeys.Alt && key == Key.Z)
        {
            if (Vm.IsZenMode)
            {
                Vm.ToggleActiveZenFieldSource();
                e.Handled = true;
            }
        }
        else if (mods == ModifierKeys.Alt && key == Key.W)
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.SelectNextWarning();
                e.Handled = true;
            }
        }
        else if ((mods == ModifierKeys.Alt && key == Key.Left) || (mods == ModifierKeys.Control && key == Key.PageUp))
        {
            if (Vm.ActiveSection == "Editor")
            {
                if (Vm.IsZenMode) Vm.SelectPreviousEntry();
                else Vm.PrevPage();
                e.Handled = true;
            }
        }
        else if ((mods == ModifierKeys.Alt && key == Key.Right) || (mods == ModifierKeys.Control && key == Key.PageDown))
        {
            if (Vm.ActiveSection == "Editor")
            {
                if (Vm.IsZenMode) Vm.SelectNextEntry();
                else Vm.NextPage();
                e.Handled = true;
            }
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.E)
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.CopyEnglishToSelected();
                e.Handled = true;
            }
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.C)
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.CopySourceToSelected();
                e.Handled = true;
            }
        }
        else if (mods == ModifierKeys.Control && key == Key.R)
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.RevertSelectedEntry();
                e.Handled = true;
            }
        }
    }

    public void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _savedWindowStyle = WindowStyle;
            _savedResizeMode = ResizeMode;
            _savedWindowState = WindowState;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
            _isFullscreen = true;
            Vm.StatusMessage = "Fullscreen enabled (press F11 or Esc to restore windowed mode)";
        }
        else
        {
            WindowStyle = _savedWindowStyle;
            ResizeMode = _savedResizeMode;
            WindowState = _savedWindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
            _isFullscreen = false;
            Vm.StatusMessage = "Windowed mode restored";
        }
        FullscreenIconPath.Data = Geometry.Parse(_isFullscreen
            ? "M 6,3 V 6 H 3 M 10,3 V 6 H 13 M 13,10 H 10 V 13 M 3,10 H 6 V 13"
            : "M 3,6 V 3 H 6 M 10,3 H 13 V 6 M 13,10 V 13 H 10 M 6,13 H 3 V 10");
        FullscreenBtn.ToolTip = _isFullscreen
            ? "Restore Windowed mode (F11)"
            : "Toggle Fullscreen / Windowed mode (F11)";
    }

    private void OnToggleShortcutsOverlayClick(object sender, RoutedEventArgs e) =>
        Vm.IsShortcutsOverlayOpen = !Vm.IsShortcutsOverlayOpen;

    private void OnShortcutsBackdropClick(object sender, MouseButtonEventArgs e) =>
        Vm.IsShortcutsOverlayOpen = false;

    private void OnShortcutsCardMouseDown(object sender, MouseButtonEventArgs e) =>
        e.Handled = true;

    // --- Header & Navigation ---

    private async void OnMainWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (!Vm.HasRepo && !Vm.SkipRepoSetupPrompt)
        {
            OpenRepoSetupDialog(openedOnStartup: true);
        }

        if (Vm.HasRepo && Vm.AutoCheckTranslationUpdates)
        {
            await Vm.CheckForTranslationUpdatesAsync(manual: false);
        }

        if (Vm.AutoCheckAppUpdates)
        {
            await Vm.CheckForAppUpdateAsync(manual: false);
        }
    }

    private void OpenRepoSetupDialog(bool openedOnStartup)
    {
        var dlg = new RepoSetupDialog(openedOnStartup, Vm.SkipRepoSetupPrompt, Vm.PcDir, !Vm.IsLightTheme)
        {
            Owner = this
        };
        bool? result = dlg.ShowDialog();
        if (openedOnStartup)
        {
            Vm.SkipRepoSetupPrompt = dlg.SkipStartupPromptRequested;
        }

        if (result == true && !string.IsNullOrWhiteSpace(dlg.ResultRepoRoot))
        {
            if (!string.IsNullOrWhiteSpace(dlg.ResultPcDir))
            {
                Vm.PcDir = dlg.ResultPcDir;
            }
            Vm.LoadRepository(dlg.ResultRepoRoot);
            if (Vm.AutoCheckTranslationUpdates)
            {
                _ = Vm.CheckForTranslationUpdatesAsync(manual: false);
            }
        }
    }

    private void OnOpenRepoSetupClick(object sender, RoutedEventArgs e) => OpenRepoSetupDialog(openedOnStartup: false);

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        var status = await Vm.CheckForTranslationUpdatesAsync(manual: true);
        if (!status.Checked && !string.IsNullOrWhiteSpace(status.ErrorMessage))
        {
            MessageBox.Show(this, status.ErrorMessage, "Check Translation Updates", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnDownloadUpdatesClick(object sender, RoutedEventArgs e)
    {
        if (!Vm.HasRepo)
        {
            OpenRepoSetupDialog(openedOnStartup: false);
            return;
        }

        if (Vm.HasAnyUnsavedChanges)
        {
            var choice = MessageBox.Show(
                this,
                $"You have {Vm.TotalUnsavedCount} unsaved edit(s) in memory.\n\nSave them to disk before downloading updated translations? (Choose No to discard in-memory edits, or Cancel to abort.)",
                "Unsaved Changes",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);
            if (choice == MessageBoxResult.Cancel) return;
            if (choice == MessageBoxResult.Yes)
            {
                Vm.SaveAllModifiedTables();
            }
        }

        var res = await Vm.DownloadTranslationUpdatesAsync(stashIfDirty: false);
        if (!res.Success && res.Message.Contains("Local modified files", StringComparison.OrdinalIgnoreCase))
        {
            var stashChoice = MessageBox.Show(
                this,
                "Your Git repository has local uncommitted edits.\n\nTemporarily stash your local edits, pull the latest translations, and re-apply your edits?",
                "Local Modifications Detected",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (stashChoice == MessageBoxResult.Yes)
            {
                res = await Vm.DownloadTranslationUpdatesAsync(stashIfDirty: true);
            }
            else
            {
                return;
            }
        }

        if (res.HasMergeConflicts && res.ConflictedFiles is { Count: > 0 })
        {
            var conflictSvc = new MergeConflictService();
            var report = await conflictSvc.InspectConflictsAsync(Vm.RepoRoot, res.ConflictedFiles, res.IsStashPopConflict);

            if (report.Conflicts.Count == 0)
            {
                res = await conflictSvc.ApplyResolutionsAsync(
                    Vm.RepoRoot,
                    res.ConflictedFiles,
                    Array.Empty<MergeConflictItem>(),
                    res.IsStashPopConflict);
                if (res.Success)
                {
                    Vm.ReloadLocaleFromDisk();
                    _ = Vm.CheckForTranslationUpdatesAsync(manual: false);
                }
            }
            else
            {
                var resolver = new ConflictResolverDialog(
                    Vm.RepoRoot,
                    res.ConflictedFiles,
                    report.Conflicts,
                    res.IsStashPopConflict,
                    report.AutoResolvedFileCount,
                    isSimulated: false,
                    isDarkTheme: !Vm.IsLightTheme)
                {
                    Owner = this
                };

                bool? applied = resolver.ShowDialog();
                res = resolver.FinalResult ?? new RepoSyncResult(false, "Sync cancelled.");
                if (applied == true && res.Success)
                {
                    Vm.ReloadLocaleFromDisk();
                    _ = Vm.CheckForTranslationUpdatesAsync(manual: false);
                }
                else
                {
                    Vm.StatusMessage = res.Message;
                    MessageBox.Show(this, res.Message, "Merge Conflicts", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
            }
        }

        MessageBox.Show(
            this,
            res.Message,
            res.Success ? "Translations Updated" : "Update Failed",
            MessageBoxButton.OK,
            res.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnDismissUpdateBannerClick(object sender, RoutedEventArgs e) => Vm.DismissUpdateBanner();
    private void OnDismissAppUpdateBannerClick(object sender, RoutedEventArgs e) => Vm.DismissAppUpdateBanner();

    private void OnSimulateConflictsClick(object sender, RoutedEventArgs e)
    {
        var items = MergeConflictService.CreateSimulatedConflicts();
        var files = items.Select(i => i.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var dlg = new ConflictResolverDialog(
            Vm.RepoRoot,
            files,
            items,
            isStashPop: false,
            autoMergedCount: 1,
            isSimulated: true,
            isDarkTheme: !Vm.IsLightTheme)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true && dlg.FinalResult != null)
        {
            Vm.LogDebug("ConflictTest", dlg.FinalResult.Message);
            Vm.StatusMessage = dlg.FinalResult.Message;
        }
    }

    private void OnOpenSettingsFolderClick(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PvzFusionLocalizer");
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }

    private void OnCopyDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        var payload = $"{Vm.DebugEnvironmentInfo}\n\n--- Debug Log ---\n{Vm.DebugLogText}";
        Clipboard.SetText(payload);
        Vm.StatusMessage = "Copied diagnostics & debug log to clipboard.";
    }

    private void OnClearDebugLogClick(object sender, RoutedEventArgs e) => Vm.ClearDebugLog();

    private async void OnCheckAppUpdateClick(object sender, RoutedEventArgs e)
    {
        var status = await Vm.CheckForAppUpdateAsync(manual: true);
        if (!status.Checked && !string.IsNullOrWhiteSpace(status.ErrorMessage))
        {
            MessageBox.Show(this, status.ErrorMessage, "Check Localizer App Update", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else if (status.Checked && !status.UpdateAvailable)
        {
            MessageBox.Show(this, status.Summary, "PvZ Fusion Localizer", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void OnInstallAppUpdateClick(object sender, RoutedEventArgs e)
    {
        if (Vm.HasAnyUnsavedChanges)
        {
            var choice = MessageBox.Show(
                this,
                $"You have {Vm.TotalUnsavedCount} unsaved edit(s) in memory.\n\nSave them before restarting to install the Localizer update?",
                "Unsaved Changes",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);
            if (choice == MessageBoxResult.Cancel) return;
            if (choice == MessageBoxResult.Yes)
            {
                Vm.SaveAllModifiedTables();
            }
        }

        var res = await Vm.InstallAppUpdateAsync();
        if (!res.Success)
        {
            MessageBox.Show(this, res.Message, "Localizer Self-Update", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        MessageBox.Show(this, res.Message, "Restarting to Update", MessageBoxButton.OK, MessageBoxImage.Information);
        Application.Current.Shutdown();
    }

    private void OnBrowseRepoClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select PvZ Fusion Translation Repository Root" };
        if (dialog.ShowDialog(this) == true)
        {
            Vm.LoadRepository(dialog.FolderName);
        }
    }

    private void OnOpenRepoExplorerClick(object sender, RoutedEventArgs e) => Vm.OpenRepoInExplorer();

    private void OnNewLocaleClick(object sender, RoutedEventArgs e)
    {
        var dlg = new NewLocaleDialog { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                Vm.CreateNewLocale(dlg.LocaleCode, dlg.LanguageName, dlg.NativeLanguageName, dlg.SeedFromEnglish, dlg.GameVersion);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Failed to Create Locale", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OnSaveCommand(object sender, ExecutedRoutedEventArgs e) => Vm.SaveCurrentTable();
    private void OnSaveClick(object sender, RoutedEventArgs e) => Vm.SaveCurrentTable();
    private void OnSaveAllClick(object sender, RoutedEventArgs e) => Vm.SaveAllModifiedTables();

    private static T? FindVisualOrLogicalAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match) return match;
            if (current is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D)
            {
                current = VisualTreeHelper.GetParent(current);
            }
            else if (current is ContentElement ce)
            {
                current = ContentOperations.GetParent(ce) ?? LogicalTreeHelper.GetParent(current);
            }
            else
            {
                current = LogicalTreeHelper.GetParent(current);
            }
        }
        return null;
    }

    private void OnTablesListPreviewRightClick(object sender, MouseButtonEventArgs e)
    {
        var item = FindVisualOrLogicalAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (item != null)
        {
            item.IsSelected = true;
            item.Focus();
        }
    }

    private void OnSubmitPrClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Vm.RepoRoot) || Vm.SelectedLocale == null)
        {
            MessageBox.Show(this, "Open a localization repository and select a locale first.", "Submit Pull Request", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (Vm.HasAnyUnsavedChanges)
        {
            var choice = MessageBox.Show(
                this,
                $"You have {Vm.TotalUnsavedCount} unsaved edit(s) in memory.\n\nSave all modified tables before creating a Pull Request?",
                "Unsaved Edits",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (choice == MessageBoxResult.Cancel) return;
            if (choice == MessageBoxResult.Yes)
            {
                Vm.SaveAllModifiedTables();
            }
        }

        var dlg = new SubmitPrDialog(Vm.RepoRoot, Vm.SelectedLocale.Code, Vm.OverallWarningCount)
        {
            Owner = this
        };
        dlg.ShowDialog();
    }
    private void OnToggleThemeClick(object sender, RoutedEventArgs e) => Vm.IsLightTheme = !Vm.IsLightTheme;
    private void OnToggleSidebarClick(object sender, RoutedEventArgs e) => Vm.IsSidebarCollapsed = !Vm.IsSidebarCollapsed;
    private void OnGoToEditorClick(object sender, RoutedEventArgs e) => Vm.ActiveSection = "Editor";
    private void OnGoToSettingsClick(object sender, RoutedEventArgs e) => Vm.ActiveSection = "Settings";
    private void OnClearFiltersClick(object sender, RoutedEventArgs e)
    {
        Vm.IsFilterMenuOpen = false;
        Vm.ClearEntryFilters();
    }
    private void OnReloadLocaleClick(object sender, RoutedEventArgs e) => Vm.ReloadLocaleFromDisk();

    private void OnCopyMcpConfigClick(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(Vm.McpConfigJson);
        Vm.StatusMessage = "Copied MCP server configuration JSON to clipboard.";
    }

    private void OnToggleFullscreenClick(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void OnToggleZenModeClick(object sender, RoutedEventArgs e)
    {
        Vm.IsZenMode = !Vm.IsZenMode;
        if (Vm.IsZenMode)
        {
            Dispatcher.BeginInvoke(() =>
            {
                UpdateZenWorkspaceLayout();
                FocusActiveOrFirstZenEditor();
            });
        }
    }

    private void OnPrevEntryClick(object sender, RoutedEventArgs e) => Vm.SelectPreviousEntry();
    private void OnNextEntryClick(object sender, RoutedEventArgs e) => Vm.SelectNextEntry();
    private void OnFirstPageClick(object sender, RoutedEventArgs e) => Vm.FirstPage();
    private void OnPrevPageClick(object sender, RoutedEventArgs e) => Vm.PrevPage();
    private void OnNextPageClick(object sender, RoutedEventArgs e) => Vm.NextPage();
    private void OnLastPageClick(object sender, RoutedEventArgs e) => Vm.LastPage();

    // --- Dashboard ---

    private void OnDashboardOpenTableClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TableDescriptor table })
        {
            Vm.OpenTableInEditor(table);
        }
    }

    private void OnDashboardOpenWarningsClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TableDescriptor table })
        {
            Vm.OpenTableInEditor(table, filterWarnings: true);
        }
    }

    private void OnAttentionTableClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TableDescriptor table })
        {
            Vm.OpenTableInEditor(
                table,
                filterWarnings: table.HasWarnings,
                filterUntranslated: !table.HasWarnings && table.UntranslatedCount > 0);
        }
    }

    private void OnGlobalSearchResultActivate(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox { SelectedItem: GlobalSearchResult result })
        {
            Vm.OpenTableInEditor(result.Table, selectKey: result.Key);
        }
    }

    private void OnGlobalSearchBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !string.IsNullOrEmpty(Vm.GlobalSearchQuery))
        {
            Vm.GlobalSearchQuery = string.Empty;
            e.Handled = true;
        }
    }

    private void OnGlobalSearchResultsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is ListBox { SelectedItem: GlobalSearchResult result })
        {
            Vm.OpenTableInEditor(result.Table, selectKey: result.Key);
            e.Handled = true;
        }
    }

    private void OnOpenSearchResultClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: GlobalSearchResult result })
        {
            Vm.OpenTableInEditor(result.Table, selectKey: result.Key);
        }
    }

    private void OnContextOpenSearchResultClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { CommandParameter: GlobalSearchResult result })
        {
            Vm.OpenTableInEditor(result.Table, selectKey: result.Key);
        }
    }

    private void OnContextCopySearchTargetClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { CommandParameter: GlobalSearchResult result })
        {
            Clipboard.SetText(result.TargetText ?? string.Empty);
        }
    }

    private void OnContextCopySearchSourceClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { CommandParameter: GlobalSearchResult result })
        {
            Clipboard.SetText(result.SourceText ?? string.Empty);
        }
    }

    private void OnContextToggleSearchIncludeClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { CommandParameter: GlobalSearchResult result })
        {
            result.IsIncluded = !result.IsIncluded;
        }
    }

    private void OnSelectAllSearchResultsClick(object sender, RoutedEventArgs e)
    {
        _lastSearchCheckIndex = -1;
        Vm.SetAllSearchResultsIncluded(true);
    }

    private void OnSelectNoneSearchResultsClick(object sender, RoutedEventArgs e)
    {
        _lastSearchCheckIndex = -1;
        Vm.SetAllSearchResultsIncluded(false);
    }

    private void OnSearchResultCheckBoxPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not CheckBox { DataContext: GlobalSearchResult result }) return;
        int currentIndex = Vm.GlobalSearchResults.IndexOf(result);
        if (currentIndex < 0) return;

        if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift && _lastSearchCheckIndex >= 0)
        {
            bool targetState = !result.IsIncluded;
            Vm.SetSearchResultRangeIncluded(_lastSearchCheckIndex, currentIndex, targetState);
            _lastSearchCheckIndex = currentIndex;
            e.Handled = true;
            return;
        }

        _lastSearchCheckIndex = currentIndex;
    }

    private void OnTableChipClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TableDescriptor table })
        {
            Vm.ToggleTableChipFilter(table);
        }
    }

    private void OnRevertLastBatchReplaceClick(object sender, RoutedEventArgs e)
    {
        Vm.RevertLastBatchReplace();
    }

    private void OnSaveManifestClick(object sender, RoutedEventArgs e) => Vm.SaveLocaleManifest();

    // --- Editor Actions & Glossary ---

    private void OnNextUntranslatedClick(object sender, RoutedEventArgs e)
    {
        Vm.IsToolsMenuOpen = false;
        Vm.SelectNextUntranslated();
    }

    private void OnNextWarningClick(object sender, RoutedEventArgs e)
    {
        Vm.IsToolsMenuOpen = false;
        Vm.SelectNextWarning();
    }

    private void OnToggleGlossaryClick(object sender, RoutedEventArgs e) => Vm.IsGlossaryOpen = !Vm.IsGlossaryOpen;
    private void OnToggleInspectorPreviewClick(object sender, RoutedEventArgs e) => Vm.ShowInspectorPreview = !Vm.ShowInspectorPreview;
    private void OnToggleInspectorReferenceClick(object sender, RoutedEventArgs e) => Vm.ShowInspectorReference = !Vm.ShowInspectorReference;
    private void OnCloseInspectorClick(object sender, RoutedEventArgs e) => Vm.ShowEntryInspector = false;

    private void OnReplaceSelectedClick(object sender, RoutedEventArgs e)
    {
        ConfirmAndExecuteGlobalReplace(selectedOnly: true);
    }

    private void OnReplaceAllClick(object sender, RoutedEventArgs e)
    {
        ConfirmAndExecuteGlobalReplace(selectedOnly: false);
    }

    private void ConfirmAndExecuteGlobalReplace(bool selectedOnly)
    {
        try
        {
            var preview = Vm.BuildReplacePreview(selectedOnly, maxSamples: 5);
            if (preview.MatchCount == 0)
            {
                MessageBox.Show(this, "No replaceable target matches found in the current selection.", "Search & Replace", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var sb = new System.Text.StringBuilder();
            sb.Append($"Replace {preview.MatchCount:N0} {Helpers.TextFormatHelper.Plural(preview.MatchCount, "match", "matches").Split(' ', 2)[1]} across {Helpers.TextFormatHelper.Plural(preview.TableCount, "table")}?");
            if (preview.SkippedProtected > 0)
            {
                sb.Append($" ({preview.SkippedProtected:N0} protected identifier(s) will be skipped.)");
            }
            if (preview.Samples.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine();
                sb.AppendLine("Sample changes (Target):");
                foreach (var s in preview.Samples)
                {
                    sb.AppendLine($"• [{s.TableName}] {s.Key}");
                    sb.AppendLine($"  {s.OldTarget}  →  {s.NewTarget}");
                }
            }

            if (ConfirmDialog.ConfirmDestructive(this, "Confirm Replace", sb.ToString(), $"Replace ({preview.MatchCount:N0})"))
            {
                Vm.ExecuteGlobalReplace(selectedOnly);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Replace Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnAddEntryClick(object sender, RoutedEventArgs e)
    {
        Vm.IsToolsMenuOpen = false;
        if (Vm.SelectedTable == null) return;
        var dlg = new AddEntryDialog(Vm.SelectedTable.ShortName, Vm.IsRegexTableSelected) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            Vm.AddCustomEntry(dlg.EntryKey, dlg.EnglishReference, dlg.TargetText);
        }
    }

    private void OnCopyEnglishClick(object sender, RoutedEventArgs e) => Vm.CopyEnglishToSelected();
    private void OnCopySourceClick(object sender, RoutedEventArgs e) => Vm.CopySourceToSelected();
    private void OnRevertEntryClick(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedEntry == null) return;
        if (Vm.SelectedEntry.IsModified
            && !ConfirmDialog.ConfirmDestructive(this, "Revert Entry", "Revert this entry? This discards your unsaved edits to this entry.", "Revert"))
        {
            return;
        }
        Vm.RevertSelectedEntry();
    }

    private void OnColorPickerClick(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedEntry == null || Vm.SelectedEntry.IsProtected) return;
        TextBox? box = null;
        if (_activeTagEditor != null && _activeTagEditor.IsVisible)
            box = _activeTagEditor;
        else if (Vm.IsZenMode && _activeZenFieldEditor != null && _activeZenFieldEditor.IsVisible)
            box = _activeZenFieldEditor;
        else if (TargetEditorBox.IsVisible)
            box = TargetEditorBox;
        if (box == null) return;

        var existingTag = TextBoxLintSquiggles.FindColorTagAtIndex(box, box.CaretIndex);
        UnityColorPickerPopup.OpenForTextBox(box, existingTag, sender as UIElement ?? box);
    }

    private void OnEntriesGridPreviewRightClick(object sender, MouseButtonEventArgs e)
    {
        var row = FindVisualOrLogicalAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row != null)
        {
            row.IsSelected = true;
            if (row.Item is TranslationEntry entry)
            {
                Vm.SelectedEntry = entry;
            }
        }
    }

    private void CopyTextToClipboard(string? text, string label)
    {
        if (Vm.SelectedEntry == null) return;
        if (string.IsNullOrEmpty(text))
        {
            Vm.StatusMessage = $"Nothing to copy — {label} is empty ({Vm.SelectedEntry.Key}).";
            return;
        }
        try
        {
            Clipboard.SetText(text);
            Vm.StatusMessage = $"Copied {label} to clipboard ({Vm.SelectedEntry.Key}).";
        }
        catch (Exception ex)
        {
            Vm.LogDebug("Clipboard", ex.ToString());
            Vm.StatusMessage = $"Clipboard busy — could not copy {label}: {ex.Message}";
        }
    }

    private void OnCopyRowChineseClick(object sender, RoutedEventArgs e) => CopyTextToClipboard(Vm.SelectedEntry?.SourceChinese, "Source (Chinese)");
    private void OnCopyRowEnglishClick(object sender, RoutedEventArgs e) => CopyTextToClipboard(Vm.SelectedEntry?.EnglishReference, "English Reference");
    private void OnCopyRowTargetClick(object sender, RoutedEventArgs e) => CopyTextToClipboard(Vm.SelectedEntry?.TargetText, "Target Translation");
    private void OnCopyRowKeyClick(object sender, RoutedEventArgs e) => CopyTextToClipboard(Vm.SelectedEntry?.Key, "Key");

    private void OnRevertTableClick(object sender, RoutedEventArgs e)
    {
        Vm.IsToolsMenuOpen = false;
        if (Vm.SelectedTable == null || !Vm.SelectedTable.HasUnsaved) return;
        if (ConfirmDialog.ConfirmDestructive(
                this,
                "Revert Table",
                $"Revert '{Vm.SelectedTable.ShortName}'? This discards all unsaved edits in this table.",
                "Revert Table"))
        {
            Vm.RevertCurrentTable();
        }
    }

    private void OnFillEmptyClick(object sender, RoutedEventArgs e)
    {
        Vm.IsToolsMenuOpen = false;
        var confirm = MessageBox.Show(this,
            "Copy English reference text into all currently visible empty rows? (Protected keys are skipped.)",
            "Fill Empty Rows", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm == MessageBoxResult.Yes)
        {
            Vm.FillEmptyVisibleFromEnglish();
        }
    }

    private void OnTrimWhitespaceClick(object sender, RoutedEventArgs e)
    {
        Vm.IsToolsMenuOpen = false;
        Vm.TrimVisibleWhitespace();
    }

    private void OnExportCsvClick(object sender, RoutedEventArgs e)
    {
        Vm.IsToolsMenuOpen = false;
        if (Vm.SelectedTable == null || Vm.SelectedLocale == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "Export Table to CSV",
            Filter = "CSV File (*.csv)|*.csv",
            FileName = $"{Vm.SelectedLocale.Code}_{Vm.SelectedTable.Id}.csv"
        };
        if (dlg.ShowDialog(this) == true)
        {
            try { Vm.ExportCurrentTableToCsv(dlg.FileName); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export Failed", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    private void OnImportCsvClick(object sender, RoutedEventArgs e)
    {
        Vm.IsToolsMenuOpen = false;
        if (Vm.SelectedTable == null) return;
        var dlg = new OpenFileDialog
        {
            Title = "Import Translations from CSV",
            Filter = "CSV File (*.csv)|*.csv"
        };
        if (dlg.ShowDialog(this) != true) return;

        var overwriteChoice = MessageBox.Show(this,
            "Overwrite already-translated entries as well?\n\nYes = Update all matching keys\nNo = Only fill untranslated entries",
            "CSV Import Mode", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (overwriteChoice == MessageBoxResult.Cancel) return;

        try
        {
            Vm.ImportCsvToCurrentTable(dlg.FileName, overwriteExisting: overwriteChoice == MessageBoxResult.Yes);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Import Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnInsertTokenClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Content: string token })
        {
            InsertTextIntoTargetEditor(token);
        }
    }

    private void OnInsertGlossaryClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: GlossaryEntry item })
        {
            InsertTextIntoTargetEditor(item.InsertText);
            Vm.StatusMessage = $"Inserted glossary term '{item.InsertText}' ({item.Category}).";
        }
    }

    private void InsertTextIntoTargetEditor(string textToInsert)
    {
        if (Vm.SelectedEntry == null || string.IsNullOrEmpty(textToInsert)) return;
        if (Vm.SelectedEntry.IsProtected)
        {
            Vm.StatusMessage = "Cannot modify a protected enum identifier.";
            return;
        }

        var box = Vm.IsZenMode ? (_activeZenFieldEditor ?? TargetEditorBox) : TargetEditorBox;
        string current = box.Text ?? string.Empty;
        int selStart = box.SelectionStart;
        int selLen = box.SelectionLength;
        if (selStart < 0 || selStart > current.Length) selStart = current.Length;
        if (selLen < 0 || selStart + selLen > current.Length) selLen = 0;

        string updated = current.Remove(selStart, selLen).Insert(selStart, textToInsert);
        Vm.SelectedEntry.TargetText = updated;
        box.Focus();
        box.CaretIndex = selStart + textToInsert.Length;
    }

    // --- Assets & Font ---

    private void OnChangeFontClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select TrueType Font (.ttf)",
            Filter = "TrueType Font (*.ttf)|*.ttf"
        };
        if (dialog.ShowDialog(this) == true)
        {
            Vm.SetLocaleFont(dialog.FileName);
        }
    }

    private void OnReplaceTextureClick(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedTextureItem == null)
        {
            MessageBox.Show(this, "Select a texture from the list first.", "No Texture Selected");
            return;
        }
        var dialog = new OpenFileDialog
        {
            Title = $"Replace {Vm.SelectedTextureItem.RelativePath}",
            Filter = "Image Files (*.png;*.jpg)|*.png;*.jpg"
        };
        if (dialog.ShowDialog(this) == true)
        {
            Vm.ReplaceSelectedTexture(dialog.FileName);
        }
    }

    private void OnCopyEnglishTextureClick(object sender, RoutedEventArgs e) => Vm.CopyEnglishTextureToLocale();

    private void OnResetTextureClick(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedTextureItem == null || !Vm.CanResetSelectedTexture) return;
        if (ConfirmDialog.ConfirmDestructive(
                this,
                "Reset Texture Override",
                $"Delete custom override for '{Vm.SelectedTextureItem.RelativePath}' and revert to English fallback?",
                "Reset Override"))
        {
            Vm.ResetSelectedTexture();
        }
    }

    private void OnRevealTextureClick(object sender, RoutedEventArgs e) => Vm.OpenSelectedTextureFolder();

    private void OnTargetTextureDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = (string[]?)e.Data.GetData(DataFormats.FileDrop);
            if (files is { Length: > 0 } && IsSupportedImage(files[0]))
            {
                TargetDropHighlight.Visibility = Visibility.Visible;
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
                return;
            }
        }
        TargetDropHighlight.Visibility = Visibility.Collapsed;
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTargetTextureDragLeave(object sender, DragEventArgs e)
    {
        TargetDropHighlight.Visibility = Visibility.Collapsed;
    }

    private void OnTargetTextureDrop(object sender, DragEventArgs e)
    {
        TargetDropHighlight.Visibility = Visibility.Collapsed;
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = (string[]?)e.Data.GetData(DataFormats.FileDrop);
            if (files is { Length: > 0 } && IsSupportedImage(files[0]))
            {
                Vm.ReplaceSelectedTexture(files[0]);
            }
        }
    }

    private static bool IsSupportedImage(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase);
    }

    private void OnResetTextureZoomClick(object sender, RoutedEventArgs e) => ResetTextureZoom();

    private void ResetTextureZoom()
    {
        _texZoom = 1.0;
        if (RefTexScale == null || TargetTexScale == null) return;
        RefTexScale.ScaleX = RefTexScale.ScaleY = 1.0;
        TargetTexScale.ScaleX = TargetTexScale.ScaleY = 1.0;
        RefTexTranslate.X = RefTexTranslate.Y = 0;
        TargetTexTranslate.X = TargetTexTranslate.Y = 0;
        TextureZoomReadout.Text = "Fit (100%)";
    }

    private void OnTextureViewportWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;

        double oldZoom = _texZoom;
        double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        double nextZoom = Math.Clamp(oldZoom * factor, 0.25, 10.0);
        if (Math.Abs(nextZoom - oldZoom) < 0.001) return;

        if (sender is FrameworkElement viewport && viewport.ActualWidth > 0 && viewport.ActualHeight > 0)
        {
            var pos = e.GetPosition(viewport);
            double dx = pos.X - (viewport.ActualWidth / 2.0);
            double dy = pos.Y - (viewport.ActualHeight / 2.0);
            double ratio = nextZoom / oldZoom;

            double newTx = dx - (dx - RefTexTranslate.X) * ratio;
            double newTy = dy - (dy - RefTexTranslate.Y) * ratio;

            RefTexTranslate.X = TargetTexTranslate.X = newTx;
            RefTexTranslate.Y = TargetTexTranslate.Y = newTy;
        }

        _texZoom = nextZoom;
        RefTexScale.ScaleX = RefTexScale.ScaleY = _texZoom;
        TargetTexScale.ScaleX = TargetTexScale.ScaleY = _texZoom;
        TextureZoomReadout.Text = $"{_texZoom * 100:0}%";
    }

    private void OnTextureViewportMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right && e.ChangedButton != MouseButton.Middle) return;
        if (sender is not UIElement el) return;

        _isPanningTexture = true;
        _panStartPoint = e.GetPosition(this);
        _panOriginX = RefTexTranslate.X;
        _panOriginY = RefTexTranslate.Y;
        el.CaptureMouse();
        Cursor = Cursors.Hand;
        e.Handled = true;
    }

    private void OnTextureViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanningTexture) return;
        if (e.RightButton != MouseButtonState.Pressed && e.MiddleButton != MouseButtonState.Pressed)
        {
            _isPanningTexture = false;
            if (sender is UIElement rel && rel.IsMouseCaptured) rel.ReleaseMouseCapture();
            Cursor = null;
            return;
        }
        var pos = e.GetPosition(this);
        double dx = pos.X - _panStartPoint.X;
        double dy = pos.Y - _panStartPoint.Y;
        RefTexTranslate.X = _panOriginX + dx;
        RefTexTranslate.Y = _panOriginY + dy;
        TargetTexTranslate.X = _panOriginX + dx;
        TargetTexTranslate.Y = _panOriginY + dy;
    }

    private void OnTextureViewportMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanningTexture) return;
        _isPanningTexture = false;
        if (sender is UIElement el && el.IsMouseCaptured)
        {
            el.ReleaseMouseCapture();
        }
        Cursor = null;
        e.Handled = true;
    }

    // --- Rich-Text Tag Autocomplete & Auto-Close ---

    private void OnEditorPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!Vm.EnableTagAutocomplete || Vm.SelectedEntry == null || Vm.SelectedEntry.IsProtected) return;
        if (sender is not TextBox box) return;

        if (e.Text == "<")
        {
            _activeTagEditor = box;
            Dispatcher.BeginInvoke(() =>
            {
                if (!box.IsKeyboardFocused) return;
                UpdateTagSuggestFilter(box, openIfMatches: true);
            });
        }
        else if (TagSuggestPopup.IsOpen && ReferenceEquals(_activeTagEditor, box))
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (TagSuggestPopup.IsOpen && box.IsKeyboardFocused)
                {
                    UpdateTagSuggestFilter(box, openIfMatches: false);
                }
            });
        }
        else if (e.Text == ">")
        {
            TagSuggestPopup.IsOpen = false;
            var caret = box.CaretIndex;
            var textBefore = (box.Text ?? string.Empty)[..Math.Min(caret, (box.Text ?? string.Empty).Length)];
            var match = Regex.Match(textBefore, @"<(color=[^>]*|size=[^>]*|b|i|u)$", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                var tagName = match.Groups[1].Value.Split('=')[0].ToLowerInvariant();
                var closeTag = $"</{tagName}>";
                var current = box.Text ?? string.Empty;
                var rest = caret < current.Length ? current[caret..] : string.Empty;
                if (!rest.StartsWith(closeTag, StringComparison.OrdinalIgnoreCase))
                {
                    e.Handled = true;
                    int selStart = box.SelectionStart;
                    int selLen = box.SelectionLength;
                    using (box.DeclareChangeBlock())
                    {
                        box.Select(selStart, selLen);
                        box.SelectedText = ">" + closeTag;
                    }
                    box.Select(selStart + 1, 0);
                }
            }
        }
        else if (TagSuggestPopup.IsOpen && e.Text == " ")
        {
            TagSuggestPopup.IsOpen = false;
        }
    }

    private void OnTargetEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox changedBox && TagSuggestPopup.IsOpen && ReferenceEquals(_activeTagEditor, changedBox))
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (TagSuggestPopup.IsOpen && changedBox.IsKeyboardFocused)
                {
                    UpdateTagSuggestFilter(changedBox, openIfMatches: false);
                }
            });
        }

        if (_isApplyingUndoRedo || sender is not TextBox tb || Vm.SelectedEntry == null) return;
        if (!tb.IsKeyboardFocusWithin) return;
        Vm.UndoService.RecordEdit(Vm.SelectedEntry, tb.Text, tb.CaretIndex);
    }

    private static (int TagStart, string Prefix)? FindActiveTagPrefix(TextBox box)
    {
        string text = box.Text ?? string.Empty;
        int caret = Math.Clamp(box.CaretIndex, 0, text.Length);
        int scanStart = Math.Max(0, caret - 16);
        for (int i = caret - 1; i >= scanStart; i--)
        {
            char c = text[i];
            if (c == '<')
            {
                return (i, text.Substring(i + 1, caret - i - 1));
            }
            if (c is '>' or ' ' or '\t' or '\r' or '\n' or '=')
            {
                return null;
            }
        }
        return null;
    }

    private void UpdateTagSuggestFilter(TextBox box, bool openIfMatches)
    {
        var found = FindActiveTagPrefix(box);
        if (found == null)
        {
            TagSuggestPopup.IsOpen = false;
            return;
        }

        var prefix = found.Value.Prefix;
        var filtered = string.IsNullOrEmpty(prefix)
            ? RichTextHelper.DefaultSuggestions.ToList()
            : RichTextHelper.DefaultSuggestions
                .Where(s => s.Display.TrimStart('<').TrimEnd('>').StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .ToList();

        if (filtered.Count == 0)
        {
            TagSuggestPopup.IsOpen = false;
            return;
        }

        TagSuggestList.ItemsSource = filtered;
        TagSuggestList.SelectedIndex = 0;

        if (openIfMatches || !TagSuggestPopup.IsOpen)
        {
            var rect = box.GetRectFromCharacterIndex(found.Value.TagStart);
            TagSuggestPopup.PlacementTarget = box;
            TagSuggestPopup.HorizontalOffset = Math.Max(0, rect.Left);
            TagSuggestPopup.VerticalOffset = rect.Bottom + 4;
            TagSuggestPopup.IsOpen = true;
        }
    }

    private void ApplyUndoRedoSnapshot(TextBox tb, string text, int caretIndex)
    {
        _isApplyingUndoRedo = true;
        try
        {
            tb.Text = text;
            tb.CaretIndex = Math.Clamp(caretIndex, 0, tb.Text.Length);
        }
        finally
        {
            _isApplyingUndoRedo = false;
        }
    }

    private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is TextBox editorBox
            && Vm.SelectedEntry != null
            && ReferenceEquals(editorBox, TargetEditorBox))
        {
            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.Control && e.Key == Key.Z)
            {
                if (Vm.UndoService.TryUndo(Vm.SelectedEntry, out var undoText, out var undoCaret))
                {
                    ApplyUndoRedoSnapshot(editorBox, undoText, undoCaret);
                }
                e.Handled = true;
                return;
            }
            if ((mods == ModifierKeys.Control && e.Key == Key.Y)
                || (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z))
            {
                if (Vm.UndoService.TryRedo(Vm.SelectedEntry, out var redoText, out var redoCaret))
                {
                    ApplyUndoRedoSnapshot(editorBox, redoText, redoCaret);
                }
                e.Handled = true;
                return;
            }
        }

        if (!TagSuggestPopup.IsOpen || sender is not TextBox box) return;

        if (e.Key == Key.Down)
        {
            if (TagSuggestList.Items.Count > 0)
            {
                TagSuggestList.SelectedIndex = (TagSuggestList.SelectedIndex + 1) % TagSuggestList.Items.Count;
                TagSuggestList.ScrollIntoView(TagSuggestList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            if (TagSuggestList.Items.Count > 0)
            {
                TagSuggestList.SelectedIndex = TagSuggestList.SelectedIndex > 0
                    ? TagSuggestList.SelectedIndex - 1
                    : TagSuggestList.Items.Count - 1;
                TagSuggestList.ScrollIntoView(TagSuggestList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Tab)
        {
            if (TagSuggestList.SelectedItem is RichTagSuggestion suggestion)
            {
                ApplyTagSuggestion(box, suggestion);
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Escape)
        {
            TagSuggestPopup.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (TagSuggestPopup.IsOpen && box.IsKeyboardFocused)
                {
                    UpdateTagSuggestFilter(box, openIfMatches: false);
                }
            });
        }
    }

    private void OnTagSuggestItemClick(object sender, MouseButtonEventArgs e)
    {
        if (TagSuggestList.SelectedItem is RichTagSuggestion suggestion)
        {
            var box = _activeTagEditor ?? (Vm.IsZenMode ? (_activeZenFieldEditor ?? TargetEditorBox) : TargetEditorBox);
            ApplyTagSuggestion(box, suggestion);
        }
    }

    private void ApplyTagSuggestion(TextBox box, RichTagSuggestion suggestion)
    {
        TagSuggestPopup.IsOpen = false;
        if (Vm.SelectedEntry == null || Vm.SelectedEntry.IsProtected) return;

        string current = box.Text ?? string.Empty;
        int caret = Math.Clamp(box.CaretIndex, 0, current.Length);
        int replaceStart = caret;
        var activePrefix = FindActiveTagPrefix(box);
        if (activePrefix.HasValue)
        {
            replaceStart = activePrefix.Value.TagStart;
        }
        else if (caret > 0 && current[caret - 1] == '<')
        {
            replaceStart = caret - 1;
        }

        string payload = suggestion.OpenTag + suggestion.CloseTag;
        using (box.DeclareChangeBlock())
        {
            box.Select(replaceStart, caret - replaceStart);
            box.SelectedText = payload;
        }
        box.Focus();
        box.Select(replaceStart + suggestion.OpenTag.Length, 0);
    }

    // --- Build & Audit ---

    private void OnBrowsePcDirClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select PvZ Fusion PC Game Directory" };
        if (dialog.ShowDialog(this) == true)
        {
            Vm.PcDir = dialog.FolderName;
        }
    }

    private void OnBrowseBaseApkClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select PvZ Fusion Base APK",
            Filter = "Android Package (*.apk)|*.apk|All Files (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == true)
        {
            Vm.BaseApk = dialog.FileName;
        }
    }

    private async void OnBuildClick(object sender, RoutedEventArgs e)
    {
        if (Vm.HasAnyUnsavedChanges)
        {
            var choice = MessageBox.Show(
                this,
                $"You have {Vm.TotalUnsavedCount} unsaved edit(s) in memory.\n\nSave all changes before building so your latest translations are included?",
                "Unsaved Changes",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);
            if (choice == MessageBoxResult.Cancel) return;
            if (choice == MessageBoxResult.Yes)
            {
                Vm.SaveAllModifiedTables();
            }
        }
        await Vm.RunBuildAsync();
    }
    private async void OnAuditClick(object sender, RoutedEventArgs e) => await Vm.RunAuditAsync();
    private void OnStopBuildClick(object sender, RoutedEventArgs e) => Vm.StopBuild();
    private void OnClearLogClick(object sender, RoutedEventArgs e) => Vm.ClearLog();

    private void OnCopyLogClick(object sender, RoutedEventArgs e)
    {
        var visible = Vm.BuildConsole.GetVisibleText();
        if (!string.IsNullOrEmpty(visible))
        {
            Clipboard.SetText(visible);
            Vm.StatusMessage = "Copied visible build log to clipboard.";
        }
    }

    private void OnExportLogClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export Build Log",
            Filter = "Text File (*.txt)|*.txt|Log File (*.log)|*.log",
            FileName = $"pvz_fusion_build_{DateTime.Now:yyyyMMdd_HHmmss}.log"
        };
        if (dlg.ShowDialog(this) == true)
        {
            Vm.ExportLog(dlg.FileName);
        }
    }

    private void OnReportUntranslatedClick(object sender, RoutedEventArgs e)
    {
        var locale = Vm.SelectedLocale?.Code ?? "en";
        var table = Vm.SelectedTable?.ShortName ?? "N/A";
        var entryKey = Vm.SelectedEntry?.EffectiveDisplayKey ?? "N/A";
        var sourceSnippet = Vm.SelectedEntry?.SourceChinese ?? string.Empty;
        if (sourceSnippet.Length > 200) sourceSnippet = sourceSnippet[..200] + "...";

        var title = Uri.EscapeDataString($"[Untranslated]: ({locale}) Missing text in {table}");
        var url =
            $"https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/issues/new" +
            $"?template=report_untranslated.yml" +
            $"&title={title}" +
            $"&locale={Uri.EscapeDataString(locale)}" +
            $"&table={Uri.EscapeDataString(table)}" +
            $"&entry={Uri.EscapeDataString(entryKey)}" +
            $"&source_text={Uri.EscapeDataString(sourceSnippet)}";
        OpenGitHubUrl(url);
    }

    private void OnSendFeedbackClick(object sender, RoutedEventArgs e)
    {
        var locale = Vm.SelectedLocale?.Code ?? "en";
        var title = Uri.EscapeDataString("[Feedback]: PvZ Fusion Localizer v2.0 — ");
        var url =
            $"https://github.com/Tproplay/Pvz-Fusion-Translation-Lite/issues/new" +
            $"?template=localizer_feedback.yml" +
            $"&title={title}" +
            $"&locale={Uri.EscapeDataString(locale)}";
        OpenGitHubUrl(url);
    }

    private void OpenGitHubUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open browser: {ex.Message}", "Open Link", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnAutoScrollChecked(object sender, RoutedEventArgs e)
    {
        ScrollBuildLogToEnd();
    }

    private void OnBuildLogScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange > 0)
        {
            if (Vm.AutoScrollLog)
            {
                ScrollBuildLogToEnd();
            }
            return;
        }

        if (e.VerticalChange < 0 && e.VerticalOffset + e.ViewportHeight < e.ExtentHeight - 2)
        {
            if (Vm.AutoScrollLog)
            {
                Vm.AutoScrollLog = false;
            }
        }
        else if (e.VerticalChange > 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 2)
        {
            if (!Vm.AutoScrollLog)
            {
                Vm.AutoScrollLog = true;
            }
        }
    }

    private void ScrollBuildLogToEnd()
    {
        if (BuildLogList.Items.Count > 0)
        {
            BuildLogList.ScrollIntoView(BuildLogList.Items[^1]);
        }
    }

    // --- Structured Zen Mode Handlers ---

    private TextBox? _activeZenFieldEditor;
    private bool _isZenNarrowLayout;

    private void OnZenStructuredGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateZenWorkspaceLayout();
    }

    private void UpdateZenWorkspaceLayout()
    {
        if (ZenStructuredGrid == null || ZenFieldsPanel == null || ZenStructuredPreviewPanel == null) return;

        double w = ZenStructuredGrid.ActualWidth > 0 ? ZenStructuredGrid.ActualWidth : ActualWidth;

        if (Vm.IsStructuredZenEntry)
        {
            ZenStructuredPreviewPanel.Visibility = Visibility.Visible;
            ZenStructuredPreviewPanel.MaxHeight = double.PositiveInfinity;
            ZenStructuredSplitter.Visibility = Visibility.Visible;

            bool narrow = w > 0 && w < 1300;
            _isZenNarrowLayout = narrow;

            if (narrow)
            {
                ApplyStackedLayout(editorRatio: 1.4 / 2.4, compact: false);
            }
            else
            {
                double ratio = Math.Clamp(Vm.Settings.ZenFieldsColumnRatio, 0.38, 0.78);
                ApplySideBySideLayout(ratio);
            }
            return;
        }

        // Single-string entry layout
        var mode = ResolveEffectiveSingleLayoutMode();
        if (mode != "EditorOnly")
        {
            _lastNonEditorOnlyLayout = mode;
        }

        if (mode == "EditorOnly")
        {
            ZenFieldsCol.Width = new GridLength(1, GridUnitType.Star);
            ZenFieldsCol.MinWidth = 0;
            ZenStructuredSplitterCol.Width = new GridLength(0);
            ZenStructuredPreviewCol.Width = new GridLength(0);
            ZenStructuredPreviewCol.MinWidth = 0;

            ZenFieldsRow.Height = new GridLength(1, GridUnitType.Star);
            ZenStructuredSplitterRow.Height = new GridLength(0);
            ZenStructuredPreviewRow.Height = new GridLength(0);

            Grid.SetColumn(ZenFieldsPanel, 0);
            Grid.SetRow(ZenFieldsPanel, 0);
            ZenStructuredSplitter.Visibility = Visibility.Collapsed;
            ZenStructuredPreviewPanel.Visibility = Visibility.Collapsed;
            return;
        }

        ZenStructuredPreviewPanel.Visibility = Visibility.Visible;
        ZenStructuredSplitter.Visibility = Visibility.Visible;

        double previewRatio = Math.Clamp(Vm.Settings.ZenSinglePreviewRatio, 0.20, 0.55);
        if (Vm.IsCompactSingleZenEntry)
        {
            // Compact short entry: card sizes to content, preview is a small strip below
            _isZenNarrowLayout = true;
            ZenStructuredPreviewPanel.MaxHeight = 220;
            ApplyStackedLayout(editorRatio: 1.0 - previewRatio, compact: true);
        }
        else if (mode == "Stacked")
        {
            _isZenNarrowLayout = true;
            ZenStructuredPreviewPanel.MaxHeight = double.PositiveInfinity;
            ApplyStackedLayout(editorRatio: 1.0 - previewRatio, compact: false);
        }
        else
        {
            _isZenNarrowLayout = false;
            ZenStructuredPreviewPanel.MaxHeight = double.PositiveInfinity;
            ApplySideBySideLayout(1.0 - previewRatio);
        }
    }

    private void ApplySideBySideLayout(double fieldsRatio)
    {
        ZenFieldsCol.Width = new GridLength(fieldsRatio, GridUnitType.Star);
        ZenFieldsCol.MinWidth = 360;
        ZenStructuredSplitterCol.Width = new GridLength(8);
        ZenStructuredPreviewCol.Width = new GridLength(1.0 - fieldsRatio, GridUnitType.Star);
        ZenStructuredPreviewCol.MinWidth = 260;

        ZenFieldsRow.Height = new GridLength(1, GridUnitType.Star);
        ZenStructuredSplitterRow.Height = new GridLength(0);
        ZenStructuredPreviewRow.Height = new GridLength(0);

        Grid.SetColumn(ZenFieldsPanel, 0);
        Grid.SetRow(ZenFieldsPanel, 0);
        Grid.SetColumn(ZenStructuredSplitter, 1);
        Grid.SetRow(ZenStructuredSplitter, 0);
        ZenStructuredSplitter.Width = 8;
        ZenStructuredSplitter.Height = double.NaN;
        Grid.SetColumn(ZenStructuredPreviewPanel, 2);
        Grid.SetRow(ZenStructuredPreviewPanel, 0);
    }

    private void ApplyStackedLayout(double editorRatio, bool compact)
    {
        ZenFieldsCol.Width = new GridLength(1, GridUnitType.Star);
        ZenFieldsCol.MinWidth = 0;
        ZenStructuredSplitterCol.Width = new GridLength(0);
        ZenStructuredPreviewCol.Width = new GridLength(0);
        ZenStructuredPreviewCol.MinWidth = 0;

        if (compact)
        {
            ZenFieldsRow.Height = GridLength.Auto;
            ZenStructuredSplitterRow.Height = new GridLength(8);
            ZenStructuredPreviewRow.Height = GridLength.Auto;
        }
        else
        {
            ZenFieldsRow.Height = new GridLength(editorRatio, GridUnitType.Star);
            ZenStructuredSplitterRow.Height = new GridLength(8);
            ZenStructuredPreviewRow.Height = new GridLength(1.0 - editorRatio, GridUnitType.Star);
        }

        Grid.SetColumn(ZenFieldsPanel, 0);
        Grid.SetRow(ZenFieldsPanel, 0);
        Grid.SetColumn(ZenStructuredSplitter, 0);
        Grid.SetRow(ZenStructuredSplitter, 1);
        ZenStructuredSplitter.Width = double.NaN;
        ZenStructuredSplitter.Height = 8;
        Grid.SetColumn(ZenStructuredPreviewPanel, 0);
        Grid.SetRow(ZenStructuredPreviewPanel, 2);
    }

    private void OnZenStructuredSplitterDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (Vm.IsStructuredZenEntry)
        {
            if (_isZenNarrowLayout) return;
            double totalW = ZenFieldsCol.ActualWidth + ZenStructuredPreviewCol.ActualWidth;
            if (totalW > 0)
            {
                Vm.SaveZenFieldsColumnRatio(ZenFieldsCol.ActualWidth / totalW);
            }
            return;
        }

        if (ResolveEffectiveSingleLayoutMode() == "EditorOnly" || Vm.IsCompactSingleZenEntry) return;
        if (_isZenNarrowLayout)
        {
            double totalH = ZenFieldsRow.ActualHeight + ZenStructuredPreviewRow.ActualHeight;
            if (totalH > 0)
            {
                Vm.SaveZenSinglePreviewRatio(ZenStructuredPreviewRow.ActualHeight / totalH);
            }
        }
        else
        {
            double totalW = ZenFieldsCol.ActualWidth + ZenStructuredPreviewCol.ActualWidth;
            if (totalW > 0)
            {
                Vm.SaveZenSinglePreviewRatio(ZenStructuredPreviewCol.ActualWidth / totalW);
            }
        }
    }

    private void OnZenSingleLayoutClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.ToggleButton btn && btn.Tag is string mode)
        {
            Vm.ZenSingleLayoutMode = mode;
            SyncZenTagModeButtons();
            UpdateZenWorkspaceLayout();
        }
    }

    private void ToggleSingleZenPreview()
    {
        var cur = ResolveEffectiveSingleLayoutMode();
        Vm.ZenSingleLayoutMode = cur == "EditorOnly" ? _lastNonEditorOnlyLayout : "EditorOnly";
        SyncZenTagModeButtons();
        UpdateZenWorkspaceLayout();
    }

    private void OnZenFontToggleClick(object sender, RoutedEventArgs e)
    {
        Vm.ZenEditorFont = Vm.IsZenEditorMono ? "Proportional" : "Mono";
    }

    private void FocusActiveOrFirstZenEditor()
    {
        if (_activeZenFieldEditor != null && _activeZenFieldEditor.IsVisible)
        {
            _activeZenFieldEditor.Focus();
            return;
        }
        var first = FindVisualChildren<TextBox>(ZenFieldsItemsControl)
            .FirstOrDefault(tb => tb.Tag is string && tb.Name != "ZenFindTextBox");
        if (first != null)
        {
            _activeZenFieldEditor = first;
            first.Focus();
        }
    }

    private void OnZenFieldEditorSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (!Vm.IsZenMode || !Vm.ZenFollowCaret) return;
        if (sender is not TextBox tb || tb.DataContext is not PvzFusionLocalizer.Models.ZenFieldCard card) return;
        _pendingFollowCaretEditor = tb;
        _pendingFollowCaretCard = card;
        _followCaretDebounce?.Stop();
        _followCaretDebounce?.Start();
    }

    private void ApplyFollowCaretHighlight()
    {
        var tb = _pendingFollowCaretEditor;
        var card = _pendingFollowCaretCard;
        if (tb == null || card == null || !Vm.ZenFollowCaret) return;

        int matchedIdx = ParagraphMatcher.MatchParagraphIndex(tb.Text, tb.CaretIndex, card.EnglishText);
        card.HighlightedParagraphIndex = matchedIdx;

        // Scroll the matching EN paragraph into view only if it's outside the viewport — never steal focus
        if (matchedIdx < 0 || !card.IsSingleFieldEntry) return;
        var container = FindVisualAncestor<Border>(tb);
        if (container == null) return;

        var enHost = FindVisualChildren<StackPanel>(container)
            .FirstOrDefault(sp => sp.Tag as string == "ENRefBlocks");
        if (enHost != null && matchedIdx < enHost.Children.Count && enHost.Children[matchedIdx] is Border targetBorder)
        {
            if (IsBorderOutsideScrollViewer(targetBorder, ZenFieldsScrollViewer))
            {
                targetBorder.BringIntoView();
            }
        }
    }

    private static bool IsBorderOutsideScrollViewer(FrameworkElement elem, ScrollViewer sv)
    {
        if (sv == null || !elem.IsLoaded) return false;
        try
        {
            var pt = elem.TransformToAncestor(sv).Transform(new Point(0, 0));
            return pt.Y < 0 || pt.Y + elem.ActualHeight > sv.ViewportHeight;
        }
        catch
        {
            return false;
        }
    }

    private static T? FindVisualAncestor<T>(DependencyObject? child) where T : DependencyObject
    {
        var cur = child;
        while (cur != null)
        {
            if (cur is T typed) return typed;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    // --- In-Entry Find Bar (Ctrl+F in Zen Mode) ---

    private void ResolveActiveFindControls()
    {
        DependencyObject scope = _activeZenFieldEditor != null
            ? (DependencyObject?)FindVisualAncestor<Border>(_activeZenFieldEditor) ?? ZenFieldsItemsControl
            : ZenFieldsItemsControl;
        _activeFindBar = FindVisualChildren<Border>(scope).FirstOrDefault(b => b.Name == "ZenInEntryFindBar");
        if (_activeFindBar == null) return;
        _activeFindTextBox = FindVisualChildren<TextBox>(_activeFindBar).FirstOrDefault(t => t.Name == "ZenFindTextBox");
        _activeFindCountText = FindVisualChildren<TextBlock>(_activeFindBar).FirstOrDefault(t => t.Name == "ZenFindCountText");
        _activeFindIncludeEnCheck = FindVisualChildren<CheckBox>(_activeFindBar).FirstOrDefault(c => c.Name == "ZenFindIncludeEnCheck");
    }

    private void OpenZenFindBar()
    {
        ResolveActiveFindControls();
        if (_activeFindBar == null || _activeFindTextBox == null) return;
        _activeFindBar.Visibility = Visibility.Visible;
        _activeFindTextBox.Focus();
        _activeFindTextBox.SelectAll();
        RunZenFind(jumpToMatch: false);
    }

    private void CloseZenFindBar(bool returnFocus)
    {
        if (_activeFindBar != null)
        {
            _activeFindBar.Visibility = Visibility.Collapsed;
        }
        _zenFindMatches.Clear();
        _zenFindMatchIndex = -1;
        if (_activeFindCountText != null) _activeFindCountText.Text = string.Empty;
        if (returnFocus) FocusActiveOrFirstZenEditor();
    }

    private void RunZenFind(bool jumpToMatch)
    {
        _zenFindMatches.Clear();
        _zenFindMatchIndex = -1;

        var query = _activeFindTextBox?.Text ?? string.Empty;
        if (string.IsNullOrEmpty(query))
        {
            if (_activeFindCountText != null) _activeFindCountText.Text = string.Empty;
            return;
        }

        var tb = _activeZenFieldEditor;
        var text = tb?.Text ?? string.Empty;
        int idx = 0;
        while ((idx = text.IndexOf(query, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            _zenFindMatches.Add((idx, query.Length));
            idx += Math.Max(1, query.Length);
        }

        bool includeEn = _activeFindIncludeEnCheck?.IsChecked == true;
        int enMatches = 0;
        if (includeEn && tb?.DataContext is PvzFusionLocalizer.Models.ZenFieldCard card && !string.IsNullOrEmpty(card.EnglishText))
        {
            int eIdx = 0;
            while ((eIdx = card.EnglishText.IndexOf(query, eIdx, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                enMatches++;
                eIdx += Math.Max(1, query.Length);
            }
        }

        if (_zenFindMatches.Count == 0)
        {
            if (_activeFindCountText != null)
            {
                _activeFindCountText.Text = enMatches > 0 ? $"0 target · {enMatches} EN" : "No matches";
            }
            return;
        }

        _zenFindMatchIndex = 0;
        UpdateFindCountLabel(enMatches);
        if (jumpToMatch) SelectCurrentZenFindMatch();
    }

    private void UpdateFindCountLabel(int enMatches = 0)
    {
        if (_activeFindCountText == null) return;
        string baseText = _zenFindMatches.Count == 0
            ? "No matches"
            : $"{_zenFindMatchIndex + 1} of {_zenFindMatches.Count}";
        _activeFindCountText.Text = enMatches > 0 ? $"{baseText} (+{enMatches} EN)" : baseText;
    }

    private void StepZenFind(int delta)
    {
        if (_zenFindMatches.Count == 0)
        {
            RunZenFind(jumpToMatch: true);
            return;
        }
        _zenFindMatchIndex = (_zenFindMatchIndex + delta + _zenFindMatches.Count) % _zenFindMatches.Count;
        UpdateFindCountLabel();
        SelectCurrentZenFindMatch();
    }

    private void SelectCurrentZenFindMatch()
    {
        var tb = _activeZenFieldEditor;
        if (tb == null || _zenFindMatchIndex < 0 || _zenFindMatchIndex >= _zenFindMatches.Count) return;
        var (start, len) = _zenFindMatches[_zenFindMatchIndex];
        tb.Select(start, len);
        int line = tb.GetLineIndexFromCharacterIndex(start);
        if (line >= 0) tb.ScrollToLine(line);
        tb.BringIntoView();
    }

    private void OnZenFindTextChanged(object sender, TextChangedEventArgs e)
    {
        ResolveActiveFindControls();
        RunZenFind(jumpToMatch: true);
    }

    private void OnZenFindOptionChanged(object sender, RoutedEventArgs e)
    {
        ResolveActiveFindControls();
        RunZenFind(jumpToMatch: false);
    }

    private void OnZenFindTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            StepZenFind(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseZenFindBar(returnFocus: true);
            e.Handled = true;
        }
    }

    private void OnZenFindNextClick(object sender, RoutedEventArgs e) => StepZenFind(1);
    private void OnZenFindPrevClick(object sender, RoutedEventArgs e) => StepZenFind(-1);
    private void OnZenFindCloseClick(object sender, RoutedEventArgs e) => CloseZenFindBar(returnFocus: true);

    private void OnZenTagModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.ToggleButton btn && btn.Tag is string mode)
        {
            Vm.ZenTagDisplayMode = mode;
            SyncZenTagModeButtons();
        }
    }

    private void OnZenShowSourceClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.ToggleButton btn && btn.Tag is string val)
        {
            Vm.ZenShowSourceByDefault = string.Equals(val, "Show", StringComparison.OrdinalIgnoreCase);
            SyncZenTagModeButtons();
        }
    }

    private async void OnZenFieldCopyZhClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not PvzFusionLocalizer.Models.ZenFieldCard card)
        {
            return;
        }
        if (string.IsNullOrEmpty(card.SourceText)) return;
        try
        {
            Clipboard.SetText(card.SourceText);
            card.IsSourceCopied = true;
            await Task.Delay(1400);
            card.IsSourceCopied = false;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Clipboard temporarily locked by another process
        }
    }

    private void OnZenFieldToggleZhClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is PvzFusionLocalizer.Models.ZenFieldCard card)
        {
            Vm.ToggleZenFieldSourceExpanded(card);
        }
    }

    private void OnZenFieldSourceStripClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is PvzFusionLocalizer.Models.ZenFieldCard card)
        {
            Vm.ToggleZenFieldSourceExpanded(card);
            e.Handled = true;
        }
    }

    private void OpenZenJumpInput()
    {
        ZenJumpTriggerBtn.Visibility = Visibility.Collapsed;
        ZenJumpInputBox.Text = Vm.ZenEntryNumber > 0 ? Vm.ZenEntryNumber.ToString() : string.Empty;
        ZenJumpInputBox.Visibility = Visibility.Visible;
        ZenJumpInputBox.Focus();
        ZenJumpInputBox.SelectAll();
    }

    private void CloseZenJumpInput(bool commit)
    {
        if (commit && int.TryParse(ZenJumpInputBox.Text.Trim(), out int num))
        {
            Vm.JumpToEntryNumber(num);
        }
        ZenJumpInputBox.Visibility = Visibility.Collapsed;
        ZenJumpTriggerBtn.Visibility = Visibility.Visible;
    }

    private void OnZenJumpTriggerClick(object sender, RoutedEventArgs e) => OpenZenJumpInput();

    private void OnZenJumpInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CloseZenJumpInput(commit: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseZenJumpInput(commit: false);
            e.Handled = true;
        }
    }

    private void OnZenJumpInputLostFocus(object sender, RoutedEventArgs e)
    {
        if (ZenJumpInputBox.IsVisible)
        {
            CloseZenJumpInput(commit: false);
        }
    }

    private void OnZenFieldEditorGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb && tb.DataContext is PvzFusionLocalizer.Models.ZenFieldCard card)
        {
            _activeZenFieldEditor = tb;
            _activeTagEditor = tb;
            Vm.ZenActiveFieldName = card.FieldName;
            Vm.UndoService.EnsureInitialized(Vm.SelectedEntry, tb.CaretIndex, card.FieldName);
        }
    }

    private void OnZenFieldEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isApplyingUndoRedo || sender is not TextBox tb || tb.DataContext is not PvzFusionLocalizer.Models.ZenFieldCard card || Vm.SelectedEntry == null)
        {
            return;
        }
        Vm.UndoService.RecordEdit(Vm.SelectedEntry, Vm.SelectedEntry.TargetText, tb.CaretIndex, fieldName: card.FieldName);
    }

    private void OnZenFieldEditorPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is TextBox tb && tb.DataContext is PvzFusionLocalizer.Models.ZenFieldCard card && Vm.SelectedEntry != null)
        {
            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.Control && e.Key == Key.Z)
            {
                if (Vm.UndoService.TryUndo(Vm.SelectedEntry, out var undoText, out var undoCaret, out var undoField))
                {
                    ApplyStructuredUndoRedo(undoText, undoCaret, undoField);
                }
                e.Handled = true;
                return;
            }
            if ((mods == ModifierKeys.Control && e.Key == Key.Y)
                || (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z))
            {
                if (Vm.UndoService.TryRedo(Vm.SelectedEntry, out var redoText, out var redoCaret, out var redoField))
                {
                    ApplyStructuredUndoRedo(redoText, redoCaret, redoField);
                }
                e.Handled = true;
                return;
            }
        }

        OnEditorPreviewKeyDown(sender, e);
    }

    private void ApplyStructuredUndoRedo(string targetText, int caretIndex, string fieldName)
    {
        if (Vm.SelectedEntry == null) return;
        _isApplyingUndoRedo = true;
        try
        {
            Vm.SelectedEntry.TargetText = targetText;
            Vm.SyncZenFieldsFromEntry();
            if (!string.IsNullOrEmpty(fieldName))
            {
                FocusZenFieldEditor(fieldName, caretIndex);
            }
        }
        finally
        {
            _isApplyingUndoRedo = false;
        }
    }

    private void FocusZenFieldEditor(string fieldName, int? caretIndex = null)
    {
        Vm.ZenActiveFieldName = fieldName;
        Dispatcher.BeginInvoke(() =>
        {
            foreach (var tb in FindVisualChildren<TextBox>(ZenFieldsItemsControl))
            {
                if (tb.Tag is string tag && tag.Equals(fieldName, StringComparison.OrdinalIgnoreCase))
                {
                    tb.Focus();
                    tb.BringIntoView();
                    if (caretIndex.HasValue)
                    {
                        tb.CaretIndex = Math.Clamp(caretIndex.Value, 0, tb.Text.Length);
                    }
                    _activeZenFieldEditor = tb;
                    break;
                }
            }
        });
    }

    private void OnPreviewRegionClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string fieldName)
        {
            FocusZenFieldEditor(fieldName);
            e.Handled = true;
        }
    }

    private void OnZenFieldCopyEnglishClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is PvzFusionLocalizer.Models.ZenFieldCard card)
        {
            Vm.CopyZenFieldFromEnglish(card);
            FocusZenFieldEditor(card.FieldName, card.TargetText.Length);
        }
    }

    private void OnZenFieldRevertClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is PvzFusionLocalizer.Models.ZenFieldCard card)
        {
            Vm.RevertZenField(card);
            FocusZenFieldEditor(card.FieldName, card.TargetText.Length);
        }
    }

    private void OnZenFieldTagQuickFixClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is PvzFusionLocalizer.Models.ZenFieldCard card)
        {
            Vm.ApplyZenFieldTagQuickFix(card);
            FocusZenFieldEditor(card.FieldName);
        }
    }

    private void WrapActiveZenFieldSelection(string openTag, string closeTag)
    {
        var tb = _activeZenFieldEditor;
        if (tb == null || tb.DataContext is not PvzFusionLocalizer.Models.ZenFieldCard card || Vm.SelectedEntry == null || Vm.SelectedEntry.IsProtected)
        {
            return;
        }

        Vm.UndoService.EnsureInitialized(Vm.SelectedEntry, tb.CaretIndex, card.FieldName);
        int start = tb.SelectionStart;
        int len = tb.SelectionLength;
        string selected = len > 0 ? tb.SelectedText : string.Empty;
        string replacement = $"{openTag}{selected}{closeTag}";

        using (tb.DeclareChangeBlock())
        {
            tb.Select(start, len);
            tb.SelectedText = replacement;
        }
        int newCaret = len > 0 ? start + replacement.Length : start + openTag.Length;
        tb.CaretIndex = Math.Clamp(newCaret, 0, tb.Text.Length);
        tb.Focus();
        Vm.UndoService.RecordEdit(Vm.SelectedEntry, Vm.SelectedEntry.TargetText, tb.CaretIndex, forceNewStep: true, fieldName: card.FieldName);
    }

    private void OnZenFormatBoldClick(object sender, RoutedEventArgs e) => WrapActiveZenFieldSelection("<b>", "</b>");
    private void OnZenFormatItalicClick(object sender, RoutedEventArgs e) => WrapActiveZenFieldSelection("<i>", "</i>");
    private void OnZenFormatSizeClick(object sender, RoutedEventArgs e) => WrapActiveZenFieldSelection("<size=36>", "</size>");

    private void OnZenFormatColorClick(object sender, RoutedEventArgs e)
    {
        var tb = _activeZenFieldEditor;
        if (tb == null || Vm.SelectedEntry == null || Vm.SelectedEntry.IsProtected) return;
        var existingTag = TextBoxLintSquiggles.FindColorTagAtIndex(tb, tb.CaretIndex);
        UnityColorPickerPopup.OpenForTextBox(tb, existingTag, sender as UIElement ?? tb);
    }

    private void OnZenOverflowFieldClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string fieldName)
        {
            FocusZenFieldEditor(fieldName);
        }
    }

    private void OnZenPreviewBlockSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Overflow is now measured synchronously against the English baseline in MainViewModel.EvaluateZenFieldOverflow.
    }

    // --- Name Audit Findings & Term Hint Chips ---

    private async void OnBrowseAuditReportClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Name Audit JSON Report",
            Filter = "JSON Reports (*.json)|*.json|All Files (*.*)|*.*"
        };
        if (!string.IsNullOrEmpty(Vm.RepoRoot))
        {
            var reportsDir = Path.Combine(Vm.RepoRoot, "reports");
            if (Directory.Exists(reportsDir)) dlg.InitialDirectory = reportsDir;
        }
        if (dlg.ShowDialog(this) == true)
        {
            await Vm.LoadNameAuditReportAsync(dlg.FileName);
        }
    }

    private async void OnReloadAuditReportClick(object sender, RoutedEventArgs e)
    {
        await Vm.LoadNameAuditReportAsync();
    }

    private async void OnRunAuditClick(object sender, RoutedEventArgs e)
    {
        await Vm.RunNameAuditAsync();
    }

    private void OnCancelAuditClick(object sender, RoutedEventArgs e)
    {
        Vm.CancelNameAudit();
    }

    private void OnJumpAuditFindingClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is NameAuditFindingItem item)
        {
            if (Vm.JumpToAuditFinding(item))
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (Vm.IsZenMode) FocusActiveOrFirstZenEditor();
                    else if (TargetEditorBox.IsVisible) TargetEditorBox.Focus();
                });
            }
        }
    }

    private void OnApplyAuditFixClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is NameAuditFindingItem item)
        {
            Vm.ApplyNameAuditFix(item);
        }
    }

    private void OnBatchFixAuditTableClick(object sender, RoutedEventArgs e)
    {
        var preview = Vm.PrepareHighConfidenceBatchForCurrentTable();
        if (preview.Count == 0)
        {
            var note = preview.SkippedStale > 0
                ? $"No fresh fixes available ({preview.SkippedStale} skipped as stale — reload/re-run audit)."
                : "No fixable high-confidence findings in the current table.";
            Vm.StatusMessage = note;
            return;
        }

        var msg = $"Apply {preview.Count:N0} safe high-confidence fix(es) in \"{Vm.SelectedTable?.ShortName}\"?";
        if (preview.SkippedStale > 0)
        {
            msg += $"\n({preview.SkippedStale:N0} stale finding(s) will be skipped.)";
        }
        if (preview.Samples.Count > 0)
        {
            msg += "\n\nSamples:\n" + string.Join("\n", preview.Samples);
        }

        if (ConfirmDialog.ConfirmDestructive(this, "Batch Fix High-Confidence Findings", msg, $"Apply {preview.Count:N0} Fixes"))
        {
            Vm.CommitHighConfidenceBatch(preview);
        }
    }

    private void OnRevertAuditBatchClick(object sender, RoutedEventArgs e)
    {
        Vm.RevertLastAuditBatch();
    }

    private async void OnIgnoreAuditFindingClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is NameAuditFindingItem item)
        {
            await Vm.IgnoreNameAuditFindingAsync(item, "Accepted via workbench");
        }
    }

    private void OnTermHintChipClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string canonical || string.IsNullOrEmpty(canonical))
        {
            return;
        }
        if (Vm.SelectedEntry == null || Vm.SelectedEntry.IsProtected) return;

        TextBox? box = null;
        if (Vm.IsZenMode && _activeZenFieldEditor != null && _activeZenFieldEditor.IsVisible)
            box = _activeZenFieldEditor;
        else if (_activeTagEditor != null && _activeTagEditor.IsVisible)
            box = _activeTagEditor;
        else if (TargetEditorBox.IsVisible)
            box = TargetEditorBox;

        if (box == null) return;

        Vm.UndoService.EnsureInitialized(Vm.SelectedEntry, box.CaretIndex);
        int start = box.SelectionStart;
        int len = box.SelectionLength;
        using (box.DeclareChangeBlock())
        {
            box.Select(start, len);
            box.SelectedText = canonical;
        }
        box.CaretIndex = Math.Clamp(start + canonical.Length, 0, box.Text.Length);
        box.Focus();
        Vm.UndoService.RecordEdit(Vm.SelectedEntry, Vm.SelectedEntry.TargetText, box.CaretIndex, forceNewStep: true);
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) yield return typed;
            foreach (var grandChild in FindVisualChildren<T>(child))
            {
                yield return grandChild;
            }
        }
    }
}
