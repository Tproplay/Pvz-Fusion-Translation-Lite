using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using PvzFusionLocalizer.Helpers;

namespace PvzFusionLocalizer.Views;

public enum DiskConflictChoice
{
    KeepLocal,
    KeepDisk
}

public sealed class ExternalKeyConflict : INotifyPropertyChanged
{
    private DiskConflictChoice _choice = DiskConflictChoice.KeepDisk;
    private bool _showDiff;

    public required string Key { get; init; }
    public required string BaseValue { get; init; }
    public required string LocalValue { get; init; }
    public required string DiskValue { get; init; }

    public DiskConflictChoice Choice
    {
        get => _choice;
        set
        {
            if (_choice == value) return;
            _choice = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ChoiceLabel));
        }
    }

    public string ChoiceLabel => _choice == DiskConflictChoice.KeepLocal ? "Keep Local" : "Keep Disk";

    public bool ShowDiff
    {
        get => _showDiff;
        set
        {
            if (_showDiff == value) return;
            _showDiff = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public partial class DiskConflictDialog : Window
{
    private readonly IReadOnlyList<ExternalKeyConflict> _conflicts;

    public DiskConflictDialog(string tablePath, IReadOnlyList<ExternalKeyConflict> conflicts, bool isDarkTheme)
    {
        InitializeComponent();
        _conflicts = conflicts;
        SubtitleText.Text = $"{conflicts.Count} key(s) in '{tablePath}' were modified both locally and externally on disk. Choose which version to keep for each key:";
        ConflictsItemsControl.ItemsSource = _conflicts;
        SourceInitialized += (_, _) => WindowChromeHelper.ApplyWindowTheme(this, isDarkTheme);
    }

    private void OnKeepLocalClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ExternalKeyConflict c) c.Choice = DiskConflictChoice.KeepLocal;
    }

    private void OnKeepDiskClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ExternalKeyConflict c) c.Choice = DiskConflictChoice.KeepDisk;
    }

    private void OnKeepAllLocalClick(object sender, RoutedEventArgs e)
    {
        foreach (var c in _conflicts) c.Choice = DiskConflictChoice.KeepLocal;
    }

    private void OnKeepAllDiskClick(object sender, RoutedEventArgs e)
    {
        foreach (var c in _conflicts) c.Choice = DiskConflictChoice.KeepDisk;
    }

    private void OnApplyClick(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
