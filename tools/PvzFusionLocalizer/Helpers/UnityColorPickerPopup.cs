using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PvzFusionLocalizer.Services;

namespace PvzFusionLocalizer.Helpers;

/// <summary>
/// VS Code-style HSV + Alpha + Hue color picker popup for editing or inserting Unity &lt;color=...&gt; tags.
/// </summary>
public sealed class UnityColorPickerPopup
{
    private readonly Popup _popup;
    private readonly Border _headerSwatch;
    private readonly TextBlock _hexLabel;
    private readonly Grid _svHost;
    private readonly Border _svHueLayer;
    private readonly Ellipse _svThumb;
    private readonly Grid _alphaHost;
    private readonly Border _alphaOverlay;
    private readonly Border _alphaThumb;
    private readonly Grid _hueHost;
    private readonly Border _hueThumb;

    private double _hue;        // 0..360
    private double _sat = 1.0;  // 0..1
    private double _val = 1.0;  // 0..1
    private byte _alpha = 255;  // 0..255
    private bool _draggingSv;
    private bool _draggingAlpha;
    private bool _draggingHue;
    private Action<string>? _onHexChanged;
    private Action? _onDragStarted;
    private Action? _onDragEnded;

    private const double SvWidth = 200;
    private const double SvHeight = 150;
    private const double BarWidth = 22;

