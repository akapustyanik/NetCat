using System.Net;
using System.Net.Sockets;
using Microsoft.Win32.SafeHandles;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

[Collection("Candidate18 native resources")]
public sealed class NovemberRecoveryStressTests
{
    [Fact]
    public async Task ThousandShortMalformedDnsRequestsReleaseEveryClientSocketAndNeverReachUpstream()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));var ct=timeout.Token;
        using var guard=new CorporateDnsGuard();
        using var unusedReturn=new UdpClient(new IPEndPoint(IPAddress.Loopback,guard.DirectReturnPort));
        var released=new List<SafeSocketHandle>();
        for(int i=0;i<1000;i++)
        {
            using var client=SocketStartup.CreateLoopbackUdp(u=>u.Connect(IPAddress.Loopback,guard.DirectPort));
            released.Add(client.Client.SafeHandle);
            byte[] malformed=new byte[12];malformed[0]=(byte)(i>>8);malformed[1]=(byte)i;
            await client.SendAsync(malformed,ct);var reply=await client.ReceiveAsync(ct);
            Assert.Equal(12,reply.Buffer.Length);Assert.Equal(5,reply.Buffer[3]&15);Assert.Equal(malformed[0],reply.Buffer[0]);Assert.Equal(malformed[1],reply.Buffer[1]);
        }
        Assert.All(released,h=>Assert.True(h.IsClosed));Assert.Equal(0,unusedReturn.Available);
    }

    [Fact]
    public async Task RelayRecoveryEvidenceRequiresRemotePayloadAndIsPublishedOnlyOnce()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));var ct=timeout.Token;
        using var left = TestSockets.CreateSafeListener(); using var right = TestSockets.CreateSafeListener();
        using var user = await TestSockets.ConnectSafeAsync(((IPEndPoint)left.LocalEndpoint).Address, ((IPEndPoint)left.LocalEndpoint).Port, ct); using var relayLeft = await left.AcceptTcpClientAsync(ct);
        using var relayRight = await TestSockets.ConnectSafeAsync(((IPEndPoint)right.LocalEndpoint).Address, ((IPEndPoint)right.LocalEndpoint).Port, ct); using var remote = await right.AcceptTcpClientAsync(ct);
        int responses=0;using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var relay=TcpRelay.CopyAsync(relayLeft,relayRight,stop.Token,onResponse:()=>Interlocked.Increment(ref responses));
        await user.GetStream().WriteAsync(new byte[]{1},ct);await remote.GetStream().ReadExactlyAsync(new byte[1],ct);Assert.Equal(0,responses);
        for(int i=0;i<2;i++){await remote.GetStream().WriteAsync(new byte[]{2},ct);await user.GetStream().ReadExactlyAsync(new byte[1],ct);}
        Assert.Equal(1,responses);await stop.CancelAsync();try{await relay;}catch(Exception ex) when (ex is OperationCanceledException or IOException or SocketException){}
    }

    [Theory]
    [InlineData("socks5://synthetic-user:synthetic-password@proxy.example:1234")]
    [InlineData("Proxy-Authorization: Basic c3ludGhldGljLXVzZXI6c3ludGhldGljLXBhc3N3b3Jk")]
    [InlineData("Authorization: Bearer synthetic-api-key")]
    [InlineData("00000000-0000-4000-8000-000000000001")]
    public void ProxyCredentialsAndIdentifiersDoNotReachOrdinaryDiagnosticOutput(string value)
    {
        var redacted=ProcessHost.Redact(value);Assert.DoesNotContain("synthetic",redacted);Assert.DoesNotContain("00000000-0000",redacted);
    }
}
