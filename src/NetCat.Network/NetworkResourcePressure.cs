using System.Net;
using System.Net.Sockets;

namespace NetCat.Network;

public sealed record SocketAllocationProbe(bool TcpAvailable,bool UdpAvailable,string ErrorClass)
{public bool Available=>TcpAvailable&&UdpAvailable;}
public static class NetworkResourcePressure
{
    public static bool IsFailure(Exception error)
    {
        if(error is SocketResourceExhaustedException||error is SocketException {SocketErrorCode:SocketError.NoBufferSpaceAvailable or SocketError.TooManyOpenSockets})return true;
        return TorConnectionDiagnostics.ResourcePressure(error.Message)||error.InnerException!=null&&IsFailure(error.InnerException)||
            error is AggregateException aggregate&&aggregate.InnerExceptions.Any(IsFailure);
    }
    // Probes multi-socket availability under pressure by allocating a burst of count
    // TCP listeners and UDP clients simultaneously. All handles are disposed before returning.
    public static SocketAllocationProbe Probe() => Probe(4);
    public static SocketAllocationProbe Probe(int count) => ProbeCore(count, BindProbeTcp, BindProbeUdp);

    internal static SocketAllocationProbe ProbeCore(int count, Func<IReadOnlyCollection<int>, TcpListener> bindTcp, Func<IReadOnlyCollection<int>, UdpClient> bindUdp)
    {
        count = Math.Clamp(count, 1, 8);
        var tcpListeners = new List<TcpListener>();
        var udpClients = new List<UdpClient>();
        var usedTcpPorts = new HashSet<int>();
        var usedUdpPorts = new HashSet<int>();
        bool tcp = false, udp = false;
        string error = "";
        try
        {
            for (int i = 0; i < count; i++)
            {
                var listener = bindTcp(usedTcpPorts);
                usedTcpPorts.Add(((IPEndPoint)listener.LocalEndpoint).Port);
                tcpListeners.Add(listener);
            }
            tcp = true;
        }
        catch (Exception e) when (e is SocketException or IOException)
        {
            error = e.GetType().Name;
        }
        finally
        {
            foreach (var l in tcpListeners) try { l.Stop(); l.Dispose(); } catch { }
        }

        try
        {
            for (int i = 0; i < count; i++)
            {
                var client = bindUdp(usedUdpPorts);
                if (client.Client.LocalEndPoint is IPEndPoint ep) usedUdpPorts.Add(ep.Port);
                udpClients.Add(client);
            }
            udp = true;
        }
        catch (Exception e) when (e is SocketException or IOException)
        {
            if (string.IsNullOrEmpty(error)) error = e.GetType().Name;
        }
        finally
        {
            foreach (var c in udpClients) try { c.Dispose(); } catch { }
        }

        return new(tcp, udp, error);
    }

    private static TcpListener BindProbeTcp(IReadOnlyCollection<int> usedPorts)
        => BindProbeTcpCore(usedPorts, static () =>
        {
            var listener = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
            try { listener.Start(1); return listener; }
            catch { listener.Dispose(); throw; }
        });

    internal static TcpListener BindProbeTcpCore(IReadOnlyCollection<int> usedPorts, Func<TcpListener> bindPortZero)
    {
        try
        {
            return bindPortZero();
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
        {
            // Sequential port-0 allocation can hit WinNAT/Hyper-V excluded ranges even when ephemeral ports are plentiful.
            return BindRandomTcp(usedPorts);
        }
    }

    private static UdpClient BindProbeUdp(IReadOnlyCollection<int> usedPorts)
        => BindProbeUdpCore(usedPorts, static () =>
        {
            var client = new UdpClient(AddressFamily.InterNetwork);
            try
            {
                client.Client.ExclusiveAddressUse = true;
                client.Client.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                return client;
            }
            catch { client.Dispose(); throw; }
        });

    internal static UdpClient BindProbeUdpCore(IReadOnlyCollection<int> usedPorts, Func<UdpClient> bindPortZero)
    {
        try
        {
            return bindPortZero();
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
        {
            return BindRandomUdp(usedPorts);
        }
    }

    private static TcpListener BindRandomTcp(IReadOnlyCollection<int> usedPorts)
    {
        SocketException? last = null;
        for (int attempt = 0; attempt < 50; attempt++)
        {
            int port = PortAllocator.NextCandidate();
            if (usedPorts.Contains(port)) continue;
            TcpListener? listener = null;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
                listener.Start(1);
                return listener;
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
            {
                last = ex;
                try { listener?.Stop(); listener?.Dispose(); } catch { }
            }
            catch
            {
                try { listener?.Stop(); listener?.Dispose(); } catch { }
                throw;
            }
        }
        throw last ?? new SocketException((int)SocketError.AccessDenied);
    }

    private static UdpClient BindRandomUdp(IReadOnlyCollection<int> usedPorts)
    {
        SocketException? last = null;
        for (int attempt = 0; attempt < 50; attempt++)
        {
            int port = PortAllocator.NextCandidate();
            if (usedPorts.Contains(port)) continue;
            UdpClient? client = null;
            try
            {
                client = new UdpClient(AddressFamily.InterNetwork);
                client.Client.ExclusiveAddressUse = true;
                client.Client.Bind(new IPEndPoint(IPAddress.Loopback, port));
                return client;
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
            {
                last = ex;
                try { client?.Dispose(); } catch { }
            }
            catch
            {
                try { client?.Dispose(); } catch { }
                throw;
            }
        }
        throw last ?? new SocketException((int)SocketError.AccessDenied);
    }
}
