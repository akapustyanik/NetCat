using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace NetCat.Network;

// Token-bucket-shaped SOCKS forwarder for background ("bulk") traffic.
// sing-box routes catch-all traffic into the bulk outbound, which lands on this
// relay's own loopback port; the relay paces every direction through the shared
// TokenBucket and forwards to the authenticated bulk-return inbound, so normal
// routing (direct/vpn/openvpn) downstream is preserved while background
// bandwidth is shaped (design §3.1-3.2). The same class serves the per-capped
// relays (Task 7): one instance per capped entry with a static TokenBucket
// sized by LimitMbit; the bulk-return target is shared by all relays.
// Listener pattern follows GuardedVpnGateway: PortStartup.BindTcp,
// LocalSocksAdmission, TcpListenerRecovery.AcceptAsync; the un-paced
// TcpRelay.CopyAsync pump is replaced by bucket-paced copies.
// A null password degrades to an unauthenticated upstream handshake (mirrors
// the bulk-return inbound's users-less config); nothing here throws from the
// steady-state path, and no secret is ever logged.
public sealed class BulkRelay : IDisposable
{
    // Fixed SOCKS5 identity presented to the bulk-return inbound (RFC 1929),
    // mirroring the netcat-bulk users emitted by SingBoxConfig.
    public const string Username = "netcat-bulk";

    // Recheck paused or throttled streams after a rate change without spinning.
    private static readonly TimeSpan IdleRecheck = TimeSpan.FromMilliseconds(50);

    private readonly TokenBucket bucket;
    private readonly TimeProvider time;
    private readonly TcpListener listener;
    private readonly CancellationTokenSource lifetime = new();
    private readonly LocalSocksAdmission admission = new();
    private readonly ConcurrentDictionary<long, TcpClient> clients = new();
    private readonly int returnPort;
    private readonly string? password;
    private long sequence;
    private int disposed;

    // Own loopback listener port — the sing-box bulk outbound target.
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public BulkRelay(TokenBucket bucket, int returnPort, TimeProvider? time = null, string? password = null)
    {
        this.bucket = bucket ?? throw new ArgumentNullException(nameof(bucket));
        this.returnPort = returnPort;
        this.time = time ?? TimeProvider.System;
        this.password = password;
        listener = PortStartup.BindTcp();
    }

    // Accept loop; serve connections until the token is cancelled or disposed.
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
            while (!linked.IsCancellationRequested)
            {
                var client = await TcpListenerRecovery.AcceptAsync(listener, linked.Token);
                var lease = admission.TryAccept();
                if (lease == null) { client.Dispose(); continue; }
                _ = ServeAsync(client, lease, linked.Token);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task ServeAsync(TcpClient client, LocalSocksAdmission.Lease lease, CancellationToken ct)
    {
        long id = Interlocked.Increment(ref sequence);
        clients[id] = client;
        using (lease)
        using (client)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        try
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var stream = client.GetStream();
            await AuthenticateAsync(stream, timeout.Token);
            var header = await ReadAsync(stream, 4, timeout.Token);
            if (header[0] != 5 || header[2] != 0) throw new IOException("SOCKS request");
            var target = await ReadTargetAsync(stream, header[3], timeout.Token);
            if (!lease.Promote(header[1] == 3)) throw new IOException("Bulk relay capacity reached");
            if (header[1] == 3)
            {
                timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                var remotePort = ((IPEndPoint)client.Client.RemoteEndPoint!).Port;
                int peerPid = LocalListener.ConnectedOwner(remotePort, Port);
                if (peerPid <= 0) throw new IOException("Unknown local UDP control owner");
                await ServeUdpAsync(stream, peerPid, timeout.Token);
                return;
            }
            if (header[1] != 1) throw new IOException("SOCKS command");
            using var upstream = await ConnectUpstreamAsync(timeout.Token);
            var remote = upstream.GetStream();
            await remote.WriteAsync(new byte[] { 5, 1, 0 }.Concat(target.Wire).ToArray(), timeout.Token);
            var reply = await ReadAsync(remote, 4, timeout.Token);
            if (reply[0] != 5 || reply[1] != 0) throw new IOException("Bulk return refused");
            var bound = await ReadTargetAsync(remote, reply[3], timeout.Token);
            await stream.WriteAsync(reply.Take(3).Concat(bound.Wire).ToArray(), timeout.Token);
            timeout.CancelAfter(Timeout.InfiniteTimeSpan);
            await PumpAsync(client, upstream, timeout.Token);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or System.ComponentModel.Win32Exception) { }
        finally { clients.TryRemove(id, out _); }
    }

