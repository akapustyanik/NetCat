using System.Net;
using System.Net.Sockets;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 26 — 5000 продуктовый фикс (HANDOFF-5000): watchdog media-stall +
// авто-nudge + UDP-relay retry + port-зонд. Симптом: панель Discord RTC
// висит на «5000 ms» (потолок «нет ответа») до ручного rejoin, каждые 10-30 мин.
// Цепочка: HNS runtime-резервации портов (moving target) → пикер Windows
// бьётся в WSAEACCES(10013) бёрстами → Go-side sing-box (ретраев нет) И
// NetCat-side UDP-relay bind → тихая смерть медиа-ассоциации → Discord RTC
// не делает re-ICE сам → 5000. Доказанная лестница nudge (§3.6):
// ✓ kill voice-процесса Discord (5000→124→59-60 БЕЗ rejoina), ✓ rejoin
// (ручной), ✗ рестарт sing-box, ✗ рестарт winws.
// Четыре части:
// C1 — ретрай last-resort bind(:0) на UDP-relay пути (PortStartup/SocketStartup:
//      50-итерационный цикл уже был (user-WIP), single-shot оставался fallback);
// C5 — классификация bind-отказа по SocketErrorCode (10013 AccessDenied — код,
//      НЕ локаль-текст; дизайн T25, Уточнения FIX-PLAN :502);
// C6 — port-map зонд на reconcile (N bind(:0) → PORT_PROBE-фаза — дешёвая
//      телеметрия для «других ПК»);
// C3 — MediaStallWatchdog: детект EACCES-волны (≥2 forbidden-строк/60с — все 5
//      эпизодов HANDOFF §4) + disruption (неожиданный exit ядра) → авто-nudge
//      (уведомление) через NudgeDelay тишины, Cooldown между nudge'ами, ленивая
//      оценка без таймеров (паттерн StuckDialWatchdog).
// Паттерны: StuckDialWatchdogTests (ManualTime/Forbid-строки) + ReviewFixesTask25Tests
// (координатор-фикстура на фейках Candidate9/12) + PortStartupTests.
public sealed class ReviewFixesTask26Tests
{
    private static Profile Profile(string name) => new() { Name = name, Protocol = "vless", Host = "example.test", Port = 443, OutboundJson = "{\"type\":\"vless\",\"server\":\"example.test\",\"server_port\":443,\"uuid\":\"11111111-1111-1111-1111-111111111111\"}" };

