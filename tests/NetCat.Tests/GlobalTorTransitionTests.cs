using System.Diagnostics;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class GlobalTorTransitionTests
{
    private sealed class SlowRouter:IRouterRuntime
    {
        public readonly ManualResetEventSlim Release=new(false);
        public bool SlowOwnership,WaitForCancellation;
        public readonly TaskCompletionSource Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Cancelled;public int Starts,Stops;
        public bool IsRunning{get;private set;}public bool VpnRunning=>IsRunning;public bool TunActive=>IsRunning;
        public int ListenPort=>1080;public int LatencyPort=>1081;public int HealthSourcePort=>0;
        public NetworkSnapshot? ActivePhysical=>NovemberFrontProxyTests.Physical;public Guid? ActiveProfileId=>null;public long SessionRevision=>Starts;
        public void PrepareDomainOwnership(AppSettings settings){if(SlowOwnership)Release.Wait(TimeSpan.FromMilliseconds(250));}
        public async Task EnsureRunningAsync(AppSettings s,NetworkSnapshot p,string reason,CancellationToken ct)
        {Starts++;Entered.TrySetResult();if(WaitForCancellation)try{await Task.Delay(Timeout.Infinite,ct);}catch(OperationCanceledException){Cancelled=true;throw;}IsRunning=true;}
        public Task EnsureStoppedAsync(CancellationToken ct){Stops++;IsRunning=false;return Task.CompletedTask;}
        public Task RefreshPhysicalAsync(AppSettings s,NetworkSnapshot p,string reason,CancellationToken ct)=>Task.CompletedTask;
        public Task ApplyOpenVpnOverlayAsync(AppSettings s,OpenVpnLink? link,CancellationToken ct)=>Task.CompletedTask;
    }
    [Fact]
    public void UserRequestDoesNotSynchronouslyWaitForOwnershipFileIo()
    {
        var desired=new Candidate9Tests.FakeDesiredProvider(new());var router=new SlowRouter{SlowOwnership=true};
        using var coordinator=new RuntimeCoordinator(desired,router,new Candidate12Tests.Zapret(),new Candidate12Tests.OpenVpn())
        {PhysicalNetworkProvider=new Candidate9Tests.FakePhysicalProvider(),TunnelInspector=new Candidate12Tests.Tunnel()};
        try{var watch=Stopwatch.StartNew();coordinator.RequestReconcile(ReconcileReason.UserToggledTor);watch.Stop();Assert.True(watch.ElapsedMilliseconds<100,$"Request blocked for {watch.ElapsedMilliseconds}ms on native ownership work.");}
        finally{router.Release.Set();}
    }
    [Fact]
    public async Task NewOffIntentCancelsStaleStartAndConvergesWithoutParallelRouter()
    {
        var desired=new Candidate9Tests.FakeDesiredProvider(new(){MainVpnEnabled=true});var router=new SlowRouter{WaitForCancellation=true};
        using var coordinator=new RuntimeCoordinator(desired,router,new Candidate12Tests.Zapret(),new Candidate12Tests.OpenVpn())
        {PhysicalNetworkProvider=new Candidate9Tests.FakePhysicalProvider(),TunnelInspector=new Candidate12Tests.Tunnel()};
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.ConvergenceStateChanged+=s=>{if(!desired.Current.RouterEnabled&&s.DesiredSatisfied)done.TrySetResult();};
        coordinator.RequestReconcile(ReconcileReason.UserToggledVpn);await router.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        desired.Current=desired.Current with{MainVpnEnabled=false,TorEnabled=false};coordinator.RequestReconcile(ReconcileReason.UserStopAll);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(3));Assert.True(router.Cancelled);Assert.False(router.IsRunning);Assert.Equal(1,router.Starts);Assert.True(router.Stops>=1);
    }
}
