using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class NovemberFrontProxyTests
{
    internal static readonly NetworkSnapshot Physical = new("Ethernet", 7, "192.0.2.10", "192.0.2.1", []);
    internal static Profile Profile(FrontProxyMode mode = FrontProxyMode.Socks5) => new()
    {
        Name = "synthetic front test", Host = "vpn.front.test", Port = 443, Protocol = "vless", Core = "sing-box",
        OutboundJson = """{"type":"vless","server":"vpn.front.test","server_port":443,"uuid":"00000000-0000-4000-8000-000000000001","tls":{"enabled":true,"server_name":"vpn.front.test"}}""",
        FrontProxy = new() { Mode = mode }
    };

    [Fact]
    public void LegacySettingsDefaultToDirectAndRuntimeMetadataIsNeverPersisted()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("""{"Profiles":[{"Name":"old","FrontProxy":null}]}""", JsonSettings.Options)!;
        SettingsMigration.Apply(settings);
        Assert.Equal(FrontProxyMode.Direct, settings.Profiles[0].FrontProxy.Mode);
        var p = Profile(); p.FrontProxy.RuntimeProcessPath = @"C:\synthetic\outer.exe"; p.FrontProxy.RuntimeServerAddress = "192.0.2.99";
        var copy = JsonSettings.Clone(p);
        Assert.Equal("", copy.FrontProxy.RuntimeProcessPath); Assert.Equal("", copy.FrontProxy.RuntimeServerAddress);
    }

    [Theory]
    [InlineData("hysteria2")][InlineData("tuic")][InlineData("openvpn")]
    public void UdpOnlyProtocolsCannotSilentlyFallBackToDirect(string protocol)
    { var p = Profile(); p.Protocol = protocol; Assert.Throws<FormatException>(() => FrontProxySettings.Validate(p)); }

    [Fact]
    public void ValidationRejectsRecursionCredentialsAndUdpTransport()
    {
        var p = Profile(); Assert.Throws<FormatException>(() => FrontProxySettings.Validate(p, 9050));
        p.FrontProxy.Username = "bad\r\nuser"; Assert.Throws<FormatException>(() => FrontProxySettings.Validate(p));
        p.FrontProxy.Username = ""; p.FrontProxy.Password = "secret"; Assert.Throws<FormatException>(() => FrontProxySettings.Validate(p));
        p.FrontProxy.Password = ""; p.OutboundJson = """{"transport":{"type":"quic"}}""";
        Assert.Throws<FormatException>(() => FrontProxySettings.Validate(p));
    }

    [Theory]
    [InlineData(FrontProxyMode.Socks5)][InlineData(FrontProxyMode.HttpConnect)]
    public void DetourBelongsOnlyToTheRemoteVpnDial(FrontProxyMode mode)
    {
        var p = Profile(mode); var s = new AppSettings { Tun = false, Profiles = [p], MainProfileId = p.Id };
        var config = SingBoxConfig.Build(s, Physical, p, null, false);
        var outputs = config["outbounds"]!.AsArray();
        var vpn = outputs.Single(n => n!["tag"]!.ToString() == "vpn")!;
        Assert.Equal("front-proxy", vpn["detour"]!.ToString()); Assert.Null(vpn["domain_resolver"]);
        Assert.Null(outputs.Single(n => n!["tag"]!.ToString() == "direct")!["detour"]);
        var front = outputs.Single(n => n!["tag"]!.ToString() == "front-proxy")!;
        Assert.Equal(mode == FrontProxyMode.Socks5 ? "socks" : "http", front["type"]!.ToString()); Assert.Null(front["bind_interface"]);
        var bridge = SingBoxConfig.Build(s, Physical, p, null, false, xrayPort: 5555)["outbounds"]!.AsArray();
        Assert.DoesNotContain(bridge, n => n!["tag"]!.ToString() == "front-proxy");
        Assert.Null(bridge.Single(n => n!["tag"]!.ToString() == "vpn")!["detour"]);
        var xray = XrayConfig.Build(p, 5555, Physical.Address, physical: Physical)["outbounds"]!.AsArray();
        var remote = xray.Single(n => n!["tag"]!.ToString() == "proxy")!;
        Assert.Equal("front-proxy", remote["streamSettings"]!["sockopt"]!["dialerProxy"]!.ToString());
        Assert.Null(remote["sendThrough"]); Assert.False((bool)remote["streamSettings"]!["tlsSettings"]!["allowInsecure"]!);
    }

    [Fact]
    public void LocalProxyProcessExceptionIsScopedToItsPathAndKeepsDomainProtection()
    {
        var p = Profile(); p.FrontProxy.RuntimeProcessPath = @"C:\synthetic\outer.exe";
        var s = new AppSettings { Tun = true, Profiles = [p], MainProfileId = p.Id, OpenVpnDomains = "corp.example" };
        var gateway = new OpenVpnGateway(52001,52002,"synthetic.json","synthetic","synthetic") { GuardedDirectPort=52003 };
        var rules = SingBoxConfig.Build(s, Physical, p, null, true,openVpnGateway:gateway)["route"]!["rules"]!.AsArray();
        var exception = Assert.Single(rules, n => n?["process_path"]?.ToJsonString().Contains("outer.exe") == true)!;
        Assert.Equal("direct", exception["outbound"]!.ToString()); Assert.Equal("tun", exception["inbound"]![0]!.ToString());
        // 'direct' is the guarded local SOCKS outbound, not direct-user, which
        // bypasses the corporate destination ownership check.
        var outputs=SingBoxConfig.Build(s,Physical,p,null,true,openVpnGateway:gateway)["outbounds"]!.AsArray();
        Assert.Equal("socks",outputs.Single(n=>n!["tag"]!.ToString()=="direct")!["type"]!.ToString());
    }

    [Fact]
    public async Task ProtectedSettingsRoundTripAndSubscriptionRefreshPreserveLocalProxy()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Front-Settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = Profile(); p.FrontProxy.Username = "synthetic-user"; p.FrontProxy.Password = "synthetic-password";
            var sub = new Subscription { Name = "synthetic", Url = "https://subscription.example/test" };
            p.SubscriptionId = sub.Id;
            var s = new AppSettings { Profiles = [p], MainProfileId = p.Id, Subscriptions = [sub] };
            var store = new SettingsStore(root); await store.SaveAsync(s);
            Assert.DoesNotContain("synthetic-password", Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root,"settings.dpapi"))));
            var loaded = new SettingsStore(root).Load(); Assert.Equal("synthetic-password", loaded.Profiles[0].FrontProxy.Password);
            var incoming = JsonSettings.Clone(p); incoming.FrontProxy = new() { Mode = FrontProxyMode.HttpConnect, Host = "untrusted.example" };
            var next = SubscriptionMerge.Apply(loaded,sub.Id,new([incoming],[])).Settings;
            Assert.True(FrontProxySettings.Same(p.FrontProxy, next.Profiles.Single().FrontProxy));
            var added = Profile(); added.Host = "other.example";
            next = SubscriptionMerge.Apply(next,sub.Id,new([incoming,added],[])).Settings;
            Assert.Equal(FrontProxyMode.Direct,next.Profiles.Single(n=>n.Host=="other.example").FrontProxy.Mode);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }

    [Fact]
    public async Task EveryStopRunsEvenWhenEarlierCleanupThrows()
    {
        var called = new List<int>();
        var error = await Assert.ThrowsAsync<AggregateException>(() => RouterService.StopIndependentlyAsync(
            () => {called.Add(1); throw new IOException("synthetic first");},
            () => {called.Add(2); return Task.FromException(new IOException("synthetic second"));},
            () => {called.Add(3); return Task.CompletedTask;}));
        Assert.Equal(new[]{1,2,3},called); Assert.Equal(2,error.InnerExceptions.Count);
    }

    [Theory]
    [InlineData(FrontProxyMode.Socks5,false)][InlineData(FrontProxyMode.Socks5,true)]
    [InlineData(FrontProxyMode.HttpConnect,false)][InlineData(FrontProxyMode.HttpConnect,true)]
    public async Task ProxyProbePassesVpnNameToProxyAndSupportsAuthentication(FrontProxyMode mode,bool auth)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var proxy = new FakeFrontProxy(mode,auth ? "synthetic-user" : "",auth ? "synthetic-password" : "");
        var p = Profile(mode); p.FrontProxy.Port = proxy.Port; p.FrontProxy.Username=proxy.User; p.FrontProxy.Password=proxy.Password;
        var result = await FrontProxyProbe.CheckAsync(p,Physical,"",timeout.Token,true,(_,_)=>throw new Exception("VPN name must not resolve here"));
        Assert.Equal(FrontProxyHealth.TunnelReady,result.State); Assert.True(result.VpnTcpReachable);
        Assert.Equal("vpn.front.test",await proxy.Target.Task.WaitAsync(timeout.Token));
    }

    [Theory]
    [InlineData(FrontProxyMode.Socks5)][InlineData(FrontProxyMode.HttpConnect)]
    public async Task FailedAuthenticationIsNotSuccessOrDirectFallback(FrontProxyMode mode)
    {
        using var proxy = new FakeFrontProxy(mode,"synthetic-user","synthetic-password");
        var p = Profile(mode); p.FrontProxy.Port=proxy.Port; p.FrontProxy.Username=proxy.User; p.FrontProxy.Password="wrong";
        var result=await FrontProxyProbe.CheckAsync(p,Physical,"",CancellationToken.None,true);
        Assert.Equal(FrontProxyHealth.AuthenticationFailed,result.State); Assert.False(result.Success); Assert.False(proxy.Target.Task.IsCompleted);
        Assert.DoesNotContain("wrong",result.Detail);
    }

    [Fact]
    public async Task DownProxyAndRecursiveOwnerAreRejected()
    {
        var p = Profile(); p.FrontProxy.Port=OpenVpnService.FreePort();
        Assert.Equal(FrontProxyHealth.Unavailable,(await FrontProxyProbe.CheckAsync(p,Physical,"",CancellationToken.None,true)).State);
        using var listener = TestSockets.CreateSafeListener(); p.FrontProxy.Port=((IPEndPoint)listener.LocalEndpoint).Port;
        Assert.Equal(Environment.ProcessId,LocalListener.Owner((IPEndPoint)listener.LocalEndpoint));
        Assert.Throws<FrontProxyUnavailableException>(()=>FrontProxyRuntime.ResolveLocalProcessPath(p.FrontProxy,[]));
        var settings=new AppSettings { SocksPort=12345 };
        await Assert.ThrowsAsync<FrontProxyUnavailableException>(()=>FrontProxyRuntime.PrepareAsync(p,settings,Physical,[p.FrontProxy.Port],[],CancellationToken.None));
    }

    [Fact]
    public async Task CallerCancellationDrainsAnUnresponsiveProxy()
    {
        using var listener = TestSockets.CreateSafeListener();
        var p=Profile(); p.FrontProxy.Port=((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout=new CancellationTokenSource(); timeout.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>FrontProxyProbe.CheckAsync(p,Physical,"",timeout.Token,true));
    }
}

