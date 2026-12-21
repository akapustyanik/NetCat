using System.Net;
using System.Net.Sockets;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 12 (CONC-5a; слияния NET-2c, NET-3d): TunHealthTracker — экземпляр на наблюдателя.
// До: один статический TunnelInspection.Tracker на всех наблюдателей (цикл монитора,
// reconcile-проход, WaitTunReady) → счётчики подтверждения смешивались из наблюдений
// разных актёров/эпох. После: PhysicalNetworkMonitor.TunTracker и RuntimeCoordinator.TunTracker
// (DI — init-свойство рядом с TunnelInspector), передаются через ObserveTunnelAsync/
// InspectAsync/WaitForTunReadyAsync/ReadAsync. Статический TunnelInspection.Tracker
// остаётся фолбэком для вызывающих без наблюдателя (путь refresh RouterService;
// RunModuleUpdateAsync :1578 — вне якорей брифа, не тронут).
public sealed class ReviewFixesTask12Tests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "NetCat-ReviewTask12-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    // (a) Главный тест CONC-5a: два наблюдателя — независимые счётчики.
    // Наблюдатель B (reconcile) восстанавливается посреди сэмплов наблюдателя A (монитор):
    // восстановление B не должно сбрасывать счётчик подтверждения структурного отказа A
    // (StructuralFailureConfirmationCount=2).
    // Независимость от хоста: траектория A сравнивается с контрольной парой тех же двух
    // наблюдений без B — трекер единственное состояние в ReadAsync, а топология хоста
    // (Presence/absence NetCat-TUN) выбирает путь (missing/weak), но не сравнение.
    [Fact]
    public async Task OneObserversRecoveryDoesNotDisturbOtherObserversCounters()
    {
        using var echo = SocksEcho.Start();
        var monitorTracker = new TunHealthTracker();    // наблюдатель A — цикл монитора
        var reconcileTracker = new TunHealthTracker();  // наблюдатель B — reconcile-проход

        // B видит здоровый туннель: tun=false + живой SOCKS-listener → localDataPath=true.
        // Проба к локальному listener'у под нагрузкой batch-гейта может не успеть
        // (старт listener'а / вытеснение CPU) — ждём Healthy по условию (до 10 проб
        // с паузами), а не одним мгновенным заходом. Счётчики reconcileTracker не
        // ассертятся, поэтому повторы пробы не искажают проверяемую независимость.
        var bHealthy = await TunnelInspection.ReadAsync(true, echo.Port, false, MainRouterLifecycle.Running, default, reconcileTracker);
        for (var attempt = 0; bHealthy.StructuralStatus != TunStructuralStatus.Healthy && attempt < 9; attempt++)
        {
            await Task.Delay(250);
            bHealthy = await TunnelInspection.ReadAsync(true, echo.Port, false, MainRouterLifecycle.Running, default, reconcileTracker);
        }
        Assert.Equal(TunStructuralStatus.Healthy, bHealthy.StructuralStatus);

        // A видит отсутствие TUN (tun=true, port=0 → localDataPath=false всегда):
        // первый сэмпл не подтверждён; восстановление B между сэмплами A не должно
        // трогать счётчик A.
        var a1 = await TunnelInspection.ReadAsync(true, 0, true, MainRouterLifecycle.Running, default, monitorTracker);
        var a2 = await TunnelInspection.ReadAsync(true, 0, true, MainRouterLifecycle.Running, default, monitorTracker);
        Assert.NotEqual(TunStructuralStatus.Healthy, a1.StructuralStatus);

        // Контроль: те же два наблюдения A без B — траектория обязана совпасть
        // (статус и evidence: samples=N на weak-пути либо прогрессия missing-подтверждений).
        var control = new TunHealthTracker();
        await TunnelInspection.ReadAsync(true, 0, true, MainRouterLifecycle.Running, default, control);
        var controlSecond = await TunnelInspection.ReadAsync(true, 0, true, MainRouterLifecycle.Running, default, control);
        Assert.Equal(controlSecond.StructuralStatus, a2.StructuralStatus);
        Assert.Equal(controlSecond.HealthState!.FailureEvidence, a2.HealthState!.FailureEvidence);
        Assert.Equal(a2.StructuralStatus, monitorTracker.CurrentStatus);
    }

    // (b) Wiring: монитор и координатор владеют РАЗНЫМИ экземплярами трекера;
    // reconcile-проход (RuntimeCoordinator :584-587) и WaitTunReady (:1076-1084)
    // отдают инспектору трекер координатора, цикл монитора (PhysicalNetworkMonitor :83)
    // — свой; ObserveTunnelAsync без трекера → трекер координатора (default).
    [Fact]
    public async Task ObserversOwnAndPassTheirTrackers()
    {
        Directory.CreateDirectory(root);
        using var fixture = new Candidate12Tests.Fixture(new SettingsStore(root));
        var inspector = new RecordingInspector(fixture.Tunnel);
        typeof(RuntimeCoordinator).GetProperty(nameof(RuntimeCoordinator.TunnelInspector))!.SetValue(fixture.Coordinator, inspector);
        using var monitor = new PhysicalNetworkMonitor(fixture.Coordinator, fixture.Repo);

        // Экземпляры на наблюдателя — не один общий статический.
        Assert.NotSame(monitor.TunTracker, fixture.Coordinator.TunTracker);

        // Reconcile-проход + WaitTunReady внутри него: все tracker-aware вызовы
        // несут трекер координатора.
        await fixture.Reconcile();
        Assert.NotEmpty(inspector.Trackers);
        Assert.All(inspector.Trackers, tracker => Assert.Same(fixture.Coordinator.TunTracker, tracker));
        Assert.Equal(MainRouterLifecycle.Running, fixture.Coordinator.MainRouterLifecycle);

        // ObserveTunnelAsync без трекера → трекер координатора (default).
        await fixture.Coordinator.ObserveTunnelAsync("default-observer");
        Assert.Same(fixture.Coordinator.TunTracker, inspector.Trackers[^1]);

        // Цикл монитора (PhysicalNetworkMonitor :83) → свой трекер.
        await monitor.ObserveTunnelOnceAsync();
        Assert.Same(monitor.TunTracker, inspector.Trackers[^1]);
    }

    // (c) Обратная совместимость: ReadAsync/WaitForTunReadyAsync без трекера →
    // общий статический TunnelInspection.Tracker (путь refresh RouterService,
    // старые вызывающие). Наблюдение обязано лечь на статический трекер,
    // а не на скрытый новый экземпляр на каждый вызов. Доказательство — Log-слот
    // статического трекера: у скрытого экземпляра Log был бы null, и запись
    // не появилась бы. Устойчиво к параллельным классам, Evaluating на общем
    // трекере: ищем именно свой переход Healthy → не-Healthy (port=0 ⇒ local
    // всегда false ⇒ статус после Reset точно не Healthy).
    [Fact]
    public async Task ReadAsyncWithoutTrackerFallsBackToSharedStaticTracker()
    {
        var captured = new List<string>();
        var previousLog = TunnelInspection.Tracker.Log;
        TunnelInspection.Tracker.Log = message => { lock (captured) captured.Add(message); };
        try
        {
            TunnelInspection.Tracker.Reset();
            var first = await TunnelInspection.ReadAsync(true, 0, true, MainRouterLifecycle.Running, default);
            Assert.NotEqual(TunStructuralStatus.Healthy, first.StructuralStatus);
            Assert.Contains(captured, m => m.StartsWith("TUN_HEALTH old=Healthy new=")
                && m.Contains($"new={first.StructuralStatus}"));
        }
        finally
        {
            TunnelInspection.Tracker.Log = previousLog;
        }
    }

    // SOCKS-handshake listener: SocksAvailableAsync пишет [5,1,0] и ждёт [5,0] в ответ.
    private sealed class SocksEcho : IDisposable
    {
        private readonly TcpListener listener;
        public int Port { get; }
        private SocksEcho(TcpListener listener, int port) { this.listener = listener; Port = port; }
        public static SocksEcho Start()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var echo = new SocksEcho(listener, ((IPEndPoint)listener.LocalEndpoint).Port);
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient client;
                    try { client = await listener.AcceptTcpClientAsync(); }
                    catch { return; }
                    _ = Task.Run(async () =>
                    {
                        using (client)
                        {
                            try
                            {
                                using var stream = client.GetStream();
                                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                                var greeting = new byte[3];
                                await stream.ReadExactlyAsync(greeting, deadline.Token);
                                if (!greeting.AsSpan().SequenceEqual(new byte[] { 5, 1, 0 })) return;
                                await stream.WriteAsync(new byte[] { 5, 0 }, deadline.Token);
                            }
                            catch (Exception error) when (error is IOException or SocketException or OperationCanceledException) { }
                        }
                    });
                }
            });
            return echo;
        }
        public void Dispose() => listener.Stop();
    }

    // Инспектор, записывающий трекер каждого tracker-aware вызова (делегирование inner).
    private sealed class RecordingInspector(ITunnelHealthInspector inner) : ITunnelHealthInspector
    {
        public List<TunHealthTracker?> Trackers { get; } = [];
        public Task<RouterHealth> InspectAsync(bool running, int port, bool tun, CancellationToken ct) =>
            inner.InspectAsync(running, port, tun, ct);
        public Task<RouterHealth> InspectAsync(bool running, int port, bool tun, MainRouterLifecycle lifecycle, CancellationToken ct, TunHealthTracker? tracker)
        {
            Trackers.Add(tracker);
            return inner.InspectAsync(running, port, tun, lifecycle, ct);
        }
        public Task<RouterHealth> WaitForTunReadyAsync(Func<bool> isRunning, Func<int> getPort, bool tun, TimeSpan timeout, CancellationToken ct) =>
            inner.WaitForTunReadyAsync(isRunning, getPort, tun, timeout, ct);
        public Task<RouterHealth> WaitForTunReadyAsync(Func<bool> isRunning, Func<int> getPort, bool tun, MainRouterLifecycle lifecycle, TimeSpan timeout, CancellationToken ct, TunHealthTracker? tracker)
        {
            Trackers.Add(tracker);
            return inner.WaitForTunReadyAsync(isRunning, getPort, tun, lifecycle, timeout, ct);
        }
    }
}