using System.Net.Sockets;

namespace NetCat.Network;

internal static class SocketStartup
{
    private const int SioUdpConnReset = -1744830452;

    internal static void DisableUdpConnReset(UdpClient client)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { client.Client.IOControl((IOControlCode)SioUdpConnReset, [0, 0, 0, 0], null); }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
    }

    // Ownership transfers to the caller only after the complete setup succeeds.
    // Connect/Bind can fail under resource pressure after the socket was created.
    public static UdpClient CreateUdp(AddressFamily family, Action<UdpClient> configure)
    {
        var client = new UdpClient(family);
        try { DisableUdpConnReset(client); configure(client); return client; }
        catch { client.Dispose(); throw; }
    }
    public static UdpClient CreateLoopbackUdp(Action<UdpClient> configure)
    {
        // BindLoopbackUdp already exhausts its own bind budget. Retry only configure errors.
        // A failed configure must release its bound port before another attempt.
        return CreateLoopbackUdpFallbackCore(() => PortStartup.BindLoopbackUdp(), configure, FallbackAttempts);
    }

    internal const int FallbackAttempts = 10;
    internal static UdpClient CreateLoopbackUdpFallbackCore(Func<UdpClient> create, Action<UdpClient> configure, int attempts)
    {
        SocketException? lastDenied = null;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            UdpClient? client = null;
            try
            {
                client = create();
                DisableUdpConnReset(client);
                configure(client);
                return client;
            }
            catch (SocketException ex) when (client != null && ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
            {
                client?.Dispose();
                lastDenied = ex;
            }
            catch
            {
                client?.Dispose();
                throw;
            }
        }
        throw lastDenied ?? new SocketException((int)SocketError.AccessDenied);
    }
}
