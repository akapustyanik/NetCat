using NetCat.Core;
using NetCat.Network;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;
public sealed class Candidate29MaintenanceTests : IDisposable
{
    private readonly string root=Path.Combine(Path.GetTempPath(),"NetCat-C29-Maintenance-"+Guid.NewGuid().ToString("N"));
    public void Dispose(){if(Directory.Exists(root))Directory.Delete(root,true);}
    [Fact] public async Task ZapretUpdatePreservesMainVpnAndDesiredState()
    {
        using var f=new Candidate12Tests.Fixture(new SettingsStore(root));await f.Reconcile();
        var desired=f.Desired.Current;int mainStarts=f.Router.Starts,mainStops=f.Router.Stops,openStops=f.OpenVpn.Stops;
        await f.Coordinator.RunModuleUpdateAsync("zapret",async(health,stop,ct)=>
        {
            Assert.False(f.Zapret.IsRunning);Assert.True(f.Router.IsRunning);
            await health(ct);Assert.True(f.Zapret.IsRunning);
        },default);
        Assert.Equal(desired,f.Desired.Current);Assert.Equal(mainStarts,f.Router.Starts);Assert.Equal(mainStops,f.Router.Stops);Assert.Equal(openStops,f.OpenVpn.Stops);
    }
    [Fact] public async Task FailedNewRouterStartStopsNewCodeBeforeRollbackAndRestoresOld()
    {
        using var f=new Candidate12Tests.Fixture(new SettingsStore(root));await f.Reconcile();var desired=f.Desired.Current;bool rollback=false;
        await Assert.ThrowsAsync<IOException>(()=>f.Coordinator.RunModuleUpdateAsync("sing-box",async(health,stop,ct)=>
        {
            Assert.False(f.Router.IsRunning);
            f.Router.BeforeStart=()=>throw new IOException("new binary failed");
            try{await health(ct);}catch{Assert.False(f.Router.IsRunning);rollback=true;f.Router.BeforeStart=null;throw;}
        },default));
        Assert.True(rollback);Assert.True(f.Router.IsRunning);Assert.Equal(desired,f.Desired.Current);
    }
    [Fact] public async Task UserOffDuringUpdateIsNotOverwrittenBySavedOnState()
    {
        using var f=new Candidate12Tests.Fixture(new SettingsStore(root));await f.Reconcile();
        await f.Coordinator.RunModuleUpdateAsync("xray",async(health,stop,ct)=>
        {
            f.Desired.Current=f.Desired.Current with {MainVpnEnabled=false};await health(ct);
        },default);
        Assert.False(f.Desired.Current.MainVpnEnabled);Assert.False(f.Router.IsRunning);
    }
    [Fact] public async Task WintunUpdateIsSupportedByMaintenanceWhitelist()
    {
        using var f=new Candidate12Tests.Fixture(new SettingsStore(root));await f.Reconcile();
        var desired=f.Desired.Current;
        await f.Coordinator.RunModuleUpdateAsync("wintun",async(health,stop,ct)=>
        {
            // wintun is router-affected: sing-box holds wintun.dll and is suspended for the swap.
            Assert.False(f.Router.IsRunning);
            await health(ct);
            Assert.True(f.Router.IsRunning);
        },default);
        Assert.Equal(desired,f.Desired.Current);
    }
    [Theory]
    [InlineData("geoip")]
    [InlineData("geosite")]
    public async Task GeodataMaintenanceValidatesLocalRouterWhileTorBootstraps(string module)
    {
        using var f = new Candidate12Tests.Fixture(new SettingsStore(root));
        await f.Reconcile();
        f.Desired.Current = f.Desired.Current with { MainVpnEnabled = false, TorEnabled = true, OpenVpnEnabled = false };
        f.Router.AwaitingTransport = true;
        int previousWaits = f.Tunnel.Waits;

        await f.Coordinator.RunModuleUpdateAsync(module, async (health, _, ct) =>
        {
            await health(ct);
            Assert.True(f.Router.IsRunning);
            Assert.False(f.Router.DependenciesHealthy);
            Assert.True(f.Tunnel.Waits > previousWaits);
        }, default);
    }

    [Fact]
    public async Task GeodataMaintenanceRejectsBrokenLocalRouterWhileTorBootstraps()
    {
        using var f = new Candidate12Tests.Fixture(new SettingsStore(root));
        await f.Reconcile();
        f.Desired.Current = f.Desired.Current with { MainVpnEnabled = false, TorEnabled = true, OpenVpnEnabled = false };
        f.Router.AwaitingTransport = true;
        f.Tunnel.Status = TunStructuralStatus.TransientDegraded;

        var failure = await Assert.ThrowsAsync<IOException>(() =>
            f.Coordinator.RunModuleUpdateAsync("geoip", (health, _, ct) => health(ct), default));
        Assert.Contains("datapath validation", failure.Message);
    }

    [Fact] public void WintunIsAFirstClassJournalComponent()
    {
        var bin=Path.Combine(root,"bin");
        Directory.CreateDirectory(Path.Combine(bin,"wintun"));
        File.WriteAllText(Path.Combine(bin,"wintun","wintun.dll"),"old");
        var staged=Path.Combine(root,"staged-wintun");
        Directory.CreateDirectory(staged);
        File.WriteAllText(Path.Combine(staged,"wintun.dll"),"new");
        ComponentInstallJournal.Begin(bin,"wintun",staged);
        Assert.True(File.Exists(Path.Combine(bin,".transactions","wintun.json")));
        ComponentInstallJournal.Commit(bin,"wintun");
        Assert.False(File.Exists(Path.Combine(bin,".transactions","wintun.json")));
    }
}
