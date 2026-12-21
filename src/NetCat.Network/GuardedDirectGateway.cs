using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using NetCat.Core;

namespace NetCat.Network;

// Fixed authenticated SOCKS endpoint in the main config. Every automatic direct
// send consults in-process ownership, independently of native rule-set reload.
// User-authored Direct rules use the explicit physical outbound instead.
internal sealed record PhysicalEgressEvidence(IPAddress Destination,int Port,string LocalAddress,int InterfaceIndex);

internal sealed class GuardedDirectGateway : IDisposable
{
    internal Action<PhysicalEgressEvidence>? EgressObserved {get;set;}
    internal Func<int, bool>? AuthorizeClientPid { get; init; }
    // NET-3c: supervisory output — accept-loop restarts and serve faults with
    // their reasons. Wired by the host into the shared diagnostic log; null
    // keeps the gateway quiet (pattern CorporateDnsGuard.Log, NET-2a).
    public Action<string>? Log { get; set; }
    private readonly TcpListener listener = PortStartup.BindTcp();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Func<TcpListener, CancellationToken, ValueTask<TcpClient>>? acceptTcp;
    private readonly object gate = new();
    private readonly Dictionary<(Guid Profile, long Generation), string[]> candidates = [];
    private string[] known = [];
    private (uint Network, int Length)[] blocked = [];
    private NetworkSnapshot? physical;
    private readonly ConcurrentDictionary<long, (IPAddress? Destination, CancellationTokenSource Stop)> sessions = new();
    private long sequence;
    private bool protectionEnabled = true;
    private readonly LocalSocksAdmission admission = new();

    public CorporateDomainGuard DomainGuard { get; }
    public string Username { get; } = "netcat-direct";
    public string Password { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public GuardedDirectGateway(CorporateDomainGuard? domainGuard = null,
        Func<TcpListener, CancellationToken, ValueTask<TcpClient>>? acceptTcp = null)
    {
        DomainGuard = domainGuard ?? new();
        this.acceptTcp = acceptTcp;
        // NET-3c/NET-5d: the accept loop is supervised — a crash is logged with
        // its reason and restarted instead of leaving the bound port deaf.
        _ = LoopSupervisor.SuperviseAsync("direct-accept", lifetime.Token, line => Log?.Invoke(line), AcceptAsync);
    }

    public void Bind(NetworkSnapshot value) { lock (gate) physical = value; }
    public void SetProtectionEnabled(bool value)
    {
        lock (gate)
        {
            protectionEnabled = value;
            if (!value) { known = []; candidates.Clear(); }
            Rebuild();
        }
    }

    public void Candidate(Guid profile, long generation, IReadOnlyList<string> prefixes)
    {
        lock (gate) { if (!protectionEnabled) return; candidates[(profile, generation)] = prefixes.ToArray(); Rebuild(); }
    }

    public void ClearCandidate(Guid profile, long generation)
    {
        lock (gate) { candidates.Remove((profile, generation)); Rebuild(); }
    }

    public void Update(AppSettings settings, OpenVpnLink? link, OpenVpnOwnership ownership)
    {
        lock (gate)
        {
            DomainGuard.Prepare(settings);
            var ids = settings.Profiles.Where(p => p.IsOpenVpn).Select(p => p.Id).ToHashSet();
            foreach (var id in candidates.Keys.Where(id => !ids.Contains(id.Profile)).ToArray()) candidates.Remove(id);
            if (link?.ProfileId is { } active) candidates.Remove((active, link.Generation));
            known = protectionEnabled ? ownership.Known : [];
            Rebuild();
        }
    }

    private void Rebuild()
    {
        blocked = (protectionEnabled ? known.Concat(candidates.Values.SelectMany(x => x)) : []).Distinct().Select(prefix => {
            var parts = prefix.Split('/'); var ip = OpenVpnPushParser.Ipv4(parts[0]); int bits = int.Parse(parts[1]);
            return (System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes()), bits);
        }).ToArray();
        foreach (var session in sessions.Values) if (session.Destination != null && Blocked(session.Destination)) { try { session.Stop.Cancel(); } catch (ObjectDisposedException) { } }
    }

