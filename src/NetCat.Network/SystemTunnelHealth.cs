using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NetCat.Core;

namespace NetCat.Network;
public sealed class SystemTunnelHealth : IDisposable
{
    [DllImport("iphlpapi.dll")] private static extern uint GetBestInterface(uint destination, out uint index);
    private HttpClient? client;
    private int boundPort;
    private readonly object lifetimeGate = new();
    private bool disposed;
    public void Dispose()
    {
        lock (lifetimeGate)
        {
            if (disposed) return;
            disposed = true;
            client?.Dispose(); client = null;
        }
    }
    public static async Task<NetworkStream> ConnectProbeAsync(IPAddress local,IPEndPoint target,CancellationToken ct)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                // The actual source socket owns its ephemeral port until disposed.
                // Never reuse a pre-probed number or a prior TLS connection's tuple.
                socket.Bind(new IPEndPoint(local, 0));
                await socket.ConnectAsync(target, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException ex) when ((ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse) && attempt < 19)
            {
                socket.Dispose();
                await Task.Delay(20, ct);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        throw new SocketException((int)SocketError.AccessDenied);
    }
    public async Task<DelayResult> CheckAsync(int sourcePort, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (lifetimeGate) ObjectDisposedException.ThrowIf(disposed, this);
        var tun = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>n.Name=="NetCat-TUN" && n.OperationalStatus==OperationalStatus.Up);
        if (tun == null || sourcePort == 0) return new(false,-1,"Системный туннель не готов.");
        if (GetBestInterface(0x01010101,out var best) != 0 || best != tun.GetIPProperties().GetIPv4Properties().Index)
            return new(false,-1,"Маршрут Windows до адреса проверки проходит вне NetCat-TUN.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(8));
        HttpClient activeClient;
        lock (lifetimeGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (client == null || boundPort != sourcePort)
            {
                client?.Dispose(); boundPort = sourcePort;
                var handler = new SocketsHttpHandler { UseProxy=false, AllowAutoRedirect=false,
                    ConnectCallback=async (_,token)=>
                    {
                        return await ConnectProbeAsync(IPAddress.Parse("172.29.255.1"),new IPEndPoint(IPAddress.Parse("1.1.1.1"),443),token);
                    } };
                client=new HttpClient(handler);
            }
            activeClient = client;
        }
        try
        {
            var watch=Stopwatch.StartNew();
            using var response=await activeClient.GetAsync("https://1.1.1.1/cdn-cgi/trace",HttpCompletionOption.ResponseContentRead,timeout.Token);
            return response.IsSuccessStatusCode ? new(true,(int)watch.ElapsedMilliseconds) : new(false,-1,"HTTP "+(int)response.StatusCode);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(false,-1,"Туннель не ответил за 8 секунд."); }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException)
        {
            for(Exception? inner=ex; inner!=null; inner=inner.InnerException)
                if(inner is SocketException socket && socket.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
                    return new(false,-1,"Локальный порт проверки занят или недоступен. Это не подтверждает потерю доступа.",true);
            return new(false,-1,ex.Message);
        }
    }
}
