using System.Reflection;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class NovemberTunRetryTests
{
    private static Task<TimeSpan> Pass(RuntimeCoordinator coordinator) => (Task<TimeSpan>)typeof(RuntimeCoordinator)
        .GetMethod("ExecuteReconcilePassAsync",BindingFlags.NonPublic|BindingFlags.Instance)!
        .Invoke(coordinator,[ReconcileReason.ExternalConditionResolved,CancellationToken.None])!;

    [Fact]
    public async Task FreshHealthyTunClearsStaleStartingLifecycleWithoutAnotherRestart()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-TunReady-State-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var f=new Candidate12Tests.Fixture(new SettingsStore(root));await Pass(f.Coordinator);
            typeof(RuntimeCoordinator).GetField("mainRouterLifecycle",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(f.Coordinator,MainRouterLifecycle.Starting);
            await Pass(f.Coordinator);Assert.Equal(MainRouterLifecycle.Running,f.Coordinator.MainRouterLifecycle);Assert.Equal(1,f.Router.Starts);Assert.True(f.Coordinator.CurrentConvergenceState.DesiredSatisfied);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Fact]
    public async Task DependencyThatRecoversBeforeRouterRetryStabilizesWithoutRestartOrExpiredRetry()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Dependency-Retry-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var f=new Candidate12Tests.Fixture(new SettingsStore(root));
            // This fixture calls one private pass directly; do not also fire the
            // public event pump concurrently with that ungated test boundary.
            await Pass(f.Coordinator);f.Router.DependenciesHealthy=false;await Pass(f.Coordinator);
            Assert.Equal(1,f.Coordinator.GetFailureCount(ComponentId.MainRouter));
            f.Router.DependenciesHealthy=true;await Pass(f.Coordinator);
            f.Clock.Advance(TimeSpan.FromSeconds(31));await Pass(f.Coordinator);
            Assert.Equal(0,f.Coordinator.GetFailureCount(ComponentId.MainRouter));
            Assert.Equal(MainRouterLifecycle.Running,f.Coordinator.MainRouterLifecycle);
            Assert.True(f.Coordinator.CurrentConvergenceState.DesiredSatisfied);Assert.Equal(1,f.Router.Starts);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact]
    public async Task ExpiredTunRetryWithoutAnActionMustNotBecomeATightReconcileLoop()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-TransientTun-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var f=new Candidate12Tests.Fixture(new SettingsStore(root));
            var log=new List<string>();f.Coordinator.Log=log.Add;
            f.Tunnel.Status=TunStructuralStatus.TransientDegraded;
            Assert.Equal(TimeSpan.FromHours(1),await Pass(f.Coordinator));
            Assert.Equal(1,f.Router.Starts);
            f.Clock.Advance(TimeSpan.FromHours(1));
            var next=await Pass(f.Coordinator);
            Assert.True(next==TimeSpan.FromHours(1),$"delay={next}; lifecycle={f.Coordinator.MainRouterLifecycle}; "+string.Join(" / ",log.TakeLast(18)));
            Assert.Equal(1,f.Router.Starts);Assert.Equal(1,f.Tunnel.Waits);
            Assert.False(f.Coordinator.CurrentConvergenceState.DesiredSatisfied);
            Assert.Equal(TimeSpan.FromHours(1),await Pass(f.Coordinator));
            f.Tunnel.Status=TunStructuralStatus.Healthy;
            Assert.Equal(TimeSpan.Zero,await Pass(f.Coordinator));
            Assert.True(f.Coordinator.CurrentConvergenceState.DesiredSatisfied);
            Assert.Equal(1,f.Router.Starts);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
