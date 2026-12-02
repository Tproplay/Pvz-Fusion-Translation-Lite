using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PvzFusionLocalizer.Models;

public sealed class TranslationEntry : INotifyPropertyChanged
{
    private string _targetText = string.Empty;
    private string _warning = string.Empty;
    private bool _isModified;

    public required string Key { get; init; }
    public required string SourceChinese { get; init; }
    public required string EnglishReference { get; init; }
    public bool IsProtected { get; init; }

    public string TargetText
    {
        get => _targetText;
        set
        {
            if (_targetText == value) return;
            _targetText = value;
            IsModified = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsUntranslated));
        }
    }

    public string Warning
    {
        get => _warning;
        set
        {
            if (_warning == value) return;
            _warning = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasWarning));
        }
    }

    public bool HasWarning => !string.IsNullOrEmpty(_warning);
    public bool IsUntranslated => string.IsNullOrWhiteSpace(_targetText) || _targetText == SourceChinese;

    public bool IsModified
    {
        get => _isModified;
        set
        {
            if (_isModified == value) return;
            _isModified = value;
            OnPropertyChanged();
        }
    }

    public void SetTargetSilently(string value)
    {
        _targetText = value;
        _isModified = false;
        OnPropertyChanged(nameof(TargetText));
        OnPropertyChanged(nameof(IsUntranslated));
        OnPropertyChanged(nameof(IsModified));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
