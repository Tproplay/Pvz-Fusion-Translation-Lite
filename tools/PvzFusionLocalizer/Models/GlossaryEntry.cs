using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PvzFusionLocalizer.Models;

public sealed class GlossaryEntry : INotifyPropertyChanged
{
    private string _targetName = string.Empty;

    public required string Category { get; init; } // "Plant", "Zombie", or "Extra"
    public required string SourceChinese { get; init; }
    public required string EnglishReference { get; init; }
    public string EntityId { get; init; } = string.Empty;
    public bool IsIgnored { get; init; }
    public string AliasesSummary { get; init; } = string.Empty;

    public string TargetName
    {
        get => _targetName;
        set
        {
            if (_targetName == value) return;
            _targetName = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(InsertText));
            OnPropertyChanged(nameof(IsLocalized));
            OnPropertyChanged(nameof(BadgeText));
        }
    }

    public bool IsLocalized => !string.IsNullOrWhiteSpace(_targetName);

    public string InsertText =>
        !string.IsNullOrWhiteSpace(_targetName)
            ? _targetName
            : (!string.IsNullOrWhiteSpace(EnglishReference) ? EnglishReference : SourceChinese);

    public string BadgeText =>
        IsIgnored ? $"{Category} (ignored)"
        : IsLocalized ? Category : $"{Category} (EN)";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
