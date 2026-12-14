using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PvzFusionLocalizer.Models;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.Helpers;

/// <summary>
/// Renders search result snippet lines with Accent-tinted match highlights
/// and dimmed Unity rich-text tags.
/// </summary>
public static partial class SearchHighlightHelper
{
    [GeneratedRegex(@"</?(?:color|size|b|i|u|align|alpha|cspace|line-height|mspace|mark|sub|sup|voffset|noparse|br)(?:=[^>]*)?/?>", RegexOptions.IgnoreCase)]
    private static partial Regex RichTagRegex();

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached("Text", typeof(string), typeof(SearchHighlightHelper),
            new PropertyMetadata(string.Empty, OnHighlightPropsChanged));

    public static readonly DependencyProperty QueryProperty =
        DependencyProperty.RegisterAttached("Query", typeof(string), typeof(SearchHighlightHelper),
            new PropertyMetadata(string.Empty, OnHighlightPropsChanged));

    public static readonly DependencyProperty UseRegexProperty =
        DependencyProperty.RegisterAttached("UseRegex", typeof(bool), typeof(SearchHighlightHelper),
            new PropertyMetadata(false, OnHighlightPropsChanged));

    public static readonly DependencyProperty CaseSensitiveProperty =
        DependencyProperty.RegisterAttached("CaseSensitive", typeof(bool), typeof(SearchHighlightHelper),
            new PropertyMetadata(false, OnHighlightPropsChanged));

    public static readonly DependencyProperty ScopeProperty =
        DependencyProperty.RegisterAttached("Scope", typeof(SearchScopeField), typeof(SearchHighlightHelper),
            new PropertyMetadata(SearchScopeField.All, OnHighlightPropsChanged));

    public static readonly DependencyProperty FieldKindProperty =
        DependencyProperty.RegisterAttached("FieldKind", typeof(SearchScopeField), typeof(SearchHighlightHelper),
            new PropertyMetadata(SearchScopeField.Target, OnHighlightPropsChanged));

    public static string GetText(DependencyObject obj) => (string)obj.GetValue(TextProperty);
    public static void SetText(DependencyObject obj, string value) => obj.SetValue(TextProperty, value);

    public static string GetQuery(DependencyObject obj) => (string)obj.GetValue(QueryProperty);
    public static void SetQuery(DependencyObject obj, string value) => obj.SetValue(QueryProperty, value);

    public static bool GetUseRegex(DependencyObject obj) => (bool)obj.GetValue(UseRegexProperty);
    public static void SetUseRegex(DependencyObject obj, bool value) => obj.SetValue(UseRegexProperty, value);

    public static bool GetCaseSensitive(DependencyObject obj) => (bool)obj.GetValue(CaseSensitiveProperty);
    public static void SetCaseSensitive(DependencyObject obj, bool value) => obj.SetValue(CaseSensitiveProperty, value);

    public static SearchScopeField GetScope(DependencyObject obj) => (SearchScopeField)obj.GetValue(ScopeProperty);
    public static void SetScope(DependencyObject obj, SearchScopeField value) => obj.SetValue(ScopeProperty, value);

    public static SearchScopeField GetFieldKind(DependencyObject obj) => (SearchScopeField)obj.GetValue(FieldKindProperty);
    public static void SetFieldKind(DependencyObject obj, SearchScopeField value) => obj.SetValue(FieldKindProperty, value);

    private static void OnHighlightPropsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        Render(tb);
    }

    private static void Render(TextBlock tb)
    {
        tb.Inlines.Clear();
        var text = GetText(tb);
        if (string.IsNullOrEmpty(text)) return;

        var scope = GetScope(tb);
        var fieldKind = GetFieldKind(tb);
        bool highlightEnabled = scope == SearchScopeField.All || scope == fieldKind;

        var matchRanges = highlightEnabled
            ? GlobalSearchService.FindMatchRanges(text, GetQuery(tb), GetUseRegex(tb), GetCaseSensitive(tb))
            : new List<(int Start, int Length)>();

        var tagMatches = RichTagRegex().Matches(text);
        var tagMask = new bool[text.Length];
        foreach (Match m in tagMatches)
        {
            for (int i = m.Index; i < m.Index + m.Length && i < tagMask.Length; i++)
            {
                tagMask[i] = true;
            }
        }

        var matchMask = new bool[text.Length];
        foreach (var (start, len) in matchRanges)
        {
            for (int i = start; i < start + len && i < matchMask.Length; i++)
            {
                matchMask[i] = true;
            }
        }

        var accentSoft = tb.TryFindResource("AccentSoftBrush") as Brush ?? Brushes.MediumPurple;
        var accentText = tb.TryFindResource("AccentTextBrush") as Brush ?? tb.Foreground;
        var mutedBrush = tb.TryFindResource("TextMutedBrush") as Brush ?? Brushes.Gray;

        int runStart = 0;
        while (runStart < text.Length)
        {
            bool isMatch = matchMask[runStart];
            bool isTag = tagMask[runStart];
            int runEnd = runStart + 1;
            while (runEnd < text.Length && matchMask[runEnd] == isMatch && tagMask[runEnd] == isTag)
            {
                runEnd++;
            }

            var slice = text[runStart..runEnd];
            var run = new Run(slice);
            if (isMatch)
            {
                run.Background = accentSoft;
                run.Foreground = accentText;
                run.FontWeight = FontWeights.SemiBold;
            }
            else if (isTag)
            {
                run.Foreground = mutedBrush;
            }

            tb.Inlines.Add(run);
            runStart = runEnd;
        }
    }
}
