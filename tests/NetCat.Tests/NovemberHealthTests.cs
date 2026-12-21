using NetCat.Core;
using NetCat.Network;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

public sealed class NovemberHealthTests
{
    private sealed class ProbeRouter(Candidate12Tests.Router source) : IRouterRuntime
    {
        public bool IsRunning => source.IsRunning;
        public bool VpnRunning => source.VpnRunning;
        public bool TunActive => source.TunActive;
        public int ListenPort => source.ListenPort;
        public int LatencyPort => source.LatencyPort;
        public int HealthSourcePort => 12345; // A fake probe identity, never bound.
        public NetworkSnapshot? ActivePhysical => source.ActivePhysical;
        public Guid? ActiveProfileId => source.ActiveProfileId;
        public long SessionRevision => source.SessionRevision;
        public Task EnsureRunningAsync(AppSettings s, NetworkSnapshot n, string reason, CancellationToken ct) => source.EnsureRunningAsync(s, n, reason, ct);
        public Task EnsureStoppedAsync(CancellationToken ct) => source.EnsureStoppedAsync(ct);
        public Task RefreshPhysicalAsync(AppSettings s, NetworkSnapshot n, string reason, CancellationToken ct) => source.RefreshPhysicalAsync(s, n, reason, ct);
        public Task ApplyOpenVpnOverlayAsync(AppSettings s, OpenVpnLink? link, CancellationToken ct) => source.ApplyOpenVpnOverlayAsync(s, link, ct);
    }
    [Fact]
    public async Task FailedPrimaryProbeDoesNotLaunchSecondaryTlsOrRetainItsPriorResult()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-HealthFailure-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var f = new Candidate12Tests.Fixture(new SettingsStore(root));
            await f.Reconcile();
            await f.Repo.UpdateSettingsAsync(s => { s.AutoSwitch = false; return s; });
            using var monitor = new VpnHealthMonitorService(f.Repo, new ProbeRouter(f.Router), f.Coordinator,
                () => f.Desired.Current, change => f.Desired.Current = change(f.Desired.Current));
            bool good = true; int secondary = 0;
            monitor.MeasureLatencyFunc = (_, _, _, _) => Task.FromResult(new DelayResult(good, good ? 10 : -1, good ? "" : "endpoint unavailable"));
            monitor.CheckTunnelHealthFunc = (_, _) => { secondary++; return Task.FromResult(new DelayResult(true, 12)); };
            await monitor.ProbeOnceAsync();
            Assert.Equal(1, secondary); Assert.NotNull(monitor.LastSystemHealthResult);
            good = false;
            await monitor.ProbeOnceAsync();
            Assert.Equal(1, secondary); Assert.Null(monitor.LastSystemHealthResult);
            Assert.False(monitor.LastHealthResult!.Success);
            Assert.False(f.Coordinator.VpnUpstreamHealthy);
            Assert.Equal(MainRouterLifecycle.Running, f.Coordinator.MainRouterLifecycle);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void SkippedSecondaryProbeIsNotEvidenceOfTunnelFailure()
    {
        var policy = new TunDiagnosticPolicy();
        for (int i = 0; i < 10000; i++) policy.Observe(null, true, 1);
        Assert.Equal(0, policy.WeakFailures);
        Assert.Equal("", policy.Detail(TunStructuralStatus.Healthy));
    }

    [Fact]
    public void FailedVpnTrafficDoesNotDisplayConfirmedAccessOrBrokenWintun()
    {
        var status = MainViewModel.VpnStatusFor(PhysicalNetworkAvailability.Ready,
            MainRouterLifecycle.Running, TunStructuralStatus.Healthy, true, true, true, false, true);
        Assert.Contains("проверка доступа не пройдена", status);
        Assert.DoesNotContain("TUN недоступен", status);
        Assert.DoesNotContain("сервер не отвечает", status);
    }
}

public sealed partial class Candidate32UiAuditTests
{
    [Fact]
    public Task PrimaryProbeUpdatesVisibleDegradationWhileSecondaryFailureDoesNot() => Sta.Run(() =>
    {
        using var vm = new MainViewModel(new SettingsStore(root), new AppSettings());
        vm.SetHealth(new(false, -1, "HTTP probe unavailable"), null);
        Assert.True(vm.VpnUpstreamDegraded);
        vm.SetHealth(new(true, 12), new(false, -1, "secondary probe unavailable"));
        Assert.False(vm.VpnUpstreamDegraded);
        return Task.CompletedTask;
    });
}
