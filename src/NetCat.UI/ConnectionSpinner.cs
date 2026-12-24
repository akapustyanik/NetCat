using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Path = System.Windows.Shapes.Path;

namespace NetCat.UI;

public static class ConnectionSpinner
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ConnectionSpinner), new PropertyMetadata(false, OnChanged));

    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Path arc) return;
        if ((bool)args.NewValue)
        {
            arc.Loaded += Attach;
            arc.Unloaded += Detach;
            if (arc.IsLoaded) Attach(arc, new RoutedEventArgs());
        }
        else
        {
            arc.Loaded -= Attach;
            arc.Unloaded -= Detach;
            Detach(arc, new RoutedEventArgs());
        }
    }

    private static readonly DependencyProperty OwnerProperty = DependencyProperty.RegisterAttached(
        "Owner", typeof(Window), typeof(ConnectionSpinner));

    private static void Attach(object sender, RoutedEventArgs _)
    {
        var arc = (Path)sender;
        if (arc.GetValue(OwnerProperty) != null || Window.GetWindow(arc) is not { } owner) return;
        arc.SetValue(OwnerProperty, owner);
        var onStateChanged = new EventHandler((_, _) => Refresh(arc));
        arc.SetValue(StateChangedHandlerProperty, onStateChanged);
        owner.StateChanged += onStateChanged;
        arc.IsVisibleChanged += OnVisibilityChanged;
        Refresh(arc);
    }

    private static void Detach(object sender, RoutedEventArgs _)
    {
        var arc = (Path)sender;
        if (arc.GetValue(OwnerProperty) is not Window owner) return;
        if (arc.GetValue(StateChangedHandlerProperty) is EventHandler onStateChanged)
            owner.StateChanged -= onStateChanged;
        arc.ClearValue(StateChangedHandlerProperty);
        arc.IsVisibleChanged -= OnVisibilityChanged;
        arc.ClearValue(OwnerProperty);
        Refresh(arc);
    }

    private static readonly DependencyProperty StateChangedHandlerProperty = DependencyProperty.RegisterAttached(
        "StateChangedHandler", typeof(EventHandler), typeof(ConnectionSpinner));

    private static void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs _) => Refresh((Path)sender);

    private static void Refresh(Path arc)
    {
        if (arc.RenderTransform is not RotateTransform rotation) return;
        var owner = (Window?)arc.GetValue(OwnerProperty);
        bool animate = arc.IsVisible && owner is { WindowState: not WindowState.Minimized };
        if (animate && rotation.IsFrozen)
        {
            rotation = rotation.Clone();
            arc.RenderTransform = rotation;
        }
        if (animate == rotation.HasAnimatedProperties) return;
        var spin = animate ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.35))
        { RepeatBehavior = RepeatBehavior.Forever } : null;
        rotation.BeginAnimation(RotateTransform.AngleProperty, spin);
    }
}
