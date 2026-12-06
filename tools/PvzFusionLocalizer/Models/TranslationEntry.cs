using System.ComponentModel;
using System.Runtime.CompilerServices;
using PvzFusionLocalizer.Helpers;

namespace PvzFusionLocalizer.Models;

public enum EntryLengthState
{
    Success,
    Warn,
    Danger
}

public sealed class TranslationEntry : INotifyPropertyChanged
{
    private string _targetText = string.Empty;
    private string _originalTargetText = string.Empty;
    private string _almanacName = string.Empty;
    private string _almanacInfo = string.Empty;
    private string _almanacIntroduce = string.Empty;
    private string _warning = string.Empty;
    private bool _isModified;
    private bool _sourceHasCjk;

    public required string Key { get; init; }
    public string DisplayKey { get; init; } = string.Empty;
    public string EffectiveDisplayKey => string.IsNullOrEmpty(DisplayKey) ? Key : DisplayKey;

    public bool IsCombinedAlmanac { get; init; }
    public bool HasSeparateType { get; init; }
    public string AlmanacSourceName { get; init; } = string.Empty;
    public string AlmanacSourceInfo { get; init; } = string.Empty;
    public string AlmanacSourceIntroduce { get; init; } = string.Empty;
    public string AlmanacEnglishName { get; init; } = string.Empty;
    public string AlmanacEnglishInfo { get; init; } = string.Empty;
    public string AlmanacEnglishIntroduce { get; init; } = string.Empty;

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
            if (IsCombinedAlmanac)
            {
                var (n, inf, intro) = ParseCombinedAlmanac(value);
                _almanacName = n;
                _almanacInfo = inf;
                _almanacIntroduce = intro;
                OnPropertyChanged(nameof(AlmanacName));
                OnPropertyChanged(nameof(AlmanacInfo));
                OnPropertyChanged(nameof(AlmanacIntroduce));
            }
            IsModified = !string.Equals(_targetText, _originalTargetText, StringComparison.Ordinal);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsUntranslated));
            OnPropertyChanged(nameof(StatusLabel));
            OnPropertyChanged(nameof(TargetLength));
            OnPropertyChanged(nameof(LengthSummary));
            OnPropertyChanged(nameof(LengthState));
        }
    }

    public string AlmanacName
    {
        get => _almanacName;
        set
        {
            if (_almanacName == value) return;
            _almanacName = value;
            OnPropertyChanged();
            SyncTargetFromAlmanacFields();
        }
    }

    public string AlmanacInfo
    {
        get => _almanacInfo;
        set
        {
            if (_almanacInfo == value) return;
            _almanacInfo = value;
            OnPropertyChanged();
            SyncTargetFromAlmanacFields();
        }
    }

    public string AlmanacIntroduce
    {
        get => _almanacIntroduce;
        set
        {
            if (_almanacIntroduce == value) return;
            _almanacIntroduce = value;
            OnPropertyChanged();
            SyncTargetFromAlmanacFields();
        }
    }

    private void SyncTargetFromAlmanacFields()
    {
        if (!IsCombinedAlmanac) return;
        _targetText = FormatCombinedAlmanac(_almanacName, _almanacInfo, _almanacIntroduce);
        IsModified = !string.Equals(_targetText, _originalTargetText, StringComparison.Ordinal);
        OnPropertyChanged(nameof(TargetText));
        OnPropertyChanged(nameof(IsUntranslated));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(TargetLength));
        OnPropertyChanged(nameof(LengthSummary));
        OnPropertyChanged(nameof(LengthState));
    }

    public static string FormatCombinedAlmanac(string name, string info, string introduce) =>
        $"[Name]\n{name}\n\n[Info]\n{info}\n\n[Introduce]\n{introduce}";

    public static (string Name, string Info, string Introduce) ParseCombinedAlmanac(string text)
    {
        if (string.IsNullOrEmpty(text)) return (string.Empty, string.Empty, string.Empty);

        int nIdx = text.IndexOf("[Name]", StringComparison.Ordinal);
        int iIdx = text.IndexOf("[Info]", StringComparison.Ordinal);
        int dIdx = text.IndexOf("[Introduce]", StringComparison.Ordinal);
        if (nIdx < 0 || iIdx < 0 || dIdx < 0)
        {
            return (text.Trim(), string.Empty, string.Empty);
        }

        string Slice(int startMarker, int markerLen, int endMarker)
        {
            int s = startMarker + markerLen;
            if (s < endMarker && text[s] == '\r') s++;
            if (s < endMarker && text[s] == '\n') s++;
            int e = endMarker;
            while (e > s && (text[e - 1] == '\n' || text[e - 1] == '\r')) e--;
            return e >= s ? text[s..e] : string.Empty;
        }

        string name = Slice(nIdx, "[Name]".Length, iIdx);
        string info = Slice(iIdx, "[Info]".Length, dIdx);
        int dStart = dIdx + "[Introduce]".Length;
        if (dStart < text.Length && text[dStart] == '\r') dStart++;
        if (dStart < text.Length && text[dStart] == '\n') dStart++;
        string introduce = dStart <= text.Length ? text[dStart..] : string.Empty;
        return (name, info, introduce);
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

    public bool IsUntranslated
    {
        get
        {
            if (IsCombinedAlmanac)
            {
                bool allEmpty = string.IsNullOrWhiteSpace(_almanacName)
                    && string.IsNullOrWhiteSpace(_almanacInfo)
                    && string.IsNullOrWhiteSpace(_almanacIntroduce);
                if (allEmpty) return true;

                return !string.IsNullOrWhiteSpace(AlmanacSourceName)
                    && string.Equals(_almanacName, AlmanacSourceName, StringComparison.Ordinal)
                    && string.Equals(_almanacInfo, AlmanacSourceInfo, StringComparison.Ordinal)
                    && string.Equals(_almanacIntroduce, AlmanacSourceIntroduce, StringComparison.Ordinal);
            }

            return string.IsNullOrWhiteSpace(_targetText)
                || (!IsProtected && _sourceHasCjk && _targetText == _sourceChinese);
        }
    }

    public int TargetLength => RichTextHelper.StripTags(_targetText).Length;

    public string LengthSummary
    {
        get
        {
            int tgt = RichTextHelper.StripTags(_targetText).Length;
            int en = RichTextHelper.StripTags(EnglishReference).Length;
            if (en == 0) return $"{tgt} chars";
            double ratio = (double)tgt / en;
            return $"{tgt} chars ({ratio:0.0}x EN)";
        }
    }

    public EntryLengthState LengthState
    {
        get
        {
            int tgt = RichTextHelper.StripTags(_targetText).Length;
            int en = RichTextHelper.StripTags(EnglishReference).Length;
            if (en <= 0 || tgt <= en) return EntryLengthState.Success;
            double ratio = (double)tgt / en;
            return ratio <= 1.2 ? EntryLengthState.Warn : EntryLengthState.Danger;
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
        if (IsCombinedAlmanac)
        {
            var (n, inf, intro) = ParseCombinedAlmanac(value);
            _almanacName = n;
            _almanacInfo = inf;
            _almanacIntroduce = intro;
            OnPropertyChanged(nameof(AlmanacName));
            OnPropertyChanged(nameof(AlmanacInfo));
            OnPropertyChanged(nameof(AlmanacIntroduce));
        }
        _isModified = false;
        OnPropertyChanged(nameof(TargetText));
        OnPropertyChanged(nameof(IsUntranslated));
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(TargetLength));
        OnPropertyChanged(nameof(LengthSummary));
        OnPropertyChanged(nameof(LengthState));
    }

    public void SetCombinedAlmanacSilently(string name, string info, string introduce)
    {
        _almanacName = name;
        _almanacInfo = info;
        _almanacIntroduce = introduce;
        var combined = (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(info) && string.IsNullOrEmpty(introduce))
            ? string.Empty
            : FormatCombinedAlmanac(name, info, introduce);
        _targetText = combined;
        _originalTargetText = combined;
        _isModified = false;
        OnPropertyChanged(nameof(AlmanacName));
        OnPropertyChanged(nameof(AlmanacInfo));
        OnPropertyChanged(nameof(AlmanacIntroduce));
        OnPropertyChanged(nameof(TargetText));
        OnPropertyChanged(nameof(IsUntranslated));
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(TargetLength));
        OnPropertyChanged(nameof(LengthSummary));
        OnPropertyChanged(nameof(LengthState));
    }

    public void MarkSaved()
    {
        _originalTargetText = _targetText;
        IsModified = false;
    }

    private sealed record UndoSnapshot(string Text, int CaretIndex, DateTime TimestampUtc);
    private const int MaxUndoSteps = 200;
    private static readonly TimeSpan UndoMergeWindow = TimeSpan.FromMilliseconds(500);
    private readonly List<UndoSnapshot> _undoHistory = new();
    private int _undoIndex = -1;

    public void EnsureUndoInitialized(int caretIndex = 0)
    {
        if (_undoHistory.Count == 0)
        {
            _undoHistory.Add(new UndoSnapshot(_targetText ?? string.Empty, Math.Clamp(caretIndex, 0, (_targetText ?? string.Empty).Length), DateTime.UtcNow));
            _undoIndex = 0;
        }
    }

    public void RecordUndoEdit(string newText, int caretIndex, bool forceNewStep = false)
    {
        EnsureUndoInitialized(0);
        if (_undoIndex >= 0 && _undoIndex < _undoHistory.Count && _undoHistory[_undoIndex].Text == newText)
        {
            return;
        }

        if (_undoIndex < _undoHistory.Count - 1)
        {
            _undoHistory.RemoveRange(_undoIndex + 1, _undoHistory.Count - 1 - _undoIndex);
        }

        var now = DateTime.UtcNow;
        if (!forceNewStep
            && _undoIndex > 0
            && (now - _undoHistory[_undoIndex].TimestampUtc) <= UndoMergeWindow)
        {
            _undoHistory[_undoIndex] = new UndoSnapshot(newText, caretIndex, now);
            return;
        }

        _undoHistory.Add(new UndoSnapshot(newText, caretIndex, now));
        if (_undoHistory.Count > MaxUndoSteps)
        {
            _undoHistory.RemoveAt(0);
        }
        _undoIndex = _undoHistory.Count - 1;
    }

    public bool TryUndo(out string text, out int caretIndex)
    {
        EnsureUndoInitialized(0);
        if (_undoIndex > 0)
        {
            _undoIndex--;
            var snap = _undoHistory[_undoIndex];
            text = snap.Text;
            caretIndex = Math.Clamp(snap.CaretIndex, 0, text.Length);
            return true;
        }
        text = _targetText;
        caretIndex = 0;
        return false;
    }

    public bool TryRedo(out string text, out int caretIndex)
    {
        EnsureUndoInitialized(0);
        if (_undoIndex >= 0 && _undoIndex < _undoHistory.Count - 1)
        {
            _undoIndex++;
            var snap = _undoHistory[_undoIndex];
            text = snap.Text;
            caretIndex = Math.Clamp(snap.CaretIndex, 0, text.Length);
            return true;
        }
        text = _targetText;
        caretIndex = 0;
        return false;
    }

    public void ClearUndoHistory()
    {
        _undoHistory.Clear();
        _undoIndex = -1;
    }

    public void Revert()
    {
        ClearUndoHistory();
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
