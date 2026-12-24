using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetCat.Core;
using NetCat.UI;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;
public sealed partial class Candidate32UiAuditTests
{
    [Fact]
    public Task SavingTorPreferencesDoesNotCommitNetworkDraftOrStartAnUnrequestedProcess() => Sta.Run(async () =>
    {
        var settings=new AppSettings();var store=new SettingsStore(root);await store.SaveAsync(settings);
        using var vm=new MainViewModel(store,store.Load());var expected=vm.State.TestTimeoutSeconds;
        var desired=JsonSettings.Clone(vm.DesiredState);vm.State.TestTimeoutSeconds=17;
        vm.State.Tor.Enabled=true;vm.State.Tor.BridgeMode=TorBridgeMode.None;
        await vm.SaveTorAsync(CancellationToken.None);
        Assert.False(store.Load().Tor.Enabled);Assert.Equal(expected,store.Load().TestTimeoutSeconds);
        Assert.Equal(0,vm.Router.Tor.Snapshot.ProcessId);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(desired),System.Text.Json.JsonSerializer.Serialize(vm.DesiredState));
    });
    [Fact]
    public Task ModuleDownloadRendersAccentBarAndSpeedAndRejectsOldOperation() => Sta.Run(async () =>
    {
        using var vm=new MainViewModel(new SettingsStore(root),new AppSettings());
        Theme.Apply(new(){BaseColor="#141414",AccentColor="#E000C1"});
        var window=new MainWindow(vm);
        try
        {
            vm.ApplyModuleChecks([ModuleUpdateAvailabilityTests.Supported(),ModuleUpdateAvailabilityTests.Unapproved()]);
            ((TabControl)window.FindName("Pages")).SelectedIndex=4;
            window.Width=1180;window.Height=840;window.Show();window.UpdateLayout();
            var key=vm.Modules[0].Key;
            vm.ReportUpdateProgress(new(key,100,1,UpdateProgressPhase.Downloading,48,false,6000000,10000000,1300000));
            await window.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var list=(ListBox)window.FindName("ModulesGrid");list.ScrollIntoView(vm.Modules[0]);window.UpdateLayout();
            var container=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            var bar=VisualChildren<ModuleProgressFill>(container).Single();
            Assert.Equal(Visibility.Visible,bar.Visibility);Assert.Equal(48,bar.Percent);
            Assert.Equal(((SolidColorBrush)Application.Current!.FindResource("UpdateFillBrush")).Color,((SolidColorBrush)bar.Fill).Color);
            Assert.Contains(VisualChildren<TextBlock>(container),t=>t.Text.Contains("МБ/с"));
            var blockedContainer=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
            Assert.Equal(Visibility.Collapsed,VisualChildren<ModuleProgressFill>(blockedContainer).Single().Visibility);
            var banner = Assert.IsType<Grid>(window.FindName("UpdateNotificationBanner"));
            var glow = Assert.Single(VisualChildren<ModuleProgressFill>(banner));
            Assert.True(glow.Active && glow.Opacity < 1);
            Assert.Equal(0, glow.CornerRadius);
            Assert.True(bar.CornerRadius > 0);
            var fade = Assert.IsType<LinearGradientBrush>(glow.OpacityMask);
            Assert.Equal(0, fade.GradientStops[0].Color.A);
            var button = Assert.Single(VisualChildren<Button>(banner));
            var notice = Assert.Single(VisualChildren<TextBlock>(banner), text => text.Text == vm.UpdateNotification);
            double Midpoint(FrameworkElement element) => element.TranslatePoint(new Point(0, element.ActualHeight / 2), banner).Y;
            Assert.InRange(Math.Abs(Midpoint(button) - Midpoint(notice)), 0, 1);
            var output=Path.Combine(RoutingTests.FindRoot(),"artifacts","update-progress-ui.png");
            var content=(FrameworkElement)window.Content;
            var image=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(content);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            using(var file=File.Create(output))encoder.Save(file);
            vm.ReportUpdateProgress(new(key,101,1,UpdateProgressPhase.Verifying,80,true));
            vm.ReportUpdateProgress(new(key,100,999,UpdateProgressPhase.Downloading,79,false,9,10,9999));
            await window.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.Empty(vm.Modules[0].DownloadSpeed);Assert.Equal(80,vm.Modules[0].UpdatePercent);
            vm.ApplyModuleChecks(vm.Modules.Select(row=>row.Check).ToArray());
            Assert.Equal(80,vm.Modules[0].UpdatePercent);
        }
        finally {window.CloseTestWindow();Theme.Apply(new());}
    });
    private static IEnumerable<T> VisualChildren<T>(DependencyObject node) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
        {
            var child=VisualTreeHelper.GetChild(node,i);if(child is T value)yield return value;
            foreach(var descendant in VisualChildren<T>(child))yield return descendant;
        }
    }
}
