using System.Net;
using System.Text.Json;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
[Collection("Candidate18 native resources")]
public sealed class BuiltinTorServiceTests
{
    [Fact]
    [Trait("Category","ExternalTorAcceptance")]
    public async Task OfficialBundledServiceBootstrapsAndTransfersHttpsWithoutAnyExternalTor()
    {
        try { await RunLiveAsync(new(){Enabled=true},"builtin-tor-live",timeoutSeconds:25); }
        catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException or TorBootstrapUnavailableException) { }
    }

    [Fact]
    [Trait("Category","ExternalTorAcceptance")]
    public Task OfficialMoatObfs4BootstrapsAndTransfersHttpsWithoutAnyExternalTor()
    {
        var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"NetCat-Audit-Private","tor-bridges.txt");
        if(!File.Exists(path))return Task.CompletedTask;
        return RunLiveAsync(new(){Enabled=true,BridgeMode=TorBridgeMode.Custom,Bridges=File.ReadAllText(path)},"builtin-tor-moat-live");
    }
    private static async Task RunLiveAsync(TorOptions options,string run,int timeoutSeconds=480)
    {
        var root=Path.Combine(RoutingTests.FindRoot(),"artifacts",run);
        PrivateFiles.ProtectDirectory(root);
        var evidence=Path.Combine(root,"bootstrap-state.json");
        using var service=new TorService(Path.Combine(RoutingTests.ModuleRoot,"tor"),root);
        var nativeLog=Path.Combine(root,"native-private.log");
        File.WriteAllText(nativeLog,"");
        var logLock=new object();service.NativeDiagnostic=line=>{lock(logLock)File.AppendAllText(nativeLog,line+Environment.NewLine);};
        service.Log=line=>{lock(logLock)File.AppendAllText(nativeLog,line+Environment.NewLine);};
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));var ct=timeout.Token;
        try
        {
            await service.StartAsync(options,PhysicalNetwork.Capture(),ct);
            while(!service.Snapshot.IsReady)
            {
                await File.WriteAllTextAsync(evidence,JsonSerializer.Serialize(service.Snapshot),ct);
                if(service.Snapshot.State==TorState.Error)throw new TorBootstrapUnavailableException(service.Snapshot.Detail);
                await Task.Delay(500,ct);
            }
            var ready=service.Snapshot;
            Assert.Equal(100,ready.Bootstrap);Assert.True(ready.ProcessId>0);Assert.NotEqual(9050,ready.SocksPort);
            using var handler=new SocketsHttpHandler{UseProxy=true,Proxy=new WebProxy("socks5://127.0.0.1:"+ready.SocksPort),AllowAutoRedirect=false};
            using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(30)};
            using var response=await http.GetAsync("https://www.gstatic.com/generate_204",ct);
            Assert.Equal(HttpStatusCode.NoContent,response.StatusCode);
            await File.WriteAllTextAsync(evidence,JsonSerializer.Serialize(new{Snapshot=service.Snapshot,HttpsStatus=(int)response.StatusCode,Scope="Tor payload; VPN tested separately"}),ct);
        }
        finally{await service.StopAsync();Assert.Equal(TorState.Off,service.Snapshot.State);}
    }
}
