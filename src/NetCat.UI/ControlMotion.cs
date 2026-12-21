using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NetCat.UI;

public static class ControlMotion
{
    internal static bool Allowed => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
    public static readonly DependencyProperty OpacityTargetProperty = DependencyProperty.RegisterAttached(
        "OpacityTarget", typeof(double), typeof(ControlMotion), new PropertyMetadata(0d, UpdateOpacity));
    public static readonly DependencyProperty ShiftTargetProperty = DependencyProperty.RegisterAttached(
        "ShiftTarget", typeof(bool), typeof(ControlMotion), new PropertyMetadata(false, UpdateShift));
    public static readonly DependencyProperty IndicatorTargetProperty = DependencyProperty.RegisterAttached(
        "IndicatorTarget", typeof(double), typeof(ControlMotion), new PropertyMetadata(0d, UpdateIndicator));

    public static readonly DependencyProperty ThumbScaleProperty = DependencyProperty.RegisterAttached(
        "ThumbScale", typeof(double), typeof(ControlMotion), new PropertyMetadata(1d, UpdateThumbScale));

    public static double GetThumbScale(DependencyObject target) => (double)target.GetValue(ThumbScaleProperty);
    public static void SetThumbScale(DependencyObject target, double value) => target.SetValue(ThumbScaleProperty, value);

    public static double GetOpacityTarget(DependencyObject target) => (double)target.GetValue(OpacityTargetProperty);
    public static void SetOpacityTarget(DependencyObject target, double value) => target.SetValue(OpacityTargetProperty, value);
    public static bool GetShiftTarget(DependencyObject target) => (bool)target.GetValue(ShiftTargetProperty);
    public static void SetShiftTarget(DependencyObject target, bool value) => target.SetValue(ShiftTargetProperty, value);
    public static double GetIndicatorTarget(DependencyObject target) => (double)target.GetValue(IndicatorTargetProperty);
    public static void SetIndicatorTarget(DependencyObject target, double value) => target.SetValue(IndicatorTargetProperty, value);

    private static void UpdateOpacity(DependencyObject target, DependencyPropertyChangedEventArgs change)
    {
        if (target is not FrameworkElement element) return;
        var from = element.Opacity;
        double to = (double)change.NewValue;
        element.Opacity = to;
        element.BeginAnimation(UIElement.OpacityProperty, element.IsLoaded && Allowed ? Ease(from, to, 230) : null);
    }

    private static void UpdateShift(DependencyObject target, DependencyPropertyChangedEventArgs change)
    {
        if (target is not FrameworkElement element) return;
        if (element.RenderTransform is not TranslateTransform offset || offset.IsFrozen) element.RenderTransform = offset = new TranslateTransform();
        var from = offset.X;
        double to = (bool)change.NewValue ? 19 : 0;
        offset.X = to;
        offset.BeginAnimation(TranslateTransform.XProperty, element.IsLoaded && Allowed ? Ease(from, to, 230) : null);
    }

    private static void UpdateIndicator(DependencyObject target, DependencyPropertyChangedEventArgs change)
    {
        if (target is not FrameworkElement element) return;
        if (element.RenderTransform is not ScaleTransform scale || scale.IsFrozen) element.RenderTransform = scale = new ScaleTransform(0, 1);
        var from = scale.ScaleX;
        double to = (double)change.NewValue;
        scale.ScaleX = to;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, element.IsLoaded && Allowed ? Ease(from, to) : null);
    }

    private static void UpdateThumbScale(DependencyObject target, DependencyPropertyChangedEventArgs change)
    {
        if (target is not FrameworkElement element) return;
        if (element.RenderTransform is not ScaleTransform scale || scale.IsFrozen)
            element.RenderTransform = scale = new ScaleTransform(1, 1);
        double from = scale.ScaleX;
        double to = (double)change.NewValue;
        scale.ScaleX = scale.ScaleY = to;
        var motion = element.IsLoaded && Allowed ? Ease(from, to, 130) : null;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
    }

    internal static DoubleAnimation Ease(double from, double to, int milliseconds = 160) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
}
