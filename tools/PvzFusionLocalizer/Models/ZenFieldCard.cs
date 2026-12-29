using System.ComponentModel;
using System.Runtime.CompilerServices;
using PvzFusionLocalizer.Helpers;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.Models;

/// <summary>
/// View-model item representing a single field card (e.g. Name, Info, Introduce) in the
/// structured Zen Mode editor layout.
/// </summary>
public sealed class ZenFieldCard : INotifyPropertyChanged
{
    private readonly Action<ZenFieldCard, string> _onTargetChanged;
    private string _targetText;
    private string _originalTargetText;
    private bool _isFocused;
    private bool _isMissingTargetField;
    private bool _isSourceExpanded;
    private bool _isSourceCopied;
    private int _highlightedParagraphIndex = -1;
    private IReadOnlyList<LintSpan> _lintSpans = Array.Empty<LintSpan>();
    private IReadOnlyList<TagPairSpan> _tagPairs = Array.Empty<TagPairSpan>();
    private string _warning = string.Empty;
    private TagQuickFix? _tagQuickFix;
    private int _relativeOverflowLines;
    private int _absoluteOverflowLines;
    private IReadOnlyList<TermHintChip> _termHints = Array.Empty<TermHintChip>();

    public required string FieldName { get; init; }
    public required string Label { get; init; }
    public required string SourceText { get; init; }
    public required string EnglishText { get; init; }
    public bool IsSingleFieldEntry { get; init; }
    public bool IsSingleLine => !IsSingleFieldEntry && FieldName.Equals("Name", StringComparison.OrdinalIgnoreCase);
    public bool SupportsRichText { get; init; } = true;
    public bool ShowFormattingToolbar => _isFocused && SupportsRichText;
    public int MinLines => IsSingleLine ? 1 : 3;
    public double MinEditorHeight => IsSingleLine ? 30 : 76;
    public int TabIndexOrder { get; init; }

    public int HighlightedParagraphIndex
    {
        get => _highlightedParagraphIndex;
        set
        {
            if (_highlightedParagraphIndex == value) return;
            _highlightedParagraphIndex = value;
            OnPropertyChanged();
        }
    }

    public string TextStatsSummary
    {
        get
        {
            var text = _targetText ?? string.Empty;
            int lines = ParagraphMatcher.CountLines(text);
            int words = CountWords(RichTextHelper.StripTags(text));
            return $"{TextFormatHelper.Plural(lines, "line")} · {TextFormatHelper.Plural(words, "word")}";
        }
    }