// Bounded loopback-only HTTP/SOCKS server. The optional destination mapping is
// used by native-core tests; no system proxy, DNS or routing changes are made.
internal sealed class FakeFrontProxy : IDisposable
{
    private readonly TcpListener listener;
    private readonly CancellationTokenSource lifetime=new(TimeSpan.FromSeconds(40));
    private readonly List<Task> clients=[];
    private readonly Task loop;
    public string User {get;} public string Password {get;}
    public int Port=>((IPEndPoint)listener.LocalEndpoint).Port;
    public TaskCompletionSource<string> Target {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public FakeFrontProxy(FrontProxyMode mode,string user="",string password="",int? mappedPort=null,IPAddress? listenAddress=null)
    {
        User=user;Password=password;listener=TestSockets.CreateSafeListener(listenAddress);
        loop=Task.Run(async()=> { try { while(!lifetime.IsCancellationRequested) {var client=await listener.AcceptTcpClientAsync(lifetime.Token);clients.Add(Serve(client,mode,mappedPort));} }catch(OperationCanceledException){}catch(SocketException){} });
    }
    private async Task Serve(TcpClient client,FrontProxyMode mode,int? mappedPort)
    {
        using(client) try
        {
            var ct=lifetime.Token; var s=client.GetStream(); string host;int port;
            async Task<byte[]> Read(int n){var b=new byte[n];await s.ReadExactlyAsync(b,ct);return b;}
            if(mode==FrontProxyMode.Socks5)
            {
                var hello=await Read(2); await Read(hello[1]); await s.WriteAsync(new byte[]{5,User.Length>0?(byte)2:(byte)0},ct);
                if(User.Length>0)
                {
                    var auth=await Read(2);var u=Encoding.UTF8.GetString(await Read(auth[1]));var plen=(await Read(1))[0];var p=Encoding.UTF8.GetString(await Read(plen));
                    bool ok=u==User&&p==Password;await s.WriteAsync(new byte[]{1,ok?(byte)0:(byte)1},ct);if(!ok)return;
                }
                var request=await Read(4);
                host=request[3] switch {1=>new IPAddress(await Read(4)).ToString(),4=>new IPAddress(await Read(16)).ToString(),3=>Encoding.ASCII.GetString(await Read((await Read(1))[0])),_=>throw new IOException("Bad test proxy request")};
                var pb=await Read(2);port=pb[0]*256+pb[1];
                await s.WriteAsync(new byte[]{5,0,0,1,127,0,0,1,0,1},ct);
            }
            else
            {
                var bytes=new List<byte>();
                while(bytes.Count<16384){bytes.Add((await Read(1))[0]);if(bytes.Count>=4&&bytes.TakeLast(4).SequenceEqual(new byte[]{13,10,13,10}))break;}
                var text=Encoding.ASCII.GetString(bytes.ToArray());
                if(User.Length>0&&!text.Contains("Proxy-Authorization: Basic "+Convert.ToBase64String(Encoding.UTF8.GetBytes(User+":"+Password)),StringComparison.OrdinalIgnoreCase))
                {await s.WriteAsync("HTTP/1.1 407 Proxy Authentication Required\r\n\r\n"u8.ToArray(),ct);return;}
                var authority=text.Split(' ')[1];int split=authority.LastIndexOf(':');host=authority[..split].Trim('[',']');port=int.Parse(authority[(split+1)..]);
                await s.WriteAsync("HTTP/1.1 200 Connection established\r\n\r\n"u8.ToArray(),ct);
            }
            Target.TrySetResult(host);
            if(mappedPort.HasValue)
            {
                using var upstream=await TestSockets.ConnectSafeAsync(IPAddress.Loopback,mappedPort.Value,ct);
                using var relay=CancellationTokenSource.CreateLinkedTokenSource(ct);
                var a=s.CopyToAsync(upstream.GetStream(),relay.Token);var b=upstream.GetStream().CopyToAsync(s,relay.Token);
                await Task.WhenAny(a,b);await relay.CancelAsync();try{await Task.WhenAll(a,b);}catch(OperationCanceledException){}
            }
        }
        catch(Exception e) when(e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) {}
    }
    public void Dispose()
    {
        lifetime.Cancel();listener.Stop();try{loop.GetAwaiter().GetResult();Task.WhenAll(clients).GetAwaiter().GetResult();}catch(OperationCanceledException){}
        lifetime.Dispose();
    }
}
