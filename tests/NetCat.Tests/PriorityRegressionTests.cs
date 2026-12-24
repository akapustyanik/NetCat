using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

public sealed class PriorityRegressionTests
{
    [Fact]
    public void CapAloneDoesNotThrottleUnrelatedTraffic()
    {
        var item = new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, "example.org", 8, 2);
        var settings = new AppSettings { PriorityEnabled = true, PriorityItems = [item] };
        var config = SingBoxConfig.Build(settings, new("Ethernet", 1, "192.0.2.2", "192.0.2.1", []), null, null, true,
            bulkReturnPort: 10809, bulkRelayPort: 10810, bulkEndpoints: [new(item.Id, 10811)], clashApiPort: 10812, clashApiSecret: "test");
        var rules = config["route"]!["rules"]!.AsArray();
        Assert.Contains(rules, r => r?["outbound"]?.ToString() == "bulk-cap-" + item.Id);
        Assert.DoesNotContain(rules, r => r?["outbound"]?.ToString() == "bulk");
    }

    [Fact]
    public void ExhaustedBindBudgetDoesNotStartANewBatchOrSignalMediaFailureForTcpListener()
    {
        int calls = 0;
        Assert.Throws<SocketException>(() => SocketStartup.CreateLoopbackUdpFallbackCore(
            () => { calls++; throw new SocketException(10013); }, _ => { }, 10));
        Assert.Equal(1, calls);
        Assert.False(MediaStallWatchdog.IsForbidden("listen tcp 127.0.0.1:10808: bind: forbidden"));
    }

    private sealed class Clock : TimeProvider
    {
        public long Now;
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => Now;
    }

    [Fact]
    public void DelayUsesTimeSpanUnitsAndResizeAccountsForOldRate()
    {
        var clock = new Clock();
        var bucket = new TokenBucket(1000, 1000, clock);
        Assert.True(bucket.TryConsume(1000));
        Assert.Equal(TimeSpan.FromMilliseconds(250), bucket.DelayFor(250));
        clock.Now = 250_000;
        bucket.Resize(4000);
        Assert.False(bucket.TryConsume(251));
        Assert.True(bucket.TryConsume(250));
        bucket.Resize(0);
        Assert.True(bucket.DelayFor(1) > TimeSpan.Zero);
        Assert.Throws<ArgumentOutOfRangeException>(() => bucket.Resize(double.NaN));
    }

    [Fact]
    public void FirstMatchingCapWinsAndProcessSuffixIsNotASubstring()
    {
        var cap = new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, "example.org", 8, 2);
        var app = new PriorityItem(Guid.NewGuid(), PriorityItemType.Process, "chrome");
        var classifier = new PriorityClassifier([cap, app]);
        Assert.False(classifier.IsPriority("cdn.example.org", "chrome.exe"));
        Assert.True(classifier.IsPriority("other.org", @"C:\Apps\CHROME.EXE (User)"));
        Assert.False(classifier.IsPriority("other.org", @"C:\chrome\notchrome.exe"));
        Assert.True(new PriorityClassifier([app, cap]).IsPriority("example.org", "chrome.exe"));
    }

    [Fact]
    public void BoundPortPolicyCoversOsPickerAndRepeatedForbiddenDraws()
    {
        Assert.False(PortAllocator.IsAvoided(PortAllocator.NextCandidate(() => 50001)));
        Assert.Throws<SocketException>(() => PortAllocator.CheckAssignedPort(new IPEndPoint(IPAddress.Loopback, 50100)));
        using var udp = PortStartup.BindLoopbackUdp(() => 50050);
        Assert.False(PortAllocator.IsAvoided(((IPEndPoint)udp.Client.LocalEndPoint!).Port));
        for (int i = 0; i < 128; i++)
        {
            using var outgoing = SocketStartup.CreateLoopbackUdp(_ => { });
            Assert.False(PortAllocator.IsAvoided(((IPEndPoint)outgoing.Client.LocalEndPoint!).Port));
        }
    }

    [Fact]
    public void TunLimitsRetainedFlowsWithoutCollapsingDistinctDestinations()
    {
        var config = SingBoxConfig.Build(new(), new("Ethernet", 1, "192.0.2.2", "192.0.2.1", []), null, null, true);
        var tun = config["inbounds"]!.AsArray().Single(n => n!["tag"]!.ToString() == "tun")!;
        Assert.Equal("address_and_port_dependent", tun["udp_mapping"]!.ToString());
        Assert.Equal(1024, (int)tun["udp_nat_max"]!);
        Assert.Equal("2m", tun["udp_timeout"]!.ToString());
    }

    [Fact]
    public async Task ConfiguredRelayRefusesNoAuthBeforeMakingAnyUpstreamConnection()
    {
        using var upstream = TestSockets.CreateSafeListener();
        using var relay = new BulkRelay(new TokenBucket(1000, 1000), ((IPEndPoint)upstream.LocalEndpoint).Port, password: "test");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var run = relay.RunAsync(deadline.Token);
        using var client = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, relay.Port, deadline.Token);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 0 }, deadline.Token);
        var reply = new byte[2];
        await stream.ReadExactlyAsync(reply, deadline.Token);
        Assert.Equal(new byte[] { 5, 255 }, reply);
        Assert.False(upstream.Pending());
        deadline.Cancel();
        await run;
    }

    [Fact]
    public void StaleRowEditsKeepTheLatestOtherField()
    {
        var editor = new PriorityListEditor();
        var row = new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, "test.org");
        editor.Add(row);
        editor.SetLimit(row, 2);
        editor.ApplyPreset(row, 32);
        Assert.Equal(2, editor.Items[0].LimitMbit);
        Assert.Equal(32, editor.Items[0].GuaranteeMbit);
    }
}

