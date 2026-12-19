using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class ResourceOwnershipTests
{
    [Fact]
    public async Task InactiveCleanupPreservesActiveAndCleansAllOtherScopesDespiteOneFailure()
    {
        var manager=new NetCatResourceManager();int idle=0,active=0;
        using var a=manager.Register("active",[NetCatResourceKind.Socket],()=>true,(_,_,_)=>{active++;return Task.CompletedTask;});
        using var b=manager.Register("broken",[NetCatResourceKind.Worker],()=>false,(_,_,_)=>throw new IOException("synthetic"));
        using var c=manager.Register("idle",[NetCatResourceKind.PortLease],()=>false,(_,_,_)=>{idle++;return Task.CompletedTask;});
        var result=await manager.CleanupAsync(false,CancellationToken.None);
        Assert.Equal(0,active);Assert.Equal(1,idle);Assert.Single(result.Items,i=>i.Result=="cleanup-failed");Assert.Single(result.Items,i=>i.Result=="active-preserved");
        Assert.All(result.After,r=>{Assert.Equal(Environment.ProcessId,r.OwnerPid);Assert.Equal(manager.InstanceId,r.InstanceId);Assert.False(r.Cleaning);});
    }
    [Fact]
    public async Task ConfirmationCannotStopANewGeneration()
    {
        var manager=new NetCatResourceManager();int calls=0;
        using var scope=manager.Register("VPN",[NetCatResourceKind.NativeJob],()=>true,(_,_,_)=>{calls++;return Task.CompletedTask;});scope.SetGeneration(1);
        var approved=manager.Snapshot().ToDictionary(r=>r.Id,r=>r.Generation);scope.SetGeneration(2);
        var result=await manager.CleanupAsync(true,CancellationToken.None,approved);
        Assert.Equal(0,calls);Assert.Single(result.Items,i=>i.Result=="unconfirmed-generation-preserved");
    }
    [Fact]
    public async Task ConcurrentCleanupDoesNotRunTheSameScopeTwice()
    {
        var manager=new NetCatResourceManager();var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scope=manager.Register("worker",[NetCatResourceKind.Worker],()=>false,async(_,_,_)=>{entered.SetResult();await release.Task;});
        var first=manager.CleanupAsync(false,CancellationToken.None);await entered.Task;
        try{await Assert.ThrowsAsync<InvalidOperationException>(()=>manager.CleanupAsync(false,CancellationToken.None));}finally{release.SetResult();}
        await first;
    }
    private sealed class WeakOwner {public NetCatResourceManager.Registration? Registration;}
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<WeakOwner> AddWeak(NetCatResourceManager manager)
    {
        var owner=new WeakOwner();owner.Registration=manager.RegisterWeak(owner,"weak",[NetCatResourceKind.Worker],static _=>false,static(_,_,_,_)=>Task.CompletedTask);return new(owner);
    }
    [Fact]
    public void RegistryDoesNotKeepOwnersAliveOrAccumulateRetiredRegistrations()
    {
        var manager=new NetCatResourceManager();var weak=AddWeak(manager);
        for(int i=0;i<4;i++){GC.Collect();GC.WaitForPendingFinalizers();}
        Assert.False(weak.TryGetTarget(out _));Assert.Empty(manager.Snapshot());
        for(int i=0;i<100;i++){using var registration=manager.Register("temporary",[NetCatResourceKind.Cancellation],()=>false,(_,_,_)=>Task.CompletedTask);}
        Assert.Empty(manager.Snapshot());
    }
    [Fact]
    public void APortNumberContaining10055IsNotResourceExhaustion()=>Assert.False(NetworkResourcePressure.IsFailure(new IOException("connect to 192.0.2.1:10055 closed")));
    [Fact]
    public async Task ExhaustionCannotBeBypassedByHealthEventsOrProfileChangesAndManualRetryRequiresProbe()
    {
        bool fail=true;int probes=0;
        var router=new Candidate9Tests.FakeRouterRuntime{OnEnsureRunning=()=>{if(fail)throw new SocketResourceExhaustedException(new SocketException(10055),"fixture",1);}};
        var desired=new Candidate9Tests.FakeDesiredProvider(new(){MainVpnEnabled=true,TunEnabled=false});
        using var coordinator=new RuntimeCoordinator(desired,router,new Candidate12Tests.Zapret(),new Candidate12Tests.OpenVpn())
        {PhysicalNetworkProvider=new Candidate9Tests.FakePhysicalProvider(),TunnelInspector=new Candidate12Tests.Tunnel(),GetSettings=()=>new(){Tun=false},
            ProbeNetworkResources=()=>{probes++;return new(false,false,"synthetic pressure");}};
        await coordinator.ReconcileAsync(ReconcileReason.UserToggledVpn);Assert.True(coordinator.ResourceExhausted);Assert.Equal(1,router.EnsureRunningCalls);
        for(int i=0;i<25;i++){desired.Current=desired.Current with{SelectedVpnProfileId=Guid.NewGuid()};await coordinator.ReconcileAsync(ReconcileReason.UserChangedSettings);}
        Assert.Equal(1,router.EnsureRunningCalls);Assert.Equal(0,probes);
        fail=false;await coordinator.ReconcileAsync(ReconcileReason.ManualRetry);Assert.Equal(1,probes);Assert.Equal(1,router.EnsureRunningCalls);
    }
}

