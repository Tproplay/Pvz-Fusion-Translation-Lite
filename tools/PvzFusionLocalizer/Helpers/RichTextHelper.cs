using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace PvzFusionLocalizer.Helpers;

public sealed record RichTagSuggestion(string Display, string OpenTag, string CloseTag, string Description)
{
    public override string ToString() => $"{Display}  —  {Description}";
}

public static partial class RichTextHelper
{
    [GeneratedRegex(@"</?(?:color|size|b|i|u|align|alpha|cspace|line-height|mspace|mark|sub|sup|voffset|noparse|br)(?:=[^>]*)?/?>", RegexOptions.IgnoreCase)]
    private static partial Regex RichTagStripRegex();

    public static string StripTags(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : RichTagStripRegex().Replace(text, string.Empty);

    public static IReadOnlyList<RichTagSuggestion> DefaultSuggestions { get; } = new RichTagSuggestion[]
    {
        new("<color>", "<color=", "></color>", "Text Color"),
        new("<b>", "<b>", "</b>", "Bold"),
        new("<i>", "<i>", "</i>", "Italic"),
        new("<u>", "<u>", "</u>", "Underline"),
        new("<size>", "<size=", "></size>", "Font Size"),
        new("<align>", "<align=", ">", "Alignment")
    };

    public static readonly DependencyProperty UnityTextProperty =
        DependencyProperty.RegisterAttached(
            "UnityText",
            typeof(string),
            typeof(RichTextHelper),
            new PropertyMetadata(string.Empty, OnRenderPropsChanged));

    public static readonly DependencyProperty RenderRichTextProperty =
        DependencyProperty.RegisterAttached(
            "RenderRichText",
            typeof(bool),
            typeof(RichTextHelper),
            new PropertyMetadata(true, OnRenderPropsChanged));

    public static readonly DependencyProperty LightSurfaceProperty =
        DependencyProperty.RegisterAttached(
            "LightSurface",
            typeof(bool),
            typeof(RichTextHelper),
            new PropertyMetadata(false, OnRenderPropsChanged));

    public static readonly DependencyProperty CompactPreviewProperty =
        DependencyProperty.RegisterAttached(
            "CompactPreview",
            typeof(bool),
            typeof(RichTextHelper),
            new PropertyMetadata(false, OnRenderPropsChanged));

    public static readonly DependencyProperty HighlightSyntaxProperty =
        DependencyProperty.RegisterAttached(
            "HighlightSyntax",
            typeof(bool),
            typeof(RichTextHelper),
            new PropertyMetadata(false, OnRenderPropsChanged));

    public static readonly DependencyProperty IsRegexSyntaxProperty =
        DependencyProperty.RegisterAttached(
            "IsRegexSyntax",
            typeof(bool),
            typeof(RichTextHelper),
            new PropertyMetadata(false, OnRenderPropsChanged));

    public static readonly DependencyProperty RichBlocksTextProperty =
        DependencyProperty.RegisterAttached(
            "RichBlocksText",
            typeof(string),
            typeof(RichTextHelper),
            new PropertyMetadata(string.Empty, OnRenderPropsChanged));

    public static readonly DependencyProperty BlockFontSizeProperty =
        DependencyProperty.RegisterAttached(
            "BlockFontSize",
            typeof(double),
            typeof(RichTextHelper),
            new PropertyMetadata(13.0, OnRenderPropsChanged));

    public static readonly DependencyProperty ReferenceTextProperty =
        DependencyProperty.RegisterAttached(
            "ReferenceText",
            typeof(string),
            typeof(RichTextHelper),
            new PropertyMetadata(string.Empty, OnReferencePropsChanged));

    public static readonly DependencyProperty TagDisplayModeProperty =
        DependencyProperty.RegisterAttached(
            "TagDisplayMode",
            typeof(string),
            typeof(RichTextHelper),
            new PropertyMetadata("Dim", OnReferencePropsChanged));

    public static readonly DependencyProperty ShowColorSwatchesProperty =
        DependencyProperty.RegisterAttached(
            "ShowColorSwatches",
            typeof(bool),
            typeof(RichTextHelper),
            new PropertyMetadata(true, OnReferencePropsChanged));

    public static readonly DependencyProperty ReferenceBlocksTextProperty =
        DependencyProperty.RegisterAttached(
            "ReferenceBlocksText",
            typeof(string),
            typeof(RichTextHelper),
            new PropertyMetadata(string.Empty, OnReferenceBlocksPropsChanged));

    public static readonly DependencyProperty HighlightedParagraphIndexProperty =
        DependencyProperty.RegisterAttached(
            "HighlightedParagraphIndex",
            typeof(int),
            typeof(RichTextHelper),
            new PropertyMetadata(-1, OnHighlightedParagraphIndexChanged));

    public static readonly DependencyProperty ReferenceFontSizeProperty =
        DependencyProperty.RegisterAttached(
            "ReferenceFontSize",
            typeof(double),
            typeof(RichTextHelper),
            new PropertyMetadata(12.5, OnReferenceBlocksPropsChanged));

    public static readonly DependencyProperty ReferenceLineHeightProperty =
        DependencyProperty.RegisterAttached(
            "ReferenceLineHeight",
            typeof(double),
            typeof(RichTextHelper),
            new PropertyMetadata(18.0, OnReferenceBlocksPropsChanged));

    public static readonly DependencyProperty ReferenceFontFamilyProperty =
        DependencyProperty.RegisterAttached(
            "ReferenceFontFamily",
            typeof(FontFamily),
            typeof(RichTextHelper),
            new PropertyMetadata(null, OnReferenceBlocksPropsChanged));

    public static string GetUnityText(DependencyObject obj) => (string)obj.GetValue(UnityTextProperty);
    public static void SetUnityText(DependencyObject obj, string value) => obj.SetValue(UnityTextProperty, value);

    public static bool GetRenderRichText(DependencyObject obj) => (bool)obj.GetValue(RenderRichTextProperty);
    public static void SetRenderRichText(DependencyObject obj, bool value) => obj.SetValue(RenderRichTextProperty, value);

    public static bool GetLightSurface(DependencyObject obj) => (bool)obj.GetValue(LightSurfaceProperty);
    public static void SetLightSurface(DependencyObject obj, bool value) => obj.SetValue(LightSurfaceProperty, value);

    public static bool GetCompactPreview(DependencyObject obj) => (bool)obj.GetValue(CompactPreviewProperty);
    public static void SetCompactPreview(DependencyObject obj, bool value) => obj.SetValue(CompactPreviewProperty, value);

    public static bool GetHighlightSyntax(DependencyObject obj) => (bool)obj.GetValue(HighlightSyntaxProperty);
    public static void SetHighlightSyntax(DependencyObject obj, bool value) => obj.SetValue(HighlightSyntaxProperty, value);

    public static bool GetIsRegexSyntax(DependencyObject obj) => (bool)obj.GetValue(IsRegexSyntaxProperty);
    public static void SetIsRegexSyntax(DependencyObject obj, bool value) => obj.SetValue(IsRegexSyntaxProperty, value);

    public static string GetRichBlocksText(DependencyObject obj) => (string)obj.GetValue(RichBlocksTextProperty);
    public static void SetRichBlocksText(DependencyObject obj, string value) => obj.SetValue(RichBlocksTextProperty, value);

    public static double GetBlockFontSize(DependencyObject obj) => (double)obj.GetValue(BlockFontSizeProperty);
    public static void SetBlockFontSize(DependencyObject obj, double value) => obj.SetValue(BlockFontSizeProperty, value);

    public static string GetReferenceText(DependencyObject obj) => (string)obj.GetValue(ReferenceTextProperty);
    public static void SetReferenceText(DependencyObject obj, string value) => obj.SetValue(ReferenceTextProperty, value);

    public static string GetTagDisplayMode(DependencyObject obj) => (string)obj.GetValue(TagDisplayModeProperty);
    public static void SetTagDisplayMode(DependencyObject obj, string value) => obj.SetValue(TagDisplayModeProperty, value);

    public static bool GetShowColorSwatches(DependencyObject obj) => (bool)obj.GetValue(ShowColorSwatchesProperty);
    public static void SetShowColorSwatches(DependencyObject obj, bool value) => obj.SetValue(ShowColorSwatchesProperty, value);

    public static string GetReferenceBlocksText(DependencyObject obj) => (string)obj.GetValue(ReferenceBlocksTextProperty);
    public static void SetReferenceBlocksText(DependencyObject obj, string value) => obj.SetValue(ReferenceBlocksTextProperty, value);

    public static int GetHighlightedParagraphIndex(DependencyObject obj) => (int)obj.GetValue(HighlightedParagraphIndexProperty);
    public static void SetHighlightedParagraphIndex(DependencyObject obj, int value) => obj.SetValue(HighlightedParagraphIndexProperty, value);

    public static double GetReferenceFontSize(DependencyObject obj) => (double)obj.GetValue(ReferenceFontSizeProperty);
    public static void SetReferenceFontSize(DependencyObject obj, double value) => obj.SetValue(ReferenceFontSizeProperty, value);

    public static double GetReferenceLineHeight(DependencyObject obj) => (double)obj.GetValue(ReferenceLineHeightProperty);
    public static void SetReferenceLineHeight(DependencyObject obj, double value) => obj.SetValue(ReferenceLineHeightProperty, value);

    public static FontFamily? GetReferenceFontFamily(DependencyObject obj) => (FontFamily?)obj.GetValue(ReferenceFontFamilyProperty);
    public static void SetReferenceFontFamily(DependencyObject obj, FontFamily? value) => obj.SetValue(ReferenceFontFamilyProperty, value);

    [GeneratedRegex(@"<(/?)(color|b|i|u|size|align|alpha)(?:=([^>]+))?>", RegexOptions.IgnoreCase)]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"(?:[ \t]*\n[ \t]*){2,}")]
    private static partial Regex MultiNewlineRegex();

    [GeneratedRegex(@"(<(?:/?)(?:color|b|i|u|size|align|alpha)(?:=[^>]+)?>)|(\{\d+\})", RegexOptions.IgnoreCase)]
    private static partial Regex TagAndPlaceholderRegex();

    [GeneratedRegex(@"(<(?:/?)(?:color|b|i|u|size|align|alpha)(?:=[^>]+)?>)|(\{\d+\}|\$\d+|\\(?:d|D|s|S|w|W|b|B|n|r|t)|[\^\$\(\)\[\]\*\+\?\|])", RegexOptions.IgnoreCase)]
    private static partial Regex RegexSyntaxTokenRegex();

    private static readonly Brush FallbackTagBrush = CreateFrozenBrush("#B3CBD5E1");
    private static readonly Brush FallbackPlaceholderBrush = CreateFrozenBrush("#38BDF8");

    private static Brush ResolveTagBrush(DependencyObject? d = null) =>
        (d as FrameworkElement)?.TryFindResource("TagBrush") as Brush
        ?? Application.Current?.TryFindResource("TagBrush") as Brush
        ?? FallbackTagBrush;

    private static Brush ResolvePlaceholderBrush(DependencyObject? d = null) =>
        (d as FrameworkElement)?.TryFindResource("PlaceholderBrush") as Brush
        ?? Application.Current?.TryFindResource("PlaceholderBrush") as Brush
        ?? FallbackPlaceholderBrush;

    private static Brush CreateFrozenBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    [GeneratedRegex(@"(\{\d+\}|\$\d+|<color=[^>]+>|</color>|<b>|</b>|<i>|</i>|<u>|</u>|<size=[^>]+>|</size>|<align=[^>]+>|\\n)", RegexOptions.IgnoreCase)]
    private static partial Regex TokenRegex();

    public static List<string> ExtractInsertableTokens(string source, string english)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        foreach (var text in new[] { source, english })
        {
            if (string.IsNullOrEmpty(text)) continue;
            foreach (Match m in TokenRegex().Matches(text))
            {
                if (set.Add(m.Value))
                {
                    list.Add(m.Value);
                }
            }
        }
        return list;
    }

    private static void OnRenderPropsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Panel panel)
        {
            RenderRichBlocks(panel);
            return;
        }
        if (d is not TextBlock tb) return;
        tb.Inlines.Clear();

        var raw = GetUnityText(tb);
        if (string.IsNullOrEmpty(raw))
        {
            return;
        }

        bool compact = GetCompactPreview(tb);
        var normalized = raw.Replace("\r\n", "\n").Replace("\\n", "\n");
        if (compact)
        {
            normalized = MultiNewlineRegex().Replace(normalized.Trim('\r', '\n'), "\n");
        }

        if (!GetRenderRichText(tb))
        {
            var plain = compact ? normalized : raw;
            if (!GetHighlightSyntax(tb))
            {
                tb.Text = plain;
                return;
            }

            RenderSyntaxHighlighted(tb, plain, GetIsRegexSyntax(tb));
            return;
        }

        var text = normalized;
        bool lightSurface = GetLightSurface(tb);

        var colorStack = new Stack<Brush?>();
        var sizeStack = new Stack<double?>();
        int boldDepth = 0;
        int italicDepth = 0;
        int underlineDepth = 0;

        int pos = 0;
        foreach (Match match in TagRegex().Matches(text))
        {
            if (match.Index > pos)
            {
                AddStyledRun(tb, text[pos..match.Index],
                    colorStack.Count > 0 ? colorStack.Peek() : null,
                    sizeStack.Count > 0 ? sizeStack.Peek() : null,
                    boldDepth > 0,
                    italicDepth > 0,
                    underlineDepth > 0);
            }

            bool isClose = match.Groups[1].Value == "/";
            string tag = match.Groups[2].Value.ToLowerInvariant();
            string arg = match.Groups[3].Value.Trim();

            ApplyInlineTag(tag, isClose, arg, lightSurface, compact, colorStack, sizeStack, ref boldDepth, ref italicDepth, ref underlineDepth);

            pos = match.Index + match.Length;
        }

        if (pos < text.Length)
        {
            AddStyledRun(tb, text[pos..],
                colorStack.Count > 0 ? colorStack.Peek() : null,
                sizeStack.Count > 0 ? sizeStack.Peek() : null,
                boldDepth > 0,
                italicDepth > 0,
                underlineDepth > 0);
        }
    }

    private static void RenderRichBlocks(Panel panel)
    {
        panel.Children.Clear();
        var raw = GetRichBlocksText(panel);
        if (string.IsNullOrEmpty(raw))
        {
            return;
        }

        bool compact = GetCompactPreview(panel);
        bool lightSurface = GetLightSurface(panel);
        double fontSize = GetBlockFontSize(panel);
        var normalized = raw.Replace("\r\n", "\n").Replace("\\n", "\n");
        if (compact)
        {
            normalized = MultiNewlineRegex().Replace(normalized.Trim('\r', '\n'), "\n");
        }

        if (!GetRenderRichText(panel))
        {
            var plainTb = CreateBlockTextBlock(TextAlignment.Left, lightSurface, fontSize);
            var plain = compact ? normalized : raw;
            if (!GetHighlightSyntax(panel))
            {
                plainTb.Text = plain;
            }
            else
            {
                RenderSyntaxHighlighted(plainTb, plain, GetIsRegexSyntax(panel));
            }
            panel.Children.Add(plainTb);
            return;
        }

        var colorStack = new Stack<Brush?>();
        var sizeStack = new Stack<double?>();
        var alignStack = new Stack<TextAlignment>();
        int boldDepth = 0;
        int italicDepth = 0;
        int underlineDepth = 0;

        TextAlignment currentAlign = TextAlignment.Left;
        TextBlock? currentTb = null;
        bool justSwitchedAlign = false;

        void EnsureBlock()
        {
            if (currentTb != null) return;
            currentTb = CreateBlockTextBlock(currentAlign, lightSurface, fontSize);
            panel.Children.Add(currentTb);
        }

        void AppendSegment(string segment, bool trimTrailingNewline)
        {
            if (justSwitchedAlign && segment.StartsWith('\n'))
            {
                segment = segment[1..];
            }
            justSwitchedAlign = false;

            if (trimTrailingNewline && segment.EndsWith('\n'))
            {
                segment = segment[..^1];
            }

            if (segment.Length == 0) return;

            EnsureBlock();
            AddStyledRun(currentTb!, segment,
                colorStack.Count > 0 ? colorStack.Peek() : null,
                sizeStack.Count > 0 ? sizeStack.Peek() : null,
                boldDepth > 0,
                italicDepth > 0,
                underlineDepth > 0);
        }

        int pos = 0;
        foreach (Match match in TagRegex().Matches(normalized))
        {
            bool isClose = match.Groups[1].Value == "/";
            string tag = match.Groups[2].Value.ToLowerInvariant();
            string arg = match.Groups[3].Value.Trim();
            bool isAlignTag = tag == "align";

            if (match.Index > pos)
            {
                AppendSegment(normalized[pos..match.Index], trimTrailingNewline: isAlignTag);
            }

            if (isAlignTag)
            {
                if (isClose)
                {
                    if (alignStack.Count > 0) alignStack.Pop();
                }
                else
                {
                    alignStack.Push(ParseTextAlignment(arg));
                }

                var nextAlign = alignStack.Count > 0 ? alignStack.Peek() : TextAlignment.Left;
                if (nextAlign != currentAlign)
                {
                    currentAlign = nextAlign;
                    currentTb = null;
                    justSwitchedAlign = true;
                }
            }
            else
            {
                ApplyInlineTag(tag, isClose, arg, lightSurface, compact, colorStack, sizeStack, ref boldDepth, ref italicDepth, ref underlineDepth);
            }

            pos = match.Index + match.Length;
        }

        if (pos < normalized.Length)
        {
            AppendSegment(normalized[pos..], trimTrailingNewline: false);
        }
    }

    /// <summary>
    /// Measures the rendered height (in logical px) of rich text using the exact same block layout,
    /// font size, and line-height as the Almanac card preview.
    /// </summary>
    public static double MeasureRenderedHeight(string? raw, double width, double fontSize = 13.0, bool lightSurface = true)
    {
        if (string.IsNullOrEmpty(raw) || width <= 0) return 0.0;

        var panel = new StackPanel
        {
            Width = width
        };
        SetLightSurface(panel, lightSurface);
        SetBlockFontSize(panel, fontSize);
        SetRichBlocksText(panel, raw);
        panel.Measure(new Size(width, double.PositiveInfinity));
        return panel.DesiredSize.Height;
    }

    /// <summary>
    /// Computes the approximate rendered line count of rich text using the exact preview layout.
    /// </summary>
    public static int MeasureRenderedLines(string? raw, double width, double fontSize = 13.0, bool lightSurface = true)
    {
        double h = MeasureRenderedHeight(raw, width, fontSize, lightSurface);
        if (h <= 0.5) return 0;
        double lineHeight = Math.Round(fontSize * 1.46, 1);
        return Math.Max(1, (int)Math.Ceiling((h - 2.0) / Math.Max(1.0, lineHeight)));
    }

    private static TextBlock CreateBlockTextBlock(TextAlignment align, bool lightSurface, double fontSize)
    {
        Brush fg = lightSurface
            ? CreateFrozenBrush("#1F140A")
            : (Application.Current?.TryFindResource("PreviewDarkText") as Brush ?? CreateFrozenBrush("#F1F5F9"));
        return new TextBlock
        {
            TextAlignment = align,
            TextWrapping = TextWrapping.Wrap,
            FontSize = fontSize,
            LineHeight = Math.Round(fontSize * 1.46, 1),
            Foreground = fg,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
    }

    private static TextAlignment ParseTextAlignment(string raw)
    {
        var clean = raw.Trim().Trim('"', '\'').ToLowerInvariant();
        return clean switch
        {
            "center" or "middle" => TextAlignment.Center,
            "right" or "flush" => TextAlignment.Right,
            "justified" or "justify" => TextAlignment.Justify,
            _ => TextAlignment.Left
        };
    }

    private static void ApplyInlineTag(
        string tag,
        bool isClose,
        string arg,
        bool lightSurface,
        bool compact,
        Stack<Brush?> colorStack,
        Stack<double?> sizeStack,
        ref int boldDepth,
        ref int italicDepth,
        ref int underlineDepth)
    {
        switch (tag)
        {
            case "b":
                boldDepth = isClose ? Math.Max(0, boldDepth - 1) : boldDepth + 1;
                break;
            case "i":
                italicDepth = isClose ? Math.Max(0, italicDepth - 1) : italicDepth + 1;
                break;
            case "u":
                underlineDepth = isClose ? Math.Max(0, underlineDepth - 1) : underlineDepth + 1;
                break;
            case "color":
                if (isClose)
                {
                    if (colorStack.Count > 0) colorStack.Pop();
                }
                else
                {
                    colorStack.Push(ParseUnityColor(arg, lightSurface));
                }
                break;
            case "size":
                if (isClose)
                {
                    if (sizeStack.Count > 0) sizeStack.Pop();
                }
                else if (!compact && arg.Trim().EndsWith('%') && double.TryParse(arg.Trim().TrimEnd('%'), out double pct) && pct > 0)
                {
                    sizeStack.Push(Math.Clamp(13.0 * (pct / 100.0), 8, 32));
                }
                else if (!compact && double.TryParse(arg, out double sz) && sz > 4 && sz < 60)
                {
                    sizeStack.Push(Math.Clamp(sz * 0.65, 9, 24));
                }
                else
                {
                    sizeStack.Push(null);
                }
                break;
        }
    }

    private static void RenderSyntaxHighlighted(TextBlock tb, string text, bool isRegexMode)
    {
        var rx = isRegexMode ? RegexSyntaxTokenRegex() : TagAndPlaceholderRegex();
        var tagBrush = ResolveTagBrush(tb);
        var placeholderBrush = ResolvePlaceholderBrush(tb);
        int pos = 0;
        foreach (Match match in rx.Matches(text))
        {
            if (match.Index > pos)
            {
                tb.Inlines.Add(new Run(text[pos..match.Index]));
            }

            var run = new Run(match.Value)
            {
                Foreground = match.Groups[1].Success ? tagBrush : placeholderBrush
            };
            tb.Inlines.Add(run);
            pos = match.Index + match.Length;
        }

        if (pos < text.Length)
        {
            tb.Inlines.Add(new Run(text[pos..]));
        }
    }

    private static void OnReferencePropsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock tb)
        {
            RenderReferenceText(tb);
        }
        else if (d is StackPanel sp && sp.ReadLocalValue(ReferenceBlocksTextProperty) != DependencyProperty.UnsetValue)
        {
            RenderReferenceBlocks(sp);
        }
    }

    private static void OnReferenceBlocksPropsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StackPanel sp)
        {
            RenderReferenceBlocks(sp);
        }
    }

    private static void OnHighlightedParagraphIndexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not StackPanel sp) return;
        int highlightIdx = (int)e.NewValue;
        UpdateHighlightedParagraph(sp, highlightIdx);
    }

    private static void UpdateHighlightedParagraph(StackPanel sp, int highlightIdx)
    {
        var accentSoft = sp.TryFindResource("AccentSoftBrush") as Brush
            ?? Application.Current?.TryFindResource("AccentSoftBrush") as Brush
            ?? Brushes.Transparent;

        for (int i = 0; i < sp.Children.Count; i++)
        {
            if (sp.Children[i] is Border border)
            {
                border.Background = i == highlightIdx ? accentSoft : Brushes.Transparent;
            }
        }
    }

    private static void RenderReferenceBlocks(StackPanel sp)
    {
        sp.Children.Clear();
        var raw = GetReferenceBlocksText(sp);
        if (string.IsNullOrEmpty(raw)) return;

        var mode = GetTagDisplayMode(sp);
        bool showSwatches = GetShowColorSwatches(sp);
        double fontSize = GetReferenceFontSize(sp);
        double lineHeight = GetReferenceLineHeight(sp);
        var fontFamily = GetReferenceFontFamily(sp);
        int highlightIdx = GetHighlightedParagraphIndex(sp);
        var accentSoft = sp.TryFindResource("AccentSoftBrush") as Brush
            ?? Application.Current?.TryFindResource("AccentSoftBrush") as Brush
            ?? Brushes.Transparent;
        var textSecondary = sp.TryFindResource("TextSecondaryBrush") as Brush
            ?? Application.Current?.TryFindResource("TextSecondaryBrush") as Brush
            ?? Brushes.LightGray;

        var paras = ParagraphMatcher.SplitParagraphs(raw);
        for (int i = 0; i < paras.Count; i++)
        {
            var tb = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = fontSize,
                LineHeight = lineHeight,
                Foreground = textSecondary
            };
            if (fontFamily != null) tb.FontFamily = fontFamily;
            PopulateReferenceInlines(tb, paras[i].Text, mode, showSwatches);

            var border = new Border
            {
                Tag = i,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(-6, i == 0 ? 0 : 6, -6, 0),
                Background = i == highlightIdx ? accentSoft : Brushes.Transparent,
                Child = tb
            };
            sp.Children.Add(border);
        }
    }

    /// <summary>
    /// Renders read-only reference text (Source ZH / English EN) WITHOUT applying game &lt;color=...&gt; colors
    /// so dark colors like #8B0000 or #3D1400 remain completely legible.
    /// Supports Show | Dim | Hide tag display modes and optional 8px inline color swatches before &lt;color=...&gt; tags.
    /// </summary>
    private static void RenderReferenceText(TextBlock tb)
    {
        tb.Inlines.Clear();
        var raw = GetReferenceText(tb);
        if (string.IsNullOrEmpty(raw)) return;
        PopulateReferenceInlines(tb, raw, GetTagDisplayMode(tb), GetShowColorSwatches(tb));
    }

    private static void PopulateReferenceInlines(TextBlock tb, string raw, string mode, bool showSwatches)
    {
        var normalized = raw.Replace("\r\n", "\n").Replace("\\n", "\n");
        var tagBrush = ResolveTagBrush(tb);
        var placeholderBrush = ResolvePlaceholderBrush(tb);
        var swatchBorderBrush = tb.TryFindResource("BorderStrongBrush") as Brush
            ?? Application.Current?.TryFindResource("BorderStrongBrush") as Brush
            ?? Brushes.Gray;

        int pos = 0;
        foreach (Match match in TagAndPlaceholderRegex().Matches(normalized))
        {
            if (match.Index > pos)
            {
                tb.Inlines.Add(new Run(normalized[pos..match.Index]));
            }

            bool isTag = match.Groups[1].Success;
            if (isTag)
            {
                if (!string.Equals(mode, "Hide", StringComparison.OrdinalIgnoreCase))
                {
                    if (showSwatches && match.Value.StartsWith("<color=", StringComparison.OrdinalIgnoreCase))
                    {
                        var arg = match.Value[7..^1];
                        var color = TryParseUnityColor(arg, lightSurface: false);
                        if (color.HasValue)
                        {
                            var swatch = new Border
                            {
                                Width = 8,
                                Height = 8,
                                CornerRadius = new CornerRadius(2),
                                Background = new SolidColorBrush(color.Value),
                                BorderBrush = swatchBorderBrush,
                                BorderThickness = new Thickness(1),
                                Margin = new Thickness(1, 0, 2, 0),
                                VerticalAlignment = VerticalAlignment.Center
                            };
                            swatch.Background.Freeze();
                            tb.Inlines.Add(new InlineUIContainer(swatch)
                            {
                                BaselineAlignment = BaselineAlignment.Center
                            });
                        }
                    }

                    var run = new Run(match.Value);
                    if (!string.Equals(mode, "Show", StringComparison.OrdinalIgnoreCase))
                    {
                        run.Foreground = tagBrush;
                    }
                    tb.Inlines.Add(run);
                }
            }
            else
            {
                tb.Inlines.Add(new Run(match.Value) { Foreground = placeholderBrush });
            }

            pos = match.Index + match.Length;
        }

        if (pos < normalized.Length)
        {
            tb.Inlines.Add(new Run(normalized[pos..]));
        }
    }

    private static void AddStyledRun(TextBlock tb, string segment, Brush? fg, double? fontSize, bool isBold, bool isItalic, bool isUnderline)
    {
        var run = new Run(segment);
        if (fg != null) run.Foreground = fg;
        if (fontSize.HasValue) run.FontSize = fontSize.Value;
        if (isBold) run.FontWeight = FontWeights.Bold;
        if (isItalic) run.FontStyle = FontStyles.Italic;
        if (isUnderline) run.TextDecorations = TextDecorations.Underline;
        tb.Inlines.Add(run);
    }

    private static Brush? ParseUnityColor(string raw, bool lightSurface)
    {
        var color = TryParseUnityColor(raw, lightSurface);
        if (!color.HasValue) return null;
        var brush = new SolidColorBrush(color.Value);
        brush.Freeze();
        return brush;
    }

    public static Color? TryParseUnityColor(string raw, bool lightSurface = false)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        raw = raw.Trim().Trim('"', '\'');

        var named = raw.ToLowerInvariant() switch
        {
            "red" => "#F87171",
            "green" => "#4ADE80",
            "blue" => "#60A5FA",
            "yellow" => "#FACC15",
            "cyan" or "aqua" => "#22D3EE",
            "magenta" or "fuchsia" => "#E879F9",
            "orange" => "#FB923C",
            "purple" => "#C084FC",
            "lime" => "#A3E635",
            "white" => "#FFFFFF",
            "black" => lightSurface ? "#111827" : "#CBD5E1",
            "grey" or "gray" => "#94A3B8",
            "brown" => lightSurface ? "#78350F" : "#F59E0B",
            "lightblue" => "#7DD3FC",
            "maroon" => "#DC2626",
            "olive" => "#84CC16",
            "silver" => "#CBD5E1",
            "teal" => "#2DD4BF",
            _ => raw
        };

        try
        {
            if (named.StartsWith('#'))
            {
                if (named.Length == 9)
                {
                    named = "#" + named[7..9] + named[1..7];
                }
                return (Color)ColorConverter.ConvertFromString(named);
            }
        }
        catch
        {
            // Ignore malformed color literals
        }
        return null;
    }
}
