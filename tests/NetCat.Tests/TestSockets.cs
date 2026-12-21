using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using NetCat.Network;

namespace NetCat.Tests;

internal static class TestSockets
{
    public static void DrainEphemeralExclusion()
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            bool ok = true;
            var list = new List<TcpListener>();
            try
            {
                for (int j = 0; j < 5; j++)
                {
                    var l = new TcpListener(IPAddress.Loopback, 0);
                    l.Start();
                    list.Add(l);
                }
            }
            catch (SocketException)
            {
                ok = false;
            }
            finally
            {
                foreach (var l in list) l.Stop();
            }
            if (ok) break;
        }
    }

    public static int SafePort()
    {
        for (int i = 0; i < 50; i++)
        {
            int p = RandomNumberGenerator.GetInt32(49152, 65536);
            try
            {
                using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                udp.ExclusiveAddressUse = true;
                udp.Bind(new IPEndPoint(IPAddress.Loopback, p));
                using var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                tcp.ExclusiveAddressUse = true;
                tcp.Bind(new IPEndPoint(IPAddress.Loopback, p));
                return p;
            }
            catch (SocketException) { }
        }
        using var l = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    public static TcpListener CreateSafeListener(IPAddress? address = null)
    {
        var bind = address ?? IPAddress.Loopback;
        for (int i = 0; i < 50; i++)
        {
            try
            {
                int p = SafePort();
                var l = new TcpListener(bind, p) { ExclusiveAddressUse = true };
                l.Start();
                return l;
            }
            catch (SocketException) when (i < 49)
            {
                if (i == 10) DrainEphemeralExclusion();
            }
        }
        for (int i = 0; i < 10; i++)
        {
            try
            {
                var fallback = new TcpListener(bind, 0) { ExclusiveAddressUse = true };
                fallback.Start();
                return fallback;
            }
            catch (SocketException) when (i < 9)
            {
                Thread.Sleep(20);
            }
        }
        var last = new TcpListener(bind, 0);
        last.Start();
        return last;
    }

    public static UdpClient CreateSafeUdpClient(IPAddress? address = null)
    {
        var bind = address ?? IPAddress.Loopback;
        for (int i = 0; i < 50; i++)
        {
            UdpClient? client = null;
            try
            {
                int p = SafePort();
                client = new UdpClient(bind.AddressFamily);
                client.Client.ExclusiveAddressUse = true;
                client.Client.Bind(new IPEndPoint(bind, p));
                if (LocalListener.UdpOwner((IPEndPoint)client.Client.LocalEndPoint!) != Environment.ProcessId)
                {
                    client.Dispose();
                    continue;
                }
                return client;
            }
            catch (SocketException) when (i < 49) { client?.Dispose(); }
        }
        var fallback = new UdpClient(bind.AddressFamily);
        fallback.Client.ExclusiveAddressUse = true;
        fallback.Client.Bind(new IPEndPoint(bind, 0));
        return fallback;
    }

    public static void BindSafe(Socket socket, IPAddress? address = null)
    {
        if (!socket.ExclusiveAddressUse)
        {
            try { socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); } catch (SocketException) { }
        }
        for (int i = 0; i < 50; i++)
        {
            try
            {
                int p = SafePort();
                socket.Bind(new IPEndPoint(address ?? IPAddress.Loopback, p));
                return;
            }
            catch (SocketException) when (i < 49) { }
        }
        socket.Bind(new IPEndPoint(address ?? IPAddress.Loopback, 0));
    }

    public static TcpClient CreateSafeTcpClient(IPAddress? address = null)
    {
        var tcp = new TcpClient();
        if (address != null && !address.Equals(IPAddress.Loopback) && !address.Equals(IPAddress.Any))
        {
            tcp.Client.Bind(new IPEndPoint(address, 0));
        }
        return tcp;
    }

    public static async Task<TcpClient> ConnectSafeAsync(IPAddress address, int port, CancellationToken ct = default)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            var tcp = new TcpClient();
            try
            {
                if (attempt > 0)
                {
                    int localPort = SafePort();
                    IPAddress bindAddr = IPAddress.IsLoopback(address) ? IPAddress.Loopback : IPAddress.Any;
                    try
                    {
                        tcp.Client.Bind(new IPEndPoint(bindAddr, localPort));
                    }
                    catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
                    {
                        tcp.Dispose();
                        continue;
                    }
                }
                await tcp.ConnectAsync(address, port, ct);
                return tcp;
            }
            catch (SocketException ex) when ((ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse or SocketError.ConnectionReset or SocketError.ConnectionRefused) && attempt < 49)
            {
                tcp.Dispose();
                await Task.Delay(20, ct);
            }
            catch
            {
                tcp.Dispose();
                throw;
            }
        }
        var fallback = new TcpClient();
        await fallback.ConnectAsync(address, port, ct);
        return fallback;
    }
}