public sealed partial class Candidate32UiAuditTests
{
    [Theory]
    [InlineData(PriorityItemType.Domain, "youtube.com", true)]
    [InlineData(PriorityItemType.Domain, "m.twitch.tv", true)]
    [InlineData(PriorityItemType.Domain, "google.com", false)]
    [InlineData(PriorityItemType.Domain, "notyoutube.com", false)]
    [InlineData(PriorityItemType.Domain, "youtube.com.example", false)]
    [InlineData(PriorityItemType.Process, "twitch.exe", false)]
    public void VideoPresetsAppearOnlyForStreamingDomains(PriorityItemType type, string value, bool expected) =>
        Assert.Equal(expected, StreamingPriorityVisibility.SupportsPreset(new(Guid.NewGuid(), type, value)));

    [Fact]
    public Task PriorityActualControlsPersistPresetAndDecimalLimit() => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        await store.SaveAsync(new AppSettings { PriorityItems = [new(Guid.NewGuid(), PriorityItemType.Domain, "youtube.com")] });
        using var vm = new MainViewModel(store, store.Load());
        var window = new MainWindow(vm);
        try
        {
            ((TabControl)window.FindName("Pages")).SelectedIndex = 2;
            window.Show();
            window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var list = (ListBox)window.FindName("PriorityList");
            var preset = ProbeUxChildren<ComboBox>(list).Single(x => x.Name == "PriorityPreset");
            Assert.True(preset.IsEnabled);
            Assert.Equal(0, preset.SelectedIndex);
            preset.SelectedIndex = 1;
            await vm.PendingRoutes;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(16, store.Load().PriorityItems.Single().GuaranteeMbit);
            window.UpdateLayout();
            var field = ProbeUxChildren<TextBox>(list).Single(x => x.Name == "PriorityLimit");
            field.SetCurrentValue(TextBox.TextProperty, "2,5");
            field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, field, null)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            await vm.PendingRoutes;
            var saved = Assert.Single(store.Load().PriorityItems);
            Assert.Equal(2.5, saved.LimitMbit);
            Assert.Equal(16, saved.GuaranteeMbit);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Assert.False(ProbeUxChildren<ComboBox>(list).Single(x => x.Name == "PriorityPreset").IsEnabled);
            vm.RemovePriority(saved with { LimitMbit = null });
            await vm.PendingRoutes;
            Assert.Empty(store.Load().PriorityItems);
        }
        finally { window.CloseTestWindow(); }
    });
}

