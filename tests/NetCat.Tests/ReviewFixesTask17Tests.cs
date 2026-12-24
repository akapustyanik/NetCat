using System.Net;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 17 — NET-5a + NET-5b: TorService — реакция на мёртвый HTTPS-путь + бюджет каскада.
// NET-5a: payload-проба каждые 30 с шла, но её провал был только Diagnostic — State
// навсегда оставался Ready («подключено», а трафика нет). Теперь серия провалов проб
// (DeadPathStrikeLimit) эскалирует в поворот поколения через существующий recovery;
// подтверждённый путь сбрасывает серию.
// NET-5b: общий 6-минутный лимит мог истечь раньше, чем каскад дошёл до Meek —
// терминальная ошибка без попытки. Теперь исчерпание бюджета при оставшихся
// стадиях передаёт следующей стадии её погенерационный кап (резерв); терминал —
// только на последней стадии (BundledMeek).
// Паттерны: ReviewFixesTask4/8/10/11/12/16Tests + TorPayloadVerificationTests +
// TorAutoBootstrapTests (сжатые лимиты) + BuiltinTorServiceTests (терпимость сети).
[Collection("Candidate18 native resources")]
public sealed class ReviewFixesTask17Tests
{
    private static string TorModuleRoot => Path.Combine(RoutingTests.ModuleRoot, "tor");

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(reply(request));
    }

    private static TorSnapshot ReadySnapshot(int generation, int pid, int port) => new(
        TorState.Ready, 100, pid, port, generation, "1.0", "Ready",
        ControlReady: true, SocksReady: true, CircuitEstablished: true);

    private static void SetSnapshot(TorService service, TorSnapshot snapshot) =>
        typeof(TorService).GetField("snapshot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(service, snapshot);

    // (5a) Детектор мёртвого HTTPS-пути → реакция: три подряд проваленные пробы
    // (DeadPathStrikeLimit=3) эскалируют в запрос поворота поколения; ниже лимита
    // запрос не поднимается.
    [Fact]
    public async Task DeadHttpsPathProbeStrikesEscalateToRestartRequest()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-tor-task17-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var service = new TorService("tor.exe", tempRoot)
            {
                DeadPathStrikeLimit = 3,
                HttpHandlerFactory = _ => new Handler(_ => throw new HttpRequestException("dead path"))
            };
            SetSnapshot(service, ReadySnapshot(1, Environment.ProcessId, port));

            await service.TestVerifyPayloadAsync(1, Environment.ProcessId, port, null, default);
            await service.TestVerifyPayloadAsync(1, Environment.ProcessId, port, null, default);
            Assert.Equal(2, service.DeadPathStrikes);
            Assert.False(service.DeadPathRestartRequested, "Ниже лимита серия проб перезапуск не требует.");

            await service.TestVerifyPayloadAsync(1, Environment.ProcessId, port, null, default);
            Assert.Equal(3, service.DeadPathStrikes);
            Assert.True(service.DeadPathRestartRequested, "Три подряд проваленные пробы — перезапуск поколения.");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    // (5a) Подтверждённый путь сбрасывает серию: два провала + успех (204) →
    // strikes=0 и без запроса перезапуска (транзиентный сбой не копит серию).
    [Fact]
    public async Task ConfirmedHttpsPathResetsDeadPathStrikes()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-tor-task17-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            int calls = 0;
            using var service = new TorService("tor.exe", tempRoot)
            {
                DeadPathStrikeLimit = 3,
                HttpHandlerFactory = _ => new Handler(_ => ++calls <= 2
                    ? throw new HttpRequestException("dead path")
                    : new HttpResponseMessage(HttpStatusCode.NoContent)),
                ExitProbe = (_, _, _) => Task.FromResult(new TorExitObservation("198.51.100.5", true, DateTimeOffset.UtcNow))
            };
            SetSnapshot(service, ReadySnapshot(1, Environment.ProcessId, port));

            await service.TestVerifyPayloadAsync(1, Environment.ProcessId, port, null, default);
            await service.TestVerifyPayloadAsync(1, Environment.ProcessId, port, null, default);
            Assert.Equal(2, service.DeadPathStrikes);

            await service.TestVerifyPayloadAsync(1, Environment.ProcessId, port, null, default);
            Assert.Equal(0, service.DeadPathStrikes);
            Assert.False(service.DeadPathRestartRequested);
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    // (5b) Бюджет: общий лимит исчерпан раньше конца каскада (1 с). Оставшиеся
    // стадии всё равно получают свои погенерационные капы — каскад доходит до
    // BundledMeek и терминалится уже там; до фикса первая же итерация опроса
    // давала терминал без единого перехода «to=».
    // 2026-12-23 (аудит D1/D2): средняя стадия — BundledWebTunnel вместо
    // BundledSnowflake: при наличии WebTunnel-мостов (внешних или встроенных —
    // embedded fallback гарантирован) каскад идёт Obfs4→WebTunnel→Meek.
    // Намерение NET-5b (резерв последующим стадиям + терминал на Meek) не изменилось.
    [Fact]
    public async Task ExhaustedOverallBudgetStillGrantsRemainingCascadeStagesTheMeekAttempt()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-BudgetReserve-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        var captured = PhysicalNetwork.Capture("");
        var unreachableDns = captured with { Dns = "198.51.100.1" };
        using var tor = new TorService(TorModuleRoot, root)
        {
            BootstrapStallLimit = TimeSpan.FromMilliseconds(900),
            BootstrapAttemptLimit = TimeSpan.FromSeconds(1),
            MaximumRecoveryAttempts = 1,
            MaximumAutoRetries = 0,
        };
        tor.Log = line => { lock (logs) logs.Add(line); };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        try
        {
            await tor.StartAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto }, unreachableDns, ct);
            while (tor.Snapshot.State != TorState.Error) await Task.Delay(100, ct);

            lock (logs)
            {
                var summary = string.Join("\n", logs);
                Console.WriteLine("BUDGET_LOGS_BEGIN\n" + summary + "\nBUDGET_LOGS_END");
                Assert.Contains("to=BundledObfs4", summary);
                Assert.Contains("to=BundledWebTunnel", summary);
                Assert.Contains("to=BundledMeek", summary);
                Assert.Contains("TOR_TERMINAL", summary);
            }
        }
        finally
        {
            await tor.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (5a end-to-end) Живой worker: мёртвый HTTPS-путь (фабрика всегда падает),
    // лимит страйка=1. Если сеть хоста даёт тор забутстрапиться — требуется
    // поворот поколения (Generation≥2 + TOR_RECOVERY + страйки в логе). Если
    // бутап не завершился — ранний выход (контракт детектор→реакция покрыт
    // (a)/(a2); терпимость к сети — паттерн BuiltinTorServiceTests).
    [Fact]
    public async Task DeadPathRotationOccursAfterConfirmedStrikes()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-DeadPath-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        using var tor = new TorService(TorModuleRoot, root)
        {
            BootstrapStallLimit = TimeSpan.FromSeconds(20),
            DeadPathStrikeLimit = 1,
            HttpHandlerFactory = _ => new Handler(_ => throw new HttpRequestException("dead path"))
        };
        tor.Log = line => { lock (logs) logs.Add(line); };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(240));
        var ct = timeout.Token;
        try
        {
            await tor.StartAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.None }, PhysicalNetwork.Capture(), ct);
            while (!tor.Snapshot.IsReady)
            {
                if (tor.Snapshot.State == TorState.Error) return;
                ct.ThrowIfCancellationRequested();
                await Task.Delay(200, ct);
            }
            // Мёртвый путь: первая же проваленная проба → страйк → запрос → поворот.
            var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(90);
            while (tor.Snapshot.Generation < 2 && DateTimeOffset.UtcNow < deadline)
            {
                if (tor.Snapshot.State == TorState.Error) break;
                await Task.Delay(100, ct);
            }
            Assert.True(tor.Snapshot.Generation >= 2, "Мёртвый HTTPS-путь должен сменять поколение (перезапуск).");
            lock (logs)
            {
                var summary = string.Join("\n", logs);
                Assert.Contains("httpsConfirmed=false", summary);
                Assert.Contains("strikes=1", summary);
                Assert.Contains("TOR_RECOVERY", summary);
            }
        }
        finally
        {
            await tor.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}