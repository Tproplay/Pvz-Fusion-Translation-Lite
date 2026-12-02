using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PvzFusionLocalizer.Models;

public sealed class TranslationEntry : INotifyPropertyChanged
{
    private string _targetText = string.Empty;
    private string _originalTargetText = string.Empty;
    private string _warning = string.Empty;
    private bool _isModified;
    private bool _sourceHasCjk;

    public required string Key { get; init; }

    public required string SourceChinese
    {
        get => _sourceChinese;
        init
        {
            _sourceChinese = value;
            _sourceHasCjk = ContainsCjk(value);
        }
    }
    private readonly string _sourceChinese = string.Empty;

    public required string EnglishReference { get; init; }
    public bool IsProtected { get; init; }

    public string OriginalTargetText => _originalTargetText;

    public string TargetText
    {
        get => _targetText;
        set
        {
            if (_targetText == value) return;
            _targetText = value;
            IsModified = !string.Equals(_targetText, _originalTargetText, StringComparison.Ordinal);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsUntranslated));
            OnPropertyChanged(nameof(StatusLabel));
            OnPropertyChanged(nameof(TargetLength));
            OnPropertyChanged(nameof(LengthSummary));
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
            OnPropertyChanged(nameof(StatusLabel));
        }
    }

    public bool HasWarning => !string.IsNullOrEmpty(_warning);

    public bool IsUntranslated =>
        string.IsNullOrWhiteSpace(_targetText)
        || (!IsProtected && _sourceHasCjk && _targetText == _sourceChinese);

    public int TargetLength => _targetText?.Length ?? 0;

    public string LengthSummary
    {
        get
        {
            int tgt = _targetText?.Length ?? 0;
            int en = EnglishReference?.Length ?? 0;
            if (en == 0) return $"{tgt} chars";
            double ratio = (double)tgt / en;
            return $"{tgt} chars ({ratio:0.0}x EN)";
        }
    }

    public string StatusLabel
    {
        get
        {
            if (IsProtected) return "Protected";
            if (HasWarning) return "Warning";
            if (IsModified) return "Modified";
            if (IsUntranslated) return "Untranslated";
            return "Done";
        }
    }

    public bool IsModified
    {
        get => _isModified;
        set
        {
            if (_isModified == value) return;
            _isModified = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusLabel));
        }
    }

    public void SetTargetSilently(string value)
    {
        _targetText = value;
        _originalTargetText = value;
        _isModified = false;
        OnPropertyChanged(nameof(TargetText));
        OnPropertyChanged(nameof(IsUntranslated));
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(TargetLength));
        OnPropertyChanged(nameof(LengthSummary));
    }

    public void MarkSaved()
    {
        _originalTargetText = _targetText;
        IsModified = false;
    }

    public void Revert()
    {
        TargetText = _originalTargetText;
    }

    public static bool ContainsCjk(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (char c in text)
        {
            if ((c >= '\u4E00' && c <= '\u9FFF')
                || (c >= '\u3400' && c <= '\u4DBF')
                || (c >= '\uF900' && c <= '\uFAFF'))
            {
                return true;
            }
        }
        return false;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
