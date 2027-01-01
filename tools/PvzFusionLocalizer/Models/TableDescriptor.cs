using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PvzFusionLocalizer.Models;

public enum TableKind
{
    FlatDict,
    RegexDict,
    AlmanacPlants,
    AlmanacZombies,
    TravelBuffs,
    DetailStrings,
    RuntimeText,
    PlainText
}

public sealed class TableDescriptor : INotifyPropertyChanged
{
    private int _totalCount;
    private int _translatedCount;
    private int _warningCount;
    private int _modifiedCount;

    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string ShortName { get; init; }
    public required string Category { get; init; }
    public required string RelativePath { get; init; }
    public required TableKind Kind { get; init; }
    public string? DumpRelativePath { get; init; }
    public string Description { get; init; } = string.Empty;

    public int TotalCount
    {
        get => _totalCount;
        set
        {
            if (_totalCount == value) return;
            _totalCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(UntranslatedCount));
            OnPropertyChanged(nameof(IsComplete));
            OnPropertyChanged(nameof(IsIncomplete));
            OnPropertyChanged(nameof(ProgressPercent));
            OnPropertyChanged(nameof(ProgressLabel));
            OnPropertyChanged(nameof(ShortProgressLabel));
        }
    }

    public int TranslatedCount
    {
        get => _translatedCount;
        set
        {
            if (_translatedCount == value) return;
            _translatedCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(UntranslatedCount));
            OnPropertyChanged(nameof(IsComplete));
            OnPropertyChanged(nameof(IsIncomplete));
            OnPropertyChanged(nameof(ProgressPercent));
            OnPropertyChanged(nameof(ProgressLabel));
            OnPropertyChanged(nameof(ShortProgressLabel));
        }
    }

    public int WarningCount
    {
        get => _warningCount;
        set
        {
            if (_warningCount == value) return;
            _warningCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasWarnings));
        }
    }

    public int ModifiedCount
    {
        get => _modifiedCount;
        set
        {
            if (_modifiedCount == value) return;
            _modifiedCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasUnsaved));
        }
    }

    public int UntranslatedCount => Math.Max(0, TotalCount - TranslatedCount);
    public bool IsComplete => UntranslatedCount == 0;
    public bool IsIncomplete => UntranslatedCount > 0;
    public double ProgressPercent
    {
        get
        {
            if (TotalCount == 0 || TranslatedCount >= TotalCount) return 100.0;
            return Math.Min(99.9, Math.Round(100.0 * TranslatedCount / TotalCount, 1));
        }
    }
    public string ProgressLabel => TotalCount == 0 ? "0 / 0" : $"{TranslatedCount:N0} / {TotalCount:N0} ({ProgressPercent:0.#}%)";
    public string ShortProgressLabel => TotalCount == 0 ? "100%" : $"{ProgressPercent:0.#}%";
    public bool HasWarnings => WarningCount > 0;
    public bool HasUnsaved => ModifiedCount > 0;
    public bool SupportsAddEntry => Kind is TableKind.FlatDict or TableKind.RegexDict;
    public bool ShowCategoryTag => !string.Equals(Category, "Strings", StringComparison.OrdinalIgnoreCase);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
