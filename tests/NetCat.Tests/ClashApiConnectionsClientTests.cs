using System.Net;
using System.Net.Sockets;
using System.Text;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class ClashApiConnectionsClientTests
{
    private sealed record CapturedRequest(string RequestLine, Dictionary<string, string> Headers);

    /// <summary>
    /// Starts a one-shot fake clash_api: accepts a single connection, captures the request
    /// line + headers, and replies with the given status/body. Mirrors the hand-rolled
    /// HTTP-serving style of ConnectionLatencyTests (no http.sys URL ACL needed).
    /// </summary>
    private static (TcpListener Listener, int Port, Task<CapturedRequest?> Served) StartFakeClashApi(string statusLine, string body, CancellationToken ct)
    {
        var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var served = Task.Run(async () =>
        {
            try
            {
                using var connection = await listener.AcceptTcpClientAsync(ct);
                using var stream = connection.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync(ct) ?? "";
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(ct)))
                {
                    var colon = line.IndexOf(':');
                    if (colon > 0) headers[line[..colon]] = line[(colon + 1)..].Trim();
                }
                var payload = Encoding.UTF8.GetBytes(body);
                var head = $"HTTP/1.1 {statusLine}\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
                await stream.WriteAsync(payload, ct);
                await stream.FlushAsync(ct);
                return new CapturedRequest(requestLine, headers);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or IOException)
            {
                return null;
            }
        }, ct);
        return (listener, port, served);
    }

    [Fact]
    public async Task ClosedPort_ReturnsNull_NoThrow()
    {
        // Bind an ephemeral port then immediately release it: the port is guaranteed closed,
        // so the connect is refused without depending on any external state.
        int port;
        {
            using var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var client = new ClashApiConnectionsClient(port, "s3cret");
        var result = await client.GetConnectionsAsync(deadline.Token); // refused connect => null, never throws
        Assert.Null(result);
    }

    [Fact]
    public async Task InvalidPort_ReturnsNull_NoThrow()
    {
        // clashApiPort 0 means "priority disabled" in the app config; the client must degrade.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var client = new ClashApiConnectionsClient(0, null);
        Assert.Null(await client.GetConnectionsAsync(deadline.Token));
    }

    [Fact]
    public async Task Success_ParsesSnapshot_And_SendsBearerSecret()
    {
        // Exact sing-box 1.14.3 /connections shape (experimental/clashapi/connections.go).
        var body = """
            {"downloadTotal":300,"uploadTotal":100,"connections":[{"id":"664af2c2-1111-2222-3333-444455556666","metadata":{"network":"tcp","type":"http/tun-in","sourceIP":"127.0.0.1","destinationIP":"142.250.1.1","sourcePort":"51000","destinationPort":"443","host":"youtube.com","dnsMode":"normal","processPath":"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe (alice)"},"upload":100,"download":300,"start":"2026-12-17T10:00:00Z","chains":["direct"],"rule":"final => Action","rulePayload":""}],"memory":1048576}
            """;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var (listener, port, served) = StartFakeClashApi("200 OK", body, deadline.Token);
        try
        {
            var client = new ClashApiConnectionsClient(port, "s3cret");
            var result = await client.GetConnectionsAsync(deadline.Token);
            Assert.NotNull(result);
            var connection = Assert.Single(result);
            Assert.Equal("youtube.com", connection.Host);
            Assert.Equal(@"C:\Program Files\Google\Chrome\Application\chrome.exe (alice)", connection.Process);
            Assert.Equal(300, connection.DownloadBytes);
            Assert.Equal(100, connection.UploadBytes);
            var captured = await served.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.NotNull(captured);
            Assert.Equal("GET /connections HTTP/1.1", captured.RequestLine);
            Assert.Equal("Bearer s3cret", captured.Headers["Authorization"]);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task NullSecret_SendsNoAuthorizationHeader_EmptyListIsNotNull()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var (listener, port, served) = StartFakeClashApi("200 OK", """{"connections":[]}""", deadline.Token);
        try
        {
            var client = new ClashApiConnectionsClient(port, null);
            var result = await client.GetConnectionsAsync(deadline.Token);
            Assert.NotNull(result); // "no connections" is availability, NOT unavailability
            Assert.Empty(result);
            var captured = await served.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.NotNull(captured);
            Assert.False(captured.Headers.ContainsKey("Authorization"));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task UnauthorizedStatus_ReturnsNull()
    {
        // Wrong/missing secret against a secret-protected API => 401 => unavailable.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var (listener, port, served) = StartFakeClashApi("401 Unauthorized", """{"message":"Unauthorized"}""", deadline.Token);
        try
        {
            var client = new ClashApiConnectionsClient(port, "wrong");
            Assert.Null(await client.GetConnectionsAsync(deadline.Token));
        }
        finally
        {
            listener.Stop();
            try { await served; } catch { }
        }
    }

    [Fact]
    public async Task MalformedBody_ReturnsNull()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var (listener, port, served) = StartFakeClashApi("200 OK", "not json at all", deadline.Token);
        try
        {
            var client = new ClashApiConnectionsClient(port, null);
            Assert.Null(await client.GetConnectionsAsync(deadline.Token));
        }
        finally
        {
            listener.Stop();
            try { await served; } catch { }
        }
    }

    [Fact]
    public async Task MissingConnectionsKey_ReturnsNull()
    {
        // 200 + valid JSON but wrong shape => the snapshot is unreliable => null.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var (listener, port, served) = StartFakeClashApi("200 OK", """{"uploadTotal":0}""", deadline.Token);
        try
        {
            var client = new ClashApiConnectionsClient(port, null);
            Assert.Null(await client.GetConnectionsAsync(deadline.Token));
        }
        finally
        {
            listener.Stop();
            try { await served; } catch { }
        }
    }

    [Fact]
    public async Task EntryWithoutMetadata_YieldsNullsAndZeroCounters()
    {
        // Optional fields default leniently; only a broken top-level shape means "unavailable".
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var (listener, port, served) = StartFakeClashApi("200 OK", """{"connections":[{}]}""", deadline.Token);
        try
        {
            var client = new ClashApiConnectionsClient(port, null);
            var result = await client.GetConnectionsAsync(deadline.Token);
            Assert.NotNull(result);
            Assert.Equal(new PriorityConnection(null, null, 0, 0), Assert.Single(result));
        }
        finally
        {
            listener.Stop();
            try { await served; } catch { }
        }
    }

    [Fact]
    public async Task CancelledToken_PropagatesOperationCanceledException()
    {
        // Caller-driven cancellation is shutdown, not "API unavailable": it must propagate
        // (same contract as ConnectionLatency.MeasureAsync), so the loop can exit its tick.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var client = new ClashApiConnectionsClient(1, null);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetConnectionsAsync(cancellation.Token));
    }
}