public sealed partial class Candidate21DomainTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PriorityUdpChurnLeavesRoomForIndependentVoiceAndReleasesPorts(bool priority)
    {
        using var endpoint = new PressureVpnEndpoint();
        using var f = new Candidate21PortTests.Fixture();
        ConfigurePressureVpn(f, endpoint);
        f.Settings.PriorityEnabled = priority;
        f.Settings.TestUrl = "http://localhost:1/";
        f.Settings.PriorityItems.Add(new(Guid.NewGuid(), PriorityItemType.Domain, "protected.example.test"));
        await f.Start();
        int pid = LocalListener.Owner(f.Router.ListenPort);
        Assert.True(pid > 0);
        int Used() => SocketOwnerInventory.Capture([pid]).OwnedUdp;
        int baseline = Used();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        for (int round = 0; round < 3; round++)
        {
            var held = new List<HeldUdp>();
            try
            {
                for (int i = 0; i < 32; i++) held.Add(await OpenHeldUdp(f.Router.ListenPort, i, deadline.Token));
                using var independent = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                using var echo = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                byte[] audio = new byte[192];
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                await independent.SendAsync(audio, (IPEndPoint)echo.Client.LocalEndPoint!, timeout.Token);
                var packet = await echo.ReceiveAsync(timeout.Token);
                await echo.SendAsync(packet.Buffer, packet.RemoteEndPoint, timeout.Token);
                Assert.Equal(audio, (await independent.ReceiveAsync(timeout.Token)).Buffer);
                Assert.True(await Request(f.Router.ListenPort, "protected.example.test"));
            }
            finally { foreach (var session in held) session.Dispose(); }
        }
        for (int i = 0; i < 50 && Used() > baseline + 4; i++) await Task.Delay(100, deadline.Token);
        Assert.True(Used() <= baseline + 4, $"UDP after 96 closed associations: before={baseline}, after={Used()}");
    }

    [Fact]
    public async Task PriorityAbandonedAndRefusedUdpSessionsReleaseCoreAndManagedPorts()
    {
        using var f = new Candidate21PortTests.Fixture();
        using var unavailable = TestSockets.CreateSafeListener();
        f.Settings.Profiles.Single().Port = ((IPEndPoint)unavailable.LocalEndpoint).Port;
        unavailable.Stop();
        f.Settings.Mode = RoutingMode.Global;
        f.Settings.PriorityEnabled = true;
        f.Settings.TestUrl = "http://localhost:1/";
        f.Settings.PriorityItems.Add(new(Guid.NewGuid(), PriorityItemType.Domain, "protected.example.test"));
        await f.Start();
        int pid = LocalListener.Owner(f.Router.ListenPort);
        Assert.True(pid > 0);
        int Used() => SocketOwnerInventory.Capture([pid, Environment.ProcessId]).OwnedUdp;
        int baseline = Used();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        for (int i = 0; i < 48; i++)
        {
            using var control = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, f.Router.ListenPort, ct);
            var stream = control.GetStream();
            await stream.WriteAsync(new byte[]{5,1,0}, ct);
            await stream.ReadExactlyAsync(new byte[2], ct);
            await stream.WriteAsync(new byte[]{5,3,0,1,0,0,0,0,0,0}, ct);
            var reply = new byte[10];
            await stream.ReadExactlyAsync(reply, ct);
            Assert.Equal(0, reply[1]);
            if (i % 2 == 0) continue; // client goes away before its first datagram
            using var udp = TestSockets.CreateSafeUdpClient();
            udp.Connect(IPAddress.Loopback, reply[8] * 256 + reply[9]);
            var host = System.Text.Encoding.ASCII.GetBytes("public.example.test");
            var packet = new byte[]{0,0,0,3,(byte)host.Length}.Concat(host).Concat(new byte[]{0,80,1}).ToArray();
            await udp.SendAsync(packet, ct);
            await Task.Delay(30, ct);
        }
        for (int i = 0; i < 60 && Used() > baseline + 3; i++) await Task.Delay(100, ct);
        Assert.True(Used() <= baseline + 3, $"UDP after abandoned and refused associations: before={baseline}, after={Used()}");
    }

    [Fact]
    public async Task PriorityNativeCapShapesPayloadWhileProtectedTrafficContinues()
    {
        using var endpoint = new PressureVpnEndpoint();
        using var f = new Candidate21PortTests.Fixture();
        ConfigurePressureVpn(f, endpoint);
        f.Settings.PriorityEnabled = true;
        f.Settings.TestUrl = "http://localhost:1/";
        f.Settings.PriorityItems.Add(new(Guid.NewGuid(), PriorityItemType.Domain, "protected.example.test"));
        f.Settings.PriorityItems.Add(new(Guid.NewGuid(), PriorityItemType.Domain, "public.example.test", 8, 1));
        await f.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        var ct = timeout.Token;
        using var client = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, f.Router.ListenPort, ct);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[]{5,1,0}, ct);
        await stream.ReadExactlyAsync(new byte[2], ct);
        var name = System.Text.Encoding.ASCII.GetBytes("public.example.test");
        await stream.WriteAsync(new byte[]{5,1,0,3,(byte)name.Length}.Concat(name).Concat(new byte[]{0,80}).ToArray(), ct);
        var reply = new byte[10];
        await stream.ReadExactlyAsync(reply, ct);
        Assert.Equal(0, reply[1]);
        var payload = new byte[192 * 1024];
        new Random(11).NextBytes(payload);
        var echo = new byte[payload.Length];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var read = stream.ReadExactlyAsync(echo, ct).AsTask();
        await stream.WriteAsync(payload, ct);
        Assert.True(await Request(f.Router.ListenPort, "protected.example.test"));
        await read;
        watch.Stop();
        Assert.Equal(payload, echo);
        // 393216 bytes minus a 64 KiB initial burst at 125000 B/s requires at least 2.62 s.
        Assert.InRange(watch.Elapsed.TotalSeconds, 2.45, 12);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PriorityNativeUdpAndTcpRoundTripAndStopReleasesEveryRelay(bool capped)
    {
        using var endpoint = new PressureVpnEndpoint();
        using var f = new Candidate21PortTests.Fixture();
        ConfigurePressureVpn(f, endpoint);
        f.Settings.PriorityEnabled = true;
        f.Settings.TestUrl = "http://localhost:1/";
        f.Settings.PriorityItems.Add(new(Guid.NewGuid(), PriorityItemType.Domain, "protected.example.test"));
        if (capped) f.Settings.PriorityItems.Add(new(Guid.NewGuid(), PriorityItemType.Domain, "public.example.test", 8, 2));
        await f.Start();
        var config = f.Starts.Last();
        var relays = config["outbounds"]!.AsArray().Where(o => o!["tag"]!.ToString().StartsWith("bulk")).ToArray();
        Assert.Equal(capped ? 2 : 1, relays.Length);
        Assert.All(relays, relay => Assert.True(relay!["password"]?.ToString().Length == 64));
        Assert.True(await Request(f.Router.ListenPort, "public.example.test"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var session = await OpenHeldUdp(f.Router.ListenPort, 101, timeout.Token);
        Assert.True(await Request(f.Router.ListenPort, "protected.example.test"));
        Assert.Contains("public.example.test", endpoint.Targets);
        await f.Router.StopAllAsync();
        Assert.All(relays, relay => Assert.Equal(0, LocalListener.Owner((int)relay!["server_port"]!)));
    }
}
