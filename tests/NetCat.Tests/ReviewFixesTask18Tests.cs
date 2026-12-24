using System.Net;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 18 — NET-6a + NET-6b + carry T8-minor(3).
// NET-6a: TelegramWsSecret перегенерировался на каждом старте (settings —
// десериализованная копия, мутация не переживает вызов): сохранённая пользователем
// ссылка tg://proxy ломалась после рестарта NetCat. Теперь секрет персистится в файл
// runtime-папки (ACL — ProtectDirectory); в логи и settings store не попадает.
// NET-6b: таймаут общего бюджета в finally отбрасывал `return best` — при auto-select
// терялись уже собранные результаты кандидатов и найденная стратегия (копирование
// обратно в MainViewModel.TestZapretAsync не выполнялось). Теперь таймаут срабатывает,
// только если best не найден.
// T8-minor(3)/CONC-2a(б): check-then-act в StartAsync (`if (Running) return;` →
// CreateNew-файлы) и отложенный старт после Stop — сериализуются гейтом.
// Паттерны: ReviewFixesTask4/8/10/11/17Tests + TelegramConnectionReadinessTests +
// Build05Tests.FakeZapret (StartInternal/CreateTestClient-оверлоады) +
// Candidate32RecoveryTests (гейт через reflection).
[Collection("Candidate18 native resources")]
public sealed class ReviewFixesTask18Tests
{
    private static string SecretFile(string runtime) => Path.Combine(runtime, "telegram-secret.txt");

    private static string SecretFromLink(string link)
    {
        const string marker = "secret=dd";
        int index = link.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(index >= 0, "Ссылка прокси содержит секрет: " + link);
        return link[(index + marker.Length)..];
    }

