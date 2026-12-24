using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Collections.Specialized;
using System.Collections;

namespace NetCat.UI;

public sealed class RouteFilterLabelConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        value is string text && !string.IsNullOrWhiteSpace(text) ? text : "любой";

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        System.Windows.Data.Binding.DoNothing;
}

/// <summary>Preview the order in the viewport. Only a completed drop changes the routing collection.</summary>
internal sealed class RuleDragController
{
    private readonly ListBox list;
    private readonly Border slot;
    private readonly Border ghost;
    private readonly Border shadow;
    private readonly ContentPresenter ghostContent;
    private readonly IList items;
    private readonly INotifyCollectionChanged changes;
    private readonly Action<int, int> move;
    private readonly Canvas overlay;
    private readonly DispatcherTimer scroll = new() { Interval = TimeSpan.FromMilliseconds(32) };
    private object? source;
    private Panel? panel;
    private ScrollViewer? viewer;
    private Point origin;
    private Point pointer;
    private double? requestedOffset;
    private int from;
    private int to;
    private double grabOffset;
    private readonly TranslateTransform ghostMotion = new();
    private readonly ScaleTransform ghostLift = new(1, 1);
    private readonly Dictionary<ListBoxItem, TranslateTransform> shiftedRows = new();
    private ListBoxItem? hiddenRow;
    private double sourceStride;
    private Point ghostOrigin;
    private double destinationTop;
    private bool settling;
    private int generation;
    private double velocity;
    private bool dragging;
    private DispatcherOperation? pendingPreview;

    private void QueuePreview(Point point)
    {
        pointer = point;
        pendingPreview ??= list.Dispatcher.InvokeAsync(() =>
        {
            pendingPreview = null;
            Preview(pointer);
        }, DispatcherPriority.Render);
    }

