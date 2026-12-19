using System.Net;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Phase 3 Task 3 — Tor probe-дизъюнкт (plan Task 3 Step 1; design §5.3/§7.7).
// RULING (recorded per autonomous mode): the reallocation condition at TorService.cs:293-294
// is UNREACHABLE from unit tests via StartAsync — the worker is gated by the real tor.exe
// trust check (TorBundleTrust.Acquire, :122/:131). The condition is therefore extracted into
// internal SocksPortNeedsReallocation(port) with a BindableProbe seam (the file's existing
// PhysicalDnsLookup seam pattern, :64). Semantics identical to the design sketch:
//   port<=0 || Owner(Loopback:port)!=0 || !BindableProbe(port)
// — the probe joins the existing trigger class as a third disjunct; old condition preserved.
public sealed class TorPortProbeTests
{
    // §7.7 new trigger: owner==0 (the table is blind to WinNAT/HNS reservations) but the
    // bind probe says forbidden → reallocation. This is the root-cause case.
    [Fact]
    public void FreePort_ForbiddenProbe_NeedsReallocation()
    {
        var root = RoutingTests.TestArtifacts("t-tor-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var tor = new TorService("tor", root) { BindableProbe = _ => false };
        try
        {
            Assert.True(tor.SocksPortNeedsReallocation(TestSockets.SafePort()));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FreePort_BindableProbe_NoReallocation()
    {
        var root = RoutingTests.TestArtifacts("t-tor-probe-free-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var tor = new TorService("tor", root) { BindableProbe = _ => true };
        try
        {
            Assert.False(tor.SocksPortNeedsReallocation(TestSockets.SafePort()));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // Old condition (regression): port<=0 fires first — probe not consulted (|| short-circuit).
    [Fact]
    public void NonPositivePort_NeedsReallocation_ProbeNotCalled()
    {
        var root = RoutingTests.TestArtifacts("t-tor-probe-neg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var probeCalls = 0;
        using var tor = new TorService("tor", root) { BindableProbe = _ => { probeCalls++; return true; } };
        try
        {
            Assert.True(tor.SocksPortNeedsReallocation(0));
            Assert.Equal(0, probeCalls);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // Old condition (regression): Owner!=0 fires before the probe (|| short-circuit).
    [Fact]
    public void HeldPort_NeedsReallocation_ProbeNotCalled()
    {
        using var held = TestSockets.CreateSafeListener();
        int heldPort = ((IPEndPoint)held.LocalEndpoint!).Port;
        var root = RoutingTests.TestArtifacts("t-tor-probe-held-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var probeCalls = 0;
        using var tor = new TorService("tor", root) { BindableProbe = _ => { probeCalls++; return true; } };
        try
        {
            Assert.True(tor.SocksPortNeedsReallocation(heldPort));
            Assert.Equal(0, probeCalls);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
