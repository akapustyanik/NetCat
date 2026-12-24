using System.Net;
using System.Net.Sockets;
using System.Text;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class ManagedTorGatewayTests
{
    private static async Task<byte[]> Read(Stream stream,int count,CancellationToken ct)
    {var data=new byte[count];await stream.ReadExactlyAsync(data,ct);return data;}
    private static async Task<NetworkStream> Authenticate(TcpClient client,ManagedTorGateway gateway,CancellationToken ct,string? password=null)
    {
        TestSockets.BindSafe(client.Client, IPAddress.Loopback); await client.ConnectAsync(IPAddress.Loopback,gateway.Port,ct);var stream=client.GetStream();
        await stream.WriteAsync(new byte[]{5,1,2},ct);Assert.Equal(new byte[]{5,2},await Read(stream,2,ct));
        var user=Encoding.ASCII.GetBytes(gateway.Username);var secret=Encoding.ASCII.GetBytes(password??gateway.Password);
        await stream.WriteAsync(new byte[]{1,(byte)user.Length}.Concat(user).Concat(new byte[]{(byte)secret.Length}).Concat(secret).ToArray(),ct);
        return stream;
    }
    private static byte[] Request(string domain="must-not-resolve.example")
    {var name=Encoding.ASCII.GetBytes(domain);return new byte[]{5,1,0,3,(byte)name.Length}.Concat(name).Concat(new byte[]{1,187}).ToArray();}
    [Theory]
    [InlineData(false,true)] [InlineData(true,false)]
    public async Task NotReadyOrForeignOwnerFailsClosedBeforeAnyUpstreamDial(bool ready,bool owner)
    {
        var tor = TestSockets.CreateSafeListener();
        using var gateway=new ManagedTorGateway(()=>new(ready?TorState.Ready:TorState.Bootstrapping,ready?100:50,
            owner?Environment.ProcessId:int.MaxValue,((IPEndPoint)tor.LocalEndpoint).Port,1,"test","test",ControlReady:ready,SocksReady:ready,CircuitEstablished:ready));
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            using var client=new TcpClient();var stream=await Authenticate(client,gateway,timeout.Token);
            Assert.Equal(new byte[]{1,0},await Read(stream,2,timeout.Token));await stream.WriteAsync(Request(),timeout.Token);
            Assert.Equal(0,await stream.ReadAsync(new byte[1],timeout.Token));Assert.False(tor.Pending());
        }
        finally{tor.Stop();}
    }
    [Fact]
    public async Task InvalidCredentialsCannotReachTor()
    {
        using var gateway=new ManagedTorGateway(()=>throw new Exception("must not query Tor before authentication"));
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));using var client=new TcpClient();
        var stream=await Authenticate(client,gateway,timeout.Token,"wrong");
        Assert.Equal(0,await stream.ReadAsync(new byte[1],timeout.Token));
    }
    [Fact]
    public async Task DomainWireAndPayloadAreRelayedAndInvalidationClosesTheSession()
    {
        var tor = TestSockets.CreateSafeListener();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));var ct=timeout.Token;
        using var gateway=new ManagedTorGateway(()=>new(TorState.Ready,100,Environment.ProcessId,((IPEndPoint)tor.LocalEndpoint).Port,1,"test","test",ControlReady:true,SocksReady:true,CircuitEstablished:true));
        var observed=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var upstream=Task.Run(async()=>
        {
            using var accepted=await tor.AcceptTcpClientAsync(ct);var stream=accepted.GetStream();
            Assert.Equal(new byte[]{5,1,0},await Read(stream,3,ct));await stream.WriteAsync(new byte[]{5,0},ct);
            observed.SetResult(await Read(stream,Request().Length,ct));
            await stream.WriteAsync(new byte[]{5,0,0,1,0,0,0,0,0,0},ct);
            var data=await Read(stream,4,ct);await stream.WriteAsync(data,ct);
            Assert.Equal(0,await stream.ReadAsync(new byte[1],ct));
        },ct);
        try
        {
            using var client=new TcpClient();var stream=await Authenticate(client,gateway,ct);
            Assert.Equal(new byte[]{1,0},await Read(stream,2,ct));await stream.WriteAsync(Request(),ct);
            Assert.Equal(10,(await Read(stream,10,ct)).Length);Assert.Equal(Request(),await observed.Task.WaitAsync(ct));
            await stream.WriteAsync(new byte[]{9,8,7,6},ct);Assert.Equal(new byte[]{9,8,7,6},await Read(stream,4,ct));
            gateway.Invalidate();Assert.Equal(0,await stream.ReadAsync(new byte[1],ct));await upstream;
        }
        finally{tor.Stop();}
    }
}
