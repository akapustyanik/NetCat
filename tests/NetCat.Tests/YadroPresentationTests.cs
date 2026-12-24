using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using NetCat.Core;
using NetCat.UI;
using Xunit;
using Path = System.IO.Path;

namespace NetCat.Tests;

public sealed partial class Candidate32UiAuditTests
{
    [Theory]
    [InlineData(false, false, TunStructuralStatus.Healthy, false, ConnectionPhase.Off)]
    [InlineData(true, false, TunStructuralStatus.Healthy, false, ConnectionPhase.Error)]
    [InlineData(true, true, TunStructuralStatus.StructuralFailure, false, ConnectionPhase.Error)]
    [InlineData(true, true, TunStructuralStatus.TransientDegraded, false, ConnectionPhase.Connecting)]
    [InlineData(true, true, TunStructuralStatus.Starting, false, ConnectionPhase.Connecting)]
    [InlineData(true, true, TunStructuralStatus.Healthy, true, ConnectionPhase.Error)]
    [InlineData(true, true, TunStructuralStatus.Healthy, false, ConnectionPhase.Connected)]
    public void YadroStatusMatchesRuntime(bool desired, bool running, TunStructuralStatus tun, bool degraded, ConnectionPhase expected)
    {
        var result = MainViewModel.DescribeVpn(PhysicalNetworkAvailability.Ready, MainRouterLifecycle.Running,
            tun, desired, true, running, false, degraded);
        Assert.Equal(expected, result.Phase);
        Assert.Equal(expected == ConnectionPhase.Connected, result.Text == "VPN подключён");
    }

