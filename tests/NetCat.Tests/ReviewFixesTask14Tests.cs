using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 14 (NET-2a): супервизор четырёх fire-and-forget циклов CorporateDnsGuard.
// До: внешнее catch UdpLoop/TcpLoop глотало любой SocketException вне retry-фильтра
// (а исключения вне семейства {SocketException, OperationCanceledException,
// ObjectDisposedException} улетали без наблюдателя) → петля тихо умирала, порт оставался
// забинденным, но глухим, причина не попадала ни в один лог. После: супервизор логирует
// причину (DNS_GUARD_LOOP_RESTART) и перезапускает петлю с ограниченным backoff;
// отфильтрованные ошибки (включая добавленный ConnectionAborted — паритет с
// TcpListenerRecovery.cs:18-21) ретраятся внутри петли как прежде.
// Паттерны: CorporateDnsRecoveryTests/TcpListenerRecoveryTests (fault-injection) +
// ReviewFixesTask10/11/12Tests (структурный red → green).
public sealed class ReviewFixesTask14Tests
{
    private static byte[] Query(string label) =>
        new byte[] { 0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, (byte)label.Length }
        .Concat(System.Text.Encoding.ASCII.GetBytes(label))
        .Concat(new byte[] { 4, (byte)'t', (byte)'e', (byte)'s', (byte)'t', 0, 0, 1, 0, 1 }).ToArray();

    // Fault-injection: первый приём на сокет настоящий (петля доказуемо жива), второй
    // бросает заданную ошибку, остальные — настоящие. Падение случается ПОСЛЕ подписки
    // на Log: первый приём блокируется до первого запроса теста, поэтому причина
    // гарантированно логируется (гонка «крэш до подписки» мертва).
    private static Func<UdpClient, CancellationToken, ValueTask<UdpReceiveResult>> FailSecondReceive(Exception error, ConcurrentDictionary<UdpClient, int> calls) =>
        (socket, ct) => calls.AddOrUpdate(socket, 1, (_, count) => count + 1) is 2
            ? ValueTask.FromException<UdpReceiveResult>(error)
            : socket.ReceiveAsync(ct);

    // Запрос ordinary через ingress-порт: гард форвардит на return-порт, апстрим
    // эхо-отвечает, клиент получает ответ гарда (полный путь петли).
    private static async Task ExchangeAsync(int ingress, UdpClient upstream, CancellationToken ct)
    {
        using var client = TestSockets.CreateSafeUdpClient();
        var query = Query("ordinary");
        await client.SendAsync(query, new IPEndPoint(IPAddress.Loopback, ingress), ct);
        var received = await upstream.ReceiveAsync(ct);
        Assert.Equal(query, received.Buffer);
        var response = received.Buffer; response[2] = 0x81; response[3] = 0x80;
        await upstream.SendAsync(response, received.RemoteEndPoint, ct);
        Assert.Equal(response, (await client.ReceiveAsync(ct)).Buffer);
    }

    private static string[] Restarts(List<string> lines)
    {
        lock (lines) return lines.Where(line => line.StartsWith("DNS_GUARD_LOOP_RESTART")).ToArray();
    }

    // (a) Главный NET-2a: HostUnreachable вне retry-фильтра — старый код убивал петлю
    // молча; супервизор перезапускает её, а причина (код ошибки) попадает в лог.
    // Доказательство перезапуска: второй запрос к тому же эндпоинту отвечает
    // (после падения — backoff 100 мс — петля жива). По рестарту на UDP-эндпоинт:
    // TCP-петли не падают (acceptTcp не внедрён — блокируются на accept).
    [Fact]
    public async Task UdpLoopCrashRestartsTheLoopAndLogsTheReason()
    {
        var calls = new ConcurrentDictionary<UdpClient, int>();
        var domains = new CorporateDomainGuard(); domains.Prepare("corp.test");
        using var guard = new CorporateDnsGuard(domains, receiveUdp: FailSecondReceive(new SocketException((int)SocketError.HostUnreachable), calls));
        var lines = new List<string>();
        guard.Log = line => { lock (lines) lines.Add(line); };
        using var direct = TestSockets.CreateSafeUdpClient();
        using var vpn = TestSockets.CreateSafeUdpClient();
        guard.RestoreReturnPorts(((IPEndPoint)direct.Client.LocalEndPoint!).Port, ((IPEndPoint)vpn.Client.LocalEndPoint!).Port);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await ExchangeAsync(guard.DirectPort, direct, deadline.Token); // петля жива (настоящий приём).
        await ExchangeAsync(guard.DirectPort, direct, deadline.Token); // крах (вызов 2) + перезапуск → ответ.
        await ExchangeAsync(guard.VpnPort, vpn, deadline.Token);
        await ExchangeAsync(guard.VpnPort, vpn, deadline.Token);
        var restarts = Restarts(lines);
        Assert.Equal(2, restarts.Length);
        Assert.Contains(restarts, line => line.Contains("loop=udp-direct") && line.Contains("error=SocketException") && line.Contains("reason=HostUnreachable"));
        Assert.Contains(restarts, line => line.Contains("loop=udp-vpn") && line.Contains("error=SocketException") && line.Contains("reason=HostUnreachable"));
    }

