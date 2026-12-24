using System.Net;
using System.Net.Sockets;
using System.Text;
using NetCat.Core;
using NetCat.Engine;

namespace NetCat.Network;

// Fixed main-core DNS transports. Native domain-rule reload can lag behind an
// edit: the ordinary-resolver path must synchronously reject the new suffix.
// Corporate resolution still uses the existing authenticated sidecar path.
public sealed class CorporateDnsGuard : IDisposable
{
    private readonly object gate = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim capacity = new(256);
    private readonly Endpoint direct, vpn;
    private readonly Func<UdpClient, CancellationToken, ValueTask<UdpReceiveResult>> receiveUdp;
    private readonly Func<TcpListener, CancellationToken, ValueTask<TcpClient>> acceptTcp;
    public CorporateDomainGuard DomainGuard { get; }
    // NET-2a: supervisory output — loop restarts with their reasons. Wired by
    // RouterService into the shared diagnostic log; null keeps the guard quiet.
    public Action<string>? Log { get; set; }

    private sealed class Endpoint(TcpListener tcp, UdpClient udp, int returnPort)
    {
        public TcpListener Tcp { get; } = tcp;
        public UdpClient Udp { get; } = udp;
        public int ReturnPort = returnPort;
        public int Port => ((IPEndPoint)Tcp.LocalEndpoint).Port;
    }
    private readonly HashSet<int> retiredReturns = [];
    internal sealed record ReturnPorts(int Direct, int Vpn);
    public void RestoreReturnPorts(int directPort,int vpnPort)
    { lock(gate) { direct.ReturnPort=directPort;vpn.ReturnPort=vpnPort; } }

    public void ReallocateReturnPorts(params int[] excluded)
        => CommitReturnPorts(PlanReturnPorts(OpenVpnService.FreeTcpUdpPort, excluded));

    internal ReturnPorts PlanReturnPorts(Func<int> allocate, params int[] excluded)
    {
        lock (gate)
        {
            var taken = retiredReturns.Concat(excluded).Concat([DirectPort, VpnPort, direct.ReturnPort, vpn.ReturnPort]).Select(p => (int?)p).ToArray();
            int nextDirect = PortStartup.Distinct(allocate, taken);
            int nextVpn = PortStartup.Distinct(allocate, taken.Append(nextDirect).ToArray());
            return new(nextDirect, nextVpn);
        }
    }
    internal void CommitReturnPorts(ReturnPorts ports)
    {
        lock (gate)
        {
            retiredReturns.Add(direct.ReturnPort); retiredReturns.Add(vpn.ReturnPort);
            direct.ReturnPort = ports.Direct; vpn.ReturnPort = ports.Vpn;
        }
    }

    public int DirectPort => direct.Port;
    public int VpnPort => vpn.Port;
    public int DirectReturnPort => direct.ReturnPort;
    public int VpnReturnPort => vpn.ReturnPort;

    public CorporateDnsGuard(CorporateDomainGuard? domainGuard = null, Func<int>? allocatePort = null, IReadOnlyCollection<int>? excludedPorts = null,
        Func<UdpClient, CancellationToken, ValueTask<UdpReceiveResult>>? receiveUdp = null,
        Func<TcpListener, CancellationToken, ValueTask<TcpClient>>? acceptTcp = null)
    {
        this.receiveUdp = receiveUdp ?? ((socket, ct) => socket.ReceiveAsync(ct));
        this.acceptTcp = acceptTcp ?? ((listener, ct) => listener.AcceptTcpClientAsync(ct));
        DomainGuard = domainGuard ?? new();
        var excluded = excludedPorts ?? Array.Empty<int>();
        direct = Bind(allocatePort, excluded);
        try
        {
            vpn = Bind(allocatePort, excluded.Concat([direct.Port, direct.ReturnPort]).ToArray());
        }
        catch
        {
            direct.Tcp.Stop();
            direct.Udp.Dispose();
            throw;
        }
        _ = Supervise("udp-direct", () => UdpLoop(direct)); _ = Supervise("udp-vpn", () => UdpLoop(vpn));
        _ = Supervise("tcp-direct", () => TcpLoop(direct)); _ = Supervise("tcp-vpn", () => TcpLoop(vpn));
    }

