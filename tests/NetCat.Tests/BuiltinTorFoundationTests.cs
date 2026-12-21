using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
[Collection("Candidate18 native resources")]
public sealed class BuiltinTorFoundationTests
{
    [Theory]
    [InlineData("127.0.0.1:1\nSocksPort 0.0.0.0:9050")]
    [InlineData("%include secret")]
    [InlineData("obfs4 192.0.2.1:443 fingerprint\" exec bad.exe")]
    public void BridgeInputCannotInjectTorrcDirectives(string text)
        =>Assert.Throws<FormatException>(()=>TorOptions.BridgeLines(new(){BridgeMode=TorBridgeMode.Custom,Bridges=text}));

    [Fact]
    public void GeneratedConfigurationHasOnlyLoopbackPortsAndDedicatedPrivateFiles()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Config-"+Guid.NewGuid().ToString("N"));
        var files=new TorRuntimeFiles(root,Path.Combine(root,"data"),Path.Combine(root,"torrc"),Path.Combine(root,"cookie"),Path.Combine(root,"control-port"));
        var config=TorConfiguration.Build(Path.Combine(RoutingTests.ModuleRoot,"tor"),files,new(),new("Ethernet",7,"192.0.2.10","192.0.2.1",[]));
        Assert.Contains("SocksPort auto IsolateSOCKSAuth",config);Assert.Contains("ControlPort auto",config);Assert.Contains("CookieAuthentication 1",config);
        Assert.Contains("OutboundBindAddress 192.0.2.10",config);Assert.DoesNotContain("9050",config);Assert.DoesNotContain("0.0.0.0:",config);
    }

    [Fact]
    public void BootstrapAndSocksAreDistinctControlObservations()
    {
        Assert.Equal("0.4.9.15",TorConfiguration.Version(["version=0.4.9.15 (git-4d8efff53a86670b)"]));
        Assert.Equal("0.4.9.15",TorConfiguration.Version(["version=0.4.9.15"]));
        Assert.Equal(0,TorConfiguration.Bootstrap(["status/bootstrap-phase=NOTICE BOOTSTRAP PROGRESS=0 TAG=starting"]));
        Assert.Equal(100,TorConfiguration.Bootstrap(["status/bootstrap-phase=NOTICE BOOTSTRAP PROGRESS=100 TAG=done"]));
        Assert.Equal(54321,TorConfiguration.SocksPort(["net/listeners/socks=\"127.0.0.1:54321\"","OK"]));
        Assert.Throws<IOException>(()=>TorConfiguration.SocksPort(["net/listeners/socks=\"0.0.0.0:9050\""]));
    }

    [Fact]
    public async Task OfficialTorControlAuthenticatesWithSafeCookieOnAnOwnedRandomPort()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Control-"+Guid.NewGuid().ToString("N"));
        var module=Path.Combine(RoutingTests.ModuleRoot,"tor");
        PrivateFiles.ProtectDirectory(root);PrivateFiles.ProtectDirectory(Path.Combine(root,"data"));
        var files=new TorRuntimeFiles(root,Path.Combine(root,"data"),Path.Combine(root,"torrc"),Path.Combine(root,"cookie"),Path.Combine(root,"control-port"));
        using var process=new ProcessHost();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));var ct=timeout.Token;
        try
        {
            var manifest = TorBundleTrust.Describe(module);
            using (var verified = TorBundleTrust.Acquire(module))
                Assert.Equal(TorBundleTrust.Manifest.Version, manifest.Version);
            await File.WriteAllTextAsync(files.Configuration,TorConfiguration.Build(module,files,new(),PhysicalNetwork.Capture(),disableNetwork:true,controlPort:OpenVpnService.FreePort()),ct);
            await File.WriteAllTextAsync(files.Configuration+".defaults","# NetCat fixture defaults\n",ct);
            process.Start(Path.Combine(module,"tor.exe"),["--defaults-torrc",files.Configuration+".defaults","-f",files.Configuration],directory:module);
            while(!File.Exists(files.ControlPortFile)||!File.Exists(files.Cookie))
            {Assert.True(process.Running,process.LastOutput);await Task.Delay(50,ct);}
            var port=TorConfiguration.ReadControlPort(files.ControlPortFile);
            using var control=await TorControlClient.ConnectAsync(port,process.Id,files.Cookie,ct);
            var response=await control.CommandAsync("GETINFO version status/bootstrap-phase net/listeners/socks process/pid",ct);
            Assert.Equal(0,TorConfiguration.Bootstrap(response));
            // DisableNetwork suppresses listeners on some Tor versions; querying
            // bootstrap still proves the authenticated protocol, not readiness.
            Assert.Contains(response,l=>l=="process/pid="+process.Id);
            Assert.Equal(manifest.Version,TorConfiguration.Version(response));
            await File.WriteAllTextAsync(Path.Combine(RoutingTests.FindRoot(),"artifacts","tor-native-version.txt"),response.First(l=>l.StartsWith("version=")),ct);
        }
        finally{await process.StopAsync();Directory.Delete(root,true);}
    }

    // NET-6: the bundled meek bridge carries utls=HelloRandomizedALPN, which the
    // regional CDN front rejects during the TLS handshake ("tls: illegal
    // parameter"), stalling bootstrap at 20%. BundledMeekBridges must strip the
    // utls option while preserving the required url/front so the line stays valid.
    [Fact]
    public void BundledMeekBridgesStripTheUtlsOptionTheCdnFrontRejects()
    {
        var module=Path.Combine(Path.GetTempPath(),"NetCat-Tor-MeekUtls-"+Guid.NewGuid().ToString("N"));
        var ptDir=Path.Combine(module,"pluggable_transports");
        Directory.CreateDirectory(ptDir);
        try
        {
            File.WriteAllText(Path.Combine(ptDir,"pt_config.json"),
                """{"bridges":{"meek":["meek_lite 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org front=www.phpmyadmin.net utls=HelloRandomizedALPN"]}}""");
            var bridges=TorConfiguration.BundledMeekBridges(module);
            Assert.Single(bridges);
            Assert.DoesNotContain("utls=",bridges[0]);
            Assert.Contains("url=https://1603026938.rsc.cdn77.org",bridges[0]);
            Assert.Contains("front=www.phpmyadmin.net",bridges[0]);
            // The sanitized line must remain a valid meek bridge (url+front required).
            TorOptions.BridgeLines(new(){BridgeMode=TorBridgeMode.Custom,Bridges=bridges[0]});
        }
        finally{Directory.Delete(module,true);}
    }
}
