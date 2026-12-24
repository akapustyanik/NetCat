using System.Collections.Concurrent;
using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 15 (NET-3c; слияния CONC-5c + NET-5d по DECISIONS:385): хелпер цикла
// LoopSupervisor для fire-and-forget циклов гейтвеев.
// До: (1) accept-цикл умирал окончательно на SocketException вне retry-фильтра
// TcpListenerRecovery — порт оставался забинденным, но глухим («порт занят,
// соединения не принимаются»); (2) Win32Exception (таблицы владения iphlpapi)
// и FormatException (непарсабельный адрес Bind) уходили из фильтра ServeAsync
// в unobserved task — клиентский сокет закрывался без SOCKS-ответа, а в
// журнале не было ничего.
// После: супервизор логирует причину (GATEWAY_LOOP_RESTART) и перезапускает
// цикл с ограниченным backoff; faulted serve-задача наблюдается и логируется
// (GATEWAY_SERVE_FAILED); отмена завершает супервизию тихо.
// Паттерны: ReviewFixesTask14Tests (fault-injection: первый приём настоящий,
// второй бросает) + ReviewFixesTask10/11/12Tests (структурный red → green).
public sealed class ReviewFixesTask15Tests
{
    private static string[] Lines(List<string> lines) { lock (lines) return lines.ToArray(); }

    // Fault-injection (паттерн ReviewFixesTask14Tests.FailSecondReceive):
    // первый вызов accept настоящий (цикл доказуемо жив), второй бросает
    // заданную ошибку, остальные — настоящие.
    private static Func<TcpListener, CancellationToken, ValueTask<TcpClient>> FailSecondAccept(Exception error, ConcurrentDictionary<TcpListener, int> calls) =>
        (listener, ct) => calls.AddOrUpdate(listener, 1, (_, count) => count + 1) == 2
            ? ValueTask.FromException<TcpClient>(error)
            : listener.AcceptTcpClientAsync(ct);