    public UnityColorPickerPopup()
    {
        _headerSwatch = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 8, 0)
        };

        _hexLabel = new TextBlock
        {
            Text = "#FFFFFF",
            FontFamily = new FontFamily("Cascadia Code, Consolas, monospace"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)),
            VerticalAlignment = VerticalAlignment.Center
        };

        var headerContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerContent.Children.Add(_headerSwatch);
        headerContent.Children.Add(_hexLabel);

        var headerBorder = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(6, 6, 0, 0),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 0, 8),
            Child = headerContent
        };

        // 2D Saturation / Value canvas
        _svHueLayer = new Border { Background = Brushes.Red };
        var whiteGrad = new Border
        {
            Background = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), new Point(0, 0.5), new Point(1, 0.5))
        };
        var blackGrad = new Border
        {
            Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, new Point(0.5, 0), new Point(0.5, 1))
        };
        _svThumb = new Ellipse
        {
            Width = 12,
            Height = 12,
            Stroke = Brushes.White,
            StrokeThickness = 2,
            Fill = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        };
        var svThumbShadow = new Canvas { IsHitTestVisible = false };
        svThumbShadow.Children.Add(_svThumb);

        _svHost = new Grid
        {
            Width = SvWidth,
            Height = SvHeight,
            ClipToBounds = true,
            Cursor = Cursors.Cross
        };
        _svHost.Children.Add(_svHueLayer);
        _svHost.Children.Add(whiteGrad);
        _svHost.Children.Add(blackGrad);
        _svHost.Children.Add(svThumbShadow);
        _svHost.MouseLeftButtonDown += OnSvMouseDown;
        _svHost.MouseMove += OnSvMouseMove;
        _svHost.MouseLeftButtonUp += OnMouseUpCapture;

        // Alpha bar
        var checkerBrush = CreateCheckerboardBrush();
        var alphaBg = new Border { Background = checkerBrush };
        _alphaOverlay = new Border();
        _alphaThumb = new Border
        {
            Height = 4,
            Width = BarWidth + 2,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)),
            Background = Brushes.White,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        };
        var alphaCanvas = new Canvas { IsHitTestVisible = false };
        alphaCanvas.Children.Add(_alphaThumb);

        _alphaHost = new Grid
        {
            Width = BarWidth,
            Height = SvHeight,
            Margin = new Thickness(8, 0, 0, 0),
            Cursor = Cursors.SizeNS
        };
        _alphaHost.Children.Add(alphaBg);
        _alphaHost.Children.Add(_alphaOverlay);
        _alphaHost.Children.Add(alphaCanvas);
        _alphaHost.MouseLeftButtonDown += OnAlphaMouseDown;
        _alphaHost.MouseMove += OnAlphaMouseMove;
        _alphaHost.MouseLeftButtonUp += OnMouseUpCapture;

        // Hue bar
        var hueStops = new GradientStopCollection
        {
            new(Color.FromRgb(255, 0, 0), 0.000),
            new(Color.FromRgb(255, 255, 0), 0.167),
            new(Color.FromRgb(0, 255, 0), 0.333),
            new(Color.FromRgb(0, 255, 255), 0.500),
            new(Color.FromRgb(0, 0, 255), 0.667),
            new(Color.FromRgb(255, 0, 255), 0.833),
            new(Color.FromRgb(255, 0, 0), 1.000),
        };
        var hueBar = new Border
        {
            Background = new LinearGradientBrush(hueStops, new Point(0.5, 0), new Point(0.5, 1))
        };
        _hueThumb = new Border
        {
            Height = 4,
            Width = BarWidth + 2,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)),
            Background = Brushes.White,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        };
        var hueCanvas = new Canvas { IsHitTestVisible = false };
        hueCanvas.Children.Add(_hueThumb);

        _hueHost = new Grid
        {
            Width = BarWidth,
            Height = SvHeight,
            Margin = new Thickness(8, 0, 0, 0),
            Cursor = Cursors.SizeNS
        };
        _hueHost.Children.Add(hueBar);
        _hueHost.Children.Add(hueCanvas);
        _hueHost.MouseLeftButtonDown += OnHueMouseDown;
        _hueHost.MouseMove += OnHueMouseMove;
        _hueHost.MouseLeftButtonUp += OnMouseUpCapture;

        var bodyRow = new StackPanel { Orientation = Orientation.Horizontal };
        bodyRow.Children.Add(_svHost);
        bodyRow.Children.Add(_alphaHost);
        bodyRow.Children.Add(_hueHost);

        var rootStack = new StackPanel();
        rootStack.Children.Add(headerBorder);
        rootStack.Children.Add(bodyRow);

        var outerBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1B)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3F, 0x3F, 0x46)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            Child = rootStack
        };

        _popup = new Popup
        {
            AllowsTransparency = true,
            StaysOpen = false,
            Placement = PlacementMode.Bottom,
            Child = outerBorder
        };
    }

    public static void OpenForTextBox(TextBox tb, TagPairSpan? existingTag, UIElement? placementTarget = null, Rect? placementRect = null)
    {
        var picker = new UnityColorPickerPopup();
        Color initial = Colors.White;
        int replaceStart;
        int replaceLen;
        IDisposable? activeChangeBlock = null;

        void EndBlock()
        {
            activeChangeBlock?.Dispose();
            activeChangeBlock = null;
        }

        if (existingTag != null)
        {
            replaceStart = existingTag.ArgStart;
            replaceLen = existingTag.ArgLength;
            initial = RichTextHelper.TryParseUnityColor(existingTag.ColorArg) ?? Colors.White;
        }
        else
        {
            int selStart = tb.SelectionStart;
            int selLen = tb.SelectionLength;
            string selected = selLen > 0 ? tb.SelectedText : string.Empty;
            string insert = $"<color=#FFFFFF>{selected}</color>";
            using (tb.DeclareChangeBlock())
            {
                tb.Select(selStart, selLen);
                tb.SelectedText = insert;
            }
            replaceStart = selStart + "<color=".Length;
            replaceLen = "#FFFFFF".Length;
            tb.Select(replaceStart + replaceLen + 1 + selected.Length, 0);
        }

        picker.SetColor(initial);
        picker._onDragStarted = () =>
        {
            if (activeChangeBlock == null)
            {
                activeChangeBlock = tb.DeclareChangeBlock();
            }
        };
        picker._onDragEnded = EndBlock;
        picker._onHexChanged = hex =>
        {
            if (replaceStart < 0 || replaceStart + replaceLen > tb.Text.Length) return;
            IDisposable? localBlock = activeChangeBlock == null ? tb.DeclareChangeBlock() : null;
            try
            {
                tb.Select(replaceStart, replaceLen);
                tb.SelectedText = hex;
                replaceLen = hex.Length;
                tb.Select(replaceStart + replaceLen, 0);
            }
            finally
            {
                localBlock?.Dispose();
            }
        };

        picker._popup.Closed += (_, _) =>
        {
            EndBlock();
            tb.Focus();
        };

        picker._popup.PlacementTarget = placementTarget ?? tb;
        if (placementRect.HasValue)
        {
            picker._popup.Placement = PlacementMode.Relative;
            picker._popup.HorizontalOffset = placementRect.Value.Left;
            picker._popup.VerticalOffset = placementRect.Value.Bottom + 4;
        }
        else
        {
            picker._popup.Placement = PlacementMode.Bottom;
        }
        picker._popup.IsOpen = true;
    }

    public static string FormatUnityHex(Color c) =>
        c.A == 255
            ? $"#{c.R:X2}{c.G:X2}{c.B:X2}"
            : $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}";

    private void SetColor(Color c)
    {
        RgbToHsv(c, out _hue, out _sat, out _val);
        _alpha = c.A;
        UpdateVisuals(notify: false);
    }

    private void UpdateVisuals(bool notify)
    {
        var pureHue = HsvToColor(_hue, 1.0, 1.0, 255);
        _svHueLayer.Background = new SolidColorBrush(pureHue);

        var currentOpaque = HsvToColor(_hue, _sat, _val, 255);
        _alphaOverlay.Background = new LinearGradientBrush(
            currentOpaque,
            Color.FromArgb(0, currentOpaque.R, currentOpaque.G, currentOpaque.B),
            new Point(0.5, 0),
            new Point(0.5, 1));

        var current = Color.FromArgb(_alpha, currentOpaque.R, currentOpaque.G, currentOpaque.B);
        _headerSwatch.Background = new SolidColorBrush(current);
        var hex = FormatUnityHex(current);
        _hexLabel.Text = hex.ToLowerInvariant();

        Canvas.SetLeft(_svThumb, Math.Clamp(_sat * SvWidth - 6, -6, SvWidth - 6));
        Canvas.SetTop(_svThumb, Math.Clamp((1.0 - _val) * SvHeight - 6, -6, SvHeight - 6));
        Canvas.SetTop(_alphaThumb, Math.Clamp((1.0 - _alpha / 255.0) * SvHeight - 2, 0, SvHeight - 4));
        Canvas.SetTop(_hueThumb, Math.Clamp((_hue / 360.0) * SvHeight - 2, 0, SvHeight - 4));

        if (notify)
        {
            _onHexChanged?.Invoke(hex);
        }
    }

    private void OnSvMouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingSv = true;
        _onDragStarted?.Invoke();
        _svHost.CaptureMouse();
        UpdateSvFromPoint(e.GetPosition(_svHost));
    }

    private void OnSvMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingSv) UpdateSvFromPoint(e.GetPosition(_svHost));
    }

    private void UpdateSvFromPoint(Point p)
    {
        _sat = Math.Clamp(p.X / SvWidth, 0, 1);
        _val = Math.Clamp(1.0 - p.Y / SvHeight, 0, 1);
        UpdateVisuals(notify: true);
    }

    private void OnAlphaMouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingAlpha = true;
        _onDragStarted?.Invoke();
        _alphaHost.CaptureMouse();
        UpdateAlphaFromPoint(e.GetPosition(_alphaHost));
    }

    private void OnAlphaMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingAlpha) UpdateAlphaFromPoint(e.GetPosition(_alphaHost));
    }

    private void UpdateAlphaFromPoint(Point p)
    {
        _alpha = (byte)Math.Clamp(Math.Round((1.0 - p.Y / SvHeight) * 255.0), 0, 255);
        UpdateVisuals(notify: true);
    }

    private void OnHueMouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingHue = true;
        _onDragStarted?.Invoke();
        _hueHost.CaptureMouse();
        UpdateHueFromPoint(e.GetPosition(_hueHost));
    }

    private void OnHueMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingHue) UpdateHueFromPoint(e.GetPosition(_hueHost));
    }

    private void UpdateHueFromPoint(Point p)
    {
        _hue = Math.Clamp(p.Y / SvHeight, 0, 1) * 360.0;
        if (_hue >= 360.0) _hue = 359.9;
        UpdateVisuals(notify: true);
    }

    private void OnMouseUpCapture(object sender, MouseButtonEventArgs e)
    {
        _draggingSv = false;
        _draggingAlpha = false;
        _draggingHue = false;
        _onDragEnded?.Invoke();
        if (sender is UIElement el && el.IsMouseCaptured)
        {
            el.ReleaseMouseCapture();
        }
    }

    private static DrawingBrush CreateCheckerboardBrush()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)), null, new RectangleGeometry(new Rect(0, 0, 4, 4))));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)), null, new RectangleGeometry(new Rect(4, 4, 4, 4))));
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 8, 8),
            ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    private static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        h = 0;
        if (delta > 1e-6)
        {
            if (Math.Abs(max - r) < 1e-6) h = 60.0 * (((g - b) / delta) % 6.0);
            else if (Math.Abs(max - g) < 1e-6) h = 60.0 * (((b - r) / delta) + 2.0);
            else h = 60.0 * (((r - g) / delta) + 4.0);
            if (h < 0) h += 360.0;
        }
        s = max <= 1e-6 ? 0 : delta / max;
        v = max;
    }

    private static Color HsvToColor(double h, double s, double v, byte alpha)
    {
        double c = v * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = v - c;
        double r1 = 0, g1 = 0, b1 = 0;
        if (h < 60) { r1 = c; g1 = x; }
        else if (h < 120) { r1 = x; g1 = c; }
        else if (h < 180) { g1 = c; b1 = x; }
        else if (h < 240) { g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; b1 = c; }
        else { r1 = c; b1 = x; }

        return Color.FromArgb(
            alpha,
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255));
    }
}
