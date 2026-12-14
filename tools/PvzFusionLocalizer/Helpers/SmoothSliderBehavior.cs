using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PvzFusionLocalizer.Helpers;

/// <summary>
/// Attached behavior that gives WPF Sliders smooth track-click interpolation
/// instead of instantaneous jumps, while keeping Thumb dragging 1:1 responsive.
/// </summary>
public static class SmoothSliderBehavior
{
    private const double AnimationDurationMs = 170.0;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(SmoothSliderBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty AnimationStateProperty =
        DependencyProperty.RegisterAttached(
            "AnimationState",
            typeof(SliderAnimationState),
            typeof(SmoothSliderBehavior),
            new PropertyMetadata(null));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Slider slider) return;

        if ((bool)e.NewValue)
        {
            slider.PreviewMouseLeftButtonDown += OnSliderPreviewMouseLeftButtonDown;
            slider.Unloaded += OnSliderUnloaded;
        }
        else
        {
            slider.PreviewMouseLeftButtonDown -= OnSliderPreviewMouseLeftButtonDown;
            slider.Unloaded -= OnSliderUnloaded;
            CancelAnimation(slider);
        }
    }

    private static void OnSliderUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Slider slider)
        {
            CancelAnimation(slider);
        }
    }

    private static void OnSliderPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider) return;

        // If the user clicked directly on the Thumb, cancel any pending animation and let normal drag proceed.
        if (IsInsideThumb(e.OriginalSource as DependencyObject))
        {
            CancelAnimation(slider);
            return;
        }

        if (slider.Template?.FindName("PART_Track", slider) is not Track track) return;

        double target = track.ValueFromPoint(e.GetPosition(track));
        if (double.IsNaN(target) || double.IsInfinity(target)) return;

        target = Math.Clamp(target, slider.Minimum, slider.Maximum);
        if (slider.IsSnapToTickEnabled && slider.TickFrequency > 0)
        {
            double step = slider.TickFrequency;
            target = Math.Round((target - slider.Minimum) / step) * step + slider.Minimum;
            target = Math.Clamp(target, slider.Minimum, slider.Maximum);
        }

        e.Handled = true;
        slider.Focus();
        AnimateTo(slider, target);
    }

    private static bool IsInsideThumb(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is Thumb) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private static void AnimateTo(Slider slider, double targetValue)
    {
        CancelAnimation(slider);

        double startValue = slider.Value;
        if (Math.Abs(targetValue - startValue) < 1e-4)
        {
            slider.SetCurrentValue(RangeBase.ValueProperty, targetValue);
            return;
        }

        var state = new SliderAnimationState(slider, startValue, targetValue);
        slider.SetValue(AnimationStateProperty, state);
        state.Start();
    }

    private static void CancelAnimation(Slider slider)
    {
        if (slider.GetValue(AnimationStateProperty) is SliderAnimationState state)
        {
            state.Stop();
            slider.ClearValue(AnimationStateProperty);
        }
    }

    private sealed class SliderAnimationState
    {
        private readonly Slider _slider;
        private readonly double _startValue;
        private readonly double _targetValue;
        private readonly Stopwatch _stopwatch = new();
        private bool _active;

        public SliderAnimationState(Slider slider, double startValue, double targetValue)
        {
            _slider = slider;
            _startValue = startValue;
            _targetValue = targetValue;
        }

        public void Start()
        {
            _active = true;
            _stopwatch.Start();
            CompositionTarget.Rendering += OnRendering;
        }

        public void Stop()
        {
            if (!_active) return;
            _active = false;
            _stopwatch.Stop();
            CompositionTarget.Rendering -= OnRendering;
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            if (!_active) return;

            double t = Math.Clamp(_stopwatch.Elapsed.TotalMilliseconds / AnimationDurationMs, 0.0, 1.0);
            // Cubic ease-out: 1 - (1 - t)^3
            double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
            double current = _startValue + (_targetValue - _startValue) * eased;

            _slider.SetCurrentValue(RangeBase.ValueProperty, current);

            if (t >= 1.0)
            {
                _slider.SetCurrentValue(RangeBase.ValueProperty, _targetValue);
                Stop();
                _slider.ClearValue(AnimationStateProperty);
            }
        }
    }
}
