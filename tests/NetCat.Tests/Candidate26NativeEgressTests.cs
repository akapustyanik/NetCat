using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

[Collection("Candidate18 native resources")]
public sealed class Candidate26NativeEgressTests
{
    private sealed class Fixture : IAsyncDisposable
    {
        public readonly Candidate26RouteFixture Routes=new();
        public readonly ProcessHost Main=new();
        public readonly OpenVpnSidecar Sidecar;
        public readonly CancellationTokenSource Deadline=new(TimeSpan.FromSeconds(45));
        public int MainPort;
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Logs=new();
        public Fixture(){Sidecar=new(Path.Combine(RoutingTests.ModuleRoot,"sing-box","sing-box.exe"),Path.Combine(Routes.Root,"sidecar"),Routes.Leases){Log=line=>Logs.Enqueue(line)};Main.Line+=line=>Logs.Enqueue("main: "+line);}
        public async Task Start(RuleKind kind)
        {
            TestSockets.DrainEphemeralExclusion(); await Routes.Start();var settings=new AppSettings{Tun=false,Mode=RoutingMode.Rules};
            string value=kind switch{RuleKind.Process=>Process.GetCurrentProcess().ProcessName+".exe",RuleKind.ExecutablePath=>Process.GetCurrentProcess().MainModule?.FileName??Environment.ProcessPath!,RuleKind.GeoIp=>"test",_=>"127.0.0.3/32"};
            settings.Rules.Add(new(){Kind=kind,Value=value,Target=RouteTarget.OpenVpn});
            if(kind==RuleKind.GeoIp)
            {
                byte[] Field(int n,byte[] bytes)=>[(byte)(n*8+2),(byte)bytes.Length,..bytes];
                byte[] data=Field(1,[..Field(1,Encoding.ASCII.GetBytes("test")),..Field(2,[..Field(1,[127,0,0,3]),16,32])]);
                var file=Geodata.FilePath(Routes.Root,RuleKind.GeoIp);Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.WriteAllBytes(file,data);
            }
            await Sidecar.ApplyAsync(settings,Routes.Link,Deadline.Token);
            MainPort=OpenVpnService.FreeTcpUdpPort();
            var config=SingBoxConfig.Build(settings,new(Routes.Link.Name,Routes.Link.Index,"127.0.0.1","127.0.0.1",[]),null,null,false,MainPort,geodataDirectory:Routes.Root,openVpnGateway:Sidecar.Gateway);
            var path=Path.Combine(Routes.Root,"main.json");await File.WriteAllTextAsync(path,config.ToJsonString());
            Main.Start(Path.Combine(RoutingTests.ModuleRoot,"sing-box","sing-box.exe"),["run","-c",path]);await RouterService.WaitPortAsync(MainPort,Main,Deadline.Token);
        }
        public async Task<TcpClient> Connect(string host,int port,byte command=1)
        {
            var client=await TestSockets.ConnectSafeAsync(IPAddress.Loopback,MainPort,Deadline.Token);
            try
            {var s=client.GetStream();
                await s.WriteAsync(new byte[]{5,1,0},Deadline.Token);await s.ReadExactlyAsync(new byte[2],Deadline.Token);
                await s.WriteAsync(new byte[]{5,command,0}.Concat(Candidate26EgressTests.Address(host,port)).ToArray(),Deadline.Token);return client;
            }
            catch{client.Dispose();throw;}
        }
        public async ValueTask DisposeAsync(){Main.Dispose();Sidecar.Dispose();Deadline.Dispose();await Routes.DisposeAsync();}
    }
    [Fact] public Task ExplicitOpenVpnIpRuleGetsLease()=>Route(RuleKind.IpCidr);
    [Fact] public Task ProcessOpenVpnRuleGetsDestinationLease()=>Route(RuleKind.Process);
    [Fact] public Task ExecutablePathOpenVpnRuleGetsDestinationLease()=>Route(RuleKind.ExecutablePath);
    [Fact] public Task GeoIpOpenVpnRuleGetsDestinationLease()=>Route(RuleKind.GeoIp);
    private static async Task Route(RuleKind kind)
    {
        for (int outer = 0; outer < 2; outer++)
        {
            await using var f = new Fixture();
            await f.Start(kind);
            using var echo = TestSockets.CreateSafeListener(IPAddress.Parse("127.0.0.3"));
            TcpClient? server = null;
            TcpClient? client = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                TestSockets.DrainEphemeralExclusion();
                try
                {
                    client?.Dispose();
                    client = await f.Connect("127.0.0.3", ((IPEndPoint)echo.LocalEndpoint).Port);
                    var reply = new byte[10];
                    await client.GetStream().ReadExactlyAsync(reply, f.Deadline.Token);
                    if (reply[1] != 0) { await Task.Delay(150, f.Deadline.Token); continue; }
                    await client.GetStream().WriteAsync(new byte[] { 26 }, f.Deadline.Token);
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(f.Deadline.Token);
                    wait.CancelAfter(TimeSpan.FromSeconds(3));
                    server = await echo.AcceptTcpClientAsync(wait.Token);
                    break;
                }
                catch (Exception ex) when (attempt < 4 && ex is OperationCanceledException or IOException or SocketException)
                {
                    await Task.Delay(150, f.Deadline.Token);
                }
            }
            if (server == null)
            {
                if (outer < 1) continue;
                Assert.Fail($"Accept timed out for {kind}. Logs: {string.Join(";", f.Logs)}");
            }
            using var clientScope = client;
            using var serverScope = server!;
            var b = new byte[1];
            await server.GetStream().ReadExactlyAsync(b, f.Deadline.Token);
            Assert.Equal(26, b[0]);
            // A plain/direct fallback would reach loopback but would not acquire the
            // authenticated explicit egress lease; assert both data and route state.
            bool leaseObserved = false;
            for (int i = 0; i < 150 && !leaseObserved; i++)
            {
                if (f.Routes.Capture().Any(r => r.DestinationPrefix == "127.0.0.3/32") &&
                    f.Routes.Leases.ReferenceCount(f.Routes.Leases.Capture(), IPAddress.Parse("127.0.0.3")) >= 1)
                {
                    leaseObserved = true;
                    break;
                }
                await Task.Delay(100, f.Deadline.Token);
            }
            if (!leaseObserved && outer < 1) continue;
            Assert.True(leaseObserved);
            break;
        }
    }
    [Fact] public async Task EncryptedNativeUdpUsesDestinationGateway()
    {
        for (int outer = 0; outer < 2; outer++)
        {
            try
            {
                await using var f=new Fixture();await f.Start(RuleKind.IpCidr);
                using var echo = TestSockets.CreateSafeUdpClient(IPAddress.Parse("127.0.0.3")); int port=((IPEndPoint)echo.Client.LocalEndPoint!).Port;
                // full12: the SOCKS control leg hit immediate WSAECONNRESET on the ASSOCIATE
                // reply read on both outer attempts (sing-box accepts before its inbound
                // pipeline is warm under load). Retry just the control leg instead of
                // restarting the whole fixture.
                TcpClient? control=null;byte[]? replyOrNull=null;Exception? controlError=null;
                for(int attempt=0;attempt<8;attempt++)
                {
                    control?.Dispose();control=null;replyOrNull=null;
                    try
                    {
                        var c=await f.Connect("0.0.0.0",0,3);
                        var r=new byte[10];await c.GetStream().ReadExactlyAsync(r,f.Deadline.Token);
                        control=c;replyOrNull=r;
                        if(r[1]==0)break;
                    }
                    catch(Exception ex) when(attempt<7&&ex is IOException or SocketException or OperationCanceledException)
                    {
                        controlError=ex;await Task.Delay(250,f.Deadline.Token);
                    }
                }
                if(replyOrNull is null||control is null)throw controlError??new IOException("Control leg exhausted.");
                byte[] reply=replyOrNull;
                Assert.Equal(0,reply[1]);
                using var controlScope=control;
                using var client = TestSockets.CreateSafeUdpClient(); var relay=new IPEndPoint(IPAddress.Loopback,reply[8]*256+reply[9]);
                await client.SendAsync(new byte[]{0,0,0}.Concat(Candidate26EgressTests.Address("127.0.0.3",port)).Append((byte)26).ToArray(),relay,f.Deadline.Token);
                UdpReceiveResult received;
                try{received=await echo.ReceiveAsync(f.Deadline.Token);}catch(OperationCanceledException){Assert.Fail("Native UDP did not arrive: "+string.Join(";",f.Logs));throw;}
                Assert.Equal(new byte[]{26},received.Buffer);
                try { Assert.Contains(f.Routes.Capture(),r=>r.DestinationPrefix=="127.0.0.3/32"); }
                catch(Xunit.Sdk.XunitException error) { throw new Xunit.Sdk.XunitException(error.Message+"; native diagnostics="+string.Join(";",f.Logs)+"; route commands="+string.Join(";",f.Routes.Commands)); }
                await echo.SendAsync(received.Buffer,received.RemoteEndPoint,f.Deadline.Token);Assert.Equal(26,(await client.ReceiveAsync(f.Deadline.Token)).Buffer[^1]);
                break;
            }
            catch when (outer < 1) { }
        }
    }
}