    private async Task AuthenticateAsync(Stream stream, CancellationToken ct)
    {
        var head = await ReadAsync(stream, 2, ct);
        if (head[0] != 5) throw new IOException("SOCKS version");
        var methods = await ReadAsync(stream, head[1], ct);
        byte required = password == null ? (byte)0 : (byte)2;
        if (!methods.Contains(required))
        {
            await stream.WriteAsync(new byte[] { 5, 255 }, ct);
            throw new IOException("Required SOCKS authentication method unavailable");
        }
        await stream.WriteAsync(new byte[] { 5, required }, ct);
        if (password == null) return;
        if ((await ReadAsync(stream, 1, ct))[0] != 1) throw new IOException("SOCKS auth version");
        var user = await ReadAsync(stream, (await ReadAsync(stream, 1, ct))[0], ct);
        var pass = await ReadAsync(stream, (await ReadAsync(stream, 1, ct))[0], ct);
        if (password != null
            && (!CryptographicOperations.FixedTimeEquals(user, Encoding.ASCII.GetBytes(Username))
                || !CryptographicOperations.FixedTimeEquals(pass, Encoding.ASCII.GetBytes(password))))
            throw new IOException("SOCKS authentication failed");
        await stream.WriteAsync(new byte[] { 1, 0 }, ct);
    }

    // Outbound (relay => bulk-return): present netcat-bulk/<password> per RFC
    // 1929; a null password omits users entirely (degraded but valid, mirroring
    // the users-less bulk-return inbound config).
    private async Task<TcpClient> ConnectUpstreamAsync(CancellationToken ct)
    {
        var client = await PortStartup.ConnectLoopbackAsync(new IPEndPoint(IPAddress.Loopback, returnPort), ct);
        try
        {
            var stream = client.GetStream();
            if (password == null)
            {
                await stream.WriteAsync(new byte[] { 5, 1, 0 }, ct);
                var method = await ReadAsync(stream, 2, ct);
                if (method[0] != 5 || method[1] != 0) throw new IOException("Bulk return authentication");
            }
            else
            {
                await stream.WriteAsync(new byte[] { 5, 1, 2 }, ct);
                var method = await ReadAsync(stream, 2, ct);
                if (method[0] != 5 || method[1] != 2) throw new IOException("Bulk return authentication required");
                var user = Encoding.ASCII.GetBytes(Username);
                var pass = Encoding.ASCII.GetBytes(password);
                await stream.WriteAsync(new byte[] { 1, (byte)user.Length }.Concat(user).Concat(new byte[] { (byte)pass.Length }).Concat(pass).ToArray(), ct);
                var auth = await ReadAsync(stream, 2, ct);
                if (auth[0] != 1 || auth[1] != 0) throw new IOException("Bulk return authentication failed");
            }
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    // Paced replacement for TcpRelay.CopyAsync. Bucket capacity must be at
    // least one read chunk (16 KiB): a chunk larger than the capacity could
    // never be afforded, so bucket owners (Tasks 6-7) size capacity accordingly.
    private async Task PumpAsync(TcpClient client, TcpClient upstream, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var clientStream = client.GetStream();
        var upstreamStream = upstream.GetStream();
        async Task CopyPaced(NetworkStream from, NetworkStream to, Socket peer)
        {
            try
            {
                var buffer = new byte[16384];
                int count;
                while ((count = await from.ReadAsync(buffer, stop.Token)) > 0)
                {
                    while (!bucket.TryConsume(count))
                    {
                        var wait = bucket.DelayFor(count);
                        if (wait == TimeSpan.Zero) continue;
                        // Never spin on sub-millisecond delays, or sleep through a rate change.
                        await Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp(wait.TotalMilliseconds, 1, IdleRecheck.TotalMilliseconds)), time, stop.Token);
                    }
                    await to.WriteAsync(buffer.AsMemory(0, count), stop.Token);
                }
                peer.Shutdown(SocketShutdown.Send);
            }
            catch { stop.Cancel(); throw; }
        }
        await Task.WhenAll(CopyPaced(clientStream, upstreamStream, upstream.Client),
                              CopyPaced(upstreamStream, clientStream, client.Client));
    }