    private sealed class ManualTime : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public void Advance(TimeSpan elapsed) => ticks += elapsed.Ticks;
    }

    private const string BindForbidden = "listen udp 127.0.0.1:0: bind: An attempt was made to access a socket in a way forbidden by its access permissions.";
    private const string DialForbidden = "dial tcp 127.0.0.1:51440: bind: An attempt was made to access a socket in a way forbidden by its access permissions.";
    private const string ConnectForbidden = "outbound/socks[direct]: dial udp 127.0.0.1:52580: connect: An attempt was made to access a socket in a way forbidden by its access permissions.";

    // ===== C1 — ретрай UDP-relay bind (last-resort fallback) =====

    // 50-итерационный случайный цикл в BindLoopbackUdp уже есть (user-WIP);
    // оставшийся single-shot — fallback bind(:0): курсор пикера может сидеть
    // в HNS-резервации → WSAEACCES. Fallback ретраит (bounded), затем бросает
    // последний отказ.
    [Fact]
    public void BindLoopbackUdpFallbackRetriesAccessDeniedThenSucceeds()
    {
        int created = 0;
        using var result = PortStartup.BindLoopbackUdpFallbackCore(
            () => { created++; return new UdpClient(AddressFamily.InterNetwork); },
            (client, endpoint) =>
            {
                if (created <= 2) throw new SocketException((int)SocketError.AccessDenied);
                client.Client.Bind(endpoint);
            },
            attempts: 5);
        Assert.Equal(3, created);
        Assert.InRange(((IPEndPoint)result.Client.LocalEndPoint!).Port, 1, 65535);
    }

    [Fact]
    public void BindLoopbackUdpFallbackIsBoundedAndThrowsLastDenied()
    {
        int created = 0;
        var ex = Assert.Throws<SocketException>(() => PortStartup.BindLoopbackUdpFallbackCore(
            () => { created++; return new UdpClient(AddressFamily.InterNetwork); },
            (_, _) => throw new SocketException((int)SocketError.AccessDenied),
            attempts: 4));
        Assert.Equal(SocketError.AccessDenied, ex.SocketErrorCode);
        Assert.Equal(4, created);
    }

    // Характеризация реальных сокетов: все choosePort-кандидаты заняты →
    // 50 итераций исчерпаны → fallback bind(:0) возвращает рабочий клиент.
    [Fact]
    public void BindLoopbackUdpFallsBackWhenEveryChosenPortIsOccupied()
    {
        int occupiedPort = TestSockets.SafePort();
        using var blocker = new UdpClient(AddressFamily.InterNetwork);
        blocker.Client.ExclusiveAddressUse = true;
        blocker.Client.Bind(new IPEndPoint(IPAddress.Loopback, occupiedPort));
        using var client = PortStartup.BindLoopbackUdp(() => occupiedPort);
        var port = ((IPEndPoint)client.Client.LocalEndPoint!).Port;
        Assert.NotEqual(occupiedPort, port);
        Assert.InRange(port, 1, 65535);
    }

    // CreateLoopbackUdp (outgoing-сторона UDP-relay): fallback-путь
    // ретраит и AccessDenied на connect (эпизод #4: «connect forbidden»).
    [Fact]
    public void CreateLoopbackUdpFallbackRetriesDeniedConfigure()
    {
        int configured = 0;
        using var result = SocketStartup.CreateLoopbackUdpFallbackCore(
            () => new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)),
            _ => { if (++configured == 1) throw new SocketException((int)SocketError.AccessDenied); },
            attempts: 3);
        Assert.Equal(2, configured);
        Assert.InRange(((IPEndPoint)result.Client.LocalEndPoint!).Port, 1, 65535);
    }

    // ===== C5 — классификация bind-отказа по коду (не по тексту) =====

    [Fact]
    public void PortProbeClassifiesBindFailuresBySocketErrorCodeNotText()
    {
        Assert.Equal(SocketError.AccessDenied, new SocketException(10013).SocketErrorCode);
        Assert.Equal(PortBindOutcome.Denied, PortMapProbe.Classify(new SocketException(10013)));
        Assert.Equal(PortBindOutcome.InUse, PortMapProbe.Classify(new SocketException(10048)));
        Assert.Equal(PortBindOutcome.Error, PortMapProbe.Classify(new SocketException(10054)));
    }

    // ===== C6 — port-map зонд на reconcile =====

    [Fact]
    public void PortProbeMarksBadPhaseOnDeniedBurst()
    {
        var logs = new List<string>();
        var probe = new PortMapProbe { SamplesPerTransport = 4, Log = logs.Add };
        var result = probe.ProbeCore(() => PortBindOutcome.Denied, () => PortBindOutcome.Denied);
        Assert.Equal(PortProbePhase.Bad, result.Phase);
        Assert.Equal(8, result.Samples);
        Assert.Equal(8, result.Denied);
        Assert.Equal(PortProbePhase.Bad, probe.Phase);
        Assert.Contains(logs, l => l.Contains("PORT_PROBE phase=bad") && l.Contains("denied=8"));
    }

    [Fact]
    public void PortProbeStaysGoodWhenPickerHealthy()
    {
        var logs = new List<string>();
        var probe = new PortMapProbe { SamplesPerTransport = 4, Log = logs.Add };
        var healthy = probe.ProbeCore(() => PortBindOutcome.Ok, () => PortBindOutcome.Ok);
        Assert.Equal(PortProbePhase.Good, healthy.Phase);
        Assert.Equal(8, healthy.Ok);
        Assert.Contains(logs, l => l.Contains("PORT_PROBE phase=good"));
        // 1 denied из 8 (12.5% < 25%) — фоновый одиночный отказ ещё не bad-фаза.
        int udpCalls = 0;
        var mixed = probe.ProbeCore(() => ++udpCalls == 1 ? PortBindOutcome.Denied : PortBindOutcome.Ok, () => PortBindOutcome.Ok);
        Assert.Equal(PortProbePhase.Good, mixed.Phase);
        Assert.Equal(1, mixed.Denied);
    }

    // Проводка: каждая RECONCILE-генерация несёт PORT_PROBE-телеметрию.
    [Fact]
    public async Task CoordinatorReconcileEmitsPortProbeTelemetry()
    {
        var profile = Profile("A");
        var settings = new AppSettings { Profiles = [profile], MainProfileId = profile.Id, Tun = true };
        var logs = new List<string>();
        var coordinator = new RuntimeCoordinator(
            new Candidate9Tests.FakeDesiredProvider(new DesiredRuntimeState { MainVpnEnabled = true, TunEnabled = true, SelectedVpnProfileId = profile.Id }),
            new Candidate9Tests.FakeRouterRuntime(),
            new Candidate12Tests.Zapret(),
            new Candidate12Tests.OpenVpn())
        {
            GetSettings = () => settings,
            PhysicalNetworkProvider = new Candidate9Tests.FakePhysicalProvider(),
            TunnelInspector = new Candidate12Tests.Tunnel(),
            PortProbe = new PortMapProbe { UdpSampler = () => PortBindOutcome.Denied, TcpSampler = () => PortBindOutcome.Denied },
            Log = text => { lock (logs) logs.Add(text); },
        };
        try
        {
            await coordinator.ReconcileAsync(ReconcileReason.Startup);
            Assert.Contains(logs, l => l.Contains("PORT_PROBE phase=bad") && l.Contains("denied=16"));
            Assert.Equal(PortProbePhase.Bad, coordinator.PortProbe.Phase);
        }
        finally { coordinator.Dispose(); }
    }

    // ===== C3 — MediaStallWatchdog: детект + авто-nudge =====

    // Волна EACCES (≥2 forbidden-строк за 60с) → эпизод; nudge (уведомление)
    // через NudgeDelay тишины — окно на self-re-ICE Discord.
    [Fact]
    public void ForbiddenBurstOnlyNotifiesAfterQuiet()
    {
        var time = new ManualTime();
        var logs = new List<string>();
        int nudges = 0;
        var wd = new MediaStallWatchdog(time) { Notify = _ => nudges++, Log = logs.Add };
        wd.Observe(BindForbidden);
        wd.Observe(ConnectForbidden);
        Assert.Equal(0, wd.Nudges);// дедлайн ещё не истёк
        time.Advance(TimeSpan.FromSeconds(61));
        wd.Heartbeat();
        Assert.Equal(1, wd.Nudges);
        Assert.Equal(1, nudges);
        Assert.Contains(logs, l => l.Contains("MEDIA_STALL nudge=notify result=possible-interruption episode=1"));
    }

    // Cooldown (5 мин) гасит немедленный второй nudge; после истечения —
    // эпизод с прежним якорем стреляет (ленивая догоняющая оценка).
    [Fact]
    public void NudgeCooldownSuppressesImmediateSecondNudge()
    {
        var time = new ManualTime();
        var wd = new MediaStallWatchdog(time);
        wd.Observe(BindForbidden);
        wd.Observe(DialForbidden);
        time.Advance(TimeSpan.FromSeconds(61));
        wd.Heartbeat();
        Assert.Equal(1, wd.Nudges);// nudge #1 на t≈61s
        time.Advance(TimeSpan.FromSeconds(59));// t=120s — новая волна
        wd.Observe(BindForbidden);
        wd.Observe(DialForbidden);
        wd.Heartbeat();
        time.Advance(TimeSpan.FromSeconds(80));// t=200s — дедлайн истёк, но cooldown (до t≈361s)
        wd.Heartbeat();
        Assert.Equal(1, wd.Nudges);
        time.Advance(TimeSpan.FromSeconds(164));// t=364s — cooldown истёк
        wd.Heartbeat();
        Assert.Equal(2, wd.Nudges);
    }

    // Явный disruption (неожиданный exit ядра / TUN-rebind) без волны логов —
    // медиа умирает вместе с туннелем; nudge планируется по тишине.
    [Fact]
    public void CoreExitDisruptionAloneSchedulesNudge()
    {
        var time = new ManualTime();
        var logs = new List<string>();
        var wd = new MediaStallWatchdog(time) { Log = logs.Add };
        wd.RecordDisruption("core-exit");
        Assert.Contains(logs, l => l.Contains("MEDIA_STALL disruption=core-exit nudgePlanned=true"));
        Assert.Equal(0, wd.Nudges);
        time.Advance(TimeSpan.FromSeconds(61));
        wd.Heartbeat();
        Assert.Equal(1, wd.Nudges);
    }

    // Фоновые одиночки (1 строка / 90с — никогда ≥2 в окне) не дают nudge;
    // пара с интервалом 59с — даёт (граница окна).
    [Fact]
    public void SporadicBackgroundLinesNeverNudgeButClosePairsDo()
    {
        var time = new ManualTime();
        var wd = new MediaStallWatchdog(time);
        for (int i = 0; i < 12; i++)
        {
            wd.Observe(BindForbidden);
            time.Advance(TimeSpan.FromSeconds(90));
        }
        time.Advance(TimeSpan.FromSeconds(120));
        wd.Heartbeat();
        Assert.Equal(0, wd.Nudges);

        var paired = new ManualTime();
        var wd2 = new MediaStallWatchdog(paired);
        wd2.Observe(BindForbidden);
        paired.Advance(TimeSpan.FromSeconds(59));
        wd2.Observe(DialForbidden);// пара в окне 60с
        paired.Advance(TimeSpan.FromSeconds(61));
        wd2.Heartbeat();
        Assert.Equal(1, wd2.Nudges);
    }

    [Fact]
    public void CoreFailureCannotReportKillingDiscord()
    {
        var time = new ManualTime();
        var logs = new List<string>();
        var wd = new MediaStallWatchdog(time) { Log = logs.Add, Notify = logs.Add };
        wd.RecordDisruption("core-exit");
        time.Advance(TimeSpan.FromSeconds(61));
        wd.Heartbeat();
        Assert.Contains(MediaStallWatchdog.NotifyLine, logs);
        Assert.DoesNotContain(logs, line => line.Contains("kill"));
    }

    [Fact]
    public void IsForbiddenMatchesBindAndConnectVariants()
    {
        Assert.True(MediaStallWatchdog.IsForbidden(BindForbidden));   // «listen udp … bind forbidden»
        Assert.True(MediaStallWatchdog.IsForbidden(DialForbidden));   // «dial tcp … bind forbidden»
        Assert.True(MediaStallWatchdog.IsForbidden(ConnectForbidden));// «dial udp … connect forbidden»
        Assert.False(MediaStallWatchdog.IsForbidden("dial tcp 127.0.0.1:51440: bind: allowed"));// нет forbidden
        Assert.False(MediaStallWatchdog.IsForbidden("lookup example.com: i/o timeout"));// нет bind/connect
        Assert.False(MediaStallWatchdog.IsForbidden("RECONCILE gen=3 trigger=UserChangedSettings complete"));// фон
    }
}
