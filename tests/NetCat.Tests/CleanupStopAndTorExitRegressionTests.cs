using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

[Collection("Candidate18 native resources")]
public sealed class CleanupStopAndTorExitRegressionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "NetCat-Reg4-" + Guid.NewGuid().ToString("N"));

    public CleanupStopAndTorExitRegressionTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    [Fact]
    public void NetworkResourcePressure_PortZeroAccessDeniedFallsBackToUnexcludedPorts_But10055Fails()
    {
        var excludedHitProbe = NetworkResourcePressure.ProbeCore(
            4,
            used => NetworkResourcePressure.BindProbeTcpCore(used, () => throw new SocketException((int)SocketError.AccessDenied)),
            used => NetworkResourcePressure.BindProbeUdpCore(used, () => throw new SocketException((int)SocketError.AccessDenied)));
        Assert.True(excludedHitProbe.TcpAvailable);
        Assert.True(excludedHitProbe.UdpAvailable);
        Assert.True(excludedHitProbe.Available);

        // Live OS probe on this host must succeed even when WinNAT/Hyper-V holds excluded ranges.
        var liveProbe = NetworkResourcePressure.Probe(4);
        Assert.True(liveProbe.TcpAvailable, "TCP probe should succeed outside OS excluded ranges.");
        Assert.True(liveProbe.UdpAvailable, "UDP probe should succeed outside OS excluded ranges.");
        Assert.True(liveProbe.Available);

        // Winsock 10055 (NoBufferSpaceAvailable) must still fail immediately as resource exhaustion.
        var exhaustedProbe = NetworkResourcePressure.ProbeCore(
            4,
            _ => PortStartup.BindTcp(),
            _ => throw new SocketException((int)SocketError.NoBufferSpaceAvailable));
        Assert.True(exhaustedProbe.TcpAvailable);
        Assert.False(exhaustedProbe.UdpAvailable);
        Assert.False(exhaustedProbe.Available);
    }

    [Fact]
    public async Task RouterService_CleanupWithActiveAndGateways_CompletesWithoutSelfCancellationAndDisposesAllGateways()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = cts.Token;
        var physical = new NetworkSnapshot("Ethernet", 1, "192.0.2.10", "192.0.2.1", []);
        using var router = new RouterService(RoutingTests.ModuleRoot, Path.Combine(root, "router"))
        {
            CaptureBinding = _ => physical
        };

        var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
        await router.SetVpnAsync(settings, true, ct, physical: physical, mainVpnEnabled: false);
        Assert.True(router.Running);
        Assert.NotNull(router.DirectGatewayForDiagnostics);

        var manager = NetCatResourceManager.Current;
        var before = manager.Snapshot();
        var confirmed = before.Where(r => r.Active).ToDictionary(r => r.Id, r => r.Generation);

        var cleanup = await manager.CleanupAsync(true, ct, confirmed);
        Assert.DoesNotContain(cleanup.Items, i => i.Result == "cleanup-failed");
        Assert.Contains(cleanup.Items, i => i.Component == "Маршрутизация NetCat" && i.Result == "cleanup-completed");

        Assert.False(router.Running);
        Assert.Null(router.DirectGatewayForDiagnostics);
        Assert.True(router.OpenVpnGatewayReady);

        // A second cleanup pass while idle must also succeed cleanly without generation mismatch.
        var secondCleanup = await manager.CleanupAsync(false, ct);
        Assert.DoesNotContain(secondCleanup.Items, i => i.Result == "cleanup-failed");
    }

    [Fact]
    public async Task MainViewModel_StopComponentsAsync_CancelsBusyWorkAndStopsActiveRouterAndGateways()
    {
        var store = new SettingsStore(root);
        var physical = new NetworkSnapshot("Ethernet", 1, "192.0.2.10", "192.0.2.1", []);
        using var router = new RouterService(RoutingTests.ModuleRoot, Path.Combine(root, "vm-router"))
        {
            CaptureBinding = _ => physical
        };
        using var vm = new MainViewModel(store, new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules }, router);
        typeof(RuntimeCoordinator).GetProperty(nameof(RuntimeCoordinator.PhysicalNetworkProvider))!
            .SetValue(vm.RuntimeCoordinator, new Candidate9Tests.FakePhysicalProvider { Current = physical });

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await router.SetVpnAsync(vm.State, true, cts.Token, physical: physical, mainVpnEnabled: false);
        Assert.True(router.Running);

        // Simulate an in-flight Busy operation waiting on WorkCancellation.
        var workStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busyTask = vm.RunAsync(async token =>
        {
            workStarted.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        });
        await workStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(vm.Busy);

        await vm.StopComponentsAsync();
        await busyTask.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(vm.Busy);
        Assert.False(router.Running);
        Assert.False(vm.Zapret.Running);
        Assert.False(vm.DesiredState.MainVpnEnabled);
        Assert.False(vm.DesiredState.TorEnabled);
        Assert.False(vm.DesiredState.ZapretEnabled);
        Assert.False(vm.DesiredState.OpenVpnEnabled);
        Assert.Equal(TorState.Off, router.Tor.Snapshot.State);
    }

    [Fact]
    public void TorConnectionDiagnostics_ActiveExitCircuits_TracksStreamAndBuiltGeneralExitHops()
    {
        var response = new[]
        {
            "version=0.4.9.15",
            "circuit-status=",
            "11 BUILT $A1,$B1,$EXIT11~ExitOne BUILD_FLAGS=IS_INTERNAL,NEED_CAPACITY PURPOSE=MEASURE_TIMEOUT",
            "12 BUILT $A2,$B2,$EXIT12~ExitTwo BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL TIME_CREATED=2026-12-05T16:40:00",
            "14 BUILT $A3,$B3,$EXIT14~ExitThree BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL TIME_CREATED=2026-12-05T16:41:00",
            "stream-status=",
            "91 SUCCEEDED 14 80.67.167.81:443",
            "OK"
        };

        var active = TorConnectionDiagnostics.ActiveExitCircuits(response);
        Assert.Equal("14:$EXIT14", active.StreamCircuit);
        Assert.Equal("12:$EXIT12|14:$EXIT14", active.BuiltCircuits);
    }

    private sealed class StubProbeHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
    }

    [Fact]
    public async Task TorService_ExitCircuitSwitch_RefreshesExitIpAndCountryAtomically()
    {
        var torRoot = Path.Combine(root, "tor-exit-switch");
        Directory.CreateDirectory(torRoot);
        using var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        int pid = Environment.ProcessId;

        var currentExitIp = "147.90.234.34";
        int probeCount = 0;
        using var service = new TorService("tor.exe", torRoot)
        {
            HttpHandlerFactory = _ => new StubProbeHandler(),
            ExitProbe = (_, _, _) =>
            {
                Interlocked.Increment(ref probeCount);
                return Task.FromResult(new TorExitObservation(currentExitIp, true, DateTimeOffset.UtcNow));
            }
        };

        var snapshotField = typeof(TorService).GetField("snapshot", BindingFlags.NonPublic | BindingFlags.Instance)!;
        snapshotField.SetValue(service, new TorSnapshot(TorState.Ready, 100, pid, port, 1, "0.4.9.15", "Ready",
            ControlReady: true, SocksReady: true, CircuitEstablished: true));

        Task<string> CountryLookup(IPAddress ip, CancellationToken _) => Task.FromResult(
            ip.ToString() switch
            {
                "147.90.234.34" => "US",
                "80.67.167.81" => "FR",
                _ => ""
            });

        // Initial probe on stream circuit 12:$US_EXIT -> observes US IP + US country.
        await service.TestVerifyPayloadAsync(1, pid, port, null, CancellationToken.None, "12:$US_EXIT", "12:$US_EXIT", CountryLookup);
        Assert.Equal(1, probeCount);
        Assert.Equal("147.90.234.34", service.Snapshot.ExitIp);
        Assert.Equal("US", service.Snapshot.ExitCountry);

        // Same circuit immediately after -> skipped within cooldown.
        await service.TestVerifyPayloadAsync(1, pid, port, null, CancellationToken.None, "12:$US_EXIT", "12:$US_EXIT", CountryLookup);
        Assert.Equal(1, probeCount);

        // Tor rotates exit circuit to 15:$FR_EXIT -> must immediately re-probe and update both IP & Country!
        currentExitIp = "80.67.167.81";
        await service.TestVerifyPayloadAsync(1, pid, port, null, CancellationToken.None, "15:$FR_EXIT", "12:$US_EXIT|15:$FR_EXIT", CountryLookup);
        Assert.Equal(2, probeCount);
        Assert.Equal("80.67.167.81", service.Snapshot.ExitIp);
        Assert.Equal("FR", service.Snapshot.ExitCountry);
    }

    [Fact]
    public async Task MainViewModel_CleanupTemporaryResourcesAsync_WithActiveRouter_ReportsSuccessZeroFailuresAndReprobesCleanly()
    {
        var store = new SettingsStore(root);
        var physical = new NetworkSnapshot("Ethernet", 1, "192.0.2.10", "192.0.2.1", []);
        using var router = new RouterService(RoutingTests.ModuleRoot, Path.Combine(root, "vm-cleanup-router"))
        {
            CaptureBinding = _ => physical
        };
        using var vm = new MainViewModel(store, new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules }, router);
        typeof(RuntimeCoordinator).GetProperty(nameof(RuntimeCoordinator.PhysicalNetworkProvider))!
            .SetValue(vm.RuntimeCoordinator, new Candidate9Tests.FakePhysicalProvider { Current = physical });

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await router.SetVpnAsync(vm.State, true, cts.Token, physical: physical, mainVpnEnabled: false);
        Assert.True(router.Running);

        var confirmed = NetCatResourceManager.Current.Snapshot()
            .Where(r => r.Active)
            .ToDictionary(r => r.Id, r => r.Generation);
        Assert.NotEmpty(confirmed);

        await vm.CleanupTemporaryResourcesAsync(includeActive: true, confirmed, cts.Token);

        Assert.Contains("Результат: успешно.", vm.ResourceCleanupSummary);
        Assert.Contains("Не удалось очистить: 0.", vm.ResourceCleanupSummary);
        Assert.Contains("TCP bind (x4): доступен; UDP bind (x4): доступен.", vm.ResourceCleanupSummary);
        Assert.False(router.Running);
        Assert.False(vm.RuntimeCoordinator.ResourceExhausted);
    }

    [Fact]
    public async Task PortStartup_ConnectLoopbackAsync_ConnectsSuccessfully()
    {
        using var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var acceptTask = listener.AcceptTcpClientAsync(cts.Token).AsTask();
        using var client = await PortStartup.ConnectLoopbackAsync(endpoint, cts.Token);
        using var server = await acceptTask;
        Assert.True(client.Connected);
        Assert.True(server.Connected);
    }
}
