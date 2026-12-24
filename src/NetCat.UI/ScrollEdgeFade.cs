using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetCat.UI;

// Apply the mask to the scrolling viewport only, so the scrollbar and hit testing stay intact.
public static class ScrollEdgeFade
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ScrollEdgeFade), new PropertyMetadata(false, OnChanged));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(ViewportFade), typeof(ScrollEdgeFade));

    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs change)
    {
        if (target is not FrameworkElement element) return;
        if ((bool)change.NewValue)
        {
            element.Loaded += Attach;
            element.Unloaded += Detach;
            if (element.IsLoaded) Attach(element, new RoutedEventArgs());
        }
        else
        {
            element.Loaded -= Attach;
            element.Unloaded -= Detach;
            Detach(element, new RoutedEventArgs());
        }
    }

    private static void Attach(object sender, RoutedEventArgs _)
    {
        var element = (FrameworkElement)sender;
        if (element.GetValue(StateProperty) != null || SmoothScroll.FindViewer(element) is not { } viewer) return;
        viewer.ApplyTemplate();
        if (viewer.Template?.FindName("PART_ScrollContentPresenter", viewer) is not ScrollContentPresenter viewport) return;
        element.SetValue(StateProperty, new ViewportFade(viewer, viewport));
    }

    private static void Detach(object sender, RoutedEventArgs _)
    {
        var element = (FrameworkElement)sender;
        if (element.GetValue(StateProperty) is ViewportFade fade) fade.Dispose();
        element.ClearValue(StateProperty);
    }

    private sealed class ViewportFade : IDisposable
    {
        private const double MaxFadeDepth = 52;
        private readonly ScrollViewer viewer;
        private readonly ScrollContentPresenter viewport;
        private readonly LinearGradientBrush mask = new(new GradientStopCollection
        {
            new(Colors.White, 0), new(Color.FromArgb(64, 255, 255, 255), 0),
            new(Color.FromArgb(205, 255, 255, 255), 0), new(Colors.White, 0),
            new(Colors.White, 1), new(Color.FromArgb(205, 255, 255, 255), 1),
            new(Color.FromArgb(64, 255, 255, 255), 1), new(Colors.White, 1)
        }, new Point(), new Point(0, 1)) { MappingMode = BrushMappingMode.Absolute };

        public ViewportFade(ScrollViewer viewer, ScrollContentPresenter viewport)
        {
            this.viewer = viewer;
            this.viewport = viewport;
            viewer.ScrollChanged += OnScrollChanged;
            viewport.SizeChanged += OnSizeChanged;
            Refresh();
        }

        private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (ReferenceEquals(e.OriginalSource, viewer)) Refresh();
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Refresh();

        private void Refresh()
        {
            double height = viewport.ActualHeight;
            if (height <= 0 || SystemParameters.HighContrast || viewer.ScrollableHeight <= .5)
            {
                if (ReferenceEquals(viewport.OpacityMask, mask)) viewport.ClearValue(UIElement.OpacityMaskProperty);
                return;
            }

            // The fade grows with the clipped portion of the list and recedes gradually at either end.
            // The visual can contain cached rows beyond its clip. Anchor the brush
            // to the viewport in DIPs so the gradient always ends at the visible edge.
            mask.EndPoint = new Point(0, height);
            double maximum = Math.Min(MaxFadeDepth, height / 4);
            double top = Math.Clamp(viewer.VerticalOffset * 1.8, 0, maximum) / height;
            double bottom = Math.Clamp((viewer.ScrollableHeight - viewer.VerticalOffset) * 1.8, 0, maximum) / height;
            SetEdge(0, top, false);
            SetEdge(7, bottom, true);
            if (!ReferenceEquals(viewport.OpacityMask, mask)) viewport.OpacityMask = mask;
        }

        private void SetEdge(int edge, double depth, bool bottom)
        {
            int step = bottom ? -1 : 1;
            double start = bottom ? 1 : 0;
            mask.GradientStops[edge].Color = depth > 0 ? Colors.Transparent : Colors.White;
            mask.GradientStops[edge + step].Offset = start + step * depth * .21;
            mask.GradientStops[edge + 2 * step].Offset = start + step * depth * .67;
            mask.GradientStops[edge + 3 * step].Offset = start + step * depth;
            // Stops ending up at the same offset must all be opaque at a list boundary.
            mask.GradientStops[edge + step].Color = depth > 0 ? Color.FromArgb(64, 255, 255, 255) : Colors.White;
            mask.GradientStops[edge + 2 * step].Color = depth > 0 ? Color.FromArgb(205, 255, 255, 255) : Colors.White;
        }

        public void Dispose()
        {
            viewer.ScrollChanged -= OnScrollChanged;
            viewport.SizeChanged -= OnSizeChanged;
            if (ReferenceEquals(viewport.OpacityMask, mask)) viewport.ClearValue(UIElement.OpacityMaskProperty);
        }
    }
}
