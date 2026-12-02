using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace PvzFusionLocalizer.Helpers;

public static partial class RichTextHelper
{
    public static readonly DependencyProperty UnityTextProperty =
        DependencyProperty.RegisterAttached(
            "UnityText",
            typeof(string),
            typeof(RichTextHelper),
            new PropertyMetadata(string.Empty, OnUnityTextChanged));

    public static string GetUnityText(DependencyObject obj) => (string)obj.GetValue(UnityTextProperty);
    public static void SetUnityText(DependencyObject obj, string value) => obj.SetValue(UnityTextProperty, value);

    [GeneratedRegex(@"<(/?)(color|b|i|u|size|align)(?:=([^>]+))?>", RegexOptions.IgnoreCase)]
    private static partial Regex TagRegex();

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

    private static void OnUnityTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Inlines.Clear();

        var raw = e.NewValue as string;
        if (string.IsNullOrEmpty(raw))
        {
            tb.Inlines.Add(new Run("Live Unity rich-text preview appears here...")
            {
                FontStyle = FontStyles.Italic,
                Foreground = Brushes.Gray
            });
            return;
        }

        var text = raw.Replace("\\n", "\n");

        var colorStack = new Stack<Brush?>();
        var sizeStack = new Stack<double?>();
        int boldDepth = 0;
        int italicDepth = 0;

        int pos = 0;
        foreach (Match match in TagRegex().Matches(text))
        {
            if (match.Index > pos)
            {
                AddStyledRun(tb, text[pos..match.Index],
                    colorStack.Count > 0 ? colorStack.Peek() : null,
                    sizeStack.Count > 0 ? sizeStack.Peek() : null,
                    boldDepth > 0,
                    italicDepth > 0);
            }

            bool isClose = match.Groups[1].Value == "/";
            string tag = match.Groups[2].Value.ToLowerInvariant();
            string arg = match.Groups[3].Value.Trim();

            switch (tag)
            {
                case "b":
                    boldDepth = isClose ? Math.Max(0, boldDepth - 1) : boldDepth + 1;
                    break;
                case "i":
                    italicDepth = isClose ? Math.Max(0, italicDepth - 1) : italicDepth + 1;
                    break;
                case "color":
                    if (isClose)
                    {
                        if (colorStack.Count > 0) colorStack.Pop();
                    }
                    else
                    {
                        colorStack.Push(ParseUnityColor(arg));
                    }
                    break;
                case "size":
                    if (isClose)
                    {
                        if (sizeStack.Count > 0) sizeStack.Pop();
                    }
                    else if (double.TryParse(arg, out double sz) && sz > 4 && sz < 80)
                    {
                        sizeStack.Push(Math.Clamp(sz * 0.65, 9, 26));
                    }
                    else
                    {
                        sizeStack.Push(null);
                    }
                    break;
            }

            pos = match.Index + match.Length;
        }

        if (pos < text.Length)
        {
            AddStyledRun(tb, text[pos..],
                colorStack.Count > 0 ? colorStack.Peek() : null,
                sizeStack.Count > 0 ? sizeStack.Peek() : null,
                boldDepth > 0,
                italicDepth > 0);
        }
    }

    private static void AddStyledRun(TextBlock tb, string segment, Brush? fg, double? fontSize, bool isBold, bool isItalic)
    {
        var run = new Run(segment);
        if (fg != null) run.Foreground = fg;
        if (fontSize.HasValue) run.FontSize = fontSize.Value;
        if (isBold) run.FontWeight = FontWeights.Bold;
        if (isItalic) run.FontStyle = FontStyles.Italic;
        tb.Inlines.Add(run);
    }

    private static Brush? ParseUnityColor(string raw)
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
            "black" => "#111827",
            "grey" or "gray" => "#94A3B8",
            "brown" => "#D97706",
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
                var color = (Color)ColorConverter.ConvertFromString(named);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch
        {
            // Ignore malformed color literals
        }
        return null;
    }
}
