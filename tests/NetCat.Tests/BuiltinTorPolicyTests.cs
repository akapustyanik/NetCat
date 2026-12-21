using System.Security.Cryptography;
using System.Text.Json;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.Updater;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Xunit;

namespace NetCat.Tests;
[Collection("Candidate18 native resources")]
public sealed class BuiltinTorPolicyTests
{
    [Theory]
    [InlineData("sing-box")] [InlineData("Xray")]
    public async Task BuiltinTorProfilePassesNativeSyntaxValidationWithoutLaunchingTor(string core)
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Validate-"+Guid.NewGuid().ToString("N"));
        using var router=new RouterService(RoutingTests.ModuleRoot,root);
        var profile=ProfileImporter.ParseLink("vless://00000000-0000-4000-8000-000000000001@vpn.example.com:443?security=tls&type=ws&path=%2Fvpn");
        profile.Core=core;profile.FrontProxy.Mode=FrontProxyMode.BuiltInTor;
        try
        {
            await router.ValidateProfileConfigurationAsync(profile,new(){Tor=new(){Enabled=true}},CancellationToken.None);
            Assert.Equal(0,router.Tor.Snapshot.ProcessId);Assert.Equal(0,profile.FrontProxy.RuntimePort);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Theory]
    [InlineData("hysteria2")] [InlineData("tuic")]
    public void UdpTransportsNeverSilentlySwitchToDirect(string protocol)
    {
        var p=NovemberFrontProxyTests.Profile(FrontProxyMode.BuiltInTor);p.Protocol=protocol;
        Assert.Throws<FormatException>(()=>FrontProxySettings.Validate(p));
    }
    [Theory]
    [InlineData("192.0.2.1:0")] [InlineData("192.0.2.1:65536")]
    [InlineData("obfs4 127.0.0.1:443 test")] [InlineData("webtunnel 192.0.2.1:443 test")]
    [InlineData("vpn.example.com:443")] [InlineData("0.0.0.0:443")]
    public void UnverifiedBridgeTransportOrInvalidEndpointIsRejected(string value)
        =>Assert.Throws<FormatException>(()=>TorOptions.BridgeLines(new(){BridgeMode=TorBridgeMode.Custom,Bridges=value}));
    [Fact]
    public async Task LocalPreferencesPersistAndRuntimeSecretsNeverPersist()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Settings-"+Guid.NewGuid().ToString("N"));
        try
        {
            var store=new SettingsStore(root);var p=NovemberFrontProxyTests.Profile(FrontProxyMode.BuiltInTor);
            p.FrontProxy.RuntimePort=54321;p.FrontProxy.RuntimeUsername="runtime-user";p.FrontProxy.RuntimePassword="runtime-secret";
            var settings=new AppSettings{Profiles=[p],MainProfileId=p.Id,Tor=new(){Enabled=true,AutoStart=false,BridgeMode=TorBridgeMode.Custom,Bridges="192.0.2.2:443"}};
            await store.SaveAsync(settings);var loaded=new SettingsStore(root).Load();
            Assert.True(loaded.Tor.Enabled);Assert.False(loaded.Tor.AutoStart);Assert.Equal("192.0.2.2:443",loaded.Tor.Bridges);
            var proxy=Assert.Single(loaded.Profiles).FrontProxy;Assert.True(proxy.IsBuiltInTor);
            Assert.Equal(0,proxy.RuntimePort);Assert.Empty(proxy.RuntimePassword);Assert.Empty(proxy.RuntimeUsername);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact]
    public async Task DisabledGlobalTorDoesNotAttachToAnyExternalTorOrStartItSilently()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Manual-"+Guid.NewGuid().ToString("N"));
        using var tor=new TorService(Path.Combine(RoutingTests.ModuleRoot,"tor"),root);
        var p=NovemberFrontProxyTests.Profile(FrontProxyMode.BuiltInTor);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>FrontProxyRuntime.PrepareAsync(p,new(){Tor=new(){Enabled=false}},NovemberFrontProxyTests.Physical,[],[],CancellationToken.None,tor));
        Assert.Equal(TorState.Off,tor.Snapshot.State);Assert.Equal(0,p.FrontProxy.RuntimePort);
    }
    [Fact]
    public void TorComponentRequiresPublisherSignatureAndCompleteOfficialProvenance()
    {
        var names=new[]{"tor.exe","data/geoip","data/geoip6","pluggable_transports/lyrebird.exe","pluggable_transports/pt_config.json","tor-official.json"};
        var files=names.ToDictionary(n=>n,_=>new string('A',64));
        var manifest=new ComponentManifest(1,"tor","0.4.9.16","torproject/tor","tor-0.4.9.16-win-x64.zip",new string('B',64),1,"win-x64",files);
        var key=new Ed25519PrivateKeyParameters(RandomNumberGenerator.GetBytes(32),0);
        (byte[],byte[]) Sign(ComponentManifest m){var bytes=JsonSerializer.SerializeToUtf8Bytes(m);var signer=new Ed25519Signer();signer.Init(true,key);signer.BlockUpdate(bytes,0,bytes.Length);return(bytes,signer.GenerateSignature());}
        var (bytes,sig)=Sign(manifest);
        Assert.Equal(manifest.Version,ComponentTrust.Verify(bytes,sig,"tor",key.GeneratePublicKey().GetEncoded()).Version);
        Assert.Throws<InvalidDataException>(()=>ComponentTrust.Verify(bytes,sig,"tor"));
        files.Remove("tor-official.json");(bytes,sig)=Sign(manifest);
        Assert.Throws<InvalidDataException>(()=>ComponentTrust.Verify(bytes,sig,"tor",key.GeneratePublicKey().GetEncoded()));
        var untrusted=new ModuleCheck("tor","0.4.9.15",new("tor","torproject/tor","0.4.9.16","tor.tar.gz","https://dist.torproject.org/torbrowser/test",new string('A',64)));
        Assert.False(untrusted.AutoUpdateSupported);
    }
}
