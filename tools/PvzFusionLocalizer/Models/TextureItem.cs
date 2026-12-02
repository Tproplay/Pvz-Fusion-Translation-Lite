using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PvzFusionLocalizer.Models;

public sealed class TextureItem : INotifyPropertyChanged
{
    private bool _isCustomized;

    public required string RelativePath { get; init; }

    public bool IsCustomized
    {
        get => _isCustomized;
        set
        {
            if (_isCustomized == value) return;
            _isCustomized = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusBadge));
        }
    }

    public string StatusBadge => IsCustomized ? "Localized" : "Fallback";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
