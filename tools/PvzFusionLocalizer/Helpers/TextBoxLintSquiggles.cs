using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.Helpers;

/// <summary>
/// Renders syntax-colored text letters for &lt;color=...&gt; spans and matched opening/closing tags,
/// draws IDE-style yellow wavy ("snake") underlines beneath lint warning spans inside a TextBox,
/// and supports Ctrl+Click on any &lt;color=...&gt; tag to open the color picker.
/// </summary>
public static class TextBoxLintSquiggles
{
    public static readonly DependencyProperty SpansProperty =
        DependencyProperty.RegisterAttached(
            "Spans",
            typeof(IReadOnlyList<LintSpan>),
            typeof(TextBoxLintSquiggles),
            new PropertyMetadata(null, OnOverlayDataChanged));

    public static readonly DependencyProperty TagPairsProperty =
        DependencyProperty.RegisterAttached(
            "TagPairs",
            typeof(IReadOnlyList<TagPairSpan>),
            typeof(TextBoxLintSquiggles),
            new PropertyMetadata(null, OnOverlayDataChanged));

    private static readonly DependencyProperty AdornerProperty =
        DependencyProperty.RegisterAttached(
            "Adorner",
            typeof(LintSquiggleAdorner),
            typeof(TextBoxLintSquiggles));

    public static IReadOnlyList<LintSpan>? GetSpans(DependencyObject obj) =>
        (IReadOnlyList<LintSpan>?)obj.GetValue(SpansProperty);

    public static void SetSpans(DependencyObject obj, IReadOnlyList<LintSpan>? value) =>
        obj.SetValue(SpansProperty, value);

    public static IReadOnlyList<TagPairSpan>? GetTagPairs(DependencyObject obj) =>
        (IReadOnlyList<TagPairSpan>?)obj.GetValue(TagPairsProperty);

    public static void SetTagPairs(DependencyObject obj, IReadOnlyList<TagPairSpan>? value) =>
        obj.SetValue(TagPairsProperty, value);

    public static TagPairSpan? FindColorTagAtIndex(TextBox tb, int charIndex)
    {
        var pairs = GetTagPairs(tb);
        if (pairs == null) return null;

        foreach (var pair in pairs)
        {
            if (pair.TagName != "color") continue;
            if (charIndex >= pair.OpenStart && charIndex <= pair.OpenStart + pair.OpenLength)
                return pair;
            if (pair.CloseStart >= 0 && charIndex >= pair.CloseStart && charIndex <= pair.CloseStart + pair.CloseLength)
                return pair;
        }
        return null;
    }

    private static void OnOverlayDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;

