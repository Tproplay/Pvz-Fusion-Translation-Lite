using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PvzFusionLocalizer.ViewModels;

namespace PvzFusionLocalizer.Views;

public partial class MainWindow : Window
{
    private MainViewModel Vm => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }

    private void OnBrowseRepoClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Select PvZ Fusion Translation Repository Root" };
        if (dialog.ShowDialog(this) == true)
        {
            Vm.LoadRepository(dialog.FolderName);
        }
    }

    private void OnNewLocaleClick(object sender, RoutedEventArgs e)
    {
        var dlg = new NewLocaleDialog { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                Vm.CreateNewLocale(dlg.LocaleCode, dlg.LanguageName, dlg.LanguageName, dlg.SeedFromEnglish);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Failed to Create Locale", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OnSaveCommand(object sender, ExecutedRoutedEventArgs e) => Vm.SaveCurrentTable();

    private void OnSaveClick(object sender, RoutedEventArgs e) => Vm.SaveCurrentTable();

    private void OnCopyEnglishClick(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedEntry != null)
        {
            Vm.SelectedEntry.TargetText = Vm.SelectedEntry.EnglishReference;
        }
    }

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
        if (string.IsNullOrEmpty(Vm.SelectedTexture))
        {
            MessageBox.Show(this, "Select a texture from the list first.", "No Texture Selected");
            return;
        }
        var dialog = new OpenFileDialog
        {
            Title = $"Replace {Vm.SelectedTexture}",
            Filter = "Image Files (*.png;*.jpg)|*.png;*.jpg"
        };
        if (dialog.ShowDialog(this) == true)
        {
            Vm.ReplaceSelectedTexture(dialog.FileName);
        }
    }

    private async void OnBuildClick(object sender, RoutedEventArgs e) => await Vm.RunBuildAsync();

    private async void OnAuditClick(object sender, RoutedEventArgs e) => await Vm.RunAuditAsync();

    private void OnStopBuildClick(object sender, RoutedEventArgs e) => Vm.StopBuild();

    private void OnClearLogClick(object sender, RoutedEventArgs e) => Vm.ClearLog();

    private void OnBuildLogTextChanged(object sender, TextChangedEventArgs e) => BuildLogBox.ScrollToEnd();
}
