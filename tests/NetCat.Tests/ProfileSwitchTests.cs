using System.Net;
using System.Net.Sockets;
using System.Text;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;
public sealed class ProfileSwitchTests
{
    private static TcpListener SafePhysical(IPAddress addr) => TestSockets.CreateSafeListener(addr);

    [Fact]
    public async Task CancelledPreflightCannotCommitAfterNewerSelection()
    {
        var folder = RoutingTests.TestArtifacts("selection-cancel-" + Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(folder);
        var a = ProfileImporter.ParseLink("socks://127.0.0.1:19998");
        var b = ProfileImporter.ParseLink("socks://127.0.0.1:19999");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var router = new RouterService(Path.Combine(RoutingTests.FindRoot(), "bin"), folder)
        {
            PreflightOverride = async (profile, _, ct) =>
            {
                if (profile.Id == b.Id) { entered.TrySetResult(); await release.Task; }
                return new DelayResult(true, 1, "");
            }
        };
        store.SaveDesiredState(new DesiredRuntimeState { MainVpnEnabled = true, SelectedVpnProfileId = a.Id, TunEnabled = false });
        using var vm = new MainViewModel(store, new AppSettings { Profiles = [a,b], MainProfileId = a.Id, Tun = false }, router);
        // No native start: the provider explicitly reports no network.
        typeof(RuntimeCoordinator).GetProperty(nameof(RuntimeCoordinator.PhysicalNetworkProvider))!.SetValue(vm.RuntimeCoordinator,
            new Candidate9Tests.FakePhysicalProvider { Current = null });
        vm.UserSelectedVpnProfile(b.Id); var previous = vm.PendingSelection;
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        vm.UserSelectedVpnProfile(a.Id); release.TrySetResult();
        await previous; await vm.PendingSelection;
        Assert.Equal(a.Id, vm.GetCurrentDesiredState().SelectedVpnProfileId);
        Assert.Equal(a.Id, vm.ConfigRepository.CurrentSettings.MainProfileId);
        Assert.False(router.Running);
    }
    [Fact]
    public async Task FailedPreflightLeavesCurrentConnectionAvailable()
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(20)); var ct=deadline.Token;
        var physical=PhysicalNetwork.Capture("");
        using var oldServer=SafePhysical(IPAddress.Parse(physical.Address));
        using var newServer=SafePhysical(IPAddress.Parse(physical.Address));
        Profile P(TcpListener server)=>ProfileImporter.ParseLink($"socks://{physical.Address}:{((IPEndPoint)server.LocalEndpoint).Port}");
        var old=P(oldServer); var candidate=P(newServer);
        var oldServing=Serve(oldServer,204,ct); var candidateServing=Serve(newServer,503,ct);
        using var router=new RouterService(Path.Combine(RoutingTests.FindRoot(),"bin"),RoutingTests.TestArtifacts("preflight-"+Guid.NewGuid().ToString("N")));
        var s=new AppSettings {Tun=false,Profiles=[old,candidate],MainProfileId=old.Id,SocksPort=OpenVpnService.FreePort(),TestUrl="http://switch.example.invalid/probe"};
        await router.SetVpnAsync(s,true,ct); var port=router.LatencyPort;
        var store = new SettingsStore(RoutingTests.TestArtifacts("selection-fail-" + Guid.NewGuid().ToString("N")));
        store.SaveDesiredState(new DesiredRuntimeState { MainVpnEnabled = true, SelectedVpnProfileId = old.Id, TunEnabled = false });
        using var vm = new MainViewModel(store, s, router);
        vm.UserSelectedVpnProfile(candidate.Id); await vm.PendingSelection; await candidateServing;
        Assert.Equal(old.Id, vm.GetCurrentDesiredState().SelectedVpnProfileId);
        Assert.Equal(old.Id,router.ActiveProfileId); Assert.Equal(port,router.LatencyPort);
        Assert.True((await ConnectionLatency.MeasureAsync(port,s.TestUrl,ct)).Success); await oldServing;
    }
    [Fact]
    public async Task ConnectedProfileChangesTrafficAndFailedSwitchKeepsPreviousCore()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60)); var ct = deadline.Token;
        var physical = PhysicalNetwork.Capture("");
        using var first = SafePhysical(IPAddress.Parse(physical.Address));
        using var second = SafePhysical(IPAddress.Parse(physical.Address));
        Profile Profile(TcpListener server) => ProfileImporter.ParseLink($"socks://{physical.Address}:{((IPEndPoint)server.LocalEndpoint).Port}#Test");
        var p1=Profile(first); var p2=Profile(second);
        var serving1=Serve(first,204,ct); var serving2=Serve(second,503,ct);
        using var router=new RouterService(Path.Combine(RoutingTests.FindRoot(),"bin"),RoutingTests.TestArtifacts("switch-"+Guid.NewGuid().ToString("N")));
        var s=new AppSettings {Tun=false,SocksPort=OpenVpnService.FreePort(),Profiles=[p1,p2],MainProfileId=p1.Id,Mode=RoutingMode.Global};
        await router.SetVpnAsync(s,true,ct);
        // Under full-suite load the core's SOCKS relay can reset the first probes and
        // MeasureAsync itself only makes 3 attempts — give it a test-level retry budget.
        var firstProbe=await ProbeUntilAsync(router.LatencyPort,"http://switch.example.invalid/probe",ct,r=>r.Success);
        Assert.True(firstProbe.Success); await serving1;
        s.MainProfileId=p2.Id; await router.EnsureRunningAsync(s,physical,"test-profile-change",ct);
        Assert.True(router.VpnRequested); Assert.Equal(p2.Id,router.ActiveProfileId);
        var result=await ProbeUntilAsync(router.LatencyPort,"http://switch.example.invalid/probe",ct,r=>r.Error=="HTTP 503"); await serving2;
        Assert.Equal("HTTP 503",result.Error);
        var invalid=new Profile {Host="invalid.example",OutboundJson="{\"type\":\"invalid-protocol\"}"}; s.Profiles.Add(invalid); s.MainProfileId=invalid.Id;
        await Assert.ThrowsAsync<InvalidDataException>(()=>router.EnsureRunningAsync(s,physical,"test-profile-change",ct));
        Assert.True(router.VpnRunning); Assert.Equal(p2.Id,router.ActiveProfileId);
        await router.EnsureStoppedAsync(ct);
        Assert.False(router.VpnRunning);
    }
    private static async Task<DelayResult> ProbeUntilAsync(int port,string url,CancellationToken ct,Func<DelayResult,bool> done)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        DelayResult result;
        while(true)
        {
            result=await ConnectionLatency.MeasureAsync(port,url,ct);
            if(done(result))return result;
            if(watch.Elapsed>=TimeSpan.FromSeconds(15))return result;
            await Task.Delay(200,ct);
        }
    }

    private static async Task Serve(TcpListener listener,int status,CancellationToken ct)
    {
        using var connection=await listener.AcceptTcpClientAsync(ct); using var stream=connection.GetStream();
        var greeting=new byte[2]; await stream.ReadExactlyAsync(greeting,ct); await stream.ReadExactlyAsync(new byte[greeting[1]],ct);
        await stream.WriteAsync(new byte[]{5,0},ct);
        var command=new byte[5]; await stream.ReadExactlyAsync(command,ct); Assert.Equal(3,command[3]);
        await stream.ReadExactlyAsync(new byte[command[4]+2],ct);
        await stream.WriteAsync(new byte[]{5,0,0,1,127,0,0,1,0,80},ct);
        using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
        Assert.StartsWith("GET /probe",await reader.ReadLineAsync(ct));
        while(!string.IsNullOrEmpty(await reader.ReadLineAsync(ct))) { }
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Test\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"),ct);
    }
}
