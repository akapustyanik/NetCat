using System.Net;
using System.Net.Sockets;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
[Collection("Candidate18 native resources")]
public sealed class TorOnlyUdpNativeTests
{
    private static UdpClient CreateSafeUdp() => TestSockets.CreateSafeUdpClient();
    [Theory]
    [InlineData(RouteTarget.Vpn,false)] [InlineData(RouteTarget.Direct,true)] [InlineData(RouteTarget.Block,false)]
    public async Task NativeTorOnlyRejectsProxyUdpAndPreservesExplicitDirect(RouteTarget target,bool delivered)
    {
        for (int retry = 0; retry < 3; retry++)
        {
            TestSockets.DrainEphemeralExclusion();
            var root=Path.Combine(Path.GetTempPath(),"NetCat-TorUDP-"+Guid.NewGuid().ToString("N"));PrivateFiles.ProtectDirectory(root);
            using var native=new ProcessHost();using var receiver=CreateSafeUdp();
            int port=OpenVpnService.FreeTcpUdpPort(),destination=((IPEndPoint)receiver.Client.LocalEndPoint!).Port;
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));var ct=deadline.Token;
            try
            {
                var settings=new AppSettings{SocksPort=port,Mode=RoutingMode.Global,Tor=new(){Enabled=true},Rules=[new(){Kind=RuleKind.IpCidr,Value="127.0.0.1/32",Target=target}]};
                var config=SingBoxConfig.Build(settings,new("",0,"127.0.0.1","1.1.1.1",[]),TorRoutingPolicy.TorOnlyProfile(9,"test","test"),null,false);
                var path=Path.Combine(root,"router.json");await File.WriteAllTextAsync(path,config.ToJsonString(),ct);
                native.Start(Path.Combine(RoutingTests.ModuleRoot,"sing-box","sing-box.exe"),["run","-c",path]);await RouterService.WaitPortAsync(port,native,ct);
                TcpClient? control = null;
                byte[] reply = new byte[10];
                for (int attempt = 0; attempt < 25; attempt++)
                {
                    try
                    {
                        control?.Dispose();
                        control = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, port, ct);
                        var stream = control.GetStream();
                        await stream.WriteAsync(new byte[] { 5, 1, 0 }, ct);
                        var method = new byte[2];
                        await stream.ReadExactlyAsync(method, ct);
                        if (method[0] != 5 || method[1] != 0) { await Task.Delay(50, ct); continue; }
                        await stream.WriteAsync(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, ct);
                        await stream.ReadExactlyAsync(reply, ct);
                        if (reply[1] == 0) break;
                    }
                    catch (Exception ex) when (ex is IOException or SocketException)
                    {
                        await Task.Delay(50, ct);
                    }
                }
                using var controlScope = control!;
                Assert.Equal(0, reply[1]);
                int relay=reply[8]*256+reply[9];using var sender=CreateSafeUdp();
                byte[] payload=System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
                byte[] packet=new byte[]{0,0,0,1,127,0,0,1,(byte)(destination>>8),(byte)destination}.Concat(payload).ToArray();
                await sender.SendAsync(packet,new IPEndPoint(IPAddress.Loopback,relay),ct);
                using var wait=CancellationTokenSource.CreateLinkedTokenSource(ct);wait.CancelAfter(TimeSpan.FromMilliseconds(delivered?2000:500));
                if(delivered)Assert.Equal(payload,(await receiver.ReceiveAsync(wait.Token)).Buffer);
                else await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>await receiver.ReceiveAsync(wait.Token));
                return;
            }
            catch (Exception) when (retry < 2)
            {
                await Task.Delay(200);
            }
            finally{await native.StopAsync();try{Directory.Delete(root,true);}catch{}}
        }
    }
}
