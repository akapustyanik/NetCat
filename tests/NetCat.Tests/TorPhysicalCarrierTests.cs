using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class TorPhysicalCarrierTests
{
    [Fact]
    public void ManagedTorOmitsSocksProxyCarrierButPinsPhysicalEgress()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Carrier-"+Guid.NewGuid().ToString("N"));
        var files=new TorRuntimeFiles(root,Path.Combine(root,"data"),Path.Combine(root,"torrc"),Path.Combine(root,"cookie"),Path.Combine(root,"control"));
        // Tor 0.4.9.x forwards any Socks5Proxy to managed transports as TOR_PT_PROXY, and
        // webtunnel-client.exe rejects every proxy ("proxy is not supported"), which killed
        // WebTunnel before it ever reached a bridge (bootstrap stuck at 0%). The carrier is
        // retired; physical egress is pinned by OutboundBindAddress plus the TUN
        // process-bypass in SingBoxConfig instead of a SOCKS middlebox.
        var config=TorConfiguration.BuildManaged(Path.Combine(RoutingTests.ModuleRoot,"tor"),files,new(),new("Ethernet",7,"192.0.2.10","192.0.2.1",[]),0,true);
        Assert.DoesNotContain("Socks5Proxy",config);
        Assert.DoesNotContain("Socks4Proxy",config);
        // The fix must not touch bootstrap/circuit timeouts.
        Assert.DoesNotContain("CircuitBuildTimeout",config);
        // Physical egress is still pinned, now by binding Tor's own outbound sockets.
        Assert.Contains("OutboundBindAddress 192.0.2.10",config);
    }
}