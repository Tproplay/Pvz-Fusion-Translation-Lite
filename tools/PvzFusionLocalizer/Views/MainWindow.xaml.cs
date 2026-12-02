using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Models;
using PvzFusionLocalizer.ViewModels;

namespace PvzFusionLocalizer.Views;

public partial class MainWindow : Window
{
    private MainViewModel Vm => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        var vm = new MainViewModel();
        DataContext = vm;

        if (vm.IsLightTheme && Application.Current is App app)
        {
            app.ApplyTheme(true);
        }

        SourceInitialized += (_, _) =>
        {
            WindowChromeHelper.ApplyWindowTheme(this, !vm.IsLightTheme);
        };

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedEntry) && vm.SelectedEntry != null)
            {
                EntriesGrid.ScrollIntoView(vm.SelectedEntry);
            }
        };
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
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

        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            Vm.SaveAllModifiedTables();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.F)
        {
            Vm.ActiveSection = "Editor";
            EntrySearchBox.Focus();
            EntrySearchBox.SelectAll();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.H)
        {
            Vm.ActiveSection = "Editor";
            Vm.IsFindReplaceOpen = !Vm.IsFindReplaceOpen;
            if (Vm.IsFindReplaceOpen)
            {
                Dispatcher.BeginInvoke(() => { FindBox.Focus(); FindBox.SelectAll(); });
            }
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.G)
        {
            Vm.ActiveSection = "Editor";
            Vm.IsGlossaryOpen = !Vm.IsGlossaryOpen;
            if (Vm.IsGlossaryOpen)
            {
                Dispatcher.BeginInvoke(() => { GlossarySearchBox.Focus(); GlossarySearchBox.SelectAll(); });
            }
            e.Handled = true;
        }
        else if ((mods == ModifierKeys.Alt && (e.Key == Key.Down || e.SystemKey == Key.Down)) || e.Key == Key.F3)
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.SelectNextUntranslated();
                e.Handled = true;
            }
        }
        else if (mods == ModifierKeys.Alt && (e.Key == Key.W || e.SystemKey == Key.W))
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.SelectNextWarning();
                e.Handled = true;
            }
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.E)
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.CopyEnglishToSelected();
                e.Handled = true;
            }
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.C)
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.CopySourceToSelected();
                e.Handled = true;
            }
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.R)
        {
            if (Vm.ActiveSection == "Editor")
            {
                Vm.RevertSelectedEntry();
                e.Handled = true;
            }
        }
    }

    // --- Header & Navigation ---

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
    private void OnToggleThemeClick(object sender, RoutedEventArgs e) => Vm.IsLightTheme = !Vm.IsLightTheme;
    private void OnGoToEditorClick(object sender, RoutedEventArgs e) => Vm.ActiveSection = "Editor";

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

    private void OnGlobalSearchResultActivate(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox { SelectedItem: GlobalSearchResult result })
        {
            Vm.OpenTableInEditor(result.Table, selectKey: result.Key);
        }
    }

    private void OnSaveManifestClick(object sender, RoutedEventArgs e) => Vm.SaveLocaleManifest();

    // --- Editor Actions & Glossary ---

    private void OnNextUntranslatedClick(object sender, RoutedEventArgs e) => Vm.SelectNextUntranslated();
    private void OnNextWarningClick(object sender, RoutedEventArgs e) => Vm.SelectNextWarning();
    private void OnToggleGlossaryClick(object sender, RoutedEventArgs e) => Vm.IsGlossaryOpen = !Vm.IsGlossaryOpen;

    private void OnToggleFindReplaceClick(object sender, RoutedEventArgs e)
    {
        Vm.IsFindReplaceOpen = !Vm.IsFindReplaceOpen;
        if (Vm.IsFindReplaceOpen)
        {
            Dispatcher.BeginInvoke(() => { FindBox.Focus(); FindBox.SelectAll(); });
        }
    }

    private void OnReplaceSelectedClick(object sender, RoutedEventArgs e)
    {
        try { Vm.ReplaceInSelected(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Replace Error", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void OnReplaceAllClick(object sender, RoutedEventArgs e)
    {
        try { Vm.ReplaceAllInFiltered(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Replace Error", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void OnAddEntryClick(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedTable == null) return;
        var dlg = new AddEntryDialog(Vm.SelectedTable.ShortName, Vm.IsRegexTableSelected) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            Vm.AddCustomEntry(dlg.EntryKey, dlg.EnglishReference, dlg.TargetText);
        }
    }

    private void OnCopyEnglishClick(object sender, RoutedEventArgs e) => Vm.CopyEnglishToSelected();
    private void OnCopySourceClick(object sender, RoutedEventArgs e) => Vm.CopySourceToSelected();
    private void OnRevertEntryClick(object sender, RoutedEventArgs e) => Vm.RevertSelectedEntry();

    private void OnRevertTableClick(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedTable == null || !Vm.SelectedTable.HasUnsaved) return;
        var confirm = MessageBox.Show(this,
            $"Revert all unsaved edits in '{Vm.SelectedTable.ShortName}'?",
            "Revert Table", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm == MessageBoxResult.Yes)
        {
            Vm.RevertCurrentTable();
        }
    }

    private void OnFillEmptyClick(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(this,
            "Copy English reference text into all currently visible empty rows? (Protected keys are skipped.)",
            "Fill Empty Rows", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm == MessageBoxResult.Yes)
        {
            Vm.FillEmptyVisibleFromEnglish();
        }
    }

    private void OnTrimWhitespaceClick(object sender, RoutedEventArgs e) => Vm.TrimVisibleWhitespace();

    private void OnExportCsvClick(object sender, RoutedEventArgs e)
    {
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

        string current = TargetEditorBox.Text ?? string.Empty;
        int selStart = TargetEditorBox.SelectionStart;
        int selLen = TargetEditorBox.SelectionLength;
        if (selStart < 0 || selStart > current.Length) selStart = current.Length;
        if (selLen < 0 || selStart + selLen > current.Length) selLen = 0;

        string updated = current.Remove(selStart, selLen).Insert(selStart, textToInsert);
        Vm.SelectedEntry.TargetText = updated;
        TargetEditorBox.Focus();
        TargetEditorBox.CaretIndex = selStart + textToInsert.Length;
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
        if (Vm.SelectedTextureItem == null || !Vm.SelectedTextureItem.IsCustomized) return;
        var confirm = MessageBox.Show(this,
            $"Delete custom override for '{Vm.SelectedTextureItem.RelativePath}' and revert to English fallback?",
            "Reset Texture Override", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm == MessageBoxResult.Yes)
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
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
                return;
            }
        }
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTargetTextureDrop(object sender, DragEventArgs e)
    {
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

    private async void OnBuildClick(object sender, RoutedEventArgs e) => await Vm.RunBuildAsync();
    private async void OnAuditClick(object sender, RoutedEventArgs e) => await Vm.RunAuditAsync();
    private void OnStopBuildClick(object sender, RoutedEventArgs e) => Vm.StopBuild();
    private void OnClearLogClick(object sender, RoutedEventArgs e) => Vm.ClearLog();

    private void OnCopyLogClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(Vm.BuildLog))
        {
            Clipboard.SetText(Vm.BuildLog);
            Vm.StatusMessage = "Copied build log to clipboard.";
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

    private void OnBuildLogTextChanged(object sender, TextChangedEventArgs e)
    {
        if (Vm.AutoScrollLog)
        {
            BuildLogBox.ScrollToEnd();
        }
    }
}
