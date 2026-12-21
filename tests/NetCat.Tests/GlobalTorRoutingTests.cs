using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class GlobalTorRoutingTests
{
    [Theory]
    [InlineData(false,false,TorRoutingMode.Direct,false)]
    [InlineData(true,false,TorRoutingMode.Vpn,true)]
    [InlineData(true,true,TorRoutingMode.VpnOverTor,true)]
    [InlineData(false,true,TorRoutingMode.TorOnly,true)]
    public void FourIntentsProduceOneRouterAndDoNotMutateSavedProfiles(bool vpn,bool tor,TorRoutingMode mode,bool router)
    {
        var p=NovemberFrontProxyTests.Profile(FrontProxyMode.HttpConnect);var original=p.OutboundJson;
        var desired=new DesiredRuntimeState{MainVpnEnabled=vpn,TorEnabled=tor,TunEnabled=false,SelectedVpnProfileId=p.Id};
        Assert.Equal(mode,TorRoutingPolicy.Mode(vpn,tor));Assert.Equal(router,desired.RouterEnabled);
        var settings=new AppSettings{Profiles=[p],MainProfileId=p.Id};
        var config=EffectiveRuntimeConfigBuilder.Build(settings,desired,NovemberFrontProxyTests.Physical);
        Assert.Equal(tor,config.TargetSettings!.Tor.Enabled);
        Assert.Equal(!vpn&&tor,config.TunEnabled);Assert.Equal(original,p.OutboundJson);
        Assert.Equal(FrontProxyMode.HttpConnect,p.FrontProxy.Mode);
    }
    [Fact]
    public void GlobalPriorityPreservesExternalOverrideAndDisablesLegacyBuiltinWhenOff()
    {
        var p=NovemberFrontProxyTests.Profile(FrontProxyMode.HttpConnect);p.FrontProxy.Password="stored-test";
        var viaTor=TorRoutingPolicy.VpnProfile(p,true);Assert.True(viaTor.FrontProxy.IsBuiltInTor);
        Assert.Equal(FrontProxyMode.HttpConnect,p.FrontProxy.Mode);
        var external=TorRoutingPolicy.VpnProfile(p,false);Assert.Equal(FrontProxyMode.HttpConnect,external.FrontProxy.Mode);Assert.Equal("stored-test",external.FrontProxy.Password);
        p.FrontProxy.Mode=FrontProxyMode.BuiltInTor;Assert.False(TorRoutingPolicy.VpnProfile(p,false).FrontProxy.Enabled);
    }
    [Fact]
    public void TorOnlyKeepsDirectBeforeProxyRejectsUnsupportedProtocolsAndUsesRemoteDns()
    {
        var profile=TorRoutingPolicy.TorOnlyProfile(31234,"test","test-password");
        var settings=new AppSettings{Mode=RoutingMode.Global,Tor=new(){Enabled=true},Rules=[new(){Kind=RuleKind.Domain,Value="direct.example",Target=RouteTarget.Direct},new(){Kind=RuleKind.Domain,Value="proxy.example",Target=RouteTarget.Vpn},new(){Kind=RuleKind.Domain,Value="blocked.example",Target=RouteTarget.Block}]};
        var config=SingBoxConfig.Build(settings,NovemberFrontProxyTests.Physical,profile,null,true);
        var route=config["route"]!["rules"]!.AsArray();
        int direct=route.ToList().FindIndex(n=>n?["domain_suffix"]?.ToJsonString().Contains("direct.example")==true);
        int reject=route.ToList().FindIndex(n=>n?["type"]?.ToString()=="logical"&&n.ToJsonString().Contains("proxy.example"));
        Assert.True(direct>=0&&reject>direct);Assert.Equal("reject",route[reject]!["action"]!.ToString());
        Assert.Equal("reject",route.Last()!["action"]!.ToString());Assert.True((bool)route.Last()!["invert"]!);
        Assert.Equal("vpn",config["route"]!["final"]!.ToString());Assert.Equal("dns-vpn",config["dns"]!["final"]!.ToString());
        var dns=config["dns"]!["servers"]!.AsArray().Single(n=>n?["tag"]?.ToString()=="dns-vpn");
        Assert.Equal("https",dns!["type"]!.ToString());Assert.Equal("vpn",dns["detour"]!.ToString());
        Assert.Single(config["inbounds"]!.AsArray(),n=>n?["type"]?.ToString()=="tun");
    }
    [Fact]
    public async Task TorOnlyConfigurationPassesRealNativeSyntaxCheck()
    {
        var file=Path.Combine(Path.GetTempPath(),"NetCat-TorOnly-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            var config=SingBoxConfig.Build(new(){Tor=new(){Enabled=true}},NovemberFrontProxyTests.Physical,TorRoutingPolicy.TorOnlyProfile(12345,"test","pass"),null,true);
            await File.WriteAllTextAsync(file,config.ToJsonString());
            var result=await ProcessHost.RunAsync(Path.Combine(RoutingTests.ModuleRoot,"sing-box","sing-box.exe"),["check","-c",file]);
            Assert.True(result.Code==0,result.Output);
        }
        finally{File.Delete(file);}
    }
    [Fact]
    public async Task GlobalTorIntentSurvivesSettingsReload()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-TorIntent-"+Guid.NewGuid().ToString("N"));
        try{var store=new SettingsStore(root);await store.SaveAsync(new());store.SaveDesiredState(new(){TorEnabled=true,MainVpnEnabled=false,TunEnabled=false});var loaded=new SettingsStore(root).LoadDesiredState();Assert.True(loaded.TorEnabled);Assert.True(loaded.RouterEnabled);Assert.True(loaded.EffectiveTunEnabled);}
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact]
    public async Task MissingTorBundleStillPreparesOnlyRejectingOwnedFrontend()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-TorFailClosed-"+Guid.NewGuid().ToString("N"));
        using var service=new TorService(Path.Combine(root,"missing-module"),Path.Combine(root,"runtime"));
        try
        {
            var stored=NovemberFrontProxyTests.Profile(FrontProxyMode.Direct);var effective=TorRoutingPolicy.VpnProfile(stored,true);
            var result=await FrontProxyRuntime.PrepareAsync(effective,new(){Tor=new(){Enabled=true}},NovemberFrontProxyTests.Physical,[],[],CancellationToken.None,service,true);
            Assert.False(result.Success);Assert.True(effective.FrontProxy.RuntimePort>0);Assert.Equal(TorState.Error,service.Snapshot.State);Assert.False(service.Snapshot.IsReady);
            Assert.Equal(FrontProxyMode.Direct,stored.FrontProxy.Mode);Assert.True(effective.FrontProxy.IsBuiltInTor);
        }
        finally{await service.StopAsync();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact]
    public void BootstrapAloneDoesNotDeclareTorTransportOrPayloadReady()
    {
        var progress=new TorSnapshot(TorState.Ready,100,123,12345,1,"test","test");Assert.False(progress.IsReady);
        var transport=progress with{ControlReady=true,SocksReady=true,CircuitEstablished=true};Assert.True(transport.IsReady);
        Assert.False(transport.NetworkVerified);Assert.False(transport.VpnVerified);
    }
}
