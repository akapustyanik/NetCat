using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
[Collection("Candidate18 native resources")]
public sealed class GlobalTorNativeAcceptanceTests
{
    private sealed record Case(string Country,Profile Profile);
    [Fact]
    [Trait("Category","ExternalTorAcceptance")]
    public async Task TorOnlyAndVpnOverTorShareOneTunAndKeepTorAcrossTransitions()
    {
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"NetCat-Audit-Private");
        if(!Directory.Exists(root)||!File.Exists(Path.Combine(root,"profiles.json"))||!File.Exists(Path.Combine(root,"tor-bridges.txt")))return;
        var runtime=Path.Combine(root,"global-runtime");
        var cases=JsonSerializer.Deserialize<Case[]>(File.ReadAllText(Path.Combine(root,"profiles.json")),JsonSettings.Options)!;
        var data=Path.Combine(runtime,"tor","data");PrivateFiles.ProtectDirectory(data);
        var previous=Path.Combine(root,"vpn-runtime","tor","data");
        if(!Directory.EnumerateFileSystemEntries(data).Any())foreach(var file in Directory.GetFiles(previous,"*",SearchOption.AllDirectories))
        {var target=Path.Combine(data,Path.GetRelativePath(previous,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target,false);}
        var settings=new AppSettings{Profiles=cases.Select(c=>c.Profile).ToList(),MainProfileId=cases[0].Profile.Id,Mode=RoutingMode.Global,Tun=false,SocksPort=OpenVpnService.FreePort(),Tor=new(){Enabled=true,BridgeMode=TorBridgeMode.Custom,Bridges=File.ReadAllText(Path.Combine(root,"tor-bridges.txt"))}};
        foreach(var profile in settings.Profiles)profile.FrontProxy.Mode=FrontProxyMode.Direct;
        using var router=new RouterService(RoutingTests.ModuleRoot,runtime);using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(14));var ct=deadline.Token;
        var results=new List<object>();var output=Path.Combine(RoutingTests.FindRoot(),"artifacts","global-tor-native-matrix.json");
        async Task Https(string stage)
        {
            using var handler=new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,PooledConnectionLifetime=TimeSpan.Zero};
            using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(30)};
            using var result=await http.GetAsync("https://www.gstatic.com/generate_204",ct);
            results.Add(new{Stage=stage,Status=(int)result.StatusCode,router.TunActive,router.VpnRequested,router.UsesBuiltInTor,TorPid=router.Tor.Snapshot.ProcessId,TorGeneration=router.Tor.Snapshot.Generation});
            await File.WriteAllTextAsync(output,JsonSerializer.Serialize(results),ct);Assert.Equal(HttpStatusCode.NoContent,result.StatusCode);
        }
        try
        {
            await Https("VPN OFF / Tor OFF: direct control");
            await router.SetVpnAsync(settings,true,ct,mainVpnEnabled:false);
            Assert.True(router.TunActive);Assert.False(router.VpnRequested);Assert.True(router.UsesBuiltInTor);
            await router.Tor.EnsureReadyAsync(settings.Tor,router.ActivePhysical!,ct);var pid=router.Tor.Snapshot.ProcessId;
            await Https("VPN OFF / Tor ON: Tor-only TUN");
            settings.Tun=true;
            foreach(var item in cases)
            {
                settings.MainProfileId=item.Profile.Id;await router.SetVpnAsync(settings,true,ct,mainVpnEnabled:true);
                Assert.Equal(pid,router.Tor.Snapshot.ProcessId);Assert.True(router.VpnRunning);
                await Https("VPN ON / Tor ON: "+item.Country);
                Assert.Equal(FrontProxyMode.Direct,item.Profile.FrontProxy.Mode);
            }
            await router.SetVpnAsync(settings,true,ct,mainVpnEnabled:false);Assert.Equal(pid,router.Tor.Snapshot.ProcessId);
            await Https("VPN OFF / Tor ON: return to Tor-only");
            settings.Tor.Enabled=false;await router.SetVpnAsync(settings,true,ct,mainVpnEnabled:true);
            Assert.False(router.UsesBuiltInTor);Assert.Equal(0,router.Tor.Snapshot.ProcessId);
            var config=JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(runtime,"router.json"),ct))!;
            Assert.DoesNotContain(config["outbounds"]!.AsArray(),node=>node?["tag"]?.ToString()=="front-proxy");
            bool directVpnPayload;
            using(var handler=new SocketsHttpHandler{UseProxy=false,PooledConnectionLifetime=TimeSpan.Zero})using(var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(8)})
                try{using var response=await http.GetAsync("https://www.gstatic.com/generate_204",ct);directVpnPayload=response.StatusCode==HttpStatusCode.NoContent;}catch(HttpRequestException){directVpnPayload=false;}catch(OperationCanceledException)when(!ct.IsCancellationRequested){directVpnPayload=false;}
            results.Add(new{Stage="VPN ON / Tor OFF: native direct VPN configuration",DirectVpnPayload=directVpnPayload,ExternalAvailabilityRequired=true});
            await router.EnsureStoppedAsync(ct);await Https("VPN OFF / Tor OFF: direct restored");
            Assert.False(router.TunActive);Assert.Equal(TorState.Off,router.Tor.Snapshot.State);
        }
        finally{await router.StopAllAsync();}
    }
}