[Collection("Candidate18 native resources")]
public sealed class NativeResourceOwnershipTests
{
    private static string Config(int port)=>JsonSerializer.Serialize(new{inbounds=new[]{new{type="mixed",listen="127.0.0.1",listen_port=port}},outbounds=new[]{new{type="direct"}}});
    [Fact]
    public async Task CleanupUsesOwnedJobAndLeavesASameNamedForeignProcessAndListenerAlive()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-OwnedCleanup-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var exe=Path.Combine(RoutingTests.ModuleRoot,"sing-box","sing-box.exe");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));var ct=timeout.Token;
        int ownPort=OpenVpnService.FreePort(),foreignPort=OpenVpnService.FreePort();
        await File.WriteAllTextAsync(Path.Combine(root,"owned.json"),Config(ownPort),ct);await File.WriteAllTextAsync(Path.Combine(root,"foreign.json"),Config(foreignPort),ct);
        using var trusted=ModuleIntegrity.AcquireForExecutable(exe);
        using var foreign=Process.Start(new ProcessStartInfo(exe){ArgumentList={"run","-c",Path.Combine(root,"foreign.json")},UseShellExecute=false,CreateNoWindow=true})!;_=foreign.Handle;
        using var owned=new ProcessHost();owned.Start(exe,["run","-c",Path.Combine(root,"owned.json")]);
        try
        {
            await RouterService.WaitPortAsync(ownPort,owned,ct);
            while(LocalListener.Owner(foreignPort)!=foreign.Id)await Task.Delay(50,ct);
            var manager=NetCatResourceManager.Current;var scope=Assert.Single(manager.Snapshot(),r=>r.NativePid==owned.Id);
            Assert.Contains(owned.Id,scope.NativePids!);Assert.DoesNotContain(foreign.Id,scope.NativePids!);
            var before=SocketOwnerInventory.Capture(scope.NativePids!);Assert.True(before.OwnedTcp>0);
            await manager.CleanupAsync(true,ct,new Dictionary<Guid,long>{{scope.Id,scope.Generation}});
            Assert.False(owned.Running);Assert.False(foreign.HasExited);Assert.Equal(foreign.Id,LocalListener.Owner(foreignPort));
            // An idle job can be released without poisoning a later start.
            owned.Start(exe,["run","-c",Path.Combine(root,"owned.json")]);await RouterService.WaitPortAsync(ownPort,owned,ct);
        }
        finally{await owned.StopAsync();if(!foreign.HasExited){foreign.Kill();await foreign.WaitForExitAsync(ct);}Directory.Delete(root,true);}
    }
    [Fact]
    public async Task ResourceFailureDoesNotLaunchTheRollbackCore()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-NoBufferRollback-"+Guid.NewGuid().ToString("N"));int starts=0;bool fail=false;
        using var router=new RouterService(RoutingTests.ModuleRoot,root){StartProcessOverride=(host,exe,args)=>{starts++;if(fail)throw new SocketException(10055);host.Start(exe,args);}};
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));var ct=timeout.Token;
        try
        {
            var settings=new AppSettings{Tun=false,SocksPort=OpenVpnService.FreePort(),Mode=RoutingMode.Rules};
            await router.SetVpnAsync(settings,true,ct,mainVpnEnabled:false);Assert.True(router.Running);int before=starts;
            settings.SocksPort=OpenVpnService.FreePort();fail=true;
            await Assert.ThrowsAsync<SocketException>(()=>router.SetVpnAsync(settings,true,ct,mainVpnEnabled:false));
            Assert.Equal(before+1,starts);Assert.False(router.Running);
        }
        finally{await router.StopAllAsync();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}

public sealed partial class Candidate32UiAuditTests
{
    [Fact]
    public Task CleanupActionIsPresentAndCannotRunDuringUpdates()=>Sta.Run(()=>
    {
        using var vm=new NetCat.UI.MainViewModel(new SettingsStore(root),new());var window=new NetCat.UI.MainWindow(vm);
        try
        {
            Assert.Equal("Очистить временные ресурсы",Assert.IsType<System.Windows.Controls.Button>(window.FindName("JournalCleanupButton")).Content);
            Assert.True(vm.CanCleanupResources);vm.Busy=true;Assert.False(vm.CanCleanupResources);vm.Busy=false;Assert.True(vm.CanCleanupResources);
            vm.CheckingUpdates=true;Assert.False(vm.CanCleanupResources);
        }
        finally{window.CloseTestWindow();}
        return Task.CompletedTask;
    });
}