    [Fact]
    public Task YadroRulesPreviewCancelAndCommitOnlyOnce() => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        var settings = RuleSelectionSettings();
        settings.ProfileFormatVersion = 1;
        settings.Rules.AddRange(Enumerable.Range(4, 36).Select(i => new RoutingRule { Value = $"route{i}.example" }));
        settings.BaseColor = "#0A0D13";
        settings.AccentColor = "#50C9B9";
        settings.PanelBrightness = 4;
        Theme.Apply(settings);
        await store.SaveAsync(settings);
        using var vm = new MainViewModel(store, store.Load());
        var window = new MainWindow(vm);
        try
        {
            ((TabControl)window.FindName("Pages")).SelectedIndex = 2;
            window.Show();
            window.UpdateLayout();
            var list = (ListBox)window.FindName("RulesGrid");
            list.BringIntoView();
            window.UpdateLayout();
            var drag = window.RuleDrag;
            var ghost = (Border)window.FindName("RuleGhost");
            var slot = (Border)window.FindName("RuleSlot");
            var initial = vm.Rules.ToArray();
            if (Environment.GetEnvironmentVariable("NETCAT_YADRO_INTERACTIVE") == "1")
            {
                var grip = VisualChildren<Border>((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0))
                    .Single(b => b.Cursor == System.Windows.Input.Cursors.SizeNS);
                var down = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
                    System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent };
                window.Activate();
                await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                grip.RaiseEvent(down);
                Assert.True(down.Handled, "Grip press was not routed");
                Assert.True(list.IsMouseCaptured);
                drag.Preview(new Point(18, 168), force: true);
                Assert.True(ghost.IsVisible);
                var wheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120)
                    { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                list.RaiseEvent(wheel);
                window.UpdateLayout();
                Assert.True(wheel.Handled && list.IsMouseCaptured);
                Assert.True(SmoothScroll.FindViewer(list)!.VerticalOffset > 0);
                drag.Cancel();
                Assert.False(list.IsMouseCaptured);
                SmoothScroll.FindViewer(list)!.ScrollToTop();
                window.UpdateLayout();
            }
            int moves = 0;
            vm.Rules.CollectionChanged += (_, e) =>
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Move) moves++;
            };
            ListBoxItem Row(int i) => Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(i));
            Point At(int i, double fraction) => Row(i).TranslatePoint(new Point(18, Row(i).ActualHeight * fraction), list);
            Assert.True(list.IsVisible && list.IsEnabled);
            Assert.IsAssignableFrom<Panel>(VisualTreeHelper.GetParent(Row(0)));
            Assert.NotNull(SmoothScroll.FindViewer(list));
            Assert.Same(initial[0], Row(0).Content);
            var start = At(0, .25);
            var end = At(2, .8);
            var destinationY = At(2, 0).Y;
            Assert.True(drag.Begin(Row(0), start));
            drag.Preview(end);
            window.UpdateLayout();
            Assert.True(ghost.IsVisible && slot.IsVisible);
            Assert.Same(initial[0], ((ContentPresenter)ghost.Child).Content);
            if (Environment.GetEnvironmentVariable("NETCAT_YADRO_RENDER_DIR") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                await Task.Delay(180);
                var content = (FrameworkElement)window.Content;
                var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(dir, "rule-drag.png"));
                encoder.Save(file);
            }
            Assert.InRange(Canvas.GetTop(slot), destinationY - 2, destinationY + 2);
            Assert.Equal(ghost.Height, slot.Height);
            Assert.Equal(0, Row(0).Opacity);
            var moved = Assert.IsType<TranslateTransform>(Row(2).RenderTransform);
            Assert.True((double)moved.GetAnimationBaseValue(TranslateTransform.YProperty) < 0);
            var lift = (ScaleTransform)((TransformGroup)ghost.RenderTransform).Children[0];
            Assert.InRange((double)lift.GetAnimationBaseValue(ScaleTransform.ScaleXProperty), 1.02, 1.05);
            Assert.Equal(0, moves);
            Assert.Equal(initial, vm.Rules);
            Assert.True(vm.PendingRoutes.IsCompleted);
            drag.Drop(new Point(-20, end.Y));
            Assert.False(list.IsMouseCaptured);
            Assert.Null(((ContentPresenter)ghost.Child).Content);
            Assert.Equal(0, moves);
            Assert.Equal(1, Row(0).Opacity);
            Assert.True(drag.Begin(Row(0), start));
            drag.Preview(end);
            drag.Cancel();
            Assert.Equal(initial, vm.Rules);
            Assert.True(drag.Begin(Row(0), start));
            drag.Preview(end);
            drag.Drop(end, animate: false);
            Assert.Equal(1, moves);
            await vm.PendingRoutes;
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.Equal(initial[0].Id, vm.SelectedRule?.Id);
            Assert.Equal(initial[0].Id, store.Load().Rules[2].Id);
            window.UpdateLayout();
            Assert.True(drag.Begin(Row(2), At(2, .5)));
            drag.Preview(start);
            drag.Drop(start, animate: false);
            await vm.PendingRoutes;
            Assert.Equal(2, moves);
            Assert.Equal(initial.Select(x => x.Id), store.Load().Rules.Select(x => x.Id));
            window.UpdateLayout();
            var viewer = SmoothScroll.FindViewer(list)!;
            var outer = (ScrollViewer)((TabItem)((TabControl)window.FindName("Pages")).Items[2]).Content;
            double pageOffset = outer.VerticalOffset;
            void Wheel(int delta)
            {
                var wheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, delta)
                    { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                list.RaiseEvent(wheel);
                Assert.True(wheel.Handled);
            }
            Assert.True(drag.Begin(Row(0), At(0, .5)));
            Wheel(-120);
            window.UpdateLayout();
            Assert.True(ghost.IsVisible);
            Assert.True(viewer.VerticalOffset > 0);
            drag.Cancel();
            foreach (bool down in new[] { true, false })
            {
                var item = down ? 0 : vm.Rules.Count - 1;
                var destination = down ? vm.Rules.Count - 1 : 0;
                list.ScrollIntoView(vm.Rules[item]);
                window.UpdateLayout();
                Assert.True(drag.Begin(Row(item), At(item, .5)));
                var middle = new Point(32, list.ActualHeight / 2);
                drag.Preview(middle);
                var ghostTop = Canvas.GetTop(ghost) + ((TranslateTransform)((TransformGroup)ghost.RenderTransform).Children[1]).Y;
                for (int step = 0; step < 24; step++)
                {
                    for (int j = 0; j < 10; j++) Wheel(down ? -120 : 120);
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                }
                Assert.Equal(down ? viewer.ScrollableHeight : 0, viewer.VerticalOffset, 1);
                Assert.Equal(ghostTop, Canvas.GetTop(ghost) + ((TranslateTransform)((TransformGroup)ghost.RenderTransform).Children[1]).Y, 1);
                Assert.Equal(pageOffset, outer.VerticalOffset, 1);
                Assert.Equal(initial[0].Id, Assert.IsType<RoutingRule>(((ContentPresenter)ghost.Child).Content).Id);
                Assert.Equal(initial[0].Id, vm.Rules[item].Id);
                var target = At(destination, down ? .85 : .15);
                drag.Preview(target);
                drag.Drop(target, animate: false);
                await vm.PendingRoutes;
                window.UpdateLayout();
                Assert.Equal(initial[0].Id, store.Load().Rules[destination].Id);
                Assert.Equal(initial[0].Id, vm.SelectedRule?.Id);
            }
            Assert.Equal(4, moves);
            Assert.True(RuleDragController.EdgeSpeed(5, 320) < 0);
            Assert.True(RuleDragController.EdgeSpeed(315, 320) > 0);
            Assert.Equal(0, RuleDragController.EdgeSpeed(160, 320));
        }
        finally { window.CloseTestWindow(); Theme.Apply(new AppSettings()); }
    });

    [Fact]
    public Task YadroPriorityDragPersistsOrderInBothDirections() => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        var original = Enumerable.Range(1, 5)
            .Select(i => new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, $"priority-{i}.example"))
            .ToList();
        await store.SaveAsync(new AppSettings { PriorityItems = original, ProfileFormatVersion = 1 });
        using var vm = new MainViewModel(store, store.Load());
        var window = new MainWindow(vm);
        try
        {
            ((TabControl)window.FindName("Pages")).SelectedIndex = 2;
            window.Show();
            window.UpdateLayout();
            var list = (ListBox)window.FindName("PriorityList");
            list.BringIntoView();
            window.UpdateLayout();
            var drag = window.PriorityDrag;
            ListBoxItem Row(int i) => Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(i));
            Point At(int i, double fraction) => Row(i).TranslatePoint(new Point(18, Row(i).ActualHeight * fraction), list);

            void Drag(int from, int to, double fraction)
            {
                var row = Row(from);
                var start = At(from, fraction);
                var target = Row(to).TranslatePoint(new Point(18, Row(to).ActualHeight / 2), list);
                target.Y += start.Y - At(from, .5).Y + (to > from ? 5 : -5);
                Assert.True(drag.Begin(row, start));
                drag.Preview(target, force: true);
                drag.Drop(target, animate: false);
            }

            Drag(0, 1, .2);
            await vm.PendingRoutes;
            window.UpdateLayout();
            Assert.Equal(original[0].Id, store.Load().PriorityItems[1].Id);
            Drag(1, 0, .8);
            await vm.PendingRoutes;
            Assert.Equal(original.Select(item => item.Id), store.Load().PriorityItems.Select(item => item.Id));
        }
        finally { window.CloseTestWindow(); }
    });

    [Fact]
    public Task YadroPriorityDragFlipThresholdIsSymmetric() => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        var original = Enumerable.Range(1, 5)
            .Select(i => new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, $"priority-{i}.example"))
            .ToList();
        await store.SaveAsync(new AppSettings { PriorityItems = original, ProfileFormatVersion = 1 });
        using var vm = new MainViewModel(store, store.Load());
        var window = new MainWindow(vm);
        try
        {
            ((TabControl)window.FindName("Pages")).SelectedIndex = 2;
            window.Show();
            window.UpdateLayout();
            var list = (ListBox)window.FindName("PriorityList");
            list.BringIntoView();
            window.UpdateLayout();
            var drag = window.PriorityDrag;
            ListBoxItem Row(int i) => Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(i));
            Point At(int i, double fraction) => Row(i).TranslatePoint(new Point(18, Row(i).ActualHeight * fraction), list);
            double ShiftY(int i)
            {
                var t = Row(i).RenderTransform as TranslateTransform;
                if (t is null) return 0;
                return t.HasAnimatedProperties ? Convert.ToDouble(t.GetAnimationBaseValue(TranslateTransform.YProperty)) : t.Y;
            }

            var stride = Row(2).ActualHeight + Row(2).Margin.Top + Row(2).Margin.Bottom;
            var limit = (int)stride + 8;

            // Downward from the FIRST row: from a middle row the cursor would exit the list
            // (Inside()=false → to stays from) before reaching the flip distance.
            var downStart = At(0, .5);
            int kDown = 0;
            Assert.True(drag.Begin(Row(0), downStart));
            drag.Preview(downStart, force: true);
            for (int k = 1; k <= limit && kDown == 0; k++)
            {
                drag.Preview(downStart + new Vector(0, k), force: true);
                if (ShiftY(1) < 0) kDown = k;
            }

            // Upward from a middle row: fits inside the list bounds (measured: flips at stride+1).
            var upStart = At(2, .5);
            int kUp = 0;
            Assert.True(drag.Begin(Row(2), upStart));
            drag.Preview(upStart, force: true);
            for (int k = 1; k <= limit && kUp == 0; k++)
            {
                drag.Preview(upStart + new Vector(0, -k), force: true);
                if (ShiftY(1) > 0) kUp = k;
            }

            Assert.True(kUp > 0 && kDown > 0 && Math.Abs(kUp - kDown) <= 1,
                $"Flip threshold asymmetric: up={kUp}px, down={kDown}px, stride={stride:0.#}px, listHeight={list.ActualHeight:0.#}");
        }
        finally { window.CloseTestWindow(); }
    });

    [Fact]
    public Task Ghost_RetainsFullRowTemplateOutsideTheList() => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        var original = Enumerable.Range(1, 5)
            .Select(i => new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, $"priority-{i}.example"))
            .ToList();
        await store.SaveAsync(new AppSettings { PriorityItems = original, ProfileFormatVersion = 1 });
        using var vm = new MainViewModel(store, store.Load());
        var window = new MainWindow(vm);
        try
        {
            ((TabControl)window.FindName("Pages")).SelectedIndex = 2;
            window.Show();
            window.UpdateLayout();
            var list = (ListBox)window.FindName("PriorityList");
            list.BringIntoView();
            window.UpdateLayout();
            var drag = window.PriorityDrag;
            var ghost = (Border)window.FindName("PriorityGhost");
            ListBoxItem Row(int i) => Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(i));
            Point At(int i, double fraction) => Row(i).TranslatePoint(new Point(18, Row(i).ActualHeight * fraction), list);

            var start = At(2, .5);
            Assert.True(drag.Begin(Row(2), start));
            drag.Preview(start, force: true);
            window.UpdateLayout();

            var presenter = Assert.IsType<ContentPresenter>(ghost.Child);
            Assert.Equal(original[2].Id, Assert.IsType<PriorityItem>(presenter.Content).Id);
            Assert.Same(list.ItemTemplate, presenter.ContentTemplate);
            Assert.Contains(VisualChildren<TextBlock>(ghost), block => block.Text == original[2].Value);
            Assert.Contains(VisualChildren<TextBox>(ghost), box => box.Name == "PriorityLimit");
            Assert.Equal(.0, Row(2).Opacity);
            drag.Cancel();
            Assert.Equal(1d, Row(2).Opacity);
            Assert.Null(presenter.Content);

            Assert.True(drag.Begin(Row(2), start));
            drag.Preview(At(1, .5), force: true);
            await vm.UpdateSettingsAsync(settings => settings.TestTimeoutSeconds = 17);
            Assert.True(ghost.IsVisible);
            Assert.Equal(original[2].Id, Assert.IsType<PriorityItem>(presenter.Content).Id);

            drag.Drop(At(1, .5));
            if (ControlMotion.Allowed)
            {
                Assert.True(ghost.IsVisible);
                Assert.Equal(original[2].Id, vm.PriorityItems[2].Id);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (ghost.IsVisible) await Task.Delay(20, timeout.Token);
            }
            await vm.PendingRoutes;
            Assert.False(ghost.IsVisible);
            Assert.Equal(original[2].Id, store.Load().PriorityItems[1].Id);
        }
        finally { window.CloseTestWindow(); }
    });

    [Fact]
    public Task Ghost_HasDropShadow() => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        var original = Enumerable.Range(1, 5)
            .Select(i => new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, $"priority-{i}.example"))
            .ToList();
        await store.SaveAsync(new AppSettings { PriorityItems = original, ProfileFormatVersion = 1 });
        using var vm = new MainViewModel(store, store.Load());
        var window = new MainWindow(vm);
        try
        {
            ((TabControl)window.FindName("Pages")).SelectedIndex = 2;
            window.Show();
            window.UpdateLayout();
            var list = (ListBox)window.FindName("PriorityList");
            list.BringIntoView();
            window.UpdateLayout();
            var drag = window.PriorityDrag;
            var ghost = (Border)window.FindName("PriorityGhost");
            ListBoxItem Row(int i) => Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(i));
            Point At(int i, double fraction) => Row(i).TranslatePoint(new Point(18, Row(i).ActualHeight * fraction), list);

            var start = At(2, .5);
            Assert.True(drag.Begin(Row(2), start));
            drag.Preview(start, force: true);

            // The lifted ghost reads as "carried above the list" only with a soft shadow.
            var shadowBorder = Assert.IsType<Border>(window.FindName("PriorityGhostShadow"));
            Assert.True(shadowBorder.IsVisible);
            Assert.Same(ghost.RenderTransform, shadowBorder.RenderTransform);
            Assert.Null(ghost.Effect);
            Assert.Equal(ClearTypeHint.Enabled, RenderOptions.GetClearTypeHint(ghost));
            var shadow = Assert.IsType<System.Windows.Media.Effects.DropShadowEffect>(shadowBorder.Effect);
            Assert.True(shadow.BlurRadius >= 8);
            Assert.True(shadow.ShadowDepth >= 2);
            Assert.InRange(shadow.Opacity, .2, .8);
        }
        finally { window.CloseTestWindow(); }
    });

    [Fact]
    public Task Ghost_LiftScale_IsOnePointZeroFive() => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        var original = Enumerable.Range(1, 5)
            .Select(i => new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, $"priority-{i}.example"))
            .ToList();
        await store.SaveAsync(new AppSettings { PriorityItems = original, ProfileFormatVersion = 1 });
        using var vm = new MainViewModel(store, store.Load());
        var window = new MainWindow(vm);
        try
        {
            ((TabControl)window.FindName("Pages")).SelectedIndex = 2;
            window.Show();
            window.UpdateLayout();
            var list = (ListBox)window.FindName("PriorityList");
            list.BringIntoView();
            window.UpdateLayout();
            var drag = window.PriorityDrag;
            var ghost = (Border)window.FindName("PriorityGhost");
            ListBoxItem Row(int i) => Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(i));
            Point At(int i, double fraction) => Row(i).TranslatePoint(new Point(18, Row(i).ActualHeight * fraction), list);

            var start = At(2, .5);
            Assert.True(drag.Begin(Row(2), start));
            drag.Preview(start, force: true);

            // The user asked for ~5% enlargement; the base value is set synchronously by AnimateLift.
            var lift = (ScaleTransform)((TransformGroup)ghost.RenderTransform).Children[0];
            Assert.Equal(1.05, (double)lift.GetAnimationBaseValue(ScaleTransform.ScaleXProperty), 3);
            Assert.Equal(1.05, (double)lift.GetAnimationBaseValue(ScaleTransform.ScaleYProperty), 3);
        }
        finally { window.CloseTestWindow(); }
    });

    [Fact]
    public Task YadroMotionAndWindowLifetime() => Sta.Run(async () =>
    {
        var settings = new AppSettings { ProfileFormatVersion = 1, MinimizeToTray = true };
        Theme.Apply(settings);
        using var vm = new MainViewModel(new SettingsStore(root), settings);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            window.UpdateLayout();
            var aura = (ConnectionAura)window.FindName("Aura");
            var power = (Button)window.FindName("HomeVpnSwitch");
            var pages = (TabControl)window.FindName("Pages");
            HeaderSmoke.VerifyDragCaption(window);
            var first = (Ellipse)aura.Children[0];
            var transform = (TranslateTransform)first.RenderTransform;
            Assert.False(transform.HasAnimatedProperties);
            power.DataContext = aura.DataContext = new { ConnectionVisual = ConnectionPhase.Connecting, Idle = true };
            window.UpdateLayout();
            var arc = (System.Windows.Shapes.Path)power.Template.FindName("arc", power);
            Assert.True(arc.IsVisible);
            bool motion = !SystemParameters.HighContrast;
            Assert.Equal(motion, aura.IsMoving);
            Assert.Equal(motion, transform.HasAnimatedProperties);
            await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var rotation = Assert.IsType<RotateTransform>(arc.RenderTransform);
            Assert.True(rotation.HasAnimatedProperties);
            var angle = rotation.Angle;
            if (motion)
            {
                double position = transform.X;
                await Task.Delay(450);
                Assert.NotEqual(position, transform.X);
            }
            else await Task.Delay(150);
            Assert.NotEqual(angle, rotation.Angle);
            window.WindowState = WindowState.Minimized;
            Assert.False(transform.HasAnimatedProperties);
            Assert.False(rotation.HasAnimatedProperties);
            window.WindowState = WindowState.Normal;
            window.Hide();
            Assert.False(transform.HasAnimatedProperties);
            Assert.False(rotation.HasAnimatedProperties);
            window.Show();
            window.UpdateLayout();
            Assert.Equal(motion, transform.HasAnimatedProperties);
            Assert.True(rotation.HasAnimatedProperties);
            power.ClearValue(FrameworkElement.DataContextProperty);
            aura.ClearValue(FrameworkElement.DataContextProperty);
            // The aura fades glows over 420ms (ConnectionAura.FadeTime) and stops the
            // drift only on the fade's Completed; the old fixed 480ms wait left 60ms of
            // slack and flaked whenever the dispatcher or render clock lagged (observed
            // 3× in full-suite and standalone runs). Wait, bounded, for the stop itself —
            // the assertion's intent (motion stops after DataContext is cleared) is kept.
            var stopDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (transform.HasAnimatedProperties && DateTime.UtcNow < stopDeadline)
                await Task.Delay(20);
            Assert.False(transform.HasAnimatedProperties, "Motion must stop after DataContext is cleared.");
            for (int i = 1; i < pages.Items.Count; i++) HeaderSmoke.ClickTab(window, pages, i);
            HeaderSmoke.ClickTab(window, pages, 0);
            Assert.Null(window.FindName("HomeTorDetails"));
            HeaderSmoke.ClickTab(window, pages, 2);
            Assert.IsType<ComboBox>(window.FindName("RoutingModeSelector"));
            Assert.IsType<System.Windows.Controls.Primitives.ToggleButton>(window.FindName("RoutingTunSwitch"));
        }
        finally { window.CloseTestWindow(); Theme.Apply(new AppSettings()); }
    });

    [Theory]
    [InlineData(1120, 890, false)]
    [InlineData(820, 620, false)]
    [InlineData(970, 830, true)]
    public Task YadroLayoutAndNavigation(int width, int height, bool light) => Sta.Run(async () =>
    {
        var profile = new Profile { Protocol = "vless", Name = "Finland · Reality", Host = "vpn.example", Port = 443, Core = "sing-box" };
        var settings = new AppSettings { ProfileFormatVersion = 1, Profiles = [profile], MainProfileId = profile.Id,
            Rules = [
                new RoutingRule { Value = "video.example", Target = RouteTarget.Vpn },
                new RoutingRule { Value = "office.example", Target = RouteTarget.Direct },
                new RoutingRule { Value = "chat.example", Target = RouteTarget.Vpn }
            ] };
        if (!light)
        {
            settings.BaseColor = "#0A0D13";
            settings.AccentColor = "#50C9B9";
            settings.PanelBrightness = 4;
        }
        Theme.Apply(settings);
        using var vm = new MainViewModel(new SettingsStore(root), settings);
        await vm.RuntimeCoordinator.CaptureInitialPhysicalNetworkAsync();
        var window = new MainWindow(vm);
        try
        {
            var content = (FrameworkElement)window.Content;
            T Find<T>(string name) where T : FrameworkElement => Assert.IsType<T>(window.FindName(name));
            void Render(string name)
            {
                content.Measure(new Size(width, height));
                content.Arrange(new Rect(0, 0, width, height));
                content.UpdateLayout();
                if (Environment.GetEnvironmentVariable("NETCAT_YADRO_RENDER_DIR") is not { Length: > 0 } dir) return;
                Directory.CreateDirectory(dir);
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(dir, $"{name}-{width}.png"));
                encoder.Save(file);
            }

            var aura = Find<ConnectionAura>("Aura");
            var pages = Find<TabControl>("Pages");
            Render("idle");
            Assert.Equal(ConnectionPhase.Off, aura.Phase);
            Assert.False(aura.IsHitTestVisible);
            Assert.All(aura.Children.Cast<Ellipse>(), item => Assert.Equal(Visibility.Collapsed, item.Visibility));
            var power = Find<Button>("HomeVpnSwitch");
            var cards = Find<System.Windows.Controls.Primitives.UniformGrid>("HomeCards");
            Assert.True(power.TranslatePoint(new Point(0, power.ActualHeight), content).Y < cards.TranslatePoint(new Point(), content).Y);
            Assert.True(cards.ActualWidth <= width - 40);
            Assert.Equal(7, pages.Items.Count);
            // Exercise the real bindings using synthetic state. Never start the router.
            foreach (var phase in new[] { ConnectionPhase.Connecting, ConnectionPhase.Connected, ConnectionPhase.Error })
            {
                var demo = new { ConnectionVisual = phase, Idle = true };
                power.DataContext = aura.DataContext = demo;
                Find<TextBlock>("HomeStatus").Text = phase switch
                {
                    ConnectionPhase.Connecting => "VPN подключается · TUN запускается…",
                    ConnectionPhase.Error => "TUN недоступен · восстанавливаю…",
                    _ => "VPN подключён"
                };
                Find<TextBlock>("HomeDetails").Text = phase switch
                {
                    ConnectionPhase.Connecting => "Проверяю состояние сети…",
                    ConnectionPhase.Error => "Ожидают восстановления: Tun.",
                    _ => "Профиль доступен · 32 мс"
                };
                Find<TextBlock>("DownloadValue").Text = "12,34 Мбит/с";
                Find<TextBlock>("UploadValue").Text = "0,72 Мбит/с";
                Find<TextBlock>("PingValue").Text = "32 мс";
                Render(phase.ToString().ToLowerInvariant());
                Assert.Equal(phase, aura.Phase);
                if (!SystemParameters.HighContrast)
                    Assert.All(aura.Children.Cast<Ellipse>(), item => Assert.Equal(Visibility.Visible, item.Visibility));
            }
            aura.StrongContrast = true;
            Assert.All(aura.Children.Cast<Ellipse>(), item => Assert.Equal(Visibility.Collapsed, item.Visibility));
            aura.ClearValue(FrameworkElement.DataContextProperty);
            power.ClearValue(FrameworkElement.DataContextProperty);
            Assert.Null(window.FindName("HomeTorDetails"));
            for (int i = 1; i < pages.Items.Count; i++)
            {
                pages.SelectedIndex = i;
                Render("page" + i);
                Assert.NotNull(pages.SelectedContent);
            }
            Find<Button>("YadroPreset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("#50C9B9", settings.AccentColor);
            await vm.PendingAppearanceSave;
        }
        finally { window.CloseTestWindow(); Theme.Apply(new AppSettings()); }
    });
}