    private bool Blocked(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        uint value = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());
        return blocked.Any(p => p.Length == 0 || (value & (uint.MaxValue << (32 - p.Length))) == p.Network);
    }

    private async Task AcceptAsync()
    {
        try { while (!lifetime.IsCancellationRequested) { var client = await TcpListenerRecovery.AcceptAsync(listener, lifetime.Token, acceptTcp); var lease=admission.TryAccept(); if(lease==null){client.Dispose();continue;} LoopSupervisor.Observe(ServeAsync(client,lease), Log); } }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // NET-3c/NET-5d: this family ends the loop on shutdown; anything
            // else (e.g. a non-transient accept failure) is rethrown so the
            // supervisor logs the reason and restarts the loop instead of
            // leaving the bound port deaf forever.
            if (!lifetime.IsCancellationRequested) throw;
        }
    }

    private static async Task<byte> Byte(Stream stream, CancellationToken ct) { var b = new byte[1]; await stream.ReadExactlyAsync(b, ct); return b[0]; }
    private static async Task<byte[]> Bytes(Stream stream, int count, CancellationToken ct) { var b = new byte[count]; await stream.ReadExactlyAsync(b, ct); return b; }
    private static async Task<(string Host, int Port)> Address(Stream stream, byte type, CancellationToken ct)
    {
        string host = type switch { 1 => new IPAddress(await Bytes(stream, 4, ct)).ToString(), 4 => new IPAddress(await Bytes(stream, 16, ct)).ToString(), 3 => Encoding.UTF8.GetString(await Bytes(stream, await Byte(stream, ct), ct)), _ => throw new IOException("SOCKS address") };
        var p = await Bytes(stream, 2, ct); return (host, p[0] * 256 + p[1]);
    }

    public Func<string, CancellationToken, Task<IPAddress[]>>? ResolveHostOverride { get; set; }

    private async Task<IPAddress> Resolve(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var ip)) return ip;
        if (DomainGuard.IsCorporate(host)) throw new IOException("Corporate destination cannot use automatic direct.");
        var addresses = ResolveHostOverride != null ? await ResolveHostOverride(host, ct) : await Dns.GetHostAddressesAsync(host, ct);
        lock (gate) { if (addresses.Any(Blocked)) throw new IOException("Corporate destination cannot use automatic direct."); }
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.First();
    }

    private void BindSocket(Socket socket)
    {
        var binding = physical ?? throw new IOException("Direct binding unavailable.");
        if (socket.AddressFamily == AddressFamily.InterNetwork)
        {
            var localIp = IPAddress.Parse(binding.Address);
            PortAllocator.BindOutbound(socket, localIp);
            if (OperatingSystem.IsWindows()) socket.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, IPAddress.HostToNetworkOrder(binding.Index));
        }
        else
        {
            if (!binding.HasIpv6DefaultRoute) throw new IOException("IPv6 physical binding unavailable.");
            PortAllocator.BindOutbound(socket, IPAddress.IPv6Any);
            if (OperatingSystem.IsWindows()) socket.SetSocketOption(SocketOptionLevel.IPv6, (SocketOptionName)31, binding.Index);
        }
    }

    private async Task ServeAsync(TcpClient client,LocalSocksAdmission.Lease lease)
    {
        using (lease)
        using (client)
        using (var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
        {
            long id = Interlocked.Increment(ref sequence); sessions[id] = (null, stop);
            try
            {
                if (client.Client.RemoteEndPoint is not IPEndPoint peer || !IPAddress.IsLoopback(peer.Address)) return;
                int peerPid = LocalListener.ConnectedOwner(peer.Port, Port);
                if (AuthorizeClientPid is { } authorize && (peerPid <= 0 || !authorize(peerPid))) return;

                var stream = client.GetStream(); using var handshake = CancellationTokenSource.CreateLinkedTokenSource(stop.Token); handshake.CancelAfter(TimeSpan.FromSeconds(5)); var ct = handshake.Token;
                if (await Byte(stream, ct) != 5) throw new IOException("SOCKS version");
                var methods = await Bytes(stream, await Byte(stream, ct), ct); if (!methods.Contains((byte)2)) throw new IOException("SOCKS authentication required");
                await stream.WriteAsync(new byte[] { 5, 2 }, ct);
                if (await Byte(stream, ct) != 1) throw new IOException("SOCKS auth version");
                var user = await Bytes(stream, await Byte(stream, ct), ct); var password = await Bytes(stream, await Byte(stream, ct), ct);
                if (!CryptographicOperations.FixedTimeEquals(user, Encoding.ASCII.GetBytes(Username)) || !CryptographicOperations.FixedTimeEquals(password, Encoding.ASCII.GetBytes(Password))) throw new IOException("SOCKS authentication failed");
                await stream.WriteAsync(new byte[] { 1, 0 }, ct); var header = await Bytes(stream, 4, ct);
                if (header[0] != 5 || header[2] != 0) throw new IOException("SOCKS request");
                var target = await Address(stream, header[3], ct);
                if(!lease.Promote(header[1]==3))throw new IOException("Direct gateway transport capacity reached");
                if (header[1] == 3)
                {
                    if (!IPAddress.TryParse(target.Host, out var requestedIp) ||
                        !(IPAddress.IsLoopback(requestedIp) || requestedIp.Equals(IPAddress.Any) || requestedIp.Equals(IPAddress.IPv6Any)))
                        throw new IOException("Invalid UDP association");
                    await UdpAssociation(stream, target, peerPid, stop.Token);
                    return;
                }
                if (header[1] != 1) throw new IOException("SOCKS command");
                if (target.Port == 0) throw new IOException("SOCKS port");
                if (DomainGuard.IsCorporate(target.Host)) throw new IOException("Corporate destination cannot use automatic direct.");
                var ip = await Resolve(target.Host, ct);
                TcpClient? remote = null;
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    remote = new TcpClient(ip.AddressFamily);
                    try
                    {
                        Task connecting; int boundInterface = 0;
                        lock (gate)
                        {
                            if (Blocked(ip)) throw new IOException("Corporate destination cannot use automatic direct.");
                            sessions[id] = (ip, stop); BindSocket(remote.Client); boundInterface = physical!.Index; connecting = remote.ConnectAsync(ip, target.Port, stop.Token).AsTask();
                        }
                        await connecting.WaitAsync(TimeSpan.FromSeconds(10), stop.Token);
                        if (EgressObserved is { } observer)
                            try { observer(new(ip, target.Port, ((IPEndPoint)remote.Client.LocalEndPoint!).Address.ToString(), boundInterface)); } catch { }
                        break;
                    }
                    catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse && attempt < 9)
                    {
                        remote.Dispose();
                        remote = null;
                    }
                    catch
                    {
                        remote.Dispose();
                        throw;
                    }
                }
                if (remote == null) throw new SocketException((int)SocketError.AccessDenied);
                using (remote)
                {
                    await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, stop.Token);
                    await TcpRelay.CopyAsync(client, remote, stop.Token);
                }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or TimeoutException or InvalidOperationException) { }
            finally { sessions.TryRemove(id, out _); }
        }
    }

    private static bool TryParseUdpDatagram(ReadOnlySpan<byte> packet, out string host, out int port, out int payloadOffset)
    {
        host = "";
        port = 0;
        payloadOffset = 0;
        if (packet.Length < 10 || packet[0] != 0 || packet[1] != 0 || packet[2] != 0)
            return false;

        int pos = 4;
        switch (packet[3])
        {
            case 1:
                if (packet.Length < pos + 4 + 2) return false;
                host = new IPAddress(packet.Slice(pos, 4)).ToString();
                pos += 4;
                break;
            case 4:
                if (packet.Length < pos + 16 + 2) return false;
                host = new IPAddress(packet.Slice(pos, 16)).ToString();
                pos += 16;
                break;
            case 3:
                if (packet.Length < pos + 1) return false;
                int len = packet[pos++];
                if (len == 0 || packet.Length < pos + len + 2) return false;
                host = Encoding.UTF8.GetString(packet.Slice(pos, len));
                pos += len;
                break;
            default:
                return false;
        }

        port = packet[pos] * 256 + packet[pos + 1];
        payloadOffset = pos + 2;
        return port != 0;
    }

    private async Task UdpAssociation(NetworkStream control, (string Host, int Port) requested, int peerPid, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var local = PortStartup.BindLoopbackUdp();
        SocketStartup.DisableUdpConnReset(local);
        var port = ((IPEndPoint)local.Client.LocalEndPoint!).Port;
        await control.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, (byte)(port >> 8), (byte)port }, ct);
        var peers = new Dictionary<IPEndPoint, long>(); var sockets = new Dictionary<AddressFamily, UdpClient>(); var tasks = new List<Task>(); IPEndPoint? source = null;
        bool sourceVerified = false;
        long lastUdpVerifyTicks = 0;
        long lastPeerPruneTicks = Environment.TickCount64;
        var reader = Task.Run(async () => { try { await control.ReadAsync(new byte[1], linked.Token); } finally { linked.Cancel(); } }, CancellationToken.None);
        try
        {
            while (!linked.IsCancellationRequested)
            {
                var packet = await local.ReceiveAsync(linked.Token);
                if (!IPAddress.IsLoopback(packet.RemoteEndPoint.Address) || (requested.Port != 0 && packet.RemoteEndPoint.Port != requested.Port)) continue;
                if (source != null && !source.Equals(packet.RemoteEndPoint)) continue;
                long nowTicks = Environment.TickCount64;
                if ((AuthorizeClientPid != null || peerPid > 0) && (!sourceVerified || nowTicks - lastUdpVerifyTicks >= 2000))
                {
                    int udpPid = LocalListener.UdpOwner(packet.RemoteEndPoint);
                    if (peerPid > 0 && udpPid != peerPid) continue;
                    if (AuthorizeClientPid is { } authorize && (udpPid <= 0 || !authorize(udpPid))) continue;
                    sourceVerified = true;
                    lastUdpVerifyTicks = nowTicks;
                }
                source ??= packet.RemoteEndPoint;
                if (!TryParseUdpDatagram(packet.Buffer, out var destHost, out var destPort, out var payloadOffset)) continue;
                if (DomainGuard.IsCorporate(destHost)) continue;
                IPAddress ip;
                if (!IPAddress.TryParse(destHost, out ip!))
                {
                    try { ip = await Resolve(destHost, linked.Token); }
                    catch (Exception e) when (!linked.IsCancellationRequested && e is IOException or SocketException or InvalidOperationException) { continue; }
                }
                if (ip.AddressFamily == AddressFamily.InterNetworkV6 && physical is { HasIpv6DefaultRoute: false }) continue;
                var endpoint = new IPEndPoint(ip, destPort);
                var payloadLen = packet.Buffer.Length - payloadOffset;
                var payload = new byte[payloadLen];
                Buffer.BlockCopy(packet.Buffer, payloadOffset, payload, 0, payloadLen);
                ValueTask<int> send;
                lock (gate)
                {
                    long now = Environment.TickCount64;
                    if (peers.Count > 0 && (peers.Count >= 200 || now - lastPeerPruneTicks >= 5000))
                    {
                        lastPeerPruneTicks = now;
                        foreach (var old in peers.Where(p => now - p.Value > 30000).Select(p => p.Key).ToArray()) peers.Remove(old);
                    }
                    if (Blocked(ip) || !peers.ContainsKey(endpoint) && peers.Count >= 256) continue; peers[endpoint] = now;
                    if (!sockets.TryGetValue(ip.AddressFamily, out var remote))
                    {
                        remote = SocketStartup.CreateUdp(ip.AddressFamily, c => BindSocket(c.Client)); sockets[ip.AddressFamily] = remote;
                        tasks.Add(ReturnUdp(remote, local, source, peers, linked.Token));
                    }
                    send = remote.SendAsync(payload, endpoint, linked.Token);
                }
                try { await send; }
                catch (SocketException) when (!linked.IsCancellationRequested) { }
            }
        }
        finally
        {
            linked.Cancel(); foreach (var socket in sockets.Values) socket.Dispose();
            try { await Task.WhenAll(tasks.Append(reader)); } catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    private async Task ReturnUdp(UdpClient remote, UdpClient local, IPEndPoint source, Dictionary<IPEndPoint, long> peers, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult packet;
            try { packet = await remote.ReceiveAsync(ct); }
            catch (SocketException) when (!ct.IsCancellationRequested) { continue; }
            var ip = packet.RemoteEndPoint.Address;
            lock (gate) if (Blocked(ip) || !peers.TryGetValue(packet.RemoteEndPoint, out var last) || Environment.TickCount64 - last > 30000) continue;
            int port = packet.RemoteEndPoint.Port;
            int addrLen = ip.AddressFamily == AddressFamily.InterNetwork ? 4 : 16;
            var response = new byte[4 + addrLen + 2 + packet.Buffer.Length];
            response[3] = addrLen == 4 ? (byte)1 : (byte)4;
            ip.TryWriteBytes(response.AsSpan(4, addrLen), out _);
            response[4 + addrLen] = (byte)(port >> 8);
            response[4 + addrLen + 1] = (byte)port;
            Buffer.BlockCopy(packet.Buffer, 0, response, 4 + addrLen + 2, packet.Buffer.Length);
            await local.SendAsync(response, source, ct);
        }
    }

    private bool disposed;
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
        }
        try { lifetime.Cancel(); } catch (ObjectDisposedException) { }
        try { listener.Stop(); } catch { }
        foreach (var s in sessions.Values)
        {
            try { s.Stop.Cancel(); } catch (ObjectDisposedException) { }
        }
        sessions.Clear();
        try { lifetime.Dispose(); } catch (ObjectDisposedException) { }
    }
}