    // (NET-6a) Рестарт с пустым секретом: сгенерированный секрет переживает его —
    // лежит в файле runtime-папки и восстанавливается следующим сервисом.
    [Fact]
    public async Task TelegramSecretSurvivesRestartWhenSettingsCarryNoSecret()
    {
        var root = RoutingTests.TestArtifacts("task18-secret-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            using var first = new TelegramService(RoutingTests.ModuleRoot, root);
            await first.StartAsync(new AppSettings { TelegramWsPort = OpenVpnService.FreePort() }, deadline.Token);
            Assert.True(first.Ready);
            var firstSecret = SecretFromLink(first.Link);
            Assert.True(File.Exists(SecretFile(root)), "Секрет должен персиститься в файл runtime-папки.");
            Assert.Equal(firstSecret, File.ReadAllText(SecretFile(root)));
            await first.StopAsync();
            // Второй сервис в той же папке с пустым секретом — имитация рестарта
            // из CommittedSnapshot (десериализованная копия без секрета).
            using var second = new TelegramService(RoutingTests.ModuleRoot, root);
            await second.StartAsync(new AppSettings { TelegramWsPort = OpenVpnService.FreePort() }, deadline.Token);
            Assert.Equal(firstSecret, SecretFromLink(second.Link));
            await second.StopAsync();
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    // (NET-6a) Явный секрет приоритетнее файла и зеркалится в него; рестарт с пустым
    // секретом возвращает персистное значение; новый явный секрет перезаписывает файл.
    [Fact]
    public async Task ExplicitTelegramSecretWinsAndIsMirroredToSecretFile()
    {
        var root = RoutingTests.TestArtifacts("task18-explicit-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var secretA = new string('a', 32);
            var secretB = new string('b', 32);
            using var first = new TelegramService(RoutingTests.ModuleRoot, root);
            await first.StartAsync(new AppSettings { TelegramWsPort = OpenVpnService.FreePort(), TelegramWsSecret = secretA }, deadline.Token);
            Assert.Contains("secret=dd" + secretA, first.Link);
            Assert.Equal(secretA, File.ReadAllText(SecretFile(root)));
            await first.StopAsync();

            using var second = new TelegramService(RoutingTests.ModuleRoot, root);
            await second.StartAsync(new AppSettings { TelegramWsPort = OpenVpnService.FreePort() }, deadline.Token);
            Assert.Equal(secretA, SecretFromLink(second.Link));
            await second.StopAsync();

            using var third = new TelegramService(RoutingTests.ModuleRoot, root);
            await third.StartAsync(new AppSettings { TelegramWsPort = OpenVpnService.FreePort(), TelegramWsSecret = secretB }, deadline.Token);
            Assert.Contains("secret=dd" + secretB, third.Link);
            Assert.Equal(secretB, File.ReadAllText(SecretFile(root)));
            await third.StopAsync();
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    // (T8/CONC-2a(б)) Два параллельных StartAsync: гейт сериализует — без гонки
    // CreateNew на telegram.json и без ISE от ProcessHost; второй старт — no-op.
    [Fact]
    public async Task ConcurrentStartAsyncIsSerializedByGate()
    {
        var root = RoutingTests.TestArtifacts("task18-concurrent-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            using var service = new TelegramService(RoutingTests.ModuleRoot, root);
            var settings = new AppSettings { TelegramWsPort = OpenVpnService.FreePort() };
            var first = Task.Run(() => service.StartAsync(settings, deadline.Token));
            var second = Task.Run(() => service.StartAsync(settings, deadline.Token));
            await Task.WhenAll(first, second);
            Assert.True(service.Running, "Первый старт завершился; второй за гейтом стал no-op.");
            Assert.True(service.Ready);
            await service.StopAsync();
            Assert.False(service.Running);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    // (T8/CONC-2a(б)) Учёт инфейт-старта: StartAsync не трогает runtime-папку, пока
    // гейт не отпущен — Stop не может обогнать отложенный запуск процесса.
    [Fact]
    public async Task StartAsyncWaitsForGateBeforeTouchingRuntimeFolder()
    {
        var root = RoutingTests.TestArtifacts("task18-gate-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var service = new TelegramService(RoutingTests.ModuleRoot, root);
            var field = typeof(TelegramService).GetField("gate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.True(field != null, "TelegramService сериализует старт/стоп гейтом (T8-minor(3)).");
            var gate = (SemaphoreSlim)field!.GetValue(service)!;
            await gate.WaitAsync();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var start = service.StartAsync(new AppSettings { TelegramWsPort = OpenVpnService.FreePort() }, deadline.Token);
            await Task.Delay(150);
            Assert.False(start.IsCompleted, "Старт за занятым гейтом не должен продвигаться.");
            Assert.False(File.Exists(Path.Combine(root, "telegram.json")), "Старт за гейтом не трогает runtime-папку.");
            Assert.False(service.Running);
            gate.Release();
            await start;
            Assert.True(service.Running);
            await service.StopAsync();
            Assert.False(service.Running);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    // (NET-6b) Таймаут общего бюджета после находки best: медленный кандидат
    // израсходует бюджет, но найденная стратегия возвращается вызывающему
    // (до фикса TimeoutException в finally отбрасывал `return best` и
    // копирование истории в MainViewModel.TestZapretAsync терялось).
    [Fact]
    public async Task ZapretBudgetTimeoutAfterBestIsFoundStillReturnsBest()
    {
        var root = RoutingTests.TestArtifacts("task18-zapret-budget-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var zapret = new BudgetZapret(RoutingTests.ModuleRoot, root);
            var settings = new AppSettings { YouTube = ServiceRoute.Zapret, TestTimeoutSeconds = 60 };
            var fast = new StrategyResult { File = "fast.bat", Scenario = settings.Scenario };
            var burner = new StrategyResult { File = "burner.bat", Scenario = settings.Scenario };
            var statuses = new List<string>();
            using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var best = await zapret.TestAsync(settings, [fast, burner], new Progress<StrategyResult>(), guard.Token,
                statusCallback: status => { lock (statuses) statuses.Add(status); },
                globalDeadline: TimeSpan.FromSeconds(30),
                stopAfterFirstAccepted: false).WaitAsync(TimeSpan.FromSeconds(100));
            var found = best ?? throw new InvalidOperationException("Таймаут бюджета после находки best не должен отбрасывать результат.");
            Assert.Same(fast, found);
            Assert.True(found.Passed);
            Assert.False(burner.Passed);
            Assert.Equal("fast.bat", settings.BestZapretByScenario[settings.Scenario]);
            lock (statuses) Assert.Contains(statuses, s => s.Contains("Превышено время проверки"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    // ZapretService, где стратегия «fast» стартует мгновенно, а «burner» —
    // израсходует весь общий бюджет (худший кандидат: StopAsync до ~15 с +
    // готовность 5 с + пробы; см. условия NET-6b). Пробы — стаб 204 (паттерны
    // Build05Tests.FakeZapret / Zapret2AndTorLatencyTests.StubProbeHandler):
    // тест не зависит от сети хоста, только от локального sing-box.
    private sealed class BudgetZapret(string bin, string runtime) : ZapretService(bin, runtime)
    {
        protected override HttpClient CreateTestClient(int port, int timeout) =>
            new(StubHandler.Instance) { Timeout = TimeSpan.FromSeconds(timeout) };

        protected override async Task StartInternal(AppSettings s, string file, CancellationToken ct)
        {
            if (!string.Equals(Path.GetFileName(file), "burner.bat", StringComparison.OrdinalIgnoreCase)) return;
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException)
            {
                // Бюджет исчерпан на кандидатe: не-OCE, чтобы фильтр :527 пометил
                // кандидата провальным и цикл дошёл до `return best`.
                throw new TimeoutException("Самый медленный кандидат израсходовал общий бюджет проверки.");
            }
        }

        private sealed class StubHandler : HttpMessageHandler
        {
            public static readonly StubHandler Instance = new();
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }
}