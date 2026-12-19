using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetCat.Core;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

public sealed partial class Candidate32UiAuditTests
{
    [Theory]
    [InlineData(760, false)]
    [InlineData(760, true)]
    [InlineData(1000, false)]
    [InlineData(1000, true)]
    public Task HomeHasFourEqualCardsAndIndependentTorAndOpenVpnSwitches(double width, bool light) => Sta.Run(async () =>
    {
        var settings = new AppSettings { BaseColor = light ? "#F4F6F8" : "#171717", AccentColor = "#FF0000" };
        Theme.Apply(settings);
        using var vm = new MainViewModel(new SettingsStore(root), settings);
        await vm.RuntimeCoordinator.CaptureInitialPhysicalNetworkAsync();
        var window = new MainWindow(vm);
        try
        {
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(width, 940));
            content.Arrange(new Rect(0, 0, width, 940));
            content.UpdateLayout();
            var connect = Assert.IsType<ToggleButton>(window.FindName("HomeOpenVpnSwitch"));
            var tor = Assert.IsType<ToggleButton>(window.FindName("HomeTorSwitch"));
            Assert.Null(window.FindName("HomeOpenVpnDomainsButton"));Assert.Null(window.FindName("HomeOpenVpnButton"));
            var cards=Assert.IsType<UniformGrid>(window.FindName("HomeCards"));Assert.Equal(4,cards.Children.Count);
            var sizes=cards.Children.Cast<Border>().Select(card=>card.RenderSize).ToArray();
            Assert.All(sizes,size=>{Assert.Equal(sizes[0].Width,size.Width,3);Assert.Equal(sizes[0].Height,size.Height,3);Assert.True(size.Width>=260);});
            Assert.True(connect.ActualWidth>20);Assert.Equal(connect.ActualHeight,tor.ActualHeight,3);
            var output = Environment.GetEnvironmentVariable("NETCAT_TRAY_RENDER_DIR")??Path.Combine(RoutingTests.FindRoot(),"artifacts","global-tor-ui");
            if (output != null)
            {
                Directory.CreateDirectory(output);
                var bitmap = new RenderTargetBitmap((int)width, 940, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(output, $"home-openvpn-{width}-{(light ? "light" : "dark")}.png"));
                encoder.Save(file);
            }
        }
        finally { Theme.Apply(new AppSettings()); window.CloseTestWindow(); }
    });
}
