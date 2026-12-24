using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
[Collection("Candidate18 native resources")]
public sealed class BuiltinTorVpnAcceptanceTests
{
    private sealed record Case(string Country,Profile Profile);
    [Fact]
    [Trait("Category","ExternalTorAcceptance")]
    public Task BothPrivateVpnServersCarryPayloadAndTorRecoversThroughAnActiveTun()=>RunScenario(true);
    [Fact]
    [Trait("Category","ExternalTorAcceptance")]
    public Task ActiveTunRecoversAfterTorCrashAndFourProfileSwitchAttempts()=>RunScenario(false);
    [Fact]
    [Trait("Category","ExternalTorAcceptance")]
    public Task OneHundredProfileSwitchesUseFreshTcpAndKeepOwnedTor()=>RunScenario(false,100);
    private static async Task RunScenario(bool requireBoth,int switchCount=4)
    {
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"NetCat-Audit-Private");
        if(!Directory.Exists(root)||!File.Exists(Path.Combine(root,"profiles.json"))||!File.Exists(Path.Combine(root,"tor-bridges.txt")))return;
        var cases=JsonSerializer.Deserialize<Case[]>(File.ReadAllText(Path.Combine(root,"profiles.json")),JsonSettings.Options)!;
        Assert.Equal(2,cases.Length);
        var options=new TorOptions{Enabled=true,BridgeMode=TorBridgeMode.Custom,Bridges=File.ReadAllText(Path.Combine(root,"tor-bridges.txt"))};
        var runtime=Path.Combine(root,"vpn-runtime");PrivateFiles.ProtectDirectory(runtime);
        // Reuse only this NetCat test's own persistent Tor cache; no external
        // application data, process, proxy port or credentials are involved.
        var previous=Path.Combine(RoutingTests.FindRoot(),"artifacts","builtin-tor-moat-live","data");
        var next=Path.Combine(runtime,"tor","data");PrivateFiles.ProtectDirectory(next);
        if(!Directory.EnumerateFileSystemEntries(next).Any()&&Directory.Exists(previous))
            foreach(var file in Directory.EnumerateFiles(previous,"*",SearchOption.AllDirectories))
            {var target=Path.Combine(next,Path.GetRelativePath(previous,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target,false);}
        using var router=new RouterService(RoutingTests.ModuleRoot,runtime);
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(switchCount==100?40:14));var ct=deadline.Token;
        var physical=PhysicalNetwork.Capture();var results=new List<object>();
        var publicResult=Path.Combine(RoutingTests.FindRoot(),"artifacts","builtin-tor-vpn-"+(requireBoth?"both":"switch")+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+".json");
        var logGate=new object();router.Log+=line=>{lock(logGate)File.AppendAllText(Path.Combine(root,"vpn-native-private.log"),line+Environment.NewLine);};
        router.Tor.NativeDiagnostic=line=>{lock(logGate)File.AppendAllText(Path.Combine(root,"tor-switch-native-private.log"),line+Environment.NewLine);};
        router.Tor.Changed+=snapshot=>File.WriteAllText(Path.Combine(root,"tor-status.json"),JsonSerializer.Serialize(snapshot));
        var settings=new AppSettings{Tor=options,Tun=false,Mode=RoutingMode.Global,Profiles=cases.Select(c=>c.Profile).ToList(),SocksPort=OpenVpnService.FreePort()};
        try
        {
            await router.Tor.StartAsync(options,physical,ct);await Ready(router.Tor,ct);
            if(requireBoth)
            {
            foreach(var item in cases)
            {
                var result=await router.TestProfileTrafficAsync(item.Profile,settings,ct);
                await File.WriteAllTextAsync(Path.Combine(root,item.Country+"-traffic-private.json"),JsonSerializer.Serialize(result),ct);
                results.Add(new{item.Country,result.Download.Success,DownloadBytes=result.Download.ReceivedBytes,UploadSuccess=result.Upload.Success,UploadBytes=result.Upload.SentBytes,result.UdpSent,result.UdpReceived,Web=result.WebChecks?.Select(w=>new{w.Service,w.Success,w.StatusCode})});
                await File.WriteAllTextAsync(publicResult,JsonSerializer.Serialize(new{Stage="isolated VPN payload",Results=results}),ct);
            }
            var failed=cases.Where(item=>
            {
                var result=JsonSerializer.Deserialize<TrafficTestResult>(File.ReadAllText(Path.Combine(root,item.Country+"-traffic-private.json")))!;
                return !result.Download.Success||!result.Upload.Success;
            }).Select(c=>c.Country).ToArray();
            Assert.True(failed.Length==0,"Real VPN TCP payload was not confirmed for: "+string.Join(",",failed)+"; detailed errors kept only in protected guest files.");
            }
            settings.Tun=true;settings.MainProfileId=cases[0].Profile.Id;
            await router.SetVpnAsync(settings,true,ct);Assert.True(router.TunActive);
            var old=router.Tor.Snapshot;using(var process=Process.GetProcessById(old.ProcessId)){_ = process.Handle;Assert.Equal(router.Tor.Executable,process.MainModule!.FileName);Assert.Equal(old.Generation,router.Tor.Snapshot.Generation);process.Kill();}
            while(router.Tor.Snapshot.Generation<=old.Generation)await Task.Delay(100,ct);
            await Ready(router.Tor,ct);
            // Each switched profile must establish a new TCP connection: an
            // existing HTTP pool connection is not evidence of the new path.
            using var handler=new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,PooledConnectionLifetime=TimeSpan.Zero};
            using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(30)};
            using var response=await http.GetAsync("https://www.gstatic.com/generate_204",ct);
            Assert.Equal(HttpStatusCode.NoContent,response.StatusCode);
            var bridges=TorOptions.BridgeLines(options).Select(line=>IPEndPoint.Parse(line.Split(' ',StringSplitOptions.RemoveEmptyEntries)[1]).Address).ToHashSet();
            // Equivalent of the retired PhysicalEgressObserved seam: in TUN mode Tor's bridge
            // traffic egresses through the direct outbound, which binds inet4_bind_address to the
            // physical NIC, so a TCP connection to a bridge whose local address is physical.Address
            // is the runtime proof that bridge egress stays on the physical link.
            var physicalLocal=physical.Address;
            System.Net.NetworkInformation.TcpConnectionInformation[] bridgeConnections=Array.Empty<System.Net.NetworkInformation.TcpConnectionInformation>();
            for(var egressDeadline=DateTime.UtcNow.AddSeconds(30);bridgeConnections.Length==0&&DateTime.UtcNow<egressDeadline;)
            {
                bridgeConnections=System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections()
                    .Where(c=>bridges.Contains(c.RemoteEndPoint.Address)&&c.LocalEndPoint.Address.ToString()==physicalLocal).ToArray();
                if(bridgeConnections.Length==0)await Task.Delay(500,ct);
            }
            Assert.NotEmpty(bridgeConnections);
            var switches=new List<object>();var recoveredPid=router.Tor.Snapshot.ProcessId;
            var outcomes=new List<bool>();
            for(int i=0;i<(requireBoth?0:switchCount);i++)
            {
                var item=cases[(i+1)%cases.Length];settings.MainProfileId=item.Profile.Id;
                bool payload=false;int status=0;string errorClass="";
                using var attempt=CancellationTokenSource.CreateLinkedTokenSource(ct);attempt.CancelAfter(TimeSpan.FromSeconds(60));
                try
                {
                    await router.SetVpnAsync(settings,true,attempt.Token);
                    using var check=await http.GetAsync("https://www.gstatic.com/generate_204",attempt.Token);
                    status=(int)check.StatusCode;payload=check.StatusCode==HttpStatusCode.NoContent&&router.ActiveProfileId==item.Profile.Id;
                }
                catch(Exception error)when(!ct.IsCancellationRequested&&error is IOException or HttpRequestException or OperationCanceledException or InvalidOperationException)
                {errorClass=error.GetType().Name;}
                bool? isolatedDownload=null,isolatedUpload=null;
                if(!payload)
                {
                    using var diagnostic=CancellationTokenSource.CreateLinkedTokenSource(ct);diagnostic.CancelAfter(TimeSpan.FromSeconds(60));
                    try
                    {
                        var probe=await router.TestProfileTrafficAsync(item.Profile,settings,diagnostic.Token);
                        isolatedDownload=probe.Download.Success;isolatedUpload=probe.Upload.Success;
                        await File.WriteAllTextAsync(Path.Combine(root,item.Country+"-switch-probe-private.json"),JsonSerializer.Serialize(probe),ct);
                    }
                    catch(OperationCanceledException)when(!ct.IsCancellationRequested){}
                }
                outcomes.Add(payload);
                using var torProcess=Process.GetProcessById(recoveredPid);
                switches.Add(new{Attempt=i+1,item.Country,HttpsStatus=status,PayloadConfirmed=payload,ErrorClass=errorClass,IsolatedDownload=isolatedDownload,IsolatedUpload=isolatedUpload,TorProcessPreserved=router.Tor.Snapshot.ProcessId==recoveredPid,TorWorkingBytes=torProcess.WorkingSet64,HarnessPrivateBytes=Process.GetCurrentProcess().PrivateMemorySize64,UdpListeners=System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Length});
                // Preserve partial external evidence even when an assertion
                // below stops the run; never replace a failed path with a pass.
                await File.WriteAllTextAsync(publicResult,JsonSerializer.Serialize(new{Stage="Profile switch checkpoint; new TCP connection per HTTP request",Results=results,Switches=switches,TunActive=router.TunActive,TorBootstrap=router.Tor.Snapshot.Bootstrap,TorGeneration=router.Tor.Snapshot.Generation,PhysicalBridgeConnections=bridgeConnections.Length,PhysicalInterfaceConfirmed=true}),ct);
                Assert.Equal(recoveredPid,router.Tor.Snapshot.ProcessId);
                // A temporarily unreachable second server must not prevent a
                // switch back to the first verified server or leave a hung TUN.
                if(switchCount!=100&&item.Country==cases[0].Country)Assert.True(payload,"Switch back to the first verified server did not restore HTTPS.");
            }
            if(switchCount==100)Assert.True(outcomes.Count==100&&outcomes.All(ok=>ok),"Not every one of 100 fresh TCP profile switches carried HTTPS payload; partial result retained.");
            await File.WriteAllTextAsync(publicResult,JsonSerializer.Serialize(new{Stage=requireBoth?"Both VPN servers plus active TUN and Tor recovery passed":"Active TUN, Tor recovery and four bounded switch attempts completed; inspect per-attempt payload results",Results=results,Switches=switches,TunActive=router.TunActive,TorBootstrap=router.Tor.Snapshot.Bootstrap,TorGeneration=router.Tor.Snapshot.Generation,PhysicalBridgeConnections=bridgeConnections.Length,PhysicalInterfaceConfirmed=true,SystemHttps=(int)response.StatusCode}),ct);
        }
        finally{await router.StopAllAsync();Assert.Equal(TorState.Off,router.Tor.Snapshot.State);}
    }
    private static async Task Ready(TorService service,CancellationToken ct)
    {
        using var bounded=CancellationTokenSource.CreateLinkedTokenSource(ct);bounded.CancelAfter(TimeSpan.FromMinutes(8));
        while(!service.Snapshot.IsReady)await Task.Delay(500,bounded.Token);
    }
}