    // (b) Контраст «как опровергнуть» из NET-2a: ConnectionReset уже был в фильтре,
    // ConnectionAborted добавлен ради паритета с TcpListenerRecovery — коды внутри
    // фильтра ретраятся ВНУТРИ петли: петля жива, рестартов и логов нет.
    [Theory]
    [InlineData(SocketError.ConnectionReset)]
    [InlineData(SocketError.ConnectionAborted)]
    public async Task FilteredUdpErrorsAreRetriedInsideTheLoopWithoutRestart(SocketError failure)
    {
        var calls = new ConcurrentDictionary<UdpClient, int>();
        var domains = new CorporateDomainGuard(); domains.Prepare("corp.test");
        using var guard = new CorporateDnsGuard(domains, receiveUdp: FailSecondReceive(new SocketException((int)failure), calls));
        var lines = new List<string>();
        guard.Log = line => { lock (lines) lines.Add(line); };
        using var direct = TestSockets.CreateSafeUdpClient();
        using var vpn = TestSockets.CreateSafeUdpClient();
        guard.RestoreReturnPorts(((IPEndPoint)direct.Client.LocalEndPoint!).Port, ((IPEndPoint)vpn.Client.LocalEndPoint!).Port);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await ExchangeAsync(guard.DirectPort, direct, deadline.Token);
        await ExchangeAsync(guard.DirectPort, direct, deadline.Token); // ретрай внутри петли (отложенный приём).
        await ExchangeAsync(guard.VpnPort, vpn, deadline.Token);
        await ExchangeAsync(guard.VpnPort, vpn, deadline.Token);
        Assert.Empty(Restarts(lines));
        Assert.Equal(2, calls.Count);
        Assert.All(calls.Values, count => Assert.True(count >= 3));
    }

    // (c) Вторая половина сценария NET-2a: любое исключение вне семейства
    // {SocketException, OperationCanceledException, ObjectDisposedException}
    // (здесь IOException) улетало из внешнего catch без наблюдателя — петля умирала;
    // супервизор логирует причину (redact-сообщение) и перезапускает.
    [Fact]
    public async Task NonSocketCrashRestartsTheLoopAndLogsTheReason()
    {
        var calls = new ConcurrentDictionary<UdpClient, int>();
        var domains = new CorporateDomainGuard(); domains.Prepare("corp.test");
        using var guard = new CorporateDnsGuard(domains, receiveUdp: FailSecondReceive(new IOException("сбой приёма UDP-запроса"), calls));
        var lines = new List<string>();
        guard.Log = line => { lock (lines) lines.Add(line); };
        using var direct = TestSockets.CreateSafeUdpClient();
        guard.RestoreReturnPorts(((IPEndPoint)direct.Client.LocalEndPoint!).Port, 0);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await ExchangeAsync(guard.DirectPort, direct, deadline.Token);
        await ExchangeAsync(guard.DirectPort, direct, deadline.Token); // крах IOException + перезапуск → ответ.
        var restarts = Restarts(lines);
        Assert.Single(restarts);
        Assert.Contains(restarts, line => line.Contains("loop=udp-direct") && line.Contains("error=IOException") && line.Contains("reason=сбой приёма UDP-запроса"));
    }
}
