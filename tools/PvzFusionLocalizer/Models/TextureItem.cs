using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PvzFusionLocalizer.Models;

public sealed class TextureItem : INotifyPropertyChanged
{
    private bool _isCustomized;
    private bool _hasSizeMismatch;
    private string? _thumbnailPath;

    public required string RelativePath { get; init; }
    public bool IsEnglishLocale { get; init; }

    public string? ThumbnailPath
    {
        get => _thumbnailPath;
        set
        {
            if (_thumbnailPath == value) return;
            _thumbnailPath = value;
            OnPropertyChanged();
        }
    }

    public bool IsCustomized
    {
        get => _isCustomized;
        set
        {
            if (_isCustomized == value) return;
            _isCustomized = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusBadge));
            OnPropertyChanged(nameof(ExceptionBadge));
            OnPropertyChanged(nameof(HasExceptionBadge));
        }
    }

    public bool HasSizeMismatch
    {
        get => _hasSizeMismatch;
        set
        {
            if (_hasSizeMismatch == value) return;
            _hasSizeMismatch = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ExceptionBadge));
            OnPropertyChanged(nameof(HasExceptionBadge));
        }
    }

    public string StatusBadge => IsCustomized ? "Localized" : "Fallback";

    public string ExceptionBadge
    {
        get
        {
            if (HasSizeMismatch) return "Size mismatch";
            if (!IsCustomized) return "Missing";
            if (!IsEnglishLocale && IsCustomized) return "Overridden";
            return string.Empty;
        }
    }

    public bool HasExceptionBadge => !string.IsNullOrEmpty(ExceptionBadge);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