    // UDP ASSOCIATE: datagrams the bucket cannot afford are dropped; the
    // sender's congestion control backs off (coarse by design for bulk, §3.2).
    private async Task ServeUdpAsync(NetworkStream control, int peerPid, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        setup.CancelAfter(TimeSpan.FromSeconds(10));
        using var upstream = await ConnectUpstreamAsync(setup.Token);
        var remote = upstream.GetStream();
        await remote.WriteAsync(new byte[] { 5, 3, 0, 1, 127, 0, 0, 1, 0, 0 }, setup.Token);
        var reply = await ReadAsync(remote, 4, setup.Token);
        if (reply[0] != 5 || reply[1] != 0) throw new IOException("Bulk return UDP refused");
        var bound = await ReadTargetAsync(remote, reply[3], setup.Token);
        if (!IPAddress.TryParse(bound.Host, out var address) || !IPAddress.IsLoopback(address))
            throw new IOException("Nonlocal bulk UDP return");
        int upstreamPort = bound.Wire[^2] * 256 + bound.Wire[^1];
        using var outgoing = SocketStartup.CreateLoopbackUdp(u => u.Connect(address, upstreamPort));
        using var incoming = PortStartup.BindLoopbackUdp();
        SocketStartup.DisableUdpConnReset(incoming);
        int port = ((IPEndPoint)incoming.Client.LocalEndPoint!).Port;
        await control.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, (byte)(port >> 8), (byte)port }, ct);
        IPEndPoint? peer = null;
        long lastCheck = 0;
        async Task Watch(Stream stream) { try { await stream.ReadAsync(new byte[1], stop.Token); } finally { stop.Cancel(); } }
        async Task Send()
        {
            while (!stop.IsCancellationRequested)
            {
                var packet = await incoming.ReceiveAsync(stop.Token);
                if (!IPAddress.IsLoopback(packet.RemoteEndPoint.Address)) continue;
                if (peer != null && !peer.Equals(packet.RemoteEndPoint)) continue;
                if (peer == null || Environment.TickCount64 - lastCheck >= 2000)
                {
                    if (LocalListener.UdpOwner(packet.RemoteEndPoint) != peerPid) continue;
                    lastCheck = Environment.TickCount64;
                }
                var b = packet.Buffer;
                if (b.Length < 4 || b[0] != 0 || b[1] != 0 || b[2] != 0) continue;
                peer ??= packet.RemoteEndPoint;
                if (!bucket.TryConsume(b.Length)) continue; // drop when the bucket is empty
                await outgoing.SendAsync(b, stop.Token);
            }
        }
        async Task Receive()
        {
            while (!stop.IsCancellationRequested)
            {
                var packet = await outgoing.ReceiveAsync(stop.Token);
                if (peer != null && bucket.TryConsume(packet.Buffer.Length))
                    await incoming.SendAsync(packet.Buffer, peer, stop.Token);
            }
        }
        var tasks = new[] { Watch(control), Watch(remote), Send(), Receive() };
        try { await await Task.WhenAny(tasks); }
        finally { stop.Cancel(); try { await Task.WhenAll(tasks); } catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { } }
    }

    private static async Task<byte[]> ReadAsync(Stream stream, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer, ct);
        return buffer;
    }

    private static async Task<(byte[] Wire, string Host)> ReadTargetAsync(Stream stream, byte type, CancellationToken ct)
    {
        byte[] address; byte[] prefix = [type];
        if (type == 3)
        {
            byte length = (await ReadAsync(stream, 1, ct))[0];
            if (length == 0) throw new IOException("Empty SOCKS name");
            prefix = [type, length];
            address = await ReadAsync(stream, length, ct);
        }
        else address = await ReadAsync(stream, type == 1 ? 4 : type == 4 ? 16 : throw new IOException("SOCKS address type"), ct);
        var port = await ReadAsync(stream, 2, ct);
        return (prefix.Concat(address).Concat(port).ToArray(), type == 3 ? Encoding.UTF8.GetString(address) : new IPAddress(address).ToString());
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        listener.Stop();
        foreach (var client in clients.Values) client.Dispose();
        lifetime.Dispose();
    }
}