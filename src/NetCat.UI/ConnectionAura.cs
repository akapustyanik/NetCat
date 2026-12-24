using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace NetCat.UI;

public enum ConnectionPhase { Off, Connecting, Connected, Error }

/// <summary>Move cached gradients on the compositor. No polling, layout ticks or rendering callbacks.</summary>
public sealed class ConnectionAura : Canvas
{
    public static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
        nameof(Phase), typeof(ConnectionPhase), typeof(ConnectionAura), new PropertyMetadata(ConnectionPhase.Off, Changed));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(SolidColorBrush), typeof(ConnectionAura), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty StrongContrastProperty = DependencyProperty.Register(
        nameof(StrongContrast), typeof(bool), typeof(ConnectionAura), new PropertyMetadata(false, Changed));
    public ConnectionPhase Phase { get => (ConnectionPhase)GetValue(PhaseProperty); set => SetValue(PhaseProperty, value); }
    public SolidColorBrush? Accent { get => (SolidColorBrush?)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public bool StrongContrast { get => (bool)GetValue(StrongContrastProperty); set => SetValue(StrongContrastProperty, value); }

    private static readonly DependencyPropertyKey MovingKey = DependencyProperty.RegisterReadOnly(
        nameof(IsMoving), typeof(bool), typeof(ConnectionAura), new PropertyMetadata(false));
    public static readonly DependencyProperty IsMovingProperty = MovingKey.DependencyProperty;
    public bool IsMoving => (bool)GetValue(IsMovingProperty);

    private Window? owner;
    private (ConnectionPhase Phase, Color Color, Size Size, bool Visible, bool Animate)? rendered;
    private static readonly Duration FadeTime = new(TimeSpan.FromMilliseconds(420));
    private static readonly (double X, double Y, double Width, double Height, double Dx, double Dy, double Seconds, double Alpha)[] Fields =
    [
        (.29, .06, .88, .68, .50, .30, 13, .22),
        (.88, .42, .80, .96, -.46, -.37, 18, .15),
        (.08, .74, .82, .88, .55, -.46, 22, .13),
        (.64, .12, .51, .52, -.29, .12, 10, .16)
    ];

    public ConnectionAura()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        foreach (var field in Fields)
            Children.Add(new Ellipse { RenderTransform = new TranslateTransform(), Opacity = field.Alpha });
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this);
            if (owner != null) owner.StateChanged += OnWindowStateChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            if (owner != null) owner.StateChanged -= OnWindowStateChanged;
            owner = null;
            Refresh();
        };
        IsVisibleChanged += (_, _) => Refresh();
    }

    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs _) => ((ConnectionAura)target).Refresh();
    private void OnWindowStateChanged(object? sender, EventArgs e) => Refresh();

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Refresh();
    }

    private void Refresh()
    {
        var visible = Phase != ConnectionPhase.Off && !StrongContrast && !SystemParameters.HighContrast;
        var canAnimate = IsVisible && owner is { WindowState: not WindowState.Minimized }
            && !StrongContrast && !SystemParameters.HighContrast;
        var animate = visible && canAnimate;
        var color = Phase switch
        {
            ConnectionPhase.Error => Color.FromRgb(248, 76, 96),
            ConnectionPhase.Connecting => Color.FromRgb(247, 169, 53),
            _ => Accent?.Color ?? Colors.Transparent
        };
        var next = (Phase, color, RenderSize, visible, animate);
        if (rendered == next) return;
        var previous = rendered;
        rendered = next;
        SetValue(MovingKey, animate);

        if (!visible && previous is { Visible: true } && canAnimate)
        {
            for (int i = 0; i < Children.Count; i++)
            {
                var blob = (Ellipse)Children[i];
                var fade = new DoubleAnimation(blob.Opacity, 0, FadeTime);
                if (i == Children.Count - 1)
                    fade.Completed += (_, _) => { if (rendered == next) HideGlows(); };
                blob.BeginAnimation(OpacityProperty, fade);
            }
            return;
        }

        if (!visible)
        {
            HideGlows();
            return;
        }

        var gradient = new RadialGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B));
        gradient.Freeze();
        bool layoutChanged = previous is not { Visible: true } ||
            previous.Value.Size != RenderSize || previous.Value.Animate != animate || previous.Value.Phase != Phase;
        for (int i = 0; i < Children.Count; i++)
        {
            var field = Fields[i];
            var blob = (Ellipse)Children[i];
            blob.Visibility = Visibility.Visible;
            blob.Fill = gradient;
            if (!layoutChanged) continue;
            var offset = (TranslateTransform)blob.RenderTransform;
            blob.Width = field.Width * ActualWidth;
            blob.Height = field.Height * ActualHeight;
            SetLeft(blob, field.X * ActualWidth - blob.Width / 2);
            SetTop(blob, field.Y * ActualHeight - blob.Height / 2);
            blob.CacheMode = animate ? new BitmapCache(.85) : null;
            blob.Opacity = field.Alpha;
            offset.BeginAnimation(TranslateTransform.XProperty, animate ? Drift(field.Dx * ActualWidth, field.Seconds) : null);
            offset.BeginAnimation(TranslateTransform.YProperty, animate ? Drift(field.Dy * ActualHeight, field.Seconds * .83) : null);
            blob.BeginAnimation(OpacityProperty, animate ? Pulse(field.Alpha, field.Seconds * 1.17) : null);
        }
    }

    private void HideGlows()
    {
        foreach (Ellipse blob in Children)
        {
            var offset = (TranslateTransform)blob.RenderTransform;
            offset.BeginAnimation(TranslateTransform.XProperty, null);
            offset.BeginAnimation(TranslateTransform.YProperty, null);
            blob.BeginAnimation(OpacityProperty, null);
            blob.Visibility = Visibility.Collapsed;
            blob.Fill = null;
            blob.CacheMode = null;
        }
    }

    private static DoubleAnimation Drift(double distance, double seconds) =>
        Wave(0, distance, seconds, new SineEase { EasingMode = EasingMode.EaseInOut });

    private static DoubleAnimation Pulse(double opacity, double seconds) =>
        Wave(opacity, opacity * .12, seconds, new SineEase { EasingMode = EasingMode.EaseInOut });

    private static DoubleAnimation Wave(double from, double to, double seconds, IEasingFunction easing)
    {
        var animation = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = easing
        };
        Timeline.SetDesiredFrameRate(animation, 30);
        return animation;
    }
}
