using NetCat.Core;
using NetCat.Network;
using Xunit;
namespace NetCat.Tests;
public sealed class StuckDialWatchdogTests
{
    private const int Port=54152;
    private static string BindForbidden(int port=Port)=>$"dial tcp 127.0.0.1:{port}: bind: An attempt was made to access a socket in a way forbidden by its access permissions.";
    private sealed class ManualTime : TimeProvider
    {private long ticks;public override long TimestampFrequency=>TimeSpan.TicksPerSecond;public override long GetTimestamp()=>ticks;public void Advance(TimeSpan elapsed)=>ticks+=elapsed.Ticks;}
    [Fact] public void BurstOf40Within60SecondsReachesThreshold()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<40;i++){d.Observe(BindForbidden());time.Advance(TimeSpan.FromSeconds(1));}//each gap <60 s
        Assert.Equal(40,d.CountInWindow);
    }
    [Fact] public void ThirtyNineMatchingLinesStayBelowThreshold()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<39;i++)d.Observe(BindForbidden());
        Assert.Equal(39,d.CountInWindow);
    }
    [Fact] public void BackgroundRateNeverReachesThreshold()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<60;i++){d.Observe(BindForbidden());time.Advance(TimeSpan.FromSeconds(5));}//12 lines/min × 5 min
        Assert.True(d.CountInWindow<=12);
    }
    [Fact] public void WindowPrunesOlderThan60Seconds()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<40;i++)d.Observe(BindForbidden());
        time.Advance(TimeSpan.FromSeconds(61));d.Observe(BindForbidden());
        Assert.Equal(1,d.CountInWindow);
    }
    [Fact] public void MatchesIsCaseInsensitiveAndToleratesVariations()
    {
        Assert.True(StuckDialDetector.Matches(BindForbidden(),Port));
        Assert.True(StuckDialDetector.Matches($"dial tcp 127.0.0.1:{Port}: bind forbidden",Port));
        Assert.True(StuckDialDetector.Matches($"DIAL TCP 127.0.0.1:{Port}: BIND: An Attempt Was Made To Access A Socket In A Way Forbidden By Its Access Permissions.",Port));
        Assert.False(StuckDialDetector.Matches(BindForbidden(59627),Port));
        Assert.False(StuckDialDetector.Matches($"dial tcp 127.0.0.1:{Port}: access forbidden by policy",Port));//no bind
        Assert.False(StuckDialDetector.Matches($"dial tcp 127.0.0.1:{Port}: bind: allowed",Port));//no forbidden
    }
    [Fact] public void SetPortClearsBufferAndRetargets()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<40;i++)d.Observe(BindForbidden());
        Assert.Equal(40,d.CountInWindow);
        d.SetPort(59627);
        Assert.Equal(0,d.CountInWindow);Assert.Equal(59627,d.Port);
        d.Observe(BindForbidden(59627));
        Assert.Equal(1,d.CountInWindow);
    }
    [Fact] public void WaveFiresRecoveryOncePerWave()
    {
        var time=new ManualTime();var recovered=new List<int>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port};
        for(int i=0;i<40;i++){wd.GuardedPort=Port;wd.Feed(BindForbidden());}//@844@: same port per line — buffer must NOT clear
        Assert.Equal(new[]{40},recovered);//exactly 1 call with count=40
        for(int i=0;i<10;i++){wd.GuardedPort=Port;wd.Feed(BindForbidden());time.Advance(TimeSpan.FromSeconds(1));}
        Assert.Equal(new[]{40},recovered);//still 1 call — armed=false, wave already fired
    }
    [Fact] public void CooldownDefersSecondAction()
    {
        var time=new ManualTime();var recovered=new List<int>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port};
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//T=0 → action#1
        Assert.Single(recovered);
        time.Advance(TimeSpan.FromMinutes(2));//wave gone: window drained → CountInWindow<40 → re-arm
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//T+2 min wave → pendingAction (cooldown 10 min not expired)
        Assert.Single(recovered);//NO action — deferred
        // волна жива (review focus #3): matching-строки 1/сек держат CountInWindow≈60≥40, детект продолжает считаться
        for(int i=0;i<481;i++){wd.Feed(BindForbidden());time.Advance(TimeSpan.FromSeconds(1));}//T+10 мин: step 4 исполняет отложенное
        Assert.Equal(2,recovered.Count);//action#2 — отложенное pendingAction после cooldown
    }
    [Fact] public void StrikeWhenWaveReturnsWithinEvaluationWindow()
    {
        var time=new ManualTime();var recovered=new List<int>();var logs=new List<string>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port,Log=logs.Add};
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//T=0 → action#1
        time.Advance(TimeSpan.FromMinutes(2));
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//wave inside X-window → evaluationPending latched
        time.Advance(TimeSpan.FromMinutes(1.1));//T+3.1 min
        wd.Feed(BindForbidden());//lazy evaluation e≥3 min → ineffective
        Assert.Equal(1,wd.Strikes);
        Assert.Contains(logs,l=>l=="WATCHDOG_STUCK_DIAL evaluation=ineffective strike=1/3");
    }
    [Fact] public void EffectiveActionResetsStrikes()
    {
        var time=new ManualTime();var recovered=new List<int>();var logs=new List<string>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port,Log=logs.Add};
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//T=0 → action#1
        time.Advance(TimeSpan.FromMinutes(5));//wave did NOT return within X — quiet
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//T+5 min: evaluation on first line → effective, strikes=0
        Assert.Equal(0,wd.Strikes);
        Assert.DoesNotContain(logs,l=>l.Contains("evaluation=ineffective"));//series interrupted
    }
    private const string StopLine="WATCHDOG: 3 попытки без эффекта — вероятно, исключения портов Hyper-V; см. excludedportrange";
    [Fact] public void ThreeStrikesStopWatchdogAndNotify()
    {
        var time=new ManualTime();var recovered=new List<int>();var logs=new List<string>();var notifies=new List<string>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port,Log=logs.Add,Notify=notifies.Add};
        for(int cycle=0;cycle<3;cycle++)//3 ineffective cycles: action → wave within X → Feed after X → strike
        {
            if(cycle>0)time.Advance(TimeSpan.FromMinutes(7.1));//strike → next wave: ≥10 min from previous action
            for(int i=0;i<40;i++)wd.Feed(BindForbidden());//wave → action (cycle>0: cooldown expired)
            time.Advance(TimeSpan.FromMinutes(2));
            for(int i=0;i<40;i++)wd.Feed(BindForbidden());//wave within X → latch (+pendingAction at line 40)
            time.Advance(TimeSpan.FromMinutes(1.1));
            wd.Feed(BindForbidden());//lazy evaluation → strike (3rd → stop)
        }
        Assert.True(wd.Stopped);
        Assert.Contains(StopLine,notifies);//Notify called with stop-line
        Assert.Contains(StopLine,logs);//log contains stop-line
        Assert.Equal(3,recovered.Count);//exactly 3 actions
        time.Advance(TimeSpan.FromMinutes(6.5));//T+30 min
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//fourth wave — after stop
        Assert.Equal(3,recovered.Count);//no more actions
    }
    [Fact] public void StrikesResetAfterThirtyMinutesQuiet()
    {
        var time=new ManualTime();var recovered=new List<int>();var logs=new List<string>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port,Log=logs.Add};
        for(int cycle=0;cycle<2;cycle++)//2 ineffective cycles (as test 11, up to strike 2)
        {
            if(cycle>0)time.Advance(TimeSpan.FromMinutes(7.1));
            for(int i=0;i<40;i++)wd.Feed(BindForbidden());//action
            time.Advance(TimeSpan.FromMinutes(2));
            for(int i=0;i<40;i++)wd.Feed(BindForbidden());//wave within X → latch
            time.Advance(TimeSpan.FromMinutes(1.1));
            wd.Feed(BindForbidden());//strike
        }
        Assert.Equal(2,wd.Strikes);
        time.Advance(TimeSpan.FromMinutes(31));//31 min quiet — no action since lastFiredAt
        wd.Feed(BindForbidden());//→ strikes reset
        Assert.Equal(0,wd.Strikes);
        Assert.Contains(logs,l=>l=="WATCHDOG_STUCK_DIAL strikes=0 reason=30min-quiet");
    }
    [Fact] public void NotifyReconcileCompletedExecutesDeferredPending()
    {
        var time=new ManualTime();var recovered=new List<int>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port};
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//T=0 → action#1
        Assert.Single(recovered);
        time.Advance(TimeSpan.FromMinutes(9)+TimeSpan.FromSeconds(50));//T+9:50 — cooldown not expired yet
        for(int i=0;i<42;i++)wd.Feed(BindForbidden());//wave inside cooldown → pendingAction (42 lines: CountInWindow=42, wave alive)
        wd.NotifyReconcileCompleted();//reconcile completed BEFORE cooldown → guard e<Cooldown → no action
        Assert.Single(recovered);
        time.Advance(TimeSpan.FromSeconds(20));//T+10:10 — cooldown expired; wave marks 20 s old → CountInWindow=42
        wd.NotifyReconcileCompleted();//@833@: quiet log stream — deferred action runs on reconcile completion, NOT on new lines
        Assert.Equal(2,recovered.Count);//action#2
    }
    [Fact] public void VlessUpstreamFailureNeverFires()
    {
        var time=new ManualTime();var recovered=new List<int>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port};
        for(int round=0;round<3;round++)
        {
            for(int i=0;i<20;i++)wd.Feed("connection: open connection ... outbound/vless[vpn-user]: dial tcp 64.188.72.52:443: EOF");//upstream leg — other IP
            wd.Feed(BindForbidden(59627));//bind forbidden but other port
            wd.Feed($"dial tcp 127.0.0.1:{Port}: access forbidden by policy");//forbidden but no bind
            time.Advance(TimeSpan.FromMinutes(1));
        }
        Assert.Empty(recovered);//VLESS upstream failure never triggers recovery
        Assert.False(wd.Stopped);Assert.Equal(0,wd.Strikes);
    }
    [Fact] public void LogLineFormat()
    {
        var time=new ManualTime();var recovered=new List<int>();var logs=new List<string>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port,Log=logs.Add};
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());
        Assert.Contains(logs,l=>l=="WATCHDOG_STUCK_DIAL action=reconfigure count=40 window=60s strike=0/3");
    }
    // Task 3 wiring: интерфейс с default no-op — фейк БЕЗ watchdog не бросает;
    // RouterService до первого core.Line — watchdog ещё не создан.
    private sealed class NoWatchdogRouter : IRouterRuntime
    {
        public bool IsRunning => false;
        public bool VpnRunning => false;
        public bool TunActive => false;
        public int ListenPort => 0;
        public int LatencyPort => 0;
        public int HealthSourcePort => 0;
        public NetworkSnapshot? ActivePhysical => null;
        public Guid? ActiveProfileId => null;
        public long SessionRevision => 0;
        public Task EnsureRunningAsync(AppSettings settings, NetworkSnapshot physical, string reason, CancellationToken ct) => Task.CompletedTask;
        public Task EnsureStoppedAsync(CancellationToken ct) => Task.CompletedTask;
        public Task RefreshPhysicalAsync(AppSettings settings, NetworkSnapshot physical, string reason, CancellationToken ct) => Task.CompletedTask;
        public Task ApplyOpenVpnOverlayAsync(AppSettings settings, OpenVpnLink? link, CancellationToken ct) => Task.CompletedTask;
    }
    [Fact] public void NotifyWatchdogReconcileCompletedIsNullSafe()
    {
        IRouterRuntime fake=new NoWatchdogRouter();//default no-op интерфейса — вызов не бросает
        fake.NotifyWatchdogReconcileCompleted();
        using var router=new RouterService("unused",Path.Combine(Path.GetTempPath(),"stuckdial-nullsafe-"+Guid.NewGuid().ToString("N")));//до первого core.Line — watchdog не создан
        router.NotifyWatchdogReconcileCompleted();
    }
    [Fact] public void BackgroundOnlyStaysEffective()//fix 1: фон (<40/60с) НЕ лочит оценку — исцелённая волна не даёт ложный страйк
    {
        var time=new ManualTime();var recovered=new List<int>();var logs=new List<string>();var notifies=new List<string>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port,Log=logs.Add,Notify=notifies.Add};
        for(int cycle=0;cycle<3;cycle++)
        {
            if(cycle>0)time.Advance(TimeSpan.FromMinutes(7.1));//следующая волна: ≥10 мин от предыдущего действия (cooldown)
            for(int i=0;i<40;i++)wd.Feed(BindForbidden());//волна ≥40 → действие
            time.Advance(TimeSpan.FromSeconds(61));//хвост волны выпал из 60-секундного окна — окно пусто
            for(int i=0;i<36;i++){time.Advance(TimeSpan.FromSeconds(5));wd.Feed(BindForbidden());}//фон 12 строк/мин — 3 мин, заведомо <40/60с
            time.Advance(TimeSpan.FromSeconds(10));
            wd.Feed(BindForbidden());//e≥X (4:11 от действия) → ленивая оценка: результативно — окно ≤12<40, лочить нечего
            Assert.Equal(0,wd.Strikes);
        }
        Assert.Equal(3,recovered.Count);//лечение работает каждый цикл — 3 действия
        Assert.False(wd.Stopped);
        Assert.Empty(notifies);//ложная терминальная цепочка «3 попытки без эффекта» не запустилась
        Assert.DoesNotContain(logs,l=>l.Contains("evaluation=ineffective"));//ни одного ложного страйка
    }
    [Fact] public void BoundaryEqualityFiresExactlyOnTime()//fix 3: >= на всех трёх границах — X=3:00, Cooldown=10:00, StrikeReset=30:00
    {
        var time=new ManualTime();var recovered=new List<int>();var logs=new List<string>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port,Log=logs.Add};
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//T=0 → действие#1
        time.Advance(TimeSpan.FromMinutes(1));
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//волна-возврат: 40-я строка лочит (count=40≥40, e=1:00≤3:00)
        time.Advance(TimeSpan.FromMinutes(2));//ровно T+3:00 — граница EvaluationWindow
        wd.Feed(BindForbidden());//e=3:00>=X → страйк 1 (>=, не >)
        Assert.Equal(1,wd.Strikes);
        Assert.Contains(logs,l=>l=="WATCHDOG_STUCK_DIAL evaluation=ineffective strike=1/3");
        time.Advance(TimeSpan.FromMinutes(7));//ровно T+10:00 — граница Cooldown
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//step 7: 10:00<10:00 — ложь → действие#2 РОВНО на границе
        Assert.Equal(2,recovered.Count);
        time.Advance(TimeSpan.FromMinutes(2));
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//волна в пределах X от действия#2 → лочит (40-я строка)
        time.Advance(TimeSpan.FromMinutes(3));//ровно T+15:00 — e=3:00 от действия#2
        wd.Feed(BindForbidden());//>= → страйк 2
        Assert.Equal(2,wd.Strikes);
        Assert.Contains(logs,l=>l=="WATCHDOG_STUCK_DIAL evaluation=ineffective strike=2/3");
        time.Advance(TimeSpan.FromMinutes(25));//ровно +30:00 от lastFiredAt (действие#2 на T+10:00) — граница StrikeReset
        wd.Feed(BindForbidden());//elapsed=30:00>=30:00 → сброс страйков
        Assert.Equal(0,wd.Strikes);
        Assert.Contains(logs,l=>l=="WATCHDOG_STUCK_DIAL strikes=0 reason=30min-quiet");
        Assert.Equal(2,recovered.Count);//после сброса действий не было
    }
    [Fact] public void StrikeResetWinsOverStaleEvaluation()//carry-over M1: тихая пауза РЫВЁТ серию — stale-оценка не перезатирает сброс
    {
        var time=new ManualTime();var recovered=new List<int>();var logs=new List<string>();
        var wd=new StuckDialWatchdog(recovered.Add,time){GuardedPort=Port,Log=logs.Add};
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//T=0 → action#1
        Assert.Single(recovered);
        time.Advance(TimeSpan.FromMinutes(2));
        for(int i=0;i<40;i++)wd.Feed(BindForbidden());//вторая волна в пределах X → evaluationPending залочен
        time.Advance(TimeSpan.FromMinutes(31));//31 мин тишины после последнего действия
        wd.Feed(BindForbidden());//ленивый шаг: сброс 30 мин должен победить stale-оценку
        Assert.Equal(0,wd.Strikes);
        Assert.Contains(logs,l=>l=="WATCHDOG_STUCK_DIAL strikes=0 reason=30min-quiet");
        var reset=logs.FindIndex(l=>l=="WATCHDOG_STUCK_DIAL strikes=0 reason=30min-quiet");
        Assert.DoesNotContain(logs.Skip(reset+1),l=>l.Contains("evaluation=ineffective"));//после строки сброса — нет
    }
    [Fact] public void ForceMainRouterRestartEmitsStartAction()//final-review fix: planner emits StartMainRouter+WaitTunReady when forceMainRouterRestart
    {
        var desired=new DesiredRuntimeState{MainVpnEnabled=true,TunEnabled=true};
        var observed=new ObservedRuntimeState(
            MainRouterStatus:ObservedComponentState.RunningHealthy,
            ZapretStatus:ObservedComponentState.Stopped,
            OpenVpnStatus:ObservedComponentState.Stopped,
            TunReady:true,
            PhysicalNetwork:new NetworkSnapshot("Eth",1,"192.168.1.1","192.168.1.1",[]),
            PhysicalUsable:true);
        var plan=RuntimePlanner.CreatePlan(desired,observed,new AppSettings(),new Dictionary<ComponentId,int>(),forceMainRouterRestart:true);
        var starts=plan.Actions.Where(a=>a.Type==PlanActionType.StartMainRouter).ToList();
        var waits=plan.Actions.Where(a=>a.Type==PlanActionType.WaitTunReady).ToList();
        Assert.Single(starts);
        Assert.Equal(ComponentId.MainRouter,starts[0].TargetComponent);
        Assert.Single(waits);
        Assert.Equal(PlanActionType.StartMainRouter,waits[0].Prerequisite);
    }
}