    internal RuleDragController(ListBox list, Border slot, Border ghost, Border shadow, IList items,
        INotifyCollectionChanged changes, Action<int, int> move)
    {
        this.list = list;
        this.slot = slot;
        this.ghost = ghost;
        this.shadow = shadow;
        ghostContent = (ContentPresenter)ghost.Child;
        // The effect renders its element to an intermediate surface. Apply it only
        // to the shape behind the card so the text stays at the monitor's resolution.
        shadow.RenderTransformOrigin = ghost.RenderTransformOrigin = new Point(.5, .5);
        shadow.RenderTransform = ghost.RenderTransform = new TransformGroup { Children = { ghostLift, ghostMotion } };
        this.items = items;
        this.changes = changes;
        this.move = move;
        overlay = (Canvas)ghost.Parent;
        list.PreviewMouseMove += (_, e) =>
        {
            if (source == null || settling) return;
            // Capture can itself cause a synthetic move. Only an actual button-up,
            // loss of capture or cancellation ends a drag.
            if (e.LeftButton == MouseButtonState.Pressed) QueuePreview(e.GetPosition(list));
            e.Handled = true;
        };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (source == null || settling) return;
            Drop(e.GetPosition(list));
            e.Handled = true;
        };
        list.PreviewKeyDown += (_, e) =>
        {
            if (source != null)
            {
                if (e.Key == Key.Escape) Cancel();
                e.Handled = true;
            }
            else if (ReferenceEquals(e.OriginalSource, list) || e.OriginalSource is ListBoxItem)
            {
                if (Keyboard.Modifiers != ModifierKeys.Alt || list.SelectedIndex < 0 ||
                    e.Key is not (Key.Up or Key.Down)) return;
                Move(list.SelectedItem, list.SelectedIndex + (e.Key == Key.Up ? -1 : 1));
                e.Handled = true;
            }
        };
        list.LostMouseCapture += (_, _) => { if (!settling && !list.IsMouseCaptured) Cancel(); };
        list.Unloaded += (_, _) => Cancel();
        list.SizeChanged += (_, _) => Cancel();
        VirtualizingStackPanel.AddCleanUpVirtualizedItemHandler(list, (_, e) =>
        {
            if (e.UIElement is ListBoxItem row) ResetRow(row);
        });
        scroll.Tick += (_, _) =>
        {
            if (viewer == null) { scroll.Stop(); return; }
            requestedOffset = null;
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset + velocity);
        };
    }

    internal bool Begin(ListBoxItem row, Point point)
    {
        if (settling) return false;
        Cancel();
        if (row.Content is not { } rule || VisualTreeHelper.GetParent(row) is not Panel rowPanel ||
            list.Items.Count < 2 || !list.IsEnabled || !list.IsVisible ||
            SmoothScroll.FindViewer(list) is not { } scroller) return false;
        int index = items.IndexOf(rule);
        if (index < 0) return false;
        list.Focus();
        list.SelectedItem = rule;
        source = rule;
        panel = rowPanel;
        viewer = scroller;
        pointer = origin = point;
        from = to = index;
        grabOffset = point.Y - row.TranslatePoint(new Point(), list).Y;
        sourceStride = row.ActualHeight + row.Margin.Top + row.Margin.Bottom;
        viewer.ScrollChanged += Scrolled;
        changes.CollectionChanged += OnRulesChanged;
        return true;
    }

    private void OnRulesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Cancel();

    private void Scrolled(object sender, ScrollChangedEventArgs e)
    {
        if (!settling && dragging && e.VerticalChange != 0 &&
            ReferenceEquals(e.OriginalSource, viewer))
        {
            if (requestedOffset is double requested && Math.Abs(e.VerticalOffset - requested) < 1)
                requestedOffset = null;
            QueuePreview(pointer);
        }
    }

    // Handle at the window before the outer page's tunnelling SmoothScroll handler.
    // The mouse is captured by the list, so the routed source need not be a row.
    internal void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (source == null || viewer == null || e.Handled) return;
        e.Handled = true;
        if (settling || e.Delta == 0 || SystemParameters.WheelScrollLines == 0) return;
        // A wheel notch while holding the grip starts a drag even before a mouse move.
        if (!dragging) Preview(origin, force: true);
        if (!dragging || viewer == null) return;
        double step = SystemParameters.WheelScrollLines < 0 ? viewer.ViewportHeight * .85 : SystemParameters.WheelScrollLines * 16;
        requestedOffset = Math.Clamp((requestedOffset ?? viewer.VerticalOffset) - e.Delta / 120d * step, 0, viewer.ScrollableHeight);
        viewer.ScrollToVerticalOffset(requestedOffset.Value);
    }

    private bool Inside(Point point) => point.X >= 0 && point.X <= list.ActualWidth &&
        point.Y >= 0 && point.Y <= list.ActualHeight;

    internal void Preview(Point point, bool force = false)
    {
        if (source == null || panel == null || viewer == null || settling) return;
        pointer = point;
        if (!dragging)
        {
            if (!force && Math.Abs(point.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            if (list.ItemContainerGenerator.ContainerFromIndex(from) is not ListBoxItem row ||
                !ReferenceEquals(row.Content, source)) { Cancel(); return; }
            // The overlay owns a separate visual tree, so row clipping and recycling
            // cannot make the lifted card transparent.
            ghost.Padding = row.Padding;
            ghostContent.ContentTemplate = list.ItemTemplate;
            ghostContent.Content = source;
            shadow.Width = ghost.Width = row.ActualWidth;
            shadow.Height = ghost.Height = row.ActualHeight;
            ghostOrigin = row.TranslatePoint(new Point(), overlay);
            Canvas.SetLeft(ghost, ghostOrigin.X);
            Canvas.SetTop(ghost, ghostOrigin.Y);
            Canvas.SetLeft(shadow, ghostOrigin.X);
            Canvas.SetTop(shadow, ghostOrigin.Y);
            shadow.Visibility = ghost.Visibility = Visibility.Visible;
            AnimateLift(1.05);
            dragging = true;
        }

        bool inside = Inside(point);
        velocity = inside ? EdgeSpeed(point.Y, list.ActualHeight) : 0;
        if (velocity == 0 || (velocity < 0 && viewer.VerticalOffset <= 0) ||
            (velocity > 0 && viewer.VerticalOffset >= viewer.ScrollableHeight)) scroll.Stop();
        else scroll.Start();
        var cursor = list.TranslatePoint(point, overlay);
        double liftMargin = ghost.Height * .025;
        var top = Math.Clamp(cursor.Y - grabOffset, liftMargin,
            Math.Max(liftMargin, overlay.ActualHeight - ghost.Height - liftMargin));
        ghostMotion.Y = top - ghostOrigin.Y;
        slot.Visibility = inside ? Visibility.Visible : Visibility.Collapsed;

        // Use the unshifted layout slots for hit-testing. Transforms only preview the order
        // and never cause a measure/arrange cycle or modify the routing settings.
        double panelTop = panel.TranslatePoint(new Point(), list).Y;
        double center = point.Y - grabOffset + ghost.Height / 2;
        var rows = new List<(ListBoxItem Row, int Index, double Top, double Bottom)>();
        foreach (var row in panel.Children.OfType<ListBoxItem>())
        {
            int index = list.ItemContainerGenerator.IndexFromContainer(row);
            if (index < 0) continue;
            var bounds = LayoutInformation.GetLayoutSlot(row);
            rows.Add((row, index, panelTop + bounds.Y + row.Margin.Top, panelTop + bounds.Bottom));
        }
        rows.Sort((left, right) => left.Index.CompareTo(right.Index));
        if (rows.Count == 0) return;
        int insertion = rows[^1].Index + 1;
        double slotTop = rows[^1].Bottom;
        foreach (var item in rows)
        {
            if (item.Index == from) continue;
            // Switch at the midpoint between positions of the held card. The
            // neighbor moves a full stride, so its original center is too late.
            double threshold = item.Top + (item.Row.ActualHeight +
                (item.Index < from ? sourceStride : -sourceStride)) / 2;
            if (center >= threshold) continue;
            insertion = item.Index;
            slotTop = item.Top;
            break;
        }

        to = inside ? Math.Clamp(insertion > from ? insertion - 1 : insertion, 0, items.Count - 1) : from;
        if (insertion > from) slotTop -= sourceStride;
        if (to == from && rows.Find(row => row.Index == from) is { Row: not null } original)
            slotTop = original.Top;
        destinationTop = list.TranslatePoint(new Point(0, slotTop), overlay).Y;
        Canvas.SetTop(slot, slotTop);
        foreach (var item in rows)
        {
            if (item.Index == from)
            {
                if (hiddenRow != item.Row)
                {
                    if (hiddenRow != null) ResetRow(hiddenRow);
                    hiddenRow = item.Row;
                    if (!shiftedRows.ContainsKey(hiddenRow)) hiddenRow.DataContextChanged += OnRowReused;
                    hiddenRow.SetCurrentValue(UIElement.OpacityProperty, 0d);
                }
                continue;
            }
            if (hiddenRow == item.Row) ResetRow(item.Row);
            double distance = from < item.Index && item.Index <= to ? -sourceStride
                : to <= item.Index && item.Index < from ? sourceStride : 0;
            ShiftRow(item.Row, distance);
        }
        Canvas.SetLeft(slot, overlay.TranslatePoint(ghostOrigin, list).X);
        slot.Width = ghost.Width;
        slot.Height = ghost.Height;
    }

    private void AnimateLift(double size)
    {
        double previous = ghostLift.ScaleX;
        ghostLift.ScaleX = ghostLift.ScaleY = size;
        ghostLift.BeginAnimation(ScaleTransform.ScaleXProperty,
            ControlMotion.Allowed ? ControlMotion.Ease(previous, size, 125) : null);
        ghostLift.BeginAnimation(ScaleTransform.ScaleYProperty,
            ControlMotion.Allowed ? ControlMotion.Ease(previous, size, 125) : null);
    }

    private void ShiftRow(ListBoxItem row, double distance)
    {
        if (!shiftedRows.TryGetValue(row, out var offset))
        {
            if (distance == 0) return;
            offset = new TranslateTransform();
            shiftedRows.Add(row, offset);
            if (hiddenRow != row) row.DataContextChanged += OnRowReused;
            row.SetCurrentValue(UIElement.RenderTransformProperty, offset);
        }
        if ((double)offset.GetAnimationBaseValue(TranslateTransform.YProperty) == distance) return;
        double previous = offset.Y;
        offset.Y = distance;
        offset.BeginAnimation(TranslateTransform.YProperty,
            ControlMotion.Allowed ? ControlMotion.Ease(previous, distance, 155) : null);
    }

    private void OnRowReused(object sender, DependencyPropertyChangedEventArgs _) => ResetRow((ListBoxItem)sender);

    private void ResetRow(ListBoxItem row)
    {
        if (hiddenRow == row)
        {
            row.ClearValue(UIElement.OpacityProperty);
            hiddenRow = null;
        }
        if (shiftedRows.Remove(row, out var offset))
        {
            offset.BeginAnimation(TranslateTransform.YProperty, null);
            row.ClearValue(UIElement.RenderTransformProperty);
        }
        row.DataContextChanged -= OnRowReused;
    }

    internal static double EdgeSpeed(double y, double height) =>
        y < 32 ? (y - 32) * .65 : y > height - 32 ? (y - height + 32) * .65 : 0;

    internal void Drop(Point point, bool animate = true)
    {
        if (settling || source == null) return;
        pendingPreview?.Abort();
        pendingPreview = null;
        if (dragging && requestedOffset != null) list.UpdateLayout();
        if (dragging) Preview(point);
        if (!dragging || !Inside(point))
        {
            Cancel();
            return;
        }

        if (!animate || !ControlMotion.Allowed)
        {
            CompleteDrop();
            return;
        }

        // Land on the same slot shown in the preview before handing the visual back
        // to the list. Releasing capture must not clear the overlay mid-animation.
        settling = true;
        scroll.Stop();
        if (list.IsMouseCaptured) list.ReleaseMouseCapture();
        AnimateLift(1);
        var animation = ControlMotion.Ease(ghostMotion.Y, destinationTop - ghostOrigin.Y, 165);
        int current = generation;
        animation.Completed += (_, _) =>
        {
            if (settling && generation == current) CompleteDrop();
        };
        ghostMotion.BeginAnimation(TranslateTransform.YProperty, animation);
        ghostMotion.Y = destinationTop - ghostOrigin.Y;
    }

    private void CompleteDrop()
    {
        var rule = source;
        int target = to;
        Cancel();
        if (rule != null) Move(rule, target);
    }

    private void Move(object rule, int target)
    {
        int index = items.IndexOf(rule);
        if (index < 0 || target < 0 || target >= items.Count || index == target) return;
        move(index, target);
        list.SelectedItem = rule;
        list.ScrollIntoView(rule);
    }

    internal void Cancel()
    {
        if (source == null) return;
        source = null;
        settling = false;
        generation++;
        pendingPreview?.Abort();
        pendingPreview = null;
        requestedOffset = null;
        scroll.Stop();
        changes.CollectionChanged -= OnRulesChanged;
        if (viewer != null) viewer.ScrollChanged -= Scrolled;
        if (hiddenRow != null) ResetRow(hiddenRow);
        foreach (var row in shiftedRows.Keys.ToArray()) ResetRow(row);
        ghostLift.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ghostLift.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        ghostLift.ScaleX = ghostLift.ScaleY = 1;
        dragging = false;
        panel = null;
        viewer = null;
        ghostMotion.BeginAnimation(TranslateTransform.YProperty, null);
        ghostMotion.Y = 0;
        ghostContent.Content = null;
        shadow.Visibility = ghost.Visibility = slot.Visibility = Visibility.Collapsed;
        if (list.IsMouseCaptured) list.ReleaseMouseCapture();
    }
}