    // NET-2a: the four loops are fire-and-forget for the guard's lifetime. An
    // unexpected failure used to end a loop silently: its port stayed bound but
    // deaf and the reason reached no log. The supervisor owns that decision —
    // every crash is logged with its reason and the loop restarts with a
    // bounded backoff; cancellation ends the supervision quietly.
    private async Task Supervise(string loop, Func<Task> body)
    {
        var ct = lifetime.Token;
        var delay = 100;
        while (!ct.IsCancellationRequested)
        {
            var started = Environment.TickCount64;
            try { await body().ConfigureAwait(false); return; }
            catch (Exception e)
            {
                if (ct.IsCancellationRequested) return;
                // A failing log slot must not fault the supervision itself.
                try { Log?.Invoke($"DNS_GUARD_LOOP_RESTART loop={loop} error={e.GetType().Name} reason={Reason(e)}"); }
                catch (Exception) { }
                // A loop that served for a while restarts promptly; the growing
                // delay applies to consecutive crashes only (cap 1 s).
                delay = Environment.TickCount64 - started < 1000 ? Math.Min(delay * 2, 1000) : 100;
                try { await Task.Delay(delay, ct).ConfigureAwait(false); }
                catch (Exception shutdown) when (shutdown is OperationCanceledException or ObjectDisposedException) { return; }
            }
        }
    }

    private static string Reason(Exception e) =>
        e is SocketException se ? se.SocketErrorCode.ToString() : ProcessHost.Redact(e.Message);