    private static int CountWords(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        int count = 0;
        bool inWord = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                inWord = true;
                count++;
            }
        }
        return count;
    }

    public bool IsMissingTargetField
    {
        get => _isMissingTargetField;
        set
        {
            if (_isMissingTargetField == value) return;
            _isMissingTargetField = value;
            OnPropertyChanged();
        }
    }

    public bool IsFocused
    {
        get => _isFocused;
        set
        {
            if (_isFocused == value) return;
            _isFocused = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowFormattingToolbar));
        }
    }

    public bool HasSourceText => !string.IsNullOrEmpty(SourceText);

    public bool ShouldAutoExpandSource =>
        HasSourceText
        && (string.IsNullOrWhiteSpace(EnglishText)
            || string.Equals(EnglishText.Trim(), SourceText.Trim(), StringComparison.Ordinal));

    public string SourceFirstLine
    {
        get
        {
            if (string.IsNullOrEmpty(SourceText)) return string.Empty;
            var normalized = SourceText.Replace("\r\n", "\n").Replace("\r", "\n");
            foreach (var line in normalized.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!string.IsNullOrEmpty(trimmed)) return trimmed;
            }
            return normalized.Trim();
        }
    }

    public bool IsSourceExpanded
    {
        get => _isSourceExpanded;
        set
        {
            if (_isSourceExpanded == value) return;
            _isSourceExpanded = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowCollapsedSourceStrip));
        }
    }

    public bool ShowCollapsedSourceStrip => HasSourceText && !_isSourceExpanded;

    public bool IsSourceCopied
    {
        get => _isSourceCopied;
        set
        {
            if (_isSourceCopied == value) return;
            _isSourceCopied = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CopyZhLabel));
        }
    }

    public string CopyZhLabel => _isSourceCopied ? "Copied" : "Copy ZH";

    public string OriginalTargetText => _originalTargetText;

    public bool IsModified => !string.Equals(_targetText, _originalTargetText, StringComparison.Ordinal);

    public string TargetText
    {
        get => _targetText;
        set
        {
            if (_targetText == value) return;
            _targetText = value;
            if (!string.IsNullOrEmpty(value) && _isMissingTargetField)
            {
                _isMissingTargetField = false;
                OnPropertyChanged(nameof(IsMissingTargetField));
            }
            _onTargetChanged(this, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsModified));
            OnPropertyChanged(nameof(VisibleLength));
            OnPropertyChanged(nameof(LengthSummary));
            OnPropertyChanged(nameof(LengthState));
            OnPropertyChanged(nameof(TextStatsSummary));
        }
    }

    public void SetTargetWithoutCallback(string value)
    {
        if (_targetText == value) return;
        _targetText = value;
        OnPropertyChanged(nameof(TargetText));
        OnPropertyChanged(nameof(IsModified));
        OnPropertyChanged(nameof(VisibleLength));
        OnPropertyChanged(nameof(LengthSummary));
        OnPropertyChanged(nameof(LengthState));
        OnPropertyChanged(nameof(TextStatsSummary));
    }

    public void MarkSaved()
    {
        _originalTargetText = _targetText;
        OnPropertyChanged(nameof(IsModified));
    }

    public int VisibleLength => RichTextHelper.StripTags(_targetText).Length;
    public int EnglishVisibleLength => RichTextHelper.StripTags(EnglishText).Length;

    public string LengthSummary
    {
        get
        {
            int tgt = VisibleLength;
            int en = EnglishVisibleLength;
            if (en == 0) return $"{tgt} chars";
            double ratio = (double)tgt / en;
            return $"{tgt} chars ({ratio:0.0}x EN)";
        }
    }

    public EntryLengthState LengthState
    {
        get
        {
            int tgt = VisibleLength;
            int en = EnglishVisibleLength;
            if (en <= 0 || tgt <= en) return EntryLengthState.Success;
            double ratio = (double)tgt / en;
            return ratio <= 1.2 ? EntryLengthState.Warn : EntryLengthState.Danger;
        }
    }

    public IReadOnlyList<LintSpan> LintSpans
    {
        get => _lintSpans;
        set { _lintSpans = value; OnPropertyChanged(); }
    }

    public IReadOnlyList<TagPairSpan> TagPairs
    {
        get => _tagPairs;
        set { _tagPairs = value; OnPropertyChanged(); }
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

    public TagQuickFix? TagQuickFix
    {
        get => _tagQuickFix;
        set
        {
            _tagQuickFix = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasTagQuickFix));
            OnPropertyChanged(nameof(TagQuickFixLabel));
        }
    }

    public bool HasTagQuickFix => _tagQuickFix != null;
    public string TagQuickFixLabel => _tagQuickFix?.Label ?? string.Empty;

    public int RelativeOverflowLines
    {
        get => _relativeOverflowLines;
        set
        {
            if (_relativeOverflowLines == value) return;
            _relativeOverflowLines = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasOverflow));
            OnPropertyChanged(nameof(OverflowLabel));
        }
    }

    public int AbsoluteOverflowLines
    {
        get => _absoluteOverflowLines;
        set
        {
            if (_absoluteOverflowLines == value) return;
            _absoluteOverflowLines = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasOverflow));
            OnPropertyChanged(nameof(OverflowLabel));
        }
    }

    public bool HasOverflow => _relativeOverflowLines > 0 || _absoluteOverflowLines > 0;

    public IReadOnlyList<TermHintChip> TermHints
    {
        get => _termHints;
        set
        {
            _termHints = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasTermHints));
        }
    }

    public bool HasTermHints => _termHints.Count > 0;

    public string OverflowLabel
    {
        get
        {
            if (_relativeOverflowLines > 0 && _absoluteOverflowLines > 0)
            {
                return $"+{TextFormatHelper.Plural(_relativeOverflowLines, "line")} vs EN · ~{TextFormatHelper.Plural(_absoluteOverflowLines, "line")} over card";
            }
            if (_relativeOverflowLines > 0)
            {
                return $"+{TextFormatHelper.Plural(_relativeOverflowLines, "line")} vs EN";
            }
            if (_absoluteOverflowLines > 0)
            {
                return $"~{TextFormatHelper.Plural(_absoluteOverflowLines, "line")} over card";
            }
            return string.Empty;
        }
    }

    public ZenFieldCard(
        string initialTarget,
        string originalTarget,
        bool isMissingTargetField,
        Action<ZenFieldCard, string> onTargetChanged)
    {
        _targetText = initialTarget;
        _originalTargetText = originalTarget;
        _isMissingTargetField = isMissingTargetField;
        _onTargetChanged = onTargetChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
