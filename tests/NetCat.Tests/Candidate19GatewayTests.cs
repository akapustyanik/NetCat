using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class Candidate19GatewayTests
{
    private static TcpListener SafeListener()
    {
        for (int i = 0; i < 30; i++)
        {
            try
            {
                int p = TestSockets.SafePort();
                var t = new TcpListener(IPAddress.Loopback, p);
                t.Start();
                return t;
            }
            catch (SocketException) when (i < 29) { }
        }
        throw new InvalidOperationException("Failed to bind SafeListener");
    }
    private static TcpClient SafeClient() => new TcpClient();

    internal sealed class Lease : IDisposable
    {
        private readonly object value=Activator.CreateInstance(typeof(OpenVpnSidecar).Assembly.GetType("NetCat.Network.OpenVpnGatewayLease")!)!;
        public int Port=>(int)value.GetType().GetProperty("Port")!.GetValue(value)!;
        public void Backend(int? port)=>value.GetType().GetMethod("SetBackend")!.Invoke(value,[port]);
        public void Dispose()=>((IDisposable)value).Dispose();
    }
    [Fact] public async Task TcpHalfCloseStillReceivesServerResponse()
    {
        using var timer=new CancellationTokenSource(TimeSpan.FromSeconds(15));var ct=timer.Token;
        using var backend=SafeListener();using var lease=new Lease();lease.Backend(((IPEndPoint)backend.LocalEndpoint).Port);
        using var client=await TestSockets.ConnectSafeAsync(IPAddress.Loopback,lease.Port,ct);
        using var server=await backend.AcceptTcpClientAsync(ct);var inputStream=client.GetStream();var outputStream=server.GetStream();await inputStream.WriteAsync(new byte[]{19},ct);client.Client.Shutdown(SocketShutdown.Send);
        var input=new byte[1];await outputStream.ReadExactlyAsync(input,ct);Assert.Equal(19,input[0]);Assert.Equal(0,await outputStream.ReadAsync(input,ct));
        await outputStream.WriteAsync(new byte[]{42},ct);server.Client.Shutdown(SocketShutdown.Send);
        await inputStream.ReadExactlyAsync(input,ct);Assert.Equal(42,input[0]);
    }
    [Fact] public async Task ServerHalfCloseStillAllowsClientDrain()
    {
        using var timer=new CancellationTokenSource(TimeSpan.FromSeconds(15));var ct=timer.Token;
        using var backend=SafeListener();using var lease=new Lease();lease.Backend(((IPEndPoint)backend.LocalEndpoint).Port);
        using var client=await TestSockets.ConnectSafeAsync(IPAddress.Loopback,lease.Port,ct);using var server=await backend.AcceptTcpClientAsync(ct);var inputStream=client.GetStream();var outputStream=server.GetStream();
        server.Client.Shutdown(SocketShutdown.Send);var input=new byte[1];Assert.Equal(0,await inputStream.ReadAsync(input,ct));
        await inputStream.WriteAsync(new byte[]{19},ct);client.Client.Shutdown(SocketShutdown.Send);await outputStream.ReadExactlyAsync(input,ct);Assert.Equal(19,input[0]);
    }
}
