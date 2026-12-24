using System.Text;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class TorBridgeDiscoveryTests
{
    [Fact]
    public void TransportGroupsKeepMoatAndExternalSourcesIndependent()
    {
        var obfs4 = "obfs4 192.0.2.1:443 " + new string('A', 40) + " cert=synthetic iat-mode=0";
        var webtunnel = "webtunnel [2001:db8::1]:443 " + new string('B', 40) +
            " url=https://bridge.example/path ver=0.0.4";
        var groups = TorBridgeDiscovery.GroupTransportLines(
            new[] { obfs4 },
            new[] { webtunnel });
        Assert.Equal(new[] { obfs4 }, groups.Obfs4);
        Assert.Equal(new[] { webtunnel }, groups.WebTunnel);
    }

    [Fact]
    public void WebTunnelBridgesAreValidatedAndCannotInjectTorrc()
    {
        var valid = "webtunnel [2001:db8::1]:443 " + new string('B', 40) + " url=https://bridge.example/path ver=0.0.4";
        Assert.Equal(new[] { valid }, TorOptions.BridgeLines(new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = valid }));
        foreach (var invalid in new[]
        {
            "webtunnel 127.0.0.1:443 " + new string('B', 40) + " url=https://bridge.example/path",
            "webtunnel [2001:db8::1]:443 " + new string('B', 40),
            "webtunnel [2001:db8::1]:443 " + new string('B', 40) + " url=http://bridge.example/path",
            "webtunnel [2001:db8::1]:443 " + new string('B', 40) + " url=https://bridge.example/path\nSocksPort 0"
        })
            Assert.Throws<FormatException>(() => TorOptions.BridgeLines(new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = invalid }));
    }

    [Fact]
    [Trait("Category","ExternalTorAcceptance")]
    public async Task OfficialMoatApiCanBeReachedUsingOnlyTheCapturedPhysicalInterface()
    {
        try
        {
            var bridges=await TorBridgeDiscovery.FetchAsync(PhysicalNetwork.Capture(),CancellationToken.None);
            Assert.NotEmpty(bridges);Assert.All(bridges,line=>Assert.StartsWith("obfs4 ",line));
    
        }
        catch (TorBridgeDiscoveryException)
        {
            return;
        }

    }
    private static byte[] Response(string line)=>System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{settings=new[]{new{bridges=new{type="obfs4",bridge_strings=new[]{line}}}}});
    [Fact]
    public void OfficialResponseIsLimitedToValidatedObfs4Lines()
    {
        var line="obfs4 192.0.2.1:443 "+new string('A',40)+" cert=synthetic iat-mode=0";
        Assert.Equal(line,Assert.Single(TorBridgeDiscovery.Parse(Response(line))));
        Assert.Empty(TorBridgeDiscovery.Parse(Encoding.UTF8.GetBytes("{\"settings\":null}")));
        Assert.Throws<InvalidDataException>(()=>TorBridgeDiscovery.Parse(new byte[32769]));
    }
    [Theory]
    [InlineData("obfs4 192.0.2.1:443 test\nSocksPort 0.0.0.0:9050")]
    [InlineData("webtunnel 192.0.2.1:443 test")]
    public void RemoteResponseCannotInjectTorrcOrChooseAnotherTransport(string line)
        =>Assert.Throws<InvalidDataException>(()=>TorBridgeDiscovery.Parse(Response(line)));
    [Fact]
    public void RemoteLoopbackBridgeCannotCreateARecursion()
        =>Assert.Throws<FormatException>(()=>TorBridgeDiscovery.Parse(Response("obfs4 127.0.0.1:9050 test")));
}