    private static Endpoint Bind(Func<int>? allocatePort, IReadOnlyCollection<int> excluded)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            var (tcp, udp) = PortAllocator.BindTcpUdpStaged();
            try
            {
                int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
                if(excluded.Contains(port)){tcp.Stop();udp.Dispose();continue;}
                int?[] excludedArray = excluded.Select(x => (int?)x).Concat([(int?)port]).ToArray();
                int returnPort = PortStartup.Distinct(allocatePort ?? OpenVpnService.FreeTcpUdpPort, excludedArray);
                return new(tcp, udp, returnPort);
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
            {
                tcp.Stop();
                udp.Dispose();
            }
            catch {tcp.Stop();udp.Dispose();throw;}
        }
        throw new IOException("Не удалось закрепить DNS-защиту OpenVPN.");
    }

    public void Prepare(AppSettings settings)
    {
        lock (gate)
        {
            DomainGuard.Prepare(settings);
        }
    }

    private static string Question(byte[] packet)
    {
        if (packet.Length < 17 || (packet[2] & 0xf8) != 0 || packet[4] != 0 || packet[5] != 1) throw new IOException("Invalid DNS question");
        int position = 12, total = 0; var labels = new List<string>();
        while (true)
        {
            if (position >= packet.Length) throw new IOException("Truncated DNS question");
            int length = packet[position++]; if (length == 0) break;
            // Queries generated by the native resolver have one uncompressed
            // question. Reject pointers/ambiguous forms rather than bypass guard.
            if (length > 63 || position + length > packet.Length || (total += length + 1) > 254) throw new IOException("Invalid DNS name");
            var span = packet.AsSpan(position, length);
            foreach (var value in span) if (value > 127 || value == 0 || value == '.') throw new IOException("Invalid DNS label");
            labels.Add(Encoding.ASCII.GetString(span).ToLowerInvariant()); position += length;
        }
        if (position + 4 > packet.Length) throw new IOException("Truncated DNS type");
        return string.Join('.', labels);
    }

    private static byte[] Refused(byte[] query)
    {
        var result = query.ToArray(); if (result.Length < 12) return [];
        result[2] = (byte)(0x80 | (result[2] & 1)); result[3] = 0x85;
        result[6] = result[7] = result[8] = result[9] = result[10] = result[11] = 0; return result;
    }

    private async Task<byte[]> Resolve(Endpoint endpoint, byte[] query, CancellationToken ct)
    {
        string name;
        try { name = Question(query); } catch (IOException) { return Refused(query); }
        using var upstream = SocketStartup.CreateLoopbackUdp(u => u.Connect(IPAddress.Loopback, endpoint.ReturnPort));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(3));
        long started; ValueTask<int> send;
        lock (gate)
        {
            if (DomainGuard.IsCorporate(name)) return Refused(query);
            started = DomainGuard.Revision;
            // Initiating the send and updating domain ownership use one lock.
            send = upstream.SendAsync(query, deadline.Token);
        }
        try
        {
            await send; var response = (await upstream.ReceiveAsync(deadline.Token)).Buffer;
            lock (gate)
            {
                if (started != DomainGuard.Revision && DomainGuard.IsCorporate(name)) return Refused(query);
                if (response.Length < 12 || response[0] != query[0] || response[1] != query[1] || (response[2] & 0x80) == 0) return Refused(query);
                return response;
            }
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { return Refused(query); }
    }

    private async Task UdpLoop(Endpoint endpoint)
    {
        var ct = lifetime.Token;
        var retryDelay = 100;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                UdpReceiveResult q;
                try
                {
                    q = await receiveUdp(endpoint.Udp, ct).ConfigureAwait(false);
                    retryDelay = 100;
                }
                catch (SocketException e) when (e.SocketErrorCode is
                    SocketError.NoBufferSpaceAvailable or SocketError.ConnectionAborted or SocketError.ConnectionReset or
                    SocketError.ConnectionRefused or SocketError.NetworkReset or
                    SocketError.NetworkDown or SocketError.Interrupted or SocketError.TryAgain or SocketError.TimedOut)
                {
                    // Resource exhaustion and UDP ICMP errors do not invalidate
                    // this bound listener. Keep ownership and resume receiving
                    // after resources recover; never spin or outlive disposal.
                    await Task.Delay(retryDelay, ct).ConfigureAwait(false);
                    retryDelay = Math.Min(retryDelay * 2, 1000);
                    continue;
                }
                if (!IPAddress.IsLoopback(q.RemoteEndPoint.Address) || !capacity.Wait(0)) continue;
                _ = AnswerUdp(endpoint, q);
            }
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // NET-2a: this family ends the loop on shutdown; anything else
            // (e.g. HostUnreachable outside the retry filter) is rethrown so the
            // supervisor logs the reason and restarts the loop instead of leaving
            // the bound port deaf forever.
            if (!ct.IsCancellationRequested) throw;
        }
    }

    private async Task AnswerUdp(Endpoint endpoint, UdpReceiveResult q)
    {
        try { var response = await Resolve(endpoint, q.Buffer, lifetime.Token); if (response.Length > 0) await endpoint.Udp.SendAsync(response, q.RemoteEndPoint, lifetime.Token); }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { }
        finally { capacity.Release(); }
    }

    private async Task TcpLoop(Endpoint endpoint)
    {
        try { while (!lifetime.IsCancellationRequested) { var client = await TcpListenerRecovery.AcceptAsync(endpoint.Tcp, lifetime.Token, acceptTcp); if (!capacity.Wait(0)) { client.Dispose(); continue; } _ = AnswerTcp(endpoint, client); } }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // NET-2a: as in UdpLoop — shutdown ends the loop quietly; anything
            // else is rethrown so the supervisor logs it and restarts the loop.
            if (!lifetime.IsCancellationRequested) throw;
        }
    }

    private async Task AnswerTcp(Endpoint endpoint, TcpClient client)
    {
        using (client)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
        try
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(5)); var stream = client.GetStream(); var prefix = new byte[2];
            await stream.ReadExactlyAsync(prefix, timeout.Token); int length = (prefix[0] << 8) | prefix[1]; if (length < 12) return;
            var query = new byte[length]; await stream.ReadExactlyAsync(query, timeout.Token); var response = await Resolve(endpoint, query, timeout.Token);
            await stream.WriteAsync(new byte[] { (byte)(response.Length >> 8), (byte)response.Length }, timeout.Token); await stream.WriteAsync(response, timeout.Token);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        finally { capacity.Release(); }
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
        try { direct.Tcp.Stop(); } catch { }
        try { vpn.Tcp.Stop(); } catch { }
        direct.Udp.Dispose();
        vpn.Udp.Dispose();
        try { lifetime.Dispose(); } catch (ObjectDisposedException) { }
    }
}
