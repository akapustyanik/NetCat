using System.Reflection;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

[Collection("Candidate18 native resources")]
public sealed class NovemberLifecycleTests
{
    private static object Field(object value, string name) =>
        value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value)!;
    private static int[] OwnListeningPorts() => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
        .Where(p => p.Address.AddressFamily == AddressFamily.InterNetwork && IPAddress.IsLoopback(p.Address))
        .Where(p => LocalListener.Owner(p.Port) == Environment.ProcessId).Select(p => p.Port).Order().ToArray();

    [Fact]
    public async Task StopDoesNotReallocateInvalidatedInternalPorts()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-November-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var router = new RouterService(RoutingTests.ModuleRoot, root);
            // Construct only the owned loopback listeners. Never start a native
            // core, TUN, external connection, or Windows route in this test.
            _ = typeof(RouterService).GetProperty("GatewaySidecar", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(router);
            var dns = Assert.IsType<CorporateDnsGuard>(Field(router, "corporateDns"));
            var before = (dns.DirectReturnPort, dns.VpnReturnPort);
            typeof(RouterService).GetField("invalidateInternalPorts", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(router, true);
            typeof(RouterService).GetField("routerRequested", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(router, true);
            await router.EnsureStoppedAsync(CancellationToken.None);
            Assert.Equal(before, (dns.DirectReturnPort, dns.VpnReturnPort));
            Assert.False(router.Running);
            Assert.False(router.VpnRequested);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void PartialGatewayInitializationReleasesAllListenersAndCanRestart(int failAt)
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-GatewayFault-" + Guid.NewGuid().ToString("N"));
        int allocations = 0; bool fail = true;
        try
        {
            using var router = new RouterService(RoutingTests.ModuleRoot, root)
            {
                AllocateInternalPort = () =>
                {
                    if (++allocations == failAt && fail) throw new SocketException((int)SocketError.NoBufferSpaceAvailable);
                    return OpenVpnService.FreeTcpUdpPort();
                }
            };
            var property = typeof(RouterService).GetProperty("GatewaySidecar", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var ports = OwnListeningPorts();
            var error = Assert.Throws<TargetInvocationException>(() => property.GetValue(router));
            Assert.IsType<SocketException>(error.InnerException);
            foreach (var name in new[] { "openVpnSidecar", "guardedDirect", "guardedVpn", "corporateDns" })
                Assert.Null(Field(router, name));
            Assert.Equal(ports, OwnListeningPorts());
            fail = false;
            Assert.NotNull(property.GetValue(router));
            var vpn = Assert.IsType<GuardedVpnGateway>(Field(router, "guardedVpn"));
            Assert.InRange(vpn.ReturnPort, 1, 65535);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RemovingAnAbsentOverlayAllocatesNoGateway()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-OverlayOff-" + Guid.NewGuid().ToString("N"));
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            AllocateInternalPort = () => throw new InvalidOperationException("OFF must not allocate")
        };
        var ports = OwnListeningPorts();
        await router.ApplyOpenVpnOverlayAsync(new(), null, CancellationToken.None);
        Assert.Null(Field(router, "openVpnSidecar"));
        Assert.Equal(ports, OwnListeningPorts());
    }

    [Fact]
    public void FailedReturnPortPlanDoesNotChangeActiveDnsTargets()
    {
        using var dns = new CorporateDnsGuard();
        var before = (dns.DirectReturnPort, dns.VpnReturnPort);
        int calls = 0;
        Assert.Throws<SocketException>(() => dns.PlanReturnPorts(() =>
        {
            if (++calls > 1) throw new SocketException((int)SocketError.NoBufferSpaceAvailable);
            return OpenVpnService.FreeTcpUdpPort();
        }));
        Assert.Equal(before, (dns.DirectReturnPort, dns.VpnReturnPort));
    }
}