        var adorner = (LintSquiggleAdorner?)tb.GetValue(AdornerProperty);
        if (adorner == null)
        {
            tb.Loaded -= OnTextBoxLoaded;
            tb.Loaded += OnTextBoxLoaded;
            tb.TextChanged -= OnTextBoxUpdated;
            tb.TextChanged += OnTextBoxUpdated;
            tb.SizeChanged -= OnTextBoxUpdated;
            tb.SizeChanged += OnTextBoxUpdated;
            tb.IsVisibleChanged -= OnIsVisibleChanged;
            tb.IsVisibleChanged += OnIsVisibleChanged;
            tb.PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;
            tb.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
            tb.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));

            if (tb.IsLoaded)
            {
                AttachAdorner(tb);
            }
        }
        else
        {
            SyncTextBoxForeground(tb);
            adorner.Update(GetSpans(tb), GetTagPairs(tb));
        }
    }

    private static void SyncTextBoxForeground(TextBox tb)
    {
        if (tb.CaretBrush == null || Equals(tb.CaretBrush, Brushes.Transparent))
        {
            tb.CaretBrush = tb.TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.White;
        }
        if (!Equals(tb.Foreground, Brushes.Transparent))
        {
            tb.Foreground = Brushes.Transparent;
        }
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBox tb) return;
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;

        int idx = tb.GetCharacterIndexFromPoint(e.GetPosition(tb), snapToText: true);
        var tag = FindColorTagAtIndex(tb, idx);
        if (tag == null) return;

        e.Handled = true;
        var rect = tb.GetRectFromCharacterIndex(tag.OpenStart);
        UnityColorPickerPopup.OpenForTextBox(tb, tag, tb, rect);
    }

    private static void OnTextBoxLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            AttachAdorner(tb);
        }
    }

    private static void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            var adorner = (LintSquiggleAdorner?)tb.GetValue(AdornerProperty);
            adorner?.InvalidateVisual();
        }
    }

    private static void OnTextBoxUpdated(object sender, EventArgs e)
    {
        if (sender is TextBox tb)
        {
            var adorner = (LintSquiggleAdorner?)tb.GetValue(AdornerProperty);
            adorner?.ScheduleRender();
        }
    }

    private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            var adorner = (LintSquiggleAdorner?)tb.GetValue(AdornerProperty);
            adorner?.InvalidateVisual();
        }
    }

    private static void AttachAdorner(TextBox tb)
    {
        SyncTextBoxForeground(tb);

        if (tb.GetValue(AdornerProperty) is LintSquiggleAdorner existing)
        {
            existing.Update(GetSpans(tb), GetTagPairs(tb));
            return;
        }

        var layer = AdornerLayer.GetAdornerLayer(tb);
        if (layer == null) return;

        var adorner = new LintSquiggleAdorner(tb);
        tb.SetValue(AdornerProperty, adorner);
        layer.Add(adorner);
        adorner.Update(GetSpans(tb), GetTagPairs(tb));
    }

    private sealed class LintSquiggleAdorner : Adorner
    {
        private static readonly Dictionary<Color, Brush> BrushCache = new();
        private static readonly Pen YellowSquigglePen = CreateFrozenPen(Color.FromRgb(0xFA, 0xCC, 0x15), 1.4);
        private static readonly Brush[] PairTextBrushes = CreatePairTextBrushes();

        private IReadOnlyList<LintSpan> _spans = Array.Empty<LintSpan>();
        private IReadOnlyList<TagPairSpan> _tagPairs = Array.Empty<TagPairSpan>();
        private string _cachedText = string.Empty;
        private Brush? _cachedDefaultBrush;
        private Brush[] _charBrushes = Array.Empty<Brush>();

        public LintSquiggleAdorner(TextBox adornedElement) : base(adornedElement)
        {
            IsHitTestVisible = false;
        }

        private static Brush GetFrozenBrush(Color c)
        {
            if (BrushCache.TryGetValue(c, out var existing)) return existing;
            var b = new SolidColorBrush(c);
            b.Freeze();
            BrushCache[c] = b;
            return b;
        }

        private static Pen CreateFrozenPen(Color color, double thickness)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            var pen = new Pen(brush, thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            return pen;
        }

        private static Brush[] CreatePairTextBrushes()
        {
            Color[] colors =
            {
                Color.FromRgb(0x38, 0xBD, 0xF8), // Cyan
                Color.FromRgb(0xC0, 0x84, 0xFC), // Violet
                Color.FromRgb(0x34, 0xD3, 0x99), // Emerald
                Color.FromRgb(0xF4, 0x72, 0xB6), // Pink
                Color.FromRgb(0xFB, 0x92, 0x3C), // Orange
                Color.FromRgb(0x60, 0xA5, 0xFA), // Blue
            };

            var result = new Brush[colors.Length];
            for (int i = 0; i < colors.Length; i++)
            {
                result[i] = GetFrozenBrush(colors[i]);
            }
            return result;
        }

        public void Update(IReadOnlyList<LintSpan>? spans, IReadOnlyList<TagPairSpan>? tagPairs)
        {
            _spans = spans ?? Array.Empty<LintSpan>();
            _tagPairs = tagPairs ?? Array.Empty<TagPairSpan>();
            _cachedText = string.Empty;
            ScheduleRender();
        }

        public void ScheduleRender()
        {
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, InvalidateVisual);
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (AdornedElement is not TextBox tb || !tb.IsVisible || !tb.IsLoaded || !tb.IsMeasureValid || !tb.IsArrangeValid || tb.ActualWidth <= 0 || tb.ActualHeight <= 0)
            {
                return;
            }

            var text = tb.Text;
            if (string.IsNullOrEmpty(text)) return;

            var clipRect = new Rect(4, 3, Math.Max(0, tb.ActualWidth - 8), Math.Max(0, tb.ActualHeight - 6));
            if (clipRect.IsEmpty || clipRect.Width <= 0 || clipRect.Height <= 0) return;

            drawingContext.PushClip(new RectangleGeometry(clipRect));
            try
            {
                int lineCount = tb.LineCount;
                if (lineCount <= 0) return;

                int rawFirst = tb.GetFirstVisibleLineIndex();
                int rawLast = tb.GetLastVisibleLineIndex();
                if (rawFirst < 0 || rawLast < 0) return;

                int firstLine = Math.Clamp(rawFirst, 0, lineCount - 1);
                int lastLine = Math.Clamp(rawLast, firstLine, lineCount - 1);

                EnsureCharBrushes(tb, text);
                DrawVisibleColoredLines(drawingContext, tb, text, firstLine, lastLine);

                if (_spans.Count > 0)
                {
                    DrawVisibleSquiggles(drawingContext, tb, text, firstLine, lastLine);
                }
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException or IndexOutOfRangeException)
            {
                // Layout can be mid-update when switching tables; next render pass will repaint cleanly.
            }
            finally
            {
                drawingContext.Pop();
            }
        }

        private void EnsureCharBrushes(TextBox tb, string text)
        {
            var defaultBrush = tb.TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.White;
            if (ReferenceEquals(_cachedText, text) && ReferenceEquals(_cachedDefaultBrush, defaultBrush) && _charBrushes.Length == text.Length)
            {
                return;
            }

            _cachedText = text;
            _cachedDefaultBrush = defaultBrush;
            var brushes = new Brush[text.Length];
            Array.Fill(brushes, defaultBrush);

            foreach (var pair in _tagPairs.Where(p => p.TagName == "color").OrderBy(p => p.OpenStart))
            {
                var parsed = RichTextHelper.TryParseUnityColor(pair.ColorArg);
                if (!parsed.HasValue) continue;

                var b = GetFrozenBrush(parsed.Value);
                int spanEnd = pair.CloseStart >= 0
                    ? Math.Min(text.Length, pair.CloseStart + pair.CloseLength)
                    : text.Length;
                for (int i = Math.Max(0, pair.OpenStart); i < spanEnd; i++)
                {
                    brushes[i] = b;
                }
            }

            foreach (var pair in _tagPairs.Where(p => p.TagName != "color"))
            {
                var b = pair.CloseStart >= 0
                    ? PairTextBrushes[Math.Abs(pair.PairIndex) % PairTextBrushes.Length]
                    : GetFrozenBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
                for (int i = Math.Max(0, pair.OpenStart); i < Math.Min(text.Length, pair.OpenStart + pair.OpenLength); i++)
                {
                    brushes[i] = b;
                }
                if (pair.CloseStart >= 0)
                {
                    for (int i = Math.Max(0, pair.CloseStart); i < Math.Min(text.Length, pair.CloseStart + pair.CloseLength); i++)
                    {
                        brushes[i] = b;
                    }
                }
            }

            // Highlight placeholders ({0}, {1}, $1) in Info blue
            var placeholderBrush = GetFrozenBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\{[0-9]+\}|\$[0-9]+"))
            {
                for (int i = m.Index; i < Math.Min(text.Length, m.Index + m.Length); i++)
                {
                    brushes[i] = placeholderBrush;
                }
            }

            _charBrushes = brushes;
        }

        private void DrawVisibleColoredLines(DrawingContext dc, TextBox tb, string text, int firstLine, int lastLine)
        {
            var typeface = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
            double ppd = VisualTreeHelper.GetDpi(tb).PixelsPerDip;
            int lineCount = tb.LineCount;
            int maxLine = Math.Min(lastLine, lineCount - 1);

            for (int line = firstLine; line <= maxLine; line++)
            {
                int lineStart = tb.GetCharacterIndexFromLineIndex(line);
                int lineLen = tb.GetLineLength(line);
                if (lineStart < 0 || lineStart >= text.Length || lineStart >= _charBrushes.Length || lineLen <= 0) continue;

                int lineEnd = Math.Min(Math.Min(text.Length, _charBrushes.Length), lineStart + lineLen);
                while (lineEnd > lineStart && (text[lineEnd - 1] is '\r' or '\n'))
                {
                    lineEnd--;
                }
                if (lineEnd <= lineStart) continue;

                int runStart = lineStart;
                Brush runBrush = _charBrushes[lineStart];

                for (int i = lineStart + 1; i <= lineEnd; i++)
                {
                    if (i == lineEnd || !ReferenceEquals(_charBrushes[i], runBrush))
                    {
                        var r = tb.GetRectFromCharacterIndex(runStart, trailingEdge: false);
                        if (!r.IsEmpty)
                        {
                            var ft = new FormattedText(
                                text[runStart..i],
                                CultureInfo.CurrentUICulture,
                                tb.FlowDirection,
                                typeface,
                                tb.FontSize,
                                runBrush,
                                ppd);
                            dc.DrawText(ft, new Point(r.Left, r.Top));
                        }
                        if (i < lineEnd)
                        {
                            runStart = i;
                            runBrush = _charBrushes[i];
                        }
                    }
                }
            }
        }

        private void DrawVisibleSquiggles(DrawingContext dc, TextBox tb, string text, int firstLine, int lastLine)
        {
            int lineCount = tb.LineCount;
            int maxLine = Math.Min(lastLine, lineCount - 1);
            int visStart = tb.GetCharacterIndexFromLineIndex(firstLine);
            int visEnd = Math.Min(text.Length, tb.GetCharacterIndexFromLineIndex(maxLine) + tb.GetLineLength(maxLine));

            foreach (var span in _spans)
            {
                int spanStart = Math.Clamp(span.Start, 0, text.Length);
                int spanEnd = Math.Clamp(span.Start + span.Length, 0, text.Length);
                if (spanEnd <= visStart || spanStart >= visEnd) continue;

                for (int line = firstLine; line <= maxLine; line++)
                {
                    int lineStart = tb.GetCharacterIndexFromLineIndex(line);
                    int lineLen = tb.GetLineLength(line);
                    int lineEnd = Math.Min(text.Length, lineStart + lineLen);
                    while (lineEnd > lineStart && (text[lineEnd - 1] is '\r' or '\n')) lineEnd--;

                    int segStart = Math.Max(spanStart, lineStart);
                    int segEnd = Math.Min(spanEnd, lineEnd);
                    if (segEnd <= segStart) continue;

                    var r1 = tb.GetRectFromCharacterIndex(segStart, trailingEdge: false);
                    var r2 = tb.GetRectFromCharacterIndex(segEnd - 1, trailingEdge: true);
                    if (r1.IsEmpty || r2.IsEmpty) continue;

                    double x1 = Math.Min(r1.Left, r2.Left);
                    double x2 = Math.Max(r1.Right, r2.Right);
                    if (x2 > x1 + 1.0)
                    {
                        DrawSquiggleSegment(dc, x1, x2, r1.Bottom);
                    }
                }
            }
        }

        private static void DrawSquiggleSegment(DrawingContext dc, double x1, double x2, double bottom)
        {
            double yBase = bottom - 1.5;
            const double step = 3.0;
            const double amp = 1.5;

            var geom = new StreamGeometry();
            using (var ctx = geom.Open())
            {
                ctx.BeginFigure(new Point(x1, yBase), isFilled: false, isClosed: false);
                double x = x1;
                bool up = true;
                while (x < x2)
                {
                    double nextX = Math.Min(x + step, x2);
                    double y = up ? yBase - amp : yBase + amp;
                    ctx.LineTo(new Point(nextX, y), isStroked: true, isSmoothJoin: false);
                    x = nextX;
                    up = !up;
                }
            }
            geom.Freeze();
            dc.DrawGeometry(null, YellowSquigglePen, geom);
        }
    }
}
