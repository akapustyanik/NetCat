using System.Net;
using System.Net.Sockets;
namespace NetCat.Network;

// Port bindability + allocation (port-audit design §5.1, phase 3). Ground truth for port
// availability is an exclusive-bind probe: WinNAT/HNS reservations (excludedportrange) have
// NO owning process, so table-based LocalListener.Owner is blind to them.
public static class PortAllocator
{
    // Discord voice/media range, protected by the routing rule (SingBoxConfig.cs:223) and
    // zapret arguments (ZapretArguments.cs:61,66). NetCat does not squat on it itself —
    // "port separation" lives in code, not in manual (non-persistent) host exclusions.
    public static readonly (int Lo, int Hi)[] AvoidedRanges = [(50000, 50100)];

    public static bool IsAvoided(int port)
    {
        foreach (var (lo, hi) in AvoidedRanges)
            if (port >= lo && port <= hi) return true;
        return false;
    }

    // Ground truth: exclusive bind on loopback — exactly what a single-shot consumer
    // (sing-box inbound) does. Stricter than the consumer (ExclusiveAddressUse=true):
    // probe success ⇒ consumer success (except TOCTOU — covered by the retry path).
    // Bindability is NEVER cached — the probe runs per decision, so exclusion changes and
    // reboots are reflected immediately (configured-first auto-return).
    public static bool IsBindableTcp(int port, Func<int, bool>? probe = null)
    {
        try
        {
            return (probe ?? BindProbe)(port);
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
        {
            return false; // Reserved (WinNAT/excludedportrange) or held by another listener.
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.NoBufferSpaceAvailable or SocketError.TooManyOpenSockets)
        {
            throw new SocketResourceExhaustedException(e, "TCP bind probe", 1);
        }
        catch
        {
            // C9 fail-open: the lower safety net is the existing FATAL→WaitPortAsync→retry path;
            // fail-closed here would drive reallocations on false positives.
            return true;
        }
    }

    private static bool BindProbe(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        try
        {
            listener.Start();
            return true;
        }
        finally
        {
            listener.Stop();
        }
    }

    internal const int HighLo = 49152;
    internal const int HighHi = 65536; // exclusive
    internal const int WideLo = 1024;
    // Bounded reject-resample budget: a single draw hits the avoided range with ~0.6%
    // probability (101 of 16384 ports in the high range); ten consecutive draws ≈ 6e-22.
    internal const int MaxAvoidedRedraws = 10;

    // Candidate: random [49152,65536) minus avoided ranges, bounded reject-resample.
    internal static int NextCandidate(Func<int>? rng = null) => NextCandidateInRange(HighLo, HighHi, rng);

    // Same generation over an explicit range (tier 3 uses [1024,49152)); rng seam replaces
    // the raw draw (returns a candidate in-range) for deterministic tests. After the bound is
    // exhausted, select the first allowed port instead of returning a forbidden draw.
    internal static int NextCandidateInRange(int lo, int hi, Func<int>? rng = null)
    {
        for (int draw = 0; ; draw++)
        {
            int port = rng?.Invoke() ?? System.Security.Cryptography.RandomNumberGenerator.GetInt32(lo, hi);
            if (!IsAvoided(port)) return port;
            if (draw + 1 >= MaxAvoidedRedraws) break;
        }
        for (int port = lo; port < hi; port++)
            if (!IsAvoided(port)) return port;
        throw new PortCollisionException("Диапазон не содержит разрешённых портов.");
    }

    internal static void CheckAssignedPort(EndPoint? endpoint)
    {
        if (endpoint is IPEndPoint ip && IsAvoided(ip.Port))
            throw new SocketException((int)SocketError.AddressAlreadyInUse);
    }

    internal static void BindOutbound(Socket socket, IPAddress address)
    {
        for (int i = 0; ; i++)
        {
            // Keep the original interface and protocol. Use the wider range after collisions.
            var port = i < 30 ? NextCandidate() : NextCandidateInRange(WideLo, HighLo);
            try { socket.Bind(new IPEndPoint(address, port)); return; }
            catch (SocketException ex) when (i < 39 && ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse) { }
        }
    }

    // Staged TCP+UDP allocator: tier 1 random-high → tier 2 OS-picker(:0) → tier 3 wide.
    // Worst case under Distinct(8): 8×(100+100+300)=4000 binds ≈ <2 s, and only on a
    // pathological host; on a normal host tier 1 answers, exactly like today.
    public static (TcpListener Tcp, UdpClient Udp) BindTcpUdpStaged()
        => BindTcpUdpStagedCore(() => NextCandidate(), () => 0, () => NextCandidateInRange(WideLo, HighLo),
            (client, endpoint) => client.Client.Bind(endpoint), listener => listener.Start());

    // BindTcpUdpCore's attempt budget is NOT parameterized (pinned semantics — 100 attempts,
    // PortStartup.cs:143/:166/:167), so the tier budgets below describe Core's built-in loop;
    // tier 3 reaches its 300 budget via an outer ×3 wrap (minimal diff, Core untouched).
    internal const int CoreBudget = 100;
    internal const int Tier1Budget = CoreBudget; // tier 1: random [49152,65536) \ avoided — current behavior (5fcabf0)
    internal const int Tier2Budget = CoreBudget; // tier 2: OS-picker bind(:0) — the OS cursor walks through excluded chunks (T26 C1); validate the actual OS assignment
    internal const int Tier3Budget = 300;        // tier 3: random [1024,49152) \ avoided — last resort on a pathological host
    internal const int Tier3Rounds = Tier3Budget / CoreBudget;

    internal static (TcpListener, UdpClient) BindTcpUdpStagedCore(Func<int> tier1Candidate, Func<int> tier2Candidate, Func<int> tier3Candidate, Action<UdpClient, IPEndPoint> bindUdp, Action<TcpListener> startTcp)
    {
        // Tier transitions happen ONLY on PortCollisionException; SocketResourceExhaustedException
        // (NoBufferSpace/TooManyOpenSockets) propagates immediately — extra binds only worsen it.
        try { return PortStartup.BindTcpUdpCore(tier1Candidate, bindUdp, startTcp); }
        catch (PortCollisionException) { }
        try { return PortStartup.BindTcpUdpCore(tier2Candidate, bindUdp, startTcp); }
        catch (PortCollisionException) { }
        PortCollisionException last = null!;
        for (int round = 0; round < Tier3Rounds; round++)
        {
            try { return PortStartup.BindTcpUdpCore(tier3Candidate, bindUdp, startTcp); }
            catch (PortCollisionException e) { last = e; }
        }
        // Terminal failure carries the diagnostics (closes findings §8.5) — without a netsh
        // subprocess: budgets/ranges interpolated from the tier CONSTANTS (diagnostics-consistency).
        throw new PortCollisionException(
            $"Не удалось закрепить внутренний TCP/UDP-порт: исчерпаны все стратегии (случайный диапазон {HighLo}–{HighHi - 1} — {Tier1Budget} попыток; пикер ОС — {Tier2Budget}; расширенный диапазон {WideLo}–{HighLo - 1} — {Tier3Budget}). Возможно, хост резервирует очень много портов — проверьте: netsh int ipv4 show excludedportrange protocol=tcp (и protocol=udp).")
        { Attempts = Tier1Budget + Tier2Budget + Tier3Budget, LastSocketError = last.LastSocketError, NativeErrorCode = last.NativeErrorCode };
    }

    // Bounded picker-retry for TCP (twin of BindLoopbackUdpFallbackCore, PortStartup.cs:103-128;
    // design §5.4 — R3 symmetry with T26 C1). No wide tier for TCP-only (C5): BindTcp already
    // has Distinct(8)/cohort-rollback/RetryAsync above it; the asymmetry is documented, not fixed.
    public static TcpListener BindTcpPickerFallback(int attempts = PortStartup.FallbackAttempts)
        => BindTcpPickerFallbackCore(() => new TcpListener(IPAddress.Loopback, 0), listener => listener.Start(), attempts);

    internal static TcpListener BindTcpPickerFallbackCore(Func<TcpListener> create, Action<TcpListener> bind, int attempts)
    {
        SocketException? lastDenied = null;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            TcpListener? listener = null;
            try
            {
                listener = create();
                listener.ExclusiveAddressUse = true;
                bind(listener);
                CheckAssignedPort(listener.LocalEndpoint);
                return listener;
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
            {
                listener?.Stop();
                lastDenied = e;
            }
            catch
            {
                listener?.Stop();
                throw;
            }
        }
        throw lastDenied ?? new SocketException((int)SocketError.AccessDenied);
    }
}