using System.Text.Json.Nodes;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

public sealed class StaleAdapterRouteSwitchTests
{
    private static readonly Lazy<Task<System.Windows.Threading.Dispatcher>> fallbackDispatcher = new(() =>
    {
        var tcs = new TaskCompletionSource<System.Windows.Threading.Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher);
                System.Windows.Threading.Dispatcher.Run();
            }
            catch (Exception ex) { tcs.TrySetException(ex); }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    });

    private static Task RunStaAsync(Func<Task> action)
    {
        var current = System.Windows.Application.Current?.Dispatcher;
        var target = current is { HasShutdownStarted: false, HasShutdownFinished: false }
            ? current
            : fallbackDispatcher.Value.GetAwaiter().GetResult();
        return target.InvokeAsync(action).Task.Unwrap();
    }

    private static string NewArtifactsRoot()
    {
        var root = RoutingTests.TestArtifacts("stale-adapter-route-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static RouterService CreateLoopbackRouter(string root) =>
        new(RoutingTests.ModuleRoot, Path.Combine(root, "runtime"))
        {
            StartProcessOverride = (host, exe, args) =>
            {
                var config = JsonNode.Parse(File.ReadAllText(args[2]))!;
                var inbounds = config["inbounds"]!.AsArray();
                foreach (var tun in inbounds.Where(x => x?["type"]?.ToString() == "tun").ToArray())
                    inbounds.Remove(tun);
                var safe = args[2] + ".socks-only";
                File.WriteAllText(safe, config.ToJsonString());
                host.Start(exe, ["run", "-c", safe]);
            }
        };

    [Fact]
    public Task CanSwitchYouTubeAndDiscordToVpnWhenSavedPhysicalAdapterIsUnavailable() => RunStaAsync(async () =>
    {
        var root = NewArtifactsRoot();
        var store = new SettingsStore(root);
        var profile = ProfileImporter.ParseLink("socks://192.0.2.1:1080");
        const string staleAdapter = "Сетевой мост";

        var settings = new AppSettings
        {
            Tun = false,
            Profiles = [profile],
            MainProfileId = profile.Id,
            SocksPort = TestSockets.SafePort(),
            PhysicalInterface = staleAdapter,
            YouTube = ServiceRoute.Zapret,
            Discord = ServiceRoute.Zapret
        };
        await store.SaveAsync(settings);

        using var router = CreateLoopbackRouter(root);
        using var vm = new MainViewModel(store, settings, router);

        // Mirror MainWindow.xaml's adapter selector binding when the previously saved adapter is absent.
        var adapterCombo = new ComboBox
        {
            DataContext = vm,
            ItemsSource = vm.Adapters
        };
        adapterCombo.SetBinding(Selector.SelectedItemProperty, new Binding("State.PhysicalInterface") { Mode = BindingMode.TwoWay });

        vm.YouTubeIndex = (int)ServiceRoute.Vpn;
        await vm.PendingRoutes;

        Assert.Equal(ServiceRoute.Vpn, vm.State.YouTube);
        Assert.Equal((int)ServiceRoute.Vpn, vm.YouTubeIndex);
        Assert.Equal(ServiceRoute.Vpn, vm.ConfigRepository.CurrentSettings.YouTube);
        Assert.Equal(ServiceRoute.Vpn, store.Load().YouTube);
        Assert.DoesNotContain("не найден", vm.Status, StringComparison.OrdinalIgnoreCase);

        vm.DiscordIndex = (int)ServiceRoute.Vpn;
        await vm.PendingRoutes;

        Assert.Equal(ServiceRoute.Vpn, vm.State.Discord);
        Assert.Equal((int)ServiceRoute.Vpn, vm.DiscordIndex);
        Assert.Equal(ServiceRoute.Vpn, vm.ConfigRepository.CurrentSettings.Discord);
        Assert.Equal(ServiceRoute.Vpn, store.Load().Discord);
        Assert.Equal(staleAdapter, store.Load().PhysicalInterface);
        Assert.DoesNotContain("не найден", vm.Status, StringComparison.OrdinalIgnoreCase);

        await vm.StopComponentsAsync();
    });

    [Fact]
    public Task CanClearStalePhysicalAdapterToAutoWithoutBlocking() => RunStaAsync(async () =>
    {
        var root = NewArtifactsRoot();
        var store = new SettingsStore(root);
        var profile = ProfileImporter.ParseLink("socks://192.0.2.1:1080");

        var settings = new AppSettings
        {
            Tun = false,
            Profiles = [profile],
            MainProfileId = profile.Id,
            SocksPort = TestSockets.SafePort(),
            PhysicalInterface = "Сетевой мост",
            YouTube = ServiceRoute.Zapret,
            Discord = ServiceRoute.Zapret
        };
        await store.SaveAsync(settings);

        using var router = CreateLoopbackRouter(root);
        using var vm = new MainViewModel(store, settings, router);

        vm.State.PhysicalInterface = "";
        await vm.PendingRoutes;

        Assert.Equal("", vm.State.PhysicalInterface);
        Assert.Equal("", vm.ConfigRepository.CurrentSettings.PhysicalInterface);
        Assert.Equal("", store.Load().PhysicalInterface);

        await vm.StopComponentsAsync();
    });

    [Fact]
    public Task ExplicitChangeToUnavailablePhysicalAdapterStillFailsClosedAndRollsBack() => RunStaAsync(async () =>
    {
        var root = NewArtifactsRoot();
        var store = new SettingsStore(root);
        var real = PhysicalNetwork.Capture("");
        var profile = ProfileImporter.ParseLink("socks://192.0.2.1:1080");

        var settings = new AppSettings
        {
            Tun = false,
            Profiles = [profile],
            MainProfileId = profile.Id,
            SocksPort = TestSockets.SafePort(),
            PhysicalInterface = real.Name,
            YouTube = ServiceRoute.Zapret,
            Discord = ServiceRoute.Zapret
        };
        await store.SaveAsync(settings);

        using var router = CreateLoopbackRouter(root);
        using var vm = new MainViewModel(store, settings, router);

        vm.State.PhysicalInterface = "phantom-unavailable-nic";
        await vm.PendingRoutes;

        Assert.Equal(real.Name, vm.State.PhysicalInterface);
        Assert.Equal(real.Name, vm.ConfigRepository.CurrentSettings.PhysicalInterface);
        Assert.Equal(real.Name, store.Load().PhysicalInterface);
        Assert.Contains("не найден", vm.Status, StringComparison.OrdinalIgnoreCase);

        await vm.StopComponentsAsync();
    });

    [Fact]
    public Task SwitchingYouTubeAndDiscordWhileVpnRunningReconcilesWithFallbackPhysicalAdapter() => RunStaAsync(async () =>
    {
        var root = NewArtifactsRoot();
        var store = new SettingsStore(root);
        var profile = ProfileImporter.ParseLink("socks://192.0.2.1:1080");

        var settings = new AppSettings
        {
            Tun = false,
            Profiles = [profile],
            MainProfileId = profile.Id,
            SocksPort = TestSockets.SafePort(),
            PhysicalInterface = "Сетевой мост",
            YouTube = ServiceRoute.Zapret,
            Discord = ServiceRoute.Zapret
        };
        await store.SaveAsync(settings);

        using var router = CreateLoopbackRouter(root);
        using var vm = new MainViewModel(store, settings, router);
        vm.UpdateDesiredState(d => d with { MainVpnEnabled = true, SelectedVpnProfileId = profile.Id, TunEnabled = false });
        await vm.RuntimeCoordinator.ReconcileAsync(ReconcileReason.Startup);
        Assert.True(router.VpnRunning);

        vm.YouTubeIndex = (int)ServiceRoute.Vpn;
        await vm.PendingRoutes;
        vm.DiscordIndex = (int)ServiceRoute.Vpn;
        await vm.PendingRoutes;

        Assert.True(router.VpnRunning);
        Assert.Equal(ServiceRoute.Vpn, store.Load().YouTube);
        Assert.Equal(ServiceRoute.Vpn, store.Load().Discord);
        Assert.Equal("Сетевой мост", store.Load().PhysicalInterface);
        Assert.DoesNotContain("не найден", vm.Status, StringComparison.OrdinalIgnoreCase);

        await vm.StopComponentsAsync();
    });

    [Fact]
    public void NullAssignmentToPhysicalInterfaceNormalizesToEmptyString()
    {
        var settings = new AppSettings { PhysicalInterface = null! };
        Assert.Equal("", settings.PhysicalInterface);
    }

    [Fact]
    public Task AutoPhysicalAdapterChoiceMapsCleanlyAndIgnoresWpfNullCoercion() => RunStaAsync(async () =>
    {
        var root = NewArtifactsRoot();
        var store = new SettingsStore(root);
        var real = PhysicalNetwork.Capture("");
        var profile = ProfileImporter.ParseLink("socks://192.0.2.1:1080");

        var settings = new AppSettings
        {
            Tun = false,
            Profiles = [profile],
            MainProfileId = profile.Id,
            SocksPort = TestSockets.SafePort(),
            PhysicalInterface = "",
            YouTube = ServiceRoute.Zapret,
            Discord = ServiceRoute.Zapret
        };
        await store.SaveAsync(settings);

        using var router = CreateLoopbackRouter(root);
        using var vm = new MainViewModel(store, settings, router);

        Assert.Contains(MainViewModel.AutoPhysicalAdapterLabel, vm.PhysicalAdapterChoices);
        Assert.Contains(real.Name, vm.PhysicalAdapterChoices);
        Assert.Equal(MainViewModel.AutoPhysicalAdapterLabel, vm.SelectedPhysicalAdapter);

        var combo = new ComboBox
        {
            DataContext = vm,
            ItemsSource = vm.PhysicalAdapterChoices
        };
        combo.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(MainViewModel.SelectedPhysicalAdapter)) { Mode = BindingMode.TwoWay });
        Assert.Equal(MainViewModel.AutoPhysicalAdapterLabel, combo.SelectedItem);

        // WPF null coercion on unmatched items must never overwrite PhysicalInterface.
        vm.SelectedPhysicalAdapter = null;
        Assert.Equal("", vm.State.PhysicalInterface);

        // Switching YouTube/Discord while auto adapter is active works cleanly.
        vm.YouTubeIndex = (int)ServiceRoute.Vpn;
        await vm.PendingRoutes;
        Assert.Equal(ServiceRoute.Vpn, store.Load().YouTube);

        // Explicit adapter selection and reset back to Auto both persist properly.
        combo.SelectedItem = real.Name;
        await vm.PendingRoutes;
        Assert.Equal(real.Name, store.Load().PhysicalInterface);

        combo.SelectedItem = MainViewModel.AutoPhysicalAdapterLabel;
        await vm.PendingRoutes;
        Assert.Equal("", store.Load().PhysicalInterface);
        Assert.Equal(MainViewModel.AutoPhysicalAdapterLabel, vm.SelectedPhysicalAdapter);

        await vm.StopComponentsAsync();
    });

    private sealed class TrackedZapretRuntime(string bin, string runtime) : ZapretService(bin, runtime)
    {
        public string LastResolvedStrategy { get; private set; } = "";
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }
        private bool running;
        public override bool Running => running;

        protected override Task StartInternal(AppSettings s, string file, CancellationToken ct)
        {
            if (!s.YouTube.Equals(ServiceRoute.Zapret) && !s.Discord.Equals(ServiceRoute.Zapret))
            {
                running = false;
                return base.StartInternal(s, file, ct);
            }

            StartCalls++;
            LastResolvedStrategy = Path.GetFileName(file);
            running = true;
            ActiveStrategy = LastResolvedStrategy;
            ActiveScenario = s.Scenario;
            ObservedState = new ZapretObservedState(
                IsRunning: true,
                IsReady: true,
                Owned: true,
                ProcessId: 12345,
                ProcessStartTime: DateTimeOffset.UtcNow,
                BoundPhysicalInterfaceIndex: PhysicalNetwork.Capture(s.PhysicalInterface).Index,
                ConfigFingerprint: ConfigurationFingerprint(s, PhysicalNetwork.Capture(s.PhysicalInterface)) ?? "",
                LastExitReason: null);
            return Task.CompletedTask;
        }

        public override Task StopAsync()
        {
            StopCalls++;
            running = false;
            return base.StopAsync();
        }
    }

    [Fact]
    public async Task ZapretEnabledWithAllServicesOnVpnStopsCleanlyWithoutErrorLoop()
    {
        var root = NewArtifactsRoot();
        var zapret = new TrackedZapretRuntime(RoutingTests.ModuleRoot, Path.Combine(root, "zapret"));
        using var zapretOwner = zapret;
        var profile = ProfileImporter.ParseLink("socks://192.0.2.1:1080");
        var settings = new AppSettings
        {
            Tun = false,
            PhysicalInterface = "",
            Profiles = [profile],
            MainProfileId = profile.Id,
            SocksPort = TestSockets.SafePort(),
            YouTube = ServiceRoute.Zapret,
            Discord = ServiceRoute.Vpn,
            ZapretStrategy = "missing-old-strategy.bat"
        };
        var desired = new Candidate9Tests.FakeDesiredProvider(new DesiredRuntimeState { ZapretEnabled = true });
        var router = new Candidate9Tests.FakeRouterRuntime();
        var openVpn = new Candidate9Tests.FakeOpenVpnRuntime();
        var physical = PhysicalNetwork.Capture("");

        using var coordinator = new RuntimeCoordinator(desired, router, zapret, openVpn)
        {
            GetSettings = () => settings,
            PhysicalNetworkProvider = SystemPhysicalNetworkProvider.Instance
        };

        await coordinator.ReconcileAsync(ReconcileReason.Startup);
        Assert.True(zapret.Running);
        Assert.Equal(1, zapret.StartCalls);
        Assert.NotEmpty(zapret.LastResolvedStrategy);
        Assert.True(coordinator.CurrentConvergenceState.DesiredSatisfied);

        // Moving all services to VPN while Zapret switch stays ON must stop Zapret cleanly without failing StartZapret.
        settings.YouTube = ServiceRoute.Vpn;
        await coordinator.ReconcileAsync(ReconcileReason.UserChangedSettings);
        Assert.False(zapret.Running);
        Assert.Equal(1, zapret.StopCalls);
        Assert.Equal(1, zapret.StartCalls);
        Assert.True(coordinator.CurrentConvergenceState.DesiredSatisfied);
        Assert.Empty(coordinator.CurrentConvergenceState.PendingComponents);

        // Direct StartInternal invocation when both routes are VPN must also clear ObservedState cleanly.
        settings.Discord = ServiceRoute.Zapret;
        await coordinator.ReconcileAsync(ReconcileReason.UserChangedSettings);
        Assert.True(zapret.Running);
        Assert.Equal(2, zapret.StartCalls);

        settings.Discord = ServiceRoute.Vpn;
        await zapret.ApplyAsync(settings, Path.Combine(RoutingTests.ModuleRoot, "zapret", zapret.LastResolvedStrategy));
        Assert.False(zapret.Running);
        Assert.Equal("NoZapretRoutes", zapret.ObservedState?.LastExitReason);
        Assert.False(zapret.ObservedState?.IsRunning ?? true);
    }
}
