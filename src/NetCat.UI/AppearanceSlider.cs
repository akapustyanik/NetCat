using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace NetCat.UI;

public sealed class AppearanceSlider : Slider
{
    private static readonly DependencyPropertyKey PreviewValuePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(PreviewValue), typeof(double), typeof(AppearanceSlider), new PropertyMetadata(0d));
    private static readonly DependencyPropertyKey DisplayValuePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(DisplayValue), typeof(double), typeof(AppearanceSlider), new PropertyMetadata(0d));

    public static readonly DependencyProperty PreviewValueProperty = PreviewValuePropertyKey.DependencyProperty;
    public static readonly DependencyProperty DisplayValueProperty = DisplayValuePropertyKey.DependencyProperty;

    public double PreviewValue => (double)GetValue(PreviewValueProperty);
    public double DisplayValue => (double)GetValue(DisplayValueProperty);
    private double grabOffset;
    public event EventHandler? PreviewValueChanged;

    public AppearanceSlider() => Unloaded += (_, _) => EndPointerEdit();

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        if (!IsMouseCaptured) ShowValue(newValue, newValue);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (GetTemplateChild("PART_Track") is not Track { Thumb: { } thumb } track ||
            track.ActualWidth <= thumb.ActualWidth)
        {
            base.OnPreviewMouseLeftButtonDown(e);
            return;
        }

        Focus();
        var point = e.GetPosition(track);
        grabOffset = thumb.IsMouseOver
            ? point.X - thumb.TranslatePoint(new Point(thumb.ActualWidth / 2, 0), track).X : 0;
        if (CaptureMouse()) PreviewAt(track, point.X, thumb.ActualWidth);
        e.Handled = true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed ||
            GetTemplateChild("PART_Track") is not Track { Thumb: { } thumb } track) return;
        PreviewAt(track, e.GetPosition(track).X, thumb.ActualWidth);
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured)
        {
            base.OnPreviewMouseLeftButtonUp(e);
            return;
        }

        if (GetTemplateChild("PART_Track") is Track { Thumb: { } thumb } track)
            PreviewAt(track, e.GetPosition(track).X, thumb.ActualWidth);
        var chosen = DisplayValue;
        SetCurrentValue(ValueProperty, chosen);
        EndPointerEdit();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!IsMouseCaptured) ShowValue(Value, Value);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (IsMouseCaptured && e.Key == Key.Escape)
        {
            EndPointerEdit();
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    private void EndPointerEdit()
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void PreviewAt(Track track, double x, double thumbWidth)
    {
        double ratio = Math.Clamp((x - grabOffset - thumbWidth / 2) /
            Math.Max(1, track.ActualWidth - thumbWidth), 0, 1);
        if (track.IsDirectionReversed) ratio = 1 - ratio;
        double value = Minimum + (Maximum - Minimum) * ratio;
        ShowValue(value, NearestTick(value));
    }

    internal double NearestTick(double value)
    {
        if (!IsSnapToTickEnabled || TickFrequency <= 0) return value;
        double steps = Math.Round((value - Minimum) / TickFrequency, MidpointRounding.AwayFromZero);
        return Math.Clamp(Math.Round(Minimum + steps * TickFrequency, 12), Minimum, Maximum);
    }

    private void ShowValue(double preview, double display)
    {
        bool changed = preview != PreviewValue;
        SetValue(PreviewValuePropertyKey, preview);
        SetValue(DisplayValuePropertyKey, display);
        if (changed) PreviewValueChanged?.Invoke(this, EventArgs.Empty);
    }
}
