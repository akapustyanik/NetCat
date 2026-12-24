using System.Net.Sockets;
using System.Net;
namespace NetCat.Network;

public sealed class PortCollisionException(string message):IOException(message)
{
    public int Attempts { get; init; }
    public SocketError LastSocketError { get; init; }
    public int NativeErrorCode { get; init; }
}
public sealed class SocketResourceExhaustedException : IOException
{
    public SocketError SocketErrorCode { get; }
    public int NativeErrorCode { get; }
    public string Operation { get; }
    public int Attempts { get; }
    public SocketResourceExhaustedException(SocketException cause, string operation, int attempts)
        : base($"Локальные сетевые ресурсы исчерпаны ({operation}; Winsock {cause.NativeErrorCode}). Проверьте число сокетов других процессов; повторное выделение портов не выполняется.", cause)
    { SocketErrorCode = cause.SocketErrorCode; NativeErrorCode = cause.NativeErrorCode; Operation = operation; Attempts = attempts; }
}
public static class PortStartup
{
    public static TcpListener BindTcp(Func<int>? choosePort = null)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            TcpListener? t = null;
            try
            {
                int p = choosePort?.Invoke() ?? PortAllocator.NextCandidate();
                t = new TcpListener(IPAddress.Loopback, p) { ExclusiveAddressUse = true };
                t.Start();
                if (choosePort == null) PortAllocator.CheckAssignedPort(t.LocalEndpoint);
                return t;
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
            {
                t?.Stop();
            }
            catch { t?.Stop(); throw; }
        }
        // port-audit phase 3 §5.4 (R3): bounded picker-retry ×FallbackAttempts — twin of
        // BindLoopbackUdpFallback (T26 C1 precedent) — instead of single-shot bind(:0).
        // No wide tier for TCP-only (C5 asymmetry, documented not fixed): BindTcp callers
        // already sit under Distinct(8)/cohort-rollback/RetryAsync.
        return PortAllocator.BindTcpPickerFallback();
    }

    public static async Task<TcpClient> ConnectLoopbackAsync(IPEndPoint endpoint, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 30; attempt++)
        {
            var tcp = new TcpClient(AddressFamily.InterNetwork);
            try
            {
                // Explicit random bind avoids sequential OS ephemeral ports hitting Hyper-V/WinNAT excluded ranges (WSAEACCES).
                if (attempt > 0)
                {
                    int localPort = PortAllocator.NextCandidate();
                    tcp.Client.Bind(new IPEndPoint(IPAddress.Loopback, localPort));
                }
                await tcp.ConnectAsync(endpoint, ct).ConfigureAwait(false);
                return tcp;
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse && attempt < 29)
            {
                tcp.Dispose();
            }
            catch
            {
                tcp.Dispose();
                throw;
            }
        }
        throw new SocketException((int)SocketError.AccessDenied);
    }

    public static UdpClient BindLoopbackUdp(Func<int>? choosePort = null)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            UdpClient? u = null;
            try
            {
                int p = choosePort?.Invoke() ?? PortAllocator.NextCandidate();
                u = new UdpClient(AddressFamily.InterNetwork);
                u.Client.ExclusiveAddressUse = true;
                u.Client.Bind(new IPEndPoint(IPAddress.Loopback, p));
                PortAllocator.CheckAssignedPort(u.Client.LocalEndPoint);
                return u;
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
            {
                u?.Dispose();
            }
            catch { u?.Dispose(); throw; }
        }
        // T26 C1 (HANDOFF-5000 §6.1): the last-resort bind(:0) used to be a
        // single shot — the OS picker cursor can sit inside an HNS reserved
        // chunk (WSAEACCES bursts), so the fallback was the remaining single
        // point of failure on the UDP-relay path. Now bounded like the rest.
        return BindLoopbackUdpFallbackCore(
            () => new UdpClient(AddressFamily.InterNetwork),
            (client, endpoint) => client.Client.Bind(endpoint),
            FallbackAttempts);
    }

    internal const int FallbackAttempts = 10;
    internal static UdpClient BindLoopbackUdpFallbackCore(Func<UdpClient> create, Action<UdpClient, IPEndPoint> bind, int attempts)
    {
        SocketException? lastDenied = null;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            UdpClient? client = null;
            try
            {
                client = create();
                client.Client.ExclusiveAddressUse = true;
                bind(client, new IPEndPoint(IPAddress.Loopback, 0));
                PortAllocator.CheckAssignedPort(client.Client.LocalEndPoint);
                return client;
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
            {
                client?.Dispose();
                lastDenied = e;
            }
            catch
            {
                client?.Dispose();
                throw;
            }
        }
        throw lastDenied ?? new SocketException((int)SocketError.AccessDenied);
    }

    // TCP and UDP have independent allocation/exclusion tables. These listeners
    // require the same numerical port for BOTH transports; retain both leases.
    // The OS selects a UDP candidate; the actual exclusive binds in both
    // protocols, not a previously observed free number, establish ownership.
    // port-audit phase 3 §5.2: raw allocator — pinned semantics (Candidate21AllocatorTests),
    // kept for tests/explicit candidates. Production: use PortAllocator.BindTcpUdpStaged
    // (staged tiers random-high → OS-picker → wide + Discord-range avoidance).
    public static (TcpListener Tcp, UdpClient Udp) BindTcpUdp(Func<int>? choosePort = null)
        => BindTcpUdpCore(choosePort ?? (() => PortAllocator.NextCandidate()),
            (client, endpoint) => client.Client.Bind(endpoint), listener => listener.Start());

    internal static (TcpListener Tcp, UdpClient Udp) BindTcpUdpCore(Func<int>? choosePort,
        Action<UdpClient, IPEndPoint> bindUdp, Action<TcpListener> startTcp)
    {
        SocketException? last = null;
        int denied = 0, occupied = 0;
        for (int attempt = 0; attempt < 100; attempt++)
        {
            TcpListener? tcp = null; UdpClient? udp = null; bool transferred = false;
            string operation = "UDP socket";
            try
            {
                int candidate = choosePort?.Invoke() ?? PortAllocator.NextCandidate();
                udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.ExclusiveAddressUse = true;
                operation = "UDP bind";
                bindUdp(udp, new IPEndPoint(IPAddress.Loopback, candidate));
                if (candidate == 0) PortAllocator.CheckAssignedPort(udp.Client.LocalEndPoint);
                operation = "TCP bind";
                tcp = new TcpListener((IPEndPoint)udp.Client.LocalEndPoint!) { ExclusiveAddressUse = true };
                startTcp(tcp);
                transferred = true;
                return (tcp, udp);
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.NoBufferSpaceAvailable or SocketError.TooManyOpenSockets)
            { throw new SocketResourceExhaustedException(e, operation, attempt + 1); }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
            { last = e; if (e.SocketErrorCode == SocketError.AccessDenied) denied++; else occupied++; }
            finally { if (!transferred) { tcp?.Stop(); udp?.Dispose(); } }
        }
        throw new PortCollisionException($"Не удалось закрепить внутренний TCP/UDP-порт после 100 попыток (заняты: {occupied}; запрещены: {denied}; Winsock {last?.NativeErrorCode}).")
            { Attempts = 100, LastSocketError = last?.SocketErrorCode ?? SocketError.SocketError, NativeErrorCode = last?.NativeErrorCode ?? 0 };
    }
    public static int Distinct(Func<int> allocate,params int?[] excluded)
    {
        for(int i=0;i<8;i++){var port=allocate();if(port is >0 and <=65535 && !excluded.Contains(port))return port;}
        throw new PortCollisionException("Не удалось выбрать разные внутренние порты.");
    }
    public static bool IsCollision(string text) => text.Contains("address already in use",StringComparison.OrdinalIgnoreCase)
        || text.Contains("Only one usage of each socket address",StringComparison.OrdinalIgnoreCase)
        || text.Contains("WSAEADDRINUSE",StringComparison.OrdinalIgnoreCase)
        || text.Contains("listen",StringComparison.OrdinalIgnoreCase) && text.Contains("bind:",StringComparison.OrdinalIgnoreCase)
            && text.Contains("forbidden by its access permissions",StringComparison.OrdinalIgnoreCase);
    public static async Task<T> RetryAsync<T>(Func<int,Task<T>> start,CancellationToken ct,int attempts=3)
    {
        if(attempts is <1 or >5)throw new ArgumentOutOfRangeException(nameof(attempts));
        for(var i=0;;i++)
        {
            ct.ThrowIfCancellationRequested();
            try{return await start(i);}
            catch(PortCollisionException)when(i+1<attempts) { await Task.Delay(100, ct); }
            catch(SocketException e)when(e.SocketErrorCode==SocketError.AddressAlreadyInUse && i+1<attempts) { await Task.Delay(100, ct); }
        }
    }
}
