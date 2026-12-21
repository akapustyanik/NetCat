using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 25 — TUN-bind 10013: быстрый ретрай + gvisor-fallback по счётчику.
// Находка: sing-box при рестарте биндит TUN-стек → изредка WSAEACCES 10013 →
// FATAL → процесс выходит за ~8 с → NetCat ждёт tun-ready-timeout (~14.5 с)
// после уже мёртвого процесса → ~21 с на цикл, до ~70 с деградации (3 цикла).
// Две НЕЗАВИСИМЫЕ части:
// (1) Быстрый ретрай — триггер на process exit (MAIN_CORE_EXIT
//     unexpected=true), НЕ на тексте tun-ready-timeout и НЕ на Go-строке
//     «forbidden» (locale/версия-зависимы). Классификатор = exit code +
//     длительность жизни процесса (<N с), НЕ парсинг текста. Bounded = 3
//     попытки + jitter, затем существующий backoff (иначе restart-storm
//     поверх OpenVpnRetryController + watchdog).
// (2) gvisor-fallback по СЧЁТЧИКУ — «TUN не поднялся N раз подряд → следующая
//     попытка stack: gvisor». Счётчик, НЕ текстовый классификатор. FALLBACK,
//     не дефолт; гистерезис — остаться на gvisor до перезапуска или N минут;
//     переключение стека — явно в лог; дефолт (mixed) НЕ меняется.
// Паттерны: Candidate12Tests (Fixture/фейки/TestClock) + ReviewFixesTask12/16Tests.
public sealed class ReviewFixesTask25Tests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "NetCat-ReviewTask25-" + Guid.NewGuid().ToString("N"));
    public ReviewFixesTask25Tests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch { } }
    private SettingsStore Store => new(root);
    private static Profile Profile(string name) => new() { Name = name, Protocol = "vless", Host = "example.test", Port = 443, OutboundJson = "{\"type\":\"vless\",\"server\":\"example.test\",\"server_port\":443,\"uuid\":\"11111111-1111-1111-1111-111111111111\"}" };

    // (1) Главный тест T25-1: ретрай-триггер на process-exit. Фейковый exit
    // (bind 10013 → FATAL) отменяет tun-ожидание БЕЗ ожидания tun-ready-timeout
    // (60 с в фикстуре): классификатор = exit code + lifetime → быстрый ретрай
    // (jitter 250 мс → «RETRY in=0s», а не backoff 1 ч); второй запуск — TUN
    // готов → сходимость. Цикл сжимается ~21 с → ~8 с (здесь — 0 с ожидания).
    [Fact]
    public async Task ProcessExitDuringTunWaitRetriesImmediatelyWithoutWaitingForTimeout()
    {
        using var f = new Fixture(Store, healthyFromWait: 2);
        f.Tunnel.ShouldCrashOnWait = wait => wait == 1;
        var startedAt = f.Clock.UtcNow;
        var pass = f.Reconcile(ReconcileReason.Startup);
        await WaitUntilAsync(() => f.Tunnel.Waits >= 1, "вход в WaitTunReady");
        await pass;

        await AdvancePastPendingDelay(f.Clock);
        await WaitUntilAsync(() => f.Router.Starts >= 2, "немедленный ретрай (второй запуск)");
        await WaitUntilAsync(() => f.Coordinator.CurrentConvergenceState.DesiredSatisfied, "сходимость после ретрая");

        Assert.Contains(f.Logs, l => l.Contains("result=process-exit code=1"));
        Assert.Contains(f.Logs, l => l.Contains("RETRY in=0s"));
        Assert.DoesNotContain(f.Logs, l => l.Contains("RETRY in=3600s"));
        Assert.True(f.Clock.UtcNow - startedAt < TimeSpan.FromSeconds(60));
        Assert.Equal(2, f.Router.Starts);
        Assert.Equal(0, f.Coordinator.GetFailureCount(ComponentId.Tun));
    }

    // (2) Bounded быстрой ретрай-петли: 3 быстрые попытки (отказы 1-3 → jitter,
    // «RETRY in=0s»), отказ 4 → существующий backoff (1 ч). Restart-storm
    // поверх backoff/OpenVpnRetryController невозможен.
    [Fact]
    public async Task FastRetriesAreBoundedThenExistingBackoffResumes()
    {
        using var f = new Fixture(Store, healthyFromWait: int.MaxValue);
        f.Tunnel.ShouldCrashOnWait = _ => true;
        var pass = f.Reconcile(ReconcileReason.Startup);
        await WaitUntilAsync(() => f.Tunnel.Waits >= 1, "первое ожидание");
        await pass;

        for (int i = 0; i < 3; i++) await AdvancePastPendingDelay(f.Clock);
        await WaitUntilAsync(() => f.Coordinator.GetFailureCount(ComponentId.Tun) >= 4, "4-й отказ");

        Assert.Equal(4, f.Router.Starts);
        Assert.Equal(3, f.Logs.Count(l => l.Contains("RETRY in=0s")));
        Assert.Equal(1, f.Logs.Count(l => l.Contains("RETRY in=3600s")));
        Assert.True(f.Coordinator.MainRouterRetryPending);
    }

    // (3) Характеризация: триггер — exit, НЕ timeout. Процесс жив, TUN не
    // поднимается → tun-ready-timeout → существующий backoff (не быстрый
    // ретрай): «result=failed», а не «result=process-exit».
    [Fact]
    public async Task TunReadyTimeoutWithoutExitKeepsExistingBackoff()
    {
        using var f = new Fixture(Store, healthyFromWait: int.MaxValue);
        var pass = f.Reconcile(ReconcileReason.Startup);
        await WaitUntilAsync(() => f.Tunnel.Waits >= 1, "вход в ожидание");
        f.Clock.Advance(TimeSpan.FromSeconds(61));
        await pass;

        Assert.Contains(f.Logs, l => l.Contains("ACTION WaitTunReady result=failed"));
        Assert.DoesNotContain(f.Logs, l => l.Contains("result=process-exit"));
        Assert.Contains(f.Logs, l => l.Contains("RETRY in=3600s"));
        Assert.DoesNotContain(f.Logs, l => l.Contains("RETRY in=0s"));
        Assert.Equal(1, f.Router.Starts);
        Assert.Equal(1, f.Coordinator.GetFailureCount(ComponentId.Tun));
    }

    // (4) Главный тест T25-2: счётчик TUN-failed — N=2 подряд → следующая
    // конфигурация содержит stack: gvisor (третий запуск). Переключение явно
    // в логе (TUN_STACK). Успех на gvisor не отбрасывает назад (гистерезис).
    [Fact]
    public async Task ConsecutiveTunFailuresSwitchNextAttemptToGvisor()
    {
        using var f = new Fixture(Store, healthyFromWait: 3);
        f.Tunnel.ShouldCrashOnWait = wait => wait <= 2;
        var pass = f.Reconcile(ReconcileReason.Startup);
        await WaitUntilAsync(() => f.Tunnel.Waits >= 1, "ожидание 1");
        await pass;

        await AdvancePastPendingDelay(f.Clock);
        await WaitUntilAsync(() => f.Tunnel.Waits >= 2, "ожидание 2");
        await WaitUntilAsync(() => f.Coordinator.GetFailureCount(ComponentId.Tun) >= 2, "2-й отказ");
        await AdvancePastPendingDelay(f.Clock);
        await WaitUntilAsync(() => f.Router.Starts >= 3, "третий запуск (gvisor)");
        await WaitUntilAsync(() => f.Coordinator.CurrentConvergenceState.DesiredSatisfied, "сходимость на gvisor");

        Assert.Null(f.Router.StacksAtStart[0]);
        Assert.Null(f.Router.StacksAtStart[1]);
        Assert.Equal("gvisor", f.Router.StacksAtStart[2]);
        Assert.Contains(f.Logs, l => l.Contains("TUN_STACK old=mixed new=gvisor"));
        Assert.True(f.Coordinator.TunStackFallback.UseGvisor(f.Clock.UtcNow));
    }

    // (5) Гистерезис (unit, TunStackFallback — NetworkRecovery.cs): порог N=2;
    // успех сбрасывает счётчик, но НЕ снимает gvisor; истечение окна (10 мин)
    // освобождает до mixed; Reset (граница перезапуска) — полное освобождение.
    // Переключение логируется ровно один раз (без прыжков туда-обратно).
    [Fact]
    public void GvisorHysteresisKeepsStackWithoutFlipFlop()
    {
        var fallback = new TunStackFallback();
        var logs = new List<string>();
        fallback.Log = logs.Add;
        var t0 = DateTimeOffset.UtcNow;

        fallback.RecordFailure(t0);
        Assert.False(fallback.UseGvisor(t0));
        fallback.RecordFailure(t0);
        Assert.True(fallback.UseGvisor(t0));
        fallback.RecordSuccess(t0.AddSeconds(5));
        Assert.True(fallback.UseGvisor(t0.AddSeconds(5)));
        fallback.RecordFailure(t0.AddMinutes(1));
        fallback.RecordFailure(t0.AddMinutes(1));
        Assert.True(fallback.UseGvisor(t0.AddMinutes(1)));
        Assert.Single(logs, l => l.Contains("TUN_STACK"));
        fallback.RecordFailure(t0.AddMinutes(20));
        Assert.False(fallback.UseGvisor(t0.AddMinutes(20)));
        Assert.Contains(logs, l => l.Contains("old=gvisor new=mixed"));

        fallback.RecordFailure(t0.AddMinutes(21));
        fallback.RecordFailure(t0.AddMinutes(21));
        Assert.True(fallback.UseGvisor(t0.AddMinutes(21)));
        fallback.Reset(t0.AddMinutes(21));
        Assert.False(fallback.UseGvisor(t0.AddMinutes(21)));
    }

    // (6) Config-string тест (SingBoxConfig.cs:255): дефолт mixed НЕ изменён;
    // tunStack: "gvisor" → stack gvisor в tun-inbound (fallback-опция).
    [Fact]
    public void TunInboundStackIsMixedByDefaultAndGvisorWhenRequested()
    {
        var physical = new NetworkSnapshot("Ethernet", 5, "192.168.1.1", "192.168.1.50", []);
        var settings = new AppSettings { Tun = true };

        static string Stack(JsonObject config) => config["inbounds"]!.AsArray()
            .Single(n => n?["type"]?.ToString() == "tun")!["stack"]!.ToString();

        Assert.Equal("mixed", Stack(SingBoxConfig.Build(settings, physical, null, null, true)));
        Assert.Equal("gvisor", Stack(SingBoxConfig.Build(settings, physical, null, null, true, tunStack: "gvisor")));
    }

    // (7) Fingerprint включает stack: переключение на gvisor меняет целевой
    // fingerprint → EnsureRunningAsync не пропускает рестарт по совпадению.
    [Fact]
    public void ConfigFingerprintIncludesTunStackSoGvisorSwitchRestarts()
    {
        var physical = new NetworkSnapshot("Ethernet", 5, "192.168.1.1", "192.168.1.50", []);
        var profile = Profile("A");
        var settings = new AppSettings { Profiles = [profile], MainProfileId = profile.Id, Tun = true };

        var mixed = RouterService.ComputeConfigFingerprint(settings, physical, profile, null);
        var gvisor = RouterService.ComputeConfigFingerprint(settings, physical, profile, null, "gvisor");

        Assert.NotEqual(mixed, gvisor);
    }

    // Маршрутизатор с событием process-exit и захватом stack на каждом
    // EnsureRunningAsync (что RouterService использовал бы для конфига).
    private sealed class ExitAwareRouter : IRouterRuntime
    {
        public bool IsRunning { get; set; }
        public bool VpnRunning => IsRunning;
        public bool TunActive { get; set; }
        public int ListenPort => 1080;
        public int LatencyPort => 1081;
        public int HealthSourcePort => 0;
        public NetworkSnapshot? ActivePhysical { get; set; }
        public Guid? ActiveProfileId { get; set; }
        public long SessionRevision { get; private set; }
        public int Starts { get; private set; }
        public event Action<int>? MainCoreExited;
        // DIM-свойство IRouterRuntime; фейк хранит значение и фиксирует его
        // на каждом старте (TunStackOverride на момент EnsureRunningAsync).
        public string? TunStackOverride { get; set; }
        public List<string?> StacksAtStart { get; } = [];
        public Task EnsureRunningAsync(AppSettings s, NetworkSnapshot physical, string reason, CancellationToken ct)
        {
            Starts++; SessionRevision++;
            StacksAtStart.Add(TunStackOverride);
            IsRunning = true; TunActive = s.Tun; ActiveProfileId = s.MainProfileId; ActivePhysical = physical;
            return Task.CompletedTask;
        }
        public Task EnsureStoppedAsync(CancellationToken ct) { IsRunning = false; TunActive = false; return Task.CompletedTask; }
        public Task RefreshPhysicalAsync(AppSettings s, NetworkSnapshot physical, string reason, CancellationToken ct) => Task.CompletedTask;
        public Task ApplyOpenVpnOverlayAsync(AppSettings s, OpenVpnLink? link, CancellationToken ct) => Task.CompletedTask;
        // Симуляция MAIN_CORE_EXIT unexpected=true (bind 10013 → FATAL).
        public void Crash(int code = 1) { IsRunning = false; TunActive = false; MainCoreExited?.Invoke(code); }
    }

    // Инспектор, уважающий отмену: опрос по часам/дедлайну/отмене — форма как
    // у TunnelInspection.WaitForTunReadyAsync. Краш на входе ожидания
    // симулирует FATAL sing-box'а ~8 с после Starting.
    private sealed class CancellableTunnelInspector(SignalClock clock) : ITunnelHealthInspector
    {
        public ExitAwareRouter? Router { get; set; }
        public int Waits { get; private set; }
        public int HealthyFromWait = int.MaxValue;
        public Func<int, bool>? ShouldCrashOnWait;
        public Task<RouterHealth> InspectAsync(bool running, int port, bool tun, CancellationToken ct) =>
            Task.FromResult(new RouterHealth(running, true, true, Waits >= HealthyFromWait, 9,
                StructuralStatus: Waits >= HealthyFromWait ? TunStructuralStatus.Healthy : TunStructuralStatus.StructuralFailure));
        public async Task<RouterHealth> WaitForTunReadyAsync(Func<bool> isRunning, Func<int> getPort, bool tun, TimeSpan timeout, CancellationToken ct)
        {
            var wait = ++Waits;
            if (ShouldCrashOnWait?.Invoke(wait) == true) Router?.Crash();
            var deadline = clock.UtcNow + timeout;
            RouterHealth last = new(isRunning(), false, false, false, 0);
            while (!ct.IsCancellationRequested)
            {
                last = await InspectAsync(isRunning(), getPort(), tun, ct);
                if (last.StructuralStatus == TunStructuralStatus.Healthy) return last;
                if (clock.UtcNow >= deadline) break;
                await clock.Delay(TimeSpan.FromMilliseconds(300), ct);
            }
            ct.ThrowIfCancellationRequested();
            return last;
        }
    }

    // Часы с ручным временем и доступом к текущему delay (расширение паттерна
    // Candidate12Tests.TestClock — для.multi-pass-тестов нужен хендл каждого delay).
    private sealed class SignalClock : IClock
    {
        private readonly object gate = new();
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        private (DateTimeOffset Due, TaskCompletionSource<bool> Source)? pending;
        public DateTimeOffset UtcNow { get { lock (gate) return now; } }
        public Task Delay(TimeSpan duration, CancellationToken ct)
        {
            lock (gate)
            {
                var source = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = (now + duration, source);
                ct.Register(() => source.TrySetResult(true));
                return source.Task;
            }
        }
        public void Advance(TimeSpan duration)
        {
            TaskCompletionSource<bool>? due = null;
            lock (gate)
            {
                now += duration;
                if (pending is { } wait && wait.Due <= now) { due = wait.Source; pending = null; }
            }
            due?.TrySetResult(true);
        }
        public Task? PendingDelay { get { lock (gate) return pending?.Source.Task; } }
    }

    private sealed class Fixture : IDisposable
    {
        public ExitAwareRouter Router { get; }
        public SignalClock Clock { get; } = new();
        public CancellableTunnelInspector Tunnel { get; }
        public Candidate9Tests.FakeDesiredProvider Desired { get; }
        public Candidate9Tests.FakePhysicalProvider Physical { get; } = new();
        public RuntimeConfigurationRepository Repo { get; }
        public RuntimeCoordinator Coordinator { get; }
        public List<string> Logs { get; } = [];

        public Fixture(SettingsStore store, int healthyFromWait)
        {
            Router = new ExitAwareRouter();
            Tunnel = new CancellableTunnelInspector(Clock) { Router = Router, HealthyFromWait = healthyFromWait };
            var profile = Profile("A");
            Repo = new RuntimeConfigurationRepository(new AppSettings { Profiles = [profile], MainProfileId = profile.Id, Tun = true }, store);
            Desired = new Candidate9Tests.FakeDesiredProvider(new DesiredRuntimeState { MainVpnEnabled = true, TunEnabled = true, SelectedVpnProfileId = profile.Id });
            Coordinator = new RuntimeCoordinator(Desired, Router, new Candidate12Tests.Zapret(), new Candidate12Tests.OpenVpn())
            {
                GetSettings = () => Repo.CurrentSettings,
                PhysicalNetworkProvider = Physical,
                TunnelInspector = Tunnel,
                Clock = Clock,
                Log = text => { lock (Logs) Logs.Add(text); },
                BackoffIntervals = [TimeSpan.FromHours(1)],
                TunReadyTimeout = TimeSpan.FromSeconds(60),
                FastRetryJitter = () => TimeSpan.FromMilliseconds(250),
            };
        }
        public Task Reconcile(ReconcileReason reason = ReconcileReason.UserChangedSettings) => Coordinator.ReconcileAsync(reason);
        public void Dispose() => Coordinator.Dispose();
    }

    // Ждать регистрации следующего delay циклом и продвинуть часы — ретрай
    // происходит без реального ожидания (паттерн TestClock.Advance).
    private static async Task AdvancePastPendingDelay(SignalClock clock)
    {
        Task? pending = null;
        for (int i = 0; i < 300 && pending is null; i++)
        {
            pending = clock.PendingDelay;
            if (pending is null) await Task.Delay(10);
        }
        Assert.NotNull(pending);
        clock.Advance(TimeSpan.FromSeconds(1));
        await pending!.WaitAsync(TimeSpan.FromSeconds(3));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        for (int i = 0; i < 300; i++)
        {
            if (condition()) return;
            await Task.Delay(10);
        }
        Assert.Fail("Таймаут ожидания: " + what);
    }
}