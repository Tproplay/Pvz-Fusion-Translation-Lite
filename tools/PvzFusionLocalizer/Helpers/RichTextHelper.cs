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

    [GeneratedRegex(@"<(/?)(color|b|i|u|size|align|alpha)(?:=([^>]+))?>", RegexOptions.IgnoreCase)]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"(?:[ \t]*\n[ \t]*){2,}")]
    private static partial Regex MultiNewlineRegex();

    [GeneratedRegex(@"(<(?:/?)(?:color|b|i|u|size|align|alpha)(?:=[^>]+)?>)|(\{\d+\})", RegexOptions.IgnoreCase)]
    private static partial Regex TagAndPlaceholderRegex();

    [GeneratedRegex(@"(<(?:/?)(?:color|b|i|u|size|align|alpha)(?:=[^>]+)?>)|(\{\d+\}|\$\d+|\\(?:d|D|s|S|w|W|b|B|n|r|t)|[\^\$\(\)\[\]\*\+\?\|])", RegexOptions.IgnoreCase)]
    private static partial Regex RegexSyntaxTokenRegex();

    private static readonly Brush TagSyntaxBrush = CreateFrozenBrush("#F59E0B");
    private static readonly Brush RegexSyntaxBrush = CreateFrozenBrush("#38BDF8");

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
        int pos = 0;
        foreach (Match match in rx.Matches(text))
        {
            if (match.Index > pos)
            {
                tb.Inlines.Add(new Run(text[pos..match.Index]));
            }

            var run = new Run(match.Value)
            {
                Foreground = match.Groups[1].Success ? TagSyntaxBrush : RegexSyntaxBrush,
                FontWeight = FontWeights.SemiBold
            };
            tb.Inlines.Add(run);
            pos = match.Index + match.Length;
        }

        if (pos < text.Length)
        {
            tb.Inlines.Add(new Run(text[pos..]));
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
