using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class TorPhysicalCarrierTests
{
    [Fact]
    public void ManagedTorAndTransportsRequireOwnedPhysicalProxyWithoutChangingTimeouts()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Carrier-"+Guid.NewGuid().ToString("N"));
        var files=new TorRuntimeFiles(root,Path.Combine(root,"data"),Path.Combine(root,"torrc"),Path.Combine(root,"cookie"),Path.Combine(root,"control"));
        var config=TorConfiguration.BuildManaged(Path.Combine(RoutingTests.ModuleRoot,"tor"),files,new(),new("Ethernet",7,"192.0.2.10","192.0.2.1",[]),0,true,new(12345,"netcat-direct","AABBCC"));
        Assert.Contains("Socks5Proxy 127.0.0.1:12345\n",config);
        Assert.Contains("Socks5ProxyUsername netcat-direct\n",config);
        Assert.Contains("Socks5ProxyPassword AABBCC\n",config);
        Assert.DoesNotContain("Socks4Proxy",config);Assert.DoesNotContain("CircuitBuildTimeout",config);
        Assert.Throws<IOException>(()=>TorConfiguration.BuildManaged(Path.Combine(RoutingTests.ModuleRoot,"tor"),files,new(),new("Ethernet",7,"192.0.2.10","192.0.2.1",[]),0,true,new(12345,"bad\nControlPort 9051","AABBCC")));
    }
}
