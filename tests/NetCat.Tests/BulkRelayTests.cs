using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 5: BulkRelay — the token-bucket-shaped SOCKS forwarder.
// Relay_BindsToOwnPort_AndStopsOnCancel is the brief's test verbatim; the rest
// cover the controller ruling (bulk credentials presented upstream / omitted
// when null), the F4 pointer (DelayFor's TX path) and the brief's UDP drop rule.
public sealed class BulkRelayTests
{
    [Fact]
    public async Task Relay_BindsToOwnPort_AndStopsOnCancel()
    {
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        // returnPort is the FORWARD TARGET (bulk-return inbound); it need not be
        // listening for the bind test. The relay's OWN listener port is relay.Port.
        using var relay = new BulkRelay(bucket, returnPort: 21080);
        using var cts = new CancellationTokenSource();
        var run = relay.RunAsync(cts.Token);
        Assert.True(relay.Port > 0);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Relay_ForwardsConnect_AndPresentsBulkCredentials_Upstream()
    {
        using var fake = new FakeBulkReturn();
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var relay = new BulkRelay(bucket, fake.Port, password: "s3cret");
        using var cts = new CancellationTokenSource();
        var run = relay.RunAsync(cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, relay.Port);
        var stream = client.GetStream();
        await Authenticate(stream);
        await stream.WriteAsync(new byte[] { 5, 1, 0, 1, 127, 0, 0, 1, 0x1f, 0x90 });
        var reply = await ReadAsync(stream, 10);
        Assert.Equal(5, reply[0]);
        Assert.Equal(0, reply[1]);
        var payload = Encoding.ASCII.GetBytes("bulk-payload");
        await stream.WriteAsync(payload);
        var credentials = await fake.Credentials.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("netcat-bulk", credentials[0]);
        Assert.Equal("s3cret", credentials[1]);
        var received = await fake.Payload.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(payload, received);
        var echo = await ReadAsync(stream, payload.Length);
        Assert.Equal(payload, echo);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Relay_OmitsUsers_Upstream_WhenPasswordNull()
    {
        // Ruling constraint 3: no password => users omitted on the upstream
        // connect (degraded but valid). The fake REJECTS any auth offer.
        using var fake = new FakeOpenBulkReturn();
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var relay = new BulkRelay(bucket, fake.Port);
        using var cts = new CancellationTokenSource();
        var run = relay.RunAsync(cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, relay.Port);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 0 });
        Assert.Equal(new byte[] { 5, 0 }, await ReadAsync(stream, 2));
        await stream.WriteAsync(new byte[] { 5, 1, 0, 1, 127, 0, 0, 1, 0x1f, 0x90 });
        var reply = await ReadAsync(stream, 10);
        Assert.Equal(0, reply[1]);
        var payload = Encoding.ASCII.GetBytes("degraded");
        await stream.WriteAsync(payload);
        var received = await fake.Payload.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(payload, received);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Relay_TxPacing_WaitsForBucketTokens_BeforeUpstreamWrite()
    {
        // F4: DelayFor's TX path. At 1 byte/s with zero capacity a 1 KiB write
        // cannot be afforded for ~1024 s, so the bulk-return must see nothing
        // after the handshake completed (the handshake proves the relay is live).
        var bucket = new TokenBucket(bytesPerSecond: 1, capacityBytes: 0);
        using var fake = new FakeBulkReturn();
        using var relay = new BulkRelay(bucket, fake.Port, password: "s3cret");
        using var cts = new CancellationTokenSource();
        var run = relay.RunAsync(cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, relay.Port);
        var stream = client.GetStream();
        await Authenticate(stream);
        await stream.WriteAsync(new byte[] { 5, 1, 0, 1, 127, 0, 0, 1, 0x1f, 0x90 });
        Assert.Equal(0, (await ReadAsync(stream, 10))[1]);
        var credentials = await fake.Credentials.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("netcat-bulk", credentials[0]);
        await stream.WriteAsync(new byte[1024]);
        await Assert.ThrowsAsync<TimeoutException>(async () =>
            await fake.Payload.WaitAsync(TimeSpan.FromMilliseconds(400)));
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Relay_UdpAssociate_DropsDatagrams_WhenBucketEmpty()
    {
        // Brief's UDP rule: datagrams dropped when the bucket is empty. The
        // fake answers the UDP ASSOCIATE with the test-owned BSRV endpoint.
        // Capacity must exceed the datagram so the post-Resize refill can
        // actually afford it; the bucket is drained to the empty state first.
        var bucket = new TokenBucket(bytesPerSecond: 1, capacityBytes: 1000);
        while (bucket.TryConsume(1)) { }
        using var bsrv = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int bsrvPort = ((IPEndPoint)bsrv.Client.LocalEndPoint!).Port;
        using var fake = new FakeUdpBulkReturn(bsrvPort);
        using var relay = new BulkRelay(bucket, fake.Port, password: "s3cret");
        using var cts = new CancellationTokenSource();
        var run = relay.RunAsync(cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, relay.Port);
        var control = client.GetStream();
        await Authenticate(control);
        await control.WriteAsync(new byte[] { 5, 3, 0, 1, 127, 0, 0, 1, 0, 0 });
        var reply = await ReadAsync(control, 10);
        Assert.Equal(5, reply[0]);
        Assert.Equal(0, reply[1]);
        int relayUdpPort = reply[8] * 256 + reply[9];
        using var udp = new UdpClient();
        var datagram = new byte[] { 0, 0, 0, 1, 127, 0, 0, 1, 0x1f, 0x90 }
            .Concat(Encoding.ASCII.GetBytes("quic-probe")).ToArray();
        await udp.SendAsync(datagram, new IPEndPoint(IPAddress.Loopback, relayUdpPort));
        // Bucket empty (rate 1 B/s, zero capacity): the datagram must be dropped.
        using (var probe = CancellationTokenSource.CreateLinkedTokenSource(cts.Token))
        {
            probe.CancelAfter(TimeSpan.FromMilliseconds(400));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => bsrv.ReceiveAsync(probe.Token).AsTask());
        }
        // Resize grants budget: the next datagram must reach the BSRV intact.
        bucket.Resize(100_000_000);
        await Task.Delay(50);
        await udp.SendAsync(datagram, new IPEndPoint(IPAddress.Loopback, relayUdpPort));
        using (var received = CancellationTokenSource.CreateLinkedTokenSource(cts.Token))
        {
            received.CancelAfter(TimeSpan.FromSeconds(5));
            var packet = await bsrv.ReceiveAsync(received.Token);
            Assert.Equal(datagram, packet.Buffer);
        }
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Relay_AuthenticatesInboundClients_WhenCredentialsOffered()
    {
        using var fake = new FakeBulkReturn();
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var relay = new BulkRelay(bucket, fake.Port, password: "s3cret");
        using var cts = new CancellationTokenSource();
        var run = relay.RunAsync(cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, relay.Port);
        var stream = client.GetStream();
        await Authenticate(stream);
        await stream.WriteAsync(new byte[] { 5, 1, 0, 1, 127, 0, 0, 1, 0x1f, 0x90 });
        var reply = await ReadAsync(stream, 10);
        Assert.Equal(0, reply[1]);
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Relay_ChargesBothDirectionsAgainstSharedBudget()
    {
        var bucket = new TokenBucket(0, 16);
        using var fake = new FakeBulkReturn();
        using var relay = new BulkRelay(bucket, fake.Port, password: "s3cret");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var run = relay.RunAsync(cts.Token);
        using var client = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, relay.Port, cts.Token);
        var stream = client.GetStream();
        await Authenticate(stream);
        await stream.WriteAsync(new byte[] { 5, 1, 0, 1, 127, 0, 0, 1, 0x1f, 0x90 }, cts.Token);
        Assert.Equal(0, (await ReadAsync(stream, 10))[1]);
        await stream.WriteAsync(new byte[8], cts.Token);
        await stream.ReadExactlyAsync(new byte[8], cts.Token);
        Assert.False(bucket.TryConsume(1));
        cts.Cancel();
        await run;
    }

    [Fact]
    public async Task Relay_RefusesWrongInboundCredentials()
    {
        // No fake needed: rejection happens before any upstream connect.
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var relay = new BulkRelay(bucket, returnPort: 21080, password: "s3cret");
        using var cts = new CancellationTokenSource();
        var run = relay.RunAsync(cts.Token);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, relay.Port);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 2 });
        Assert.Equal(new byte[] { 5, 2 }, await ReadAsync(stream, 2));
        var user = Encoding.ASCII.GetBytes("netcat-bulk");
        var wrong = Encoding.ASCII.GetBytes("wr0ng");
        await stream.WriteAsync(new byte[] { 1, (byte)user.Length }
            .Concat(user).Concat(new byte[] { (byte)wrong.Length }).Concat(wrong).ToArray());
        var buffer = new byte[2];
        Assert.Equal(0, await stream.ReadAsync(buffer)); // closed, no status
        cts.Cancel();
        await run;
    }

    private static async Task Authenticate(NetworkStream stream)
    {
        await stream.WriteAsync(new byte[] { 5, 1, 2 });
        Assert.Equal(new byte[] { 5, 2 }, await ReadAsync(stream, 2));
        var user = Encoding.ASCII.GetBytes("netcat-bulk");
        var pass = Encoding.ASCII.GetBytes("s3cret");
        await stream.WriteAsync(new byte[] { 1, (byte)user.Length }
            .Concat(user).Concat(new byte[] { (byte)pass.Length }).Concat(pass).ToArray());
        Assert.Equal(new byte[] { 1, 0 }, await ReadAsync(stream, 2));
    }

    private static async Task<byte[]> ReadAsync(NetworkStream stream, int count)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer);
        return buffer;
    }

    // Stands in for the sing-box bulk-return inbound: requires RFC 1929
    // credentials, answers CONNECT, then records and echoes one payload.
    private sealed class FakeBulkReturn : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly TaskCompletionSource<string[]> credentials = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<byte[]> payload = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        public Task<string[]> Credentials => credentials.Task;
        public Task<byte[]> Payload => payload.Task;

        public FakeBulkReturn()
        {
            listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var head = await ReadAsync(stream, 2);
                    var methods = await ReadAsync(stream, head[1]);
                    if (methods.Length > 0 && methods[0] == 2)
                    {
                        await stream.WriteAsync(new byte[] { 5, 2 });
                        if ((await ReadAsync(stream, 1))[0] != 1) throw new IOException("SOCKS auth version");
                        var user = await ReadAsync(stream, (await ReadAsync(stream, 1))[0]);
                        var pass = await ReadAsync(stream, (await ReadAsync(stream, 1))[0]);
                        credentials.TrySetResult([Encoding.ASCII.GetString(user), Encoding.ASCII.GetString(pass)]);
                        await stream.WriteAsync(new byte[] { 1, 0 });
                    }
                    else
                    {
                        await stream.WriteAsync(new byte[] { 5, 0 });
                    }
                    var request = await ReadAsync(stream, 4);
                    if (request[0] != 5 || request[1] != 1) throw new IOException("SOCKS request");
                    if (request[3] != 1) throw new IOException("SOCKS address type");
                    await ReadAsync(stream, 6);
                    await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
                    var buffer = new byte[64];
                    var count = await stream.ReadAsync(buffer);
                    payload.TrySetResult(buffer.AsMemory(0, count).ToArray());
                    await stream.WriteAsync(buffer.AsMemory(0, count));
                }
                catch { }
            });
        }

        public void Dispose() => listener.Stop();
    }

    // Strictly requires the no-auth method: proves users were omitted upstream.
    private sealed class FakeOpenBulkReturn : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly TaskCompletionSource<byte[]> payload = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        public Task<byte[]> Payload => payload.Task;

        public FakeOpenBulkReturn()
        {
            listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var head = await ReadAsync(stream, 2);
                    var methods = await ReadAsync(stream, head[1]);
                    if (methods.Length == 0 || methods[0] != 0) throw new IOException("users must be omitted");
                    await stream.WriteAsync(new byte[] { 5, 0 });
                    var request = await ReadAsync(stream, 4);
                    if (request[0] != 5 || request[1] != 1) throw new IOException("SOCKS request");
                    if (request[3] != 1) throw new IOException("SOCKS address type");
                    await ReadAsync(stream, 6);
                    await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
                    var buffer = new byte[64];
                    var count = await stream.ReadAsync(buffer);
                    payload.TrySetResult(buffer.AsMemory(0, count).ToArray());
                }
                catch { }
            });
        }

        public void Dispose() => listener.Stop();
    }

    // Answers the UDP ASSOCIATE with the test-owned BSRV endpoint, then keeps
    // the association control connection open until the peer closes it.
    private sealed class FakeUdpBulkReturn : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public FakeUdpBulkReturn(int bsrvPort)
        {
            listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var head = await ReadAsync(stream, 2);
                    var methods = await ReadAsync(stream, head[1]);
                    if (methods.Length == 0 || methods[0] != 2) throw new IOException("SOCKS auth required");
                    await stream.WriteAsync(new byte[] { 5, 2 });
                    if ((await ReadAsync(stream, 1))[0] != 1) throw new IOException("SOCKS auth version");
                    await ReadAsync(stream, (await ReadAsync(stream, 1))[0]);
                    await ReadAsync(stream, (await ReadAsync(stream, 1))[0]);
                    await stream.WriteAsync(new byte[] { 1, 0 });
                    var request = await ReadAsync(stream, 10);
                    if (request[0] != 5 || request[1] != 3) throw new IOException("SOCKS associate");
                    await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, (byte)(bsrvPort >> 8), (byte)bsrvPort });
                    var drain = new byte[256];
                    while (await stream.ReadAsync(drain) > 0) { }
                }
                catch { }
            });
        }

        public void Dispose() => listener.Stop();
    }
}