    // Общий каркас (a)/(b): падение первого поколения → супервизор логирует
    // причину и перезапускает цикл (второе поколение доказуемо запущено);
    // отмена завершает супервизию тихо (без лишних строк, задача завершается).
    private static async Task AssertCrashRestartsAndLogs(Exception error, string expectedType, string? expectedReason)
    {
        var lines = new List<string>();
        var restarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondGeneration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int generations = 0;
        var supervised = LoopSupervisor.SuperviseAsync("test-loop", deadline.Token,
            line => { lock (lines) lines.Add(line); restarted.TrySetResult(); },
            () =>
            {
                if (Interlocked.Increment(ref generations) == 1) return Task.FromException(error);
                secondGeneration.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, deadline.Token);
            });
        await restarted.Task.WaitAsync(deadline.Token);
        await secondGeneration.Task.WaitAsync(deadline.Token);
        var restarts = Lines(lines).Where(line => line.StartsWith("GATEWAY_LOOP_RESTART")).ToArray();
        Assert.Single(restarts);
        Assert.Contains(restarts, line => line.Contains("loop=test-loop") && line.Contains("error=" + expectedType));
        if (expectedReason != null) Assert.Contains(restarts, line => line.Contains("reason=" + expectedReason));
        deadline.Cancel();
        await supervised.WaitAsync(TimeSpan.FromSeconds(5));
        // Тихое завершение: отмена не добавила строк рестарта.
        Assert.Single(Lines(lines), line => line.StartsWith("GATEWAY_LOOP_RESTART"));
    }

    // (a) Ядро NET-5d: крах вне retry-фильтра убивал цикл молча; супервизор
    // перезапускает его, причина (SocketException → SocketErrorCode —
    // локенезависимо) попадает в лог.
    [Fact]
    public async Task SupervisedLoopCrashRestartsItAndLogsTheReason() =>
        await AssertCrashRestartsAndLogs(new SocketException((int)SocketError.Fault), "SocketException", "Fault");

    // (b) CONC-5c: Win32Exception (iphlpapi-таблицы) не входила ни в один
    // фильтр — «не умирать на Win32Exception»: тип в логе есть, цикл живёт.
    // Reason Win32Exception локализован → проверяется только тип.
    [Fact]
    public async Task Win32ExceptionCrashRestartsTheLoopAndLogsTheType() =>
        await AssertCrashRestartsAndLogs(new Win32Exception(87), "Win32Exception", null);

    // (c) Падение самого лог-слота не роняет супервизию (паттерн
    // CorporateDnsGuard.Supervise / ProcessHost.ReportObserverError):
    // рестарт всё равно случается, задача супервизора завершается чисто.
    [Fact]
    public async Task FailingLogSlotDoesNotFaultTheSupervision()
    {
        var secondGeneration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int generations = 0;
        var supervised = LoopSupervisor.SuperviseAsync("test-loop", deadline.Token,
            _ => throw new InvalidOperationException("лог-слот падает"),
            () =>
            {
                if (Interlocked.Increment(ref generations) == 1) return Task.FromException(new IOException("сбой петли"));
                secondGeneration.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, deadline.Token);
            });
        await secondGeneration.Task.WaitAsync(deadline.Token);
        deadline.Cancel();
        await supervised.WaitAsync(TimeSpan.FromSeconds(5));
    }

    // (d) NET-3c/CONC-5c: faulted serve-задача раньше умирала unobserved —
    // Observe ведёт причину в лог;
    // завершённая задача молчит (OnlyOnFaulted — детерминированно, без
    // ожидания планировщика).
    [Fact]
    public async Task ObserveLogsFaultedServeTaskAndStaysQuietOnSuccess()
    {
        var lines = new List<string>();
        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LoopSupervisor.Observe(Task.FromException(new Win32Exception(1223)),
            line => { lock (lines) lines.Add(line); observed.TrySetResult(); });
        await observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(Lines(lines));
        Assert.Contains(Lines(lines), line => line.StartsWith("GATEWAY_SERVE_FAILED") && line.Contains("error=Win32Exception"));
        LoopSupervisor.Observe(Task.CompletedTask, line => { lock (lines) lines.Add(line); });
        Assert.Single(Lines(lines));
    }

    // (e) NET-5d поведение, GuardedDirectGateway (носитель PT-канала Tor):
    // нетранзиентный сбой accept убивал цикл окончательно — порт оставался
    // занятым, но глухим. После: супервизор перезапускает цикл — второй
    // клиент проходит SOCKS-greeting через ПЕРЕЗАПУЩЕННЫЙ цикл, причина в
    // логе. Падение случается ПОСЛЕ подписки на Log (гонка «крэш до
    // подписки» мертва: первый accept блокируется до подключения клиента).
    [Fact]
    public async Task DirectGatewayAcceptCrashRestartsTheLoopAndLogsTheReason()
    {
        var calls = new ConcurrentDictionary<TcpListener, int>();
        using var gateway = new GuardedDirectGateway(acceptTcp: FailSecondAccept(new SocketException((int)SocketError.Fault), calls));
        var lines = new List<string>();
        gateway.Log = line => { lock (lines) lines.Add(line); };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var first = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, deadline.Token);
        using var second = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, deadline.Token);
        var stream = second.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 2 }, deadline.Token);
        var reply = new byte[2];
        await stream.ReadExactlyAsync(reply, deadline.Token);
        Assert.Equal(new byte[] { 5, 2 }, reply);
        var restarts = Lines(lines).Where(line => line.StartsWith("GATEWAY_LOOP_RESTART")).ToArray();
        Assert.Single(restarts);
        Assert.Contains(restarts, line => line.Contains("loop=direct-accept") && line.Contains("error=SocketException") && line.Contains("reason=Fault"));
    }

    // (f) NET-5d поведение, ManagedTorGateway (первичный якорь находки):
    // тот же сценарий — после перезапуска front аутентифицирует второго
    // клиента ({5,2} на greeting).
    [Fact]
    public async Task TorGatewayAcceptCrashRestartsTheLoopAndLogsTheReason()
    {
        var calls = new ConcurrentDictionary<TcpListener, int>();
        using var gateway = new ManagedTorGateway(() => TorSnapshot.Off, acceptTcp: FailSecondAccept(new SocketException((int)SocketError.Fault), calls));
        var lines = new List<string>();
        gateway.Log = line => { lock (lines) lines.Add(line); };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var first = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, deadline.Token);
        using var second = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, deadline.Token);
        var stream = second.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 2 }, deadline.Token);
        var reply = new byte[2];
        await stream.ReadExactlyAsync(reply, deadline.Token);
        Assert.Equal(new byte[] { 5, 2 }, reply);
        var restarts = Lines(lines).Where(line => line.StartsWith("GATEWAY_LOOP_RESTART")).ToArray();
        Assert.Single(restarts);
        Assert.Contains(restarts, line => line.Contains("loop=tor-accept") && line.Contains("error=SocketException") && line.Contains("reason=Fault"));
    }

    // (g) NET-3c/CONC-5c поведение: непарсабельный адрес физического Bind
    // (FormatException IPAddress.Parse, якорь :122) уходил из фильтра :220 в
    // unobserved task — клиент закрывался без SOCKS-ответа, журнал молчал.
    // После: сбой наблюдён (Observe) и залогирован; соединение закрывается чисто.
    [Fact]
    public async Task ServeFaultEscapingTheFilterIsObservedAndLogged()
    {
        using var gateway = new GuardedDirectGateway();
        var lines = new List<string>();
        gateway.Log = line => { lock (lines) lines.Add(line); };
        gateway.Bind(new NetworkSnapshot("test", 1, "broken-address", "127.0.0.1", []));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var client = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, deadline.Token);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 2 }, deadline.Token);
        var methods = new byte[2];
        await stream.ReadExactlyAsync(methods, deadline.Token);
        Assert.Equal(new byte[] { 5, 2 }, methods);
        var user = System.Text.Encoding.ASCII.GetBytes(gateway.Username);
        var password = System.Text.Encoding.ASCII.GetBytes(gateway.Password);
        await stream.WriteAsync(new byte[] { 1, (byte)user.Length }.Concat(user).Concat(new byte[] { (byte)password.Length }).Concat(password).ToArray(), deadline.Token);
        var auth = new byte[2];
        await stream.ReadExactlyAsync(auth, deadline.Token);
        Assert.Equal(new byte[] { 1, 0 }, auth);
        // CONNECT 10.20.30.40:80 → BindSocket → IPAddress.Parse("broken-address")
        await stream.WriteAsync(new byte[] { 5, 1, 0, 1, 10, 20, 30, 40, 0, 80 }, deadline.Token);
        Assert.Equal(0, await stream.ReadAsync(new byte[1], deadline.Token)); // чистое закрытие (EOF)
        // EOF уходит клиенту в момент размотки faulted-задачи, а строка лога —
        // continuation'ом планировщика (OnlyOnFaulted): порядок гонится. Ждём
        // строку до дедлайна вместо немедленного assert (иначе flaky под
        // нагрузкой combo-сьюта — зафиксировано на прогоне 72/73).
        string[] failed = [];
        for (int attempt = 0; attempt < 100 && failed.Length == 0; attempt++)
        {
            failed = Lines(lines).Where(line => line.StartsWith("GATEWAY_SERVE_FAILED")).ToArray();
            if (failed.Length == 0) await Task.Delay(50, deadline.Token);
        }
        Assert.Single(failed);
        Assert.Contains(failed, line => line.Contains("error=FormatException"));
    }
}