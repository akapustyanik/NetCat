using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace NetCat.UI;

// Reported progress sets the front. Soft accent gradients drift beneath the same mask.
public sealed class ModuleProgressFill : FrameworkElement
{
    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(
        nameof(Percent), typeof(double), typeof(ModuleProgressFill), new FrameworkPropertyMetadata(0d, OnPercentChanged));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(ModuleProgressFill),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender, OnFillChanged));
    public static readonly DependencyProperty IndeterminateProperty = DependencyProperty.Register(
        nameof(Indeterminate), typeof(bool), typeof(ModuleProgressFill),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(double), typeof(ModuleProgressFill),
        new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveProperty = DependencyProperty.Register(
        nameof(Active), typeof(bool), typeof(ModuleProgressFill), new FrameworkPropertyMetadata(false, OnActiveChanged));

    private static readonly DependencyProperty DisplayedProperty = DependencyProperty.Register(
        "Displayed", typeof(double), typeof(ModuleProgressFill),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty WavePhaseProperty = DependencyProperty.Register(
        "WavePhase", typeof(double), typeof(ModuleProgressFill),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private const int EdgeWidth = 128;
    private const int EdgeHeight = 32;
    private readonly WriteableBitmap edgeMask = new(EdgeWidth, EdgeHeight, 96, 96, PixelFormats.Bgra32, null);
    private readonly uint[] maskPixels = new uint[EdgeWidth * EdgeHeight];
    private readonly RadialGradientBrush firstGlow = new() { RadiusX = .56, RadiusY = .93 };
    private readonly RadialGradientBrush secondGlow = new() { RadiusX = .43, RadiusY = .82 };
    private Color accent;
    private Window? owner;
    private bool moving;

    public double Percent { get => (double)GetValue(PercentProperty); set => SetValue(PercentProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public bool Indeterminate { get => (bool)GetValue(IndeterminateProperty); set => SetValue(IndeterminateProperty, value); }
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public bool Active { get => (bool)GetValue(ActiveProperty); set => SetValue(ActiveProperty, value); }

    public ModuleProgressFill()
    {
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this);
            if (owner != null) owner.StateChanged += OnWindowStateChanged;
            RefreshMotion();
        };
        Unloaded += (_, _) =>
        {
            if (owner != null) owner.StateChanged -= OnWindowStateChanged;
            owner = null;
            RefreshMotion();
        };
        IsVisibleChanged += (_, _) => RefreshMotion();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => RefreshMotion();

    private static void OnPercentChanged(DependencyObject target, DependencyPropertyChangedEventArgs _)
    {
        var view = (ModuleProgressFill)target;
        double next = double.IsFinite(view.Percent) ? Math.Clamp(view.Percent, 0, 100) : 0;
        var previous = (double)view.GetValue(DisplayedProperty);
        view.SetValue(DisplayedProperty, next);
        view.BeginAnimation(DisplayedProperty, view.IsVisible && ControlMotion.Allowed && next > previous
            ? ControlMotion.Ease(previous, next, 170) : null);
    }

    private static void OnFillChanged(DependencyObject target, DependencyPropertyChangedEventArgs change)
    {
        var view = (ModuleProgressFill)target;
        view.accent = (change.NewValue as SolidColorBrush)?.Color ?? Colors.Transparent;
        SetGlowColor(view.firstGlow, view.accent);
        SetGlowColor(view.secondGlow, view.accent);
    }

    private static void SetGlowColor(RadialGradientBrush glow, Color color)
    {
        glow.GradientStops.Clear();
        glow.GradientStops.Add(new GradientStop(Tint(color, 116), 0));
        glow.GradientStops.Add(new GradientStop(Tint(color, 70), .46));
        glow.GradientStops.Add(new GradientStop(Tint(color, 0), 1));
    }

    private static Color Tint(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
    private static void OnActiveChanged(DependencyObject target, DependencyPropertyChangedEventArgs _) =>
        ((ModuleProgressFill)target).RefreshMotion();

    private void RefreshMotion()
    {
        bool move = Active && IsVisible && ControlMotion.Allowed && owner is { WindowState: not WindowState.Minimized };
        if (moving == move) return;
        moving = move;
        var phase = move ? new DoubleAnimation(0, Math.Tau, TimeSpan.FromSeconds(17.6))
        {
            RepeatBehavior = RepeatBehavior.Forever
        } : null;
        if (phase != null) Timeline.SetDesiredFrameRate(phase, 30);
        BeginAnimation(WavePhaseProperty, phase);

        InvalidateVisual();
    }

    private Brush MakeFrontMask(Rect box, double length, double phase)
    {
        const double halfBand = 48;
        const double feather = 24;
        var band = new Rect(length - halfBand, 0, halfBand * 2, box.Height);
        // Keep the edge blurred while the bend and tilt drift across the card.
        for (int y = 0; y < EdgeHeight; y++)
        {
            double v = (y + .5) / EdgeHeight;
            double offset = (v - .5) * (23 + 13 * Math.Sin(phase)) + 6 * Math.Sin(Math.Tau * v - phase);
            double center = halfBand + offset - 6;
            for (int x = 0; x < EdgeWidth; x++)
            {
                double position = (x + .5) * band.Width / EdgeWidth;
                double amount = Math.Clamp((center + feather / 2 - position) / feather, 0, 1);
                var alpha = (uint)Math.Round(255 * amount * amount * (3 - 2 * amount));
                maskPixels[y * EdgeWidth + x] = (alpha << 24) | 0x00ffffff;
            }
        }
        edgeMask.WritePixels(new Int32Rect(0, 0, EdgeWidth, EdgeHeight), maskPixels, EdgeWidth * 4, 0);

        var mask = new DrawingGroup();
        using (var masks = mask.Open())
        {
            masks.DrawRectangle(Brushes.Transparent, null, box);
            if (band.Left > 0) masks.DrawRectangle(Brushes.White, null, new Rect(0, 0, band.Left, box.Height));
            masks.DrawImage(edgeMask, band);
        }
        return new DrawingBrush(mask)
        {
            ViewboxUnits = BrushMappingMode.Absolute, Viewbox = box,
            ViewportUnits = BrushMappingMode.Absolute, Viewport = box,
            Stretch = Stretch.Fill
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0 || accent.A == 0) return;
        var box = new Rect(RenderSize);
        double length = Indeterminate ? ActualWidth : ActualWidth * (double)GetValue(DisplayedProperty) / 100;
        if (length <= 0) return;
        dc.PushClip(new RectangleGeometry(box, CornerRadius, CornerRadius));
        var phase = (double)GetValue(WavePhaseProperty);
        bool hasFront = !Indeterminate && length < box.Width;
        if (hasFront) dc.PushOpacity(Math.Min(1, length / 42));
        if (hasFront) dc.PushOpacityMask(MakeFrontMask(box, length, phase * 4));
        if (Active) dc.PushOpacity(.62);
        dc.DrawRectangle(Indeterminate ? new SolidColorBrush(Tint(accent, 24)) : Fill, null, box);
        if (Active) dc.Pop();
        if (Active)
        {
            double drift = phase;
            var area = new Rect(0, 0, Math.Max(1, Math.Min(box.Width, length + 40)), box.Height);
            DrawGlow(dc, area, firstGlow, new Point(.27 + .26 * Math.Sin(drift), .21 + .27 * Math.Cos(drift)),
                .66 + .29 * Math.Cos(drift));
            DrawGlow(dc, area, secondGlow, new Point(.78 + .23 * Math.Cos(drift), .78 + .21 * Math.Sin(drift)),
                .62 - .28 * Math.Cos(drift));
        }
        if (hasFront) { dc.Pop(); dc.Pop(); }
        dc.Pop();
    }
    private static void DrawGlow(DrawingContext dc, Rect area, RadialGradientBrush glow, Point center, double opacity)
    {
        glow.Center = glow.GradientOrigin = center;
        glow.Opacity = opacity;
        dc.DrawRectangle(glow, null, area);
    }

}
