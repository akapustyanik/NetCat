using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

[Collection("Candidate18 native resources")]
public sealed class NovemberFrontNativeTests
{
    [Theory]
    [InlineData(false,FrontProxyMode.Socks5,false)][InlineData(false,FrontProxyMode.HttpConnect,false)]
    [InlineData(true,FrontProxyMode.Socks5,false)][InlineData(true,FrontProxyMode.HttpConnect,false)]
    [InlineData(false,FrontProxyMode.Socks5,true)][InlineData(false,FrontProxyMode.HttpConnect,true)]
    [InlineData(true,FrontProxyMode.Socks5,true)][InlineData(true,FrontProxyMode.HttpConnect,true)]
    [InlineData(false,FrontProxyMode.BuiltInTor,false)][InlineData(true,FrontProxyMode.BuiltInTor,false)]
    public Task NativeTlsVpnCarriesPayloadThroughAnAuthenticatedOuterProxy(bool xray,FrontProxyMode mode,bool ipv6)
        => RunNative(xray,mode,ipv6,true);
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task UnavailableBuiltinTorCannotReachADirectlyReachableTlsVpnServer(bool xray)
        => RunNative(xray,FrontProxyMode.BuiltInTor,false,false);
    private static async Task RunNative(bool xray,FrontProxyMode mode,bool ipv6,bool torReady)
    {
        // One full-pipeline retry: every attempt regenerates root/cert/ports and drains
        // ephemeral exclusions, so a single load-induced flake (bind/accept/reset/budget
        // stretch under the 60s deadline) does not fail the release build.
        for(var attempt=0;;attempt++)
        {
            try{await RunNativeOnce(xray,mode,ipv6,torReady);return;}
            catch(Exception)when(attempt<1){await Task.Delay(1000);}
        }
    }
    private static async Task RunNativeOnce(bool xray,FrontProxyMode mode,bool ipv6,bool torReady)
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Front-Native-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        PrivateFiles.ProtectDirectory(root);
        TestSockets.DrainEphemeralExclusion();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));var ct=timeout.Token;
        using var server=new ProcessHost();using var client=new ProcessHost();
        using var echo = TestSockets.CreateSafeListener();
        var serverPort=OpenVpnService.FreeTcpUdpPort();var clientPort=OpenVpnService.FreeTcpUdpPort();
        var certFile=Path.Combine(root,"certificate.pem");var keyFile=Path.Combine(root,"key.pem");
        using var rsa=RSA.Create(2048);
        var request=new CertificateRequest("CN=vpn.front.test",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var san=new SubjectAlternativeNameBuilder();san.AddDnsName("vpn.front.test");request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true,false,0,true));
        using var cert=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddHours(1));
        await File.WriteAllTextAsync(certFile,cert.ExportCertificatePem(),ct);await File.WriteAllTextAsync(keyFile,rsa.ExportPkcs8PrivateKeyPem(),ct);
        var singbox=Path.Combine(RoutingTests.ModuleRoot,"sing-box","sing-box.exe");var xrayExe=Path.Combine(RoutingTests.ModuleRoot,"xray","xray.exe");
        var serverConfig=JsonNode.Parse("""
        {"log":{"level":"warn"},"inbounds":[{"type":"vless","listen":"127.0.0.1","listen_port":1,"users":[{"uuid":"00000000-0000-4000-8000-000000000001"}],"tls":{"enabled":true}}],"outbounds":[{"type":"direct","tag":"direct"}],"route":{"final":"direct"}}
        """)!;
        serverConfig["inbounds"]![0]!["listen_port"]=serverPort;
        serverConfig["inbounds"]![0]!["tls"]!["certificate_path"]=certFile;serverConfig["inbounds"]![0]!["tls"]!["key_path"]=keyFile;
        var serverFile=Path.Combine(root,"server.json");await File.WriteAllTextAsync(serverFile,serverConfig.ToJsonString(),ct);
        try
        {
            server.Start(singbox,["run","-c",serverFile]);await RouterService.WaitPortAsync(serverPort,server,ct);
            using var proxy=new FakeFrontProxy(mode==FrontProxyMode.BuiltInTor?FrontProxyMode.Socks5:mode,
                mode==FrontProxyMode.BuiltInTor?"":"synthetic-user",mode==FrontProxyMode.BuiltInTor?"":"synthetic-password",serverPort,ipv6?IPAddress.IPv6Loopback:IPAddress.Loopback);
            using var gateway=mode==FrontProxyMode.BuiltInTor?new ManagedTorGateway(()=>new(torReady?TorState.Ready:TorState.Bootstrapping,torReady?100:50,Environment.ProcessId,proxy.Port,1,"fixture","synthetic Tor SOCKS",ControlReady:torReady,SocksReady:torReady,CircuitEstablished:torReady)):null;
            var p=NovemberFrontProxyTests.Profile(mode);p.Port=serverPort;p.FrontProxy.Port=proxy.Port;p.FrontProxy.Username=proxy.User;p.FrontProxy.Password=proxy.Password;
            if(ipv6)p.FrontProxy.Host="::1";
            if(!torReady)p.Host="127.0.0.1";
            if(gateway!=null)
            {
                p.FrontProxy.RuntimePort=gateway.Port;p.FrontProxy.RuntimeUsername=gateway.Username;p.FrontProxy.RuntimePassword=gateway.Password;
            }
            JsonObject config;
            if(xray)
            {
                // Native Xray schema is deliberately retained by the compiler;
                // the test trusts only its temporary CA, never allowInsecure.
                p.Core="Xray";var native=JsonNode.Parse("""
                {"protocol":"vless","settings":{"vnext":[{"address":"vpn.front.test","port":1,"users":[{"id":"00000000-0000-4000-8000-000000000001","encryption":"none"}]}]},"streamSettings":{"network":"tcp","security":"tls","tlsSettings":{"serverName":"vpn.front.test","allowInsecure":false,"disableSystemRoot":true,"certificates":[{"usage":"verify"}]}}}
                """)!;
                if(!torReady){native["settings"]!["vnext"]![0]!["address"]="127.0.0.1";native["settings"]!["vnext"]![0]!["port"]=serverPort;}
                native["streamSettings"]!["tlsSettings"]!["certificates"]![0]!["certificateFile"]=certFile;p.OutboundJson=native.ToJsonString();
                config=XrayConfig.Build(p,clientPort,"127.0.0.1",physical:NovemberFrontProxyTests.Physical);
            }
            else
            {
                var outbound=JsonNode.Parse(p.OutboundJson)!;if(!torReady){outbound["server"]="127.0.0.1";outbound["server_port"]=serverPort;}outbound["tls"]!["certificate_path"]=certFile;p.OutboundJson=outbound.ToJsonString();
                var compiled=SingBoxConfig.Build(new(){Profiles=[p],MainProfileId=p.Id,Tun=false},NovemberFrontProxyTests.Physical,p,null,false);
                var vpn=compiled["outbounds"]!.AsArray().Single(n=>n!["tag"]!.ToString()=="vpn")!.DeepClone();
                config=new(){["log"]=new JsonObject{["level"]="warn"},["inbounds"]=new JsonArray(new JsonObject{["type"]="socks",["listen"]="127.0.0.1",["listen_port"]=clientPort}),
                    ["outbounds"]=new JsonArray(vpn,FrontProxyConfig.SingBox(p,NovemberFrontProxyTests.Physical)),["route"]=new JsonObject{["final"]="vpn"},["dns"]=compiled["dns"]!.DeepClone()};
            }
            var file=Path.Combine(root,"client.json");await File.WriteAllTextAsync(file,config.ToJsonString(),ct);
            var check=await ProcessHost.RunAsync(xray?xrayExe:singbox,xray?["run","-test","-c",file]:["check","-c",file],ct);
            Assert.True(check.Code==0,check.Output);
            client.Start(xray?xrayExe:singbox,["run","-c",file]);await RouterService.WaitPortAsync(clientPort,client,ct);
            await Task.Delay(100, ct);
            using var user=await TestSockets.ConnectSafeAsync(IPAddress.Loopback,clientPort,ct);var stream=user.GetStream();
            await stream.WriteAsync(new byte[]{5,1,0},ct);var pair=new byte[2];await stream.ReadExactlyAsync(pair,ct);Assert.Equal(new byte[]{5,0},pair);
            int echoPort=((IPEndPoint)echo.LocalEndpoint).Port;
            await stream.WriteAsync(new byte[]{5,1,0,1,127,0,0,1,(byte)(echoPort>>8),(byte)echoPort},ct);
            if(!torReady)
            {
                using var shortWait=CancellationTokenSource.CreateLinkedTokenSource(ct);shortWait.CancelAfter(TimeSpan.FromSeconds(2));
                try{await Read(stream,4,shortWait.Token);await stream.WriteAsync("protected VPN payload"u8.ToArray(),shortWait.Token);}
                catch(Exception e)when(!ct.IsCancellationRequested&&e is IOException or SocketException or OperationCanceledException){}
                using var observe=CancellationTokenSource.CreateLinkedTokenSource(ct);observe.CancelAfter(TimeSpan.FromSeconds(2));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>{using var forbidden=await echo.AcceptTcpClientAsync(observe.Token);});
                Assert.False(proxy.Target.Task.IsCompleted);return;
            }
            var header=new byte[4];await stream.ReadExactlyAsync(header,ct);Assert.True(header[1]==0,client.LastOutput+" / "+server.LastOutput);
            int length=header[3] switch{1=>4,4=>16,3=>(await Read(stream,1,ct))[0],_=>throw new IOException("Unexpected reply")};await Read(stream,length+2,ct);
            await stream.WriteAsync("protected VPN payload"u8.ToArray(),ct);
            using var reached=await echo.AcceptTcpClientAsync(ct);var message=await Read(reached.GetStream(),21,ct);Assert.Equal("protected VPN payload",System.Text.Encoding.UTF8.GetString(message));
            await reached.GetStream().WriteAsync(message,ct);Assert.Equal(message,await Read(stream,message.Length,ct));
            Assert.Equal("vpn.front.test",await proxy.Target.Task.WaitAsync(ct));
        }
        finally {await client.StopAsync();await server.StopAsync();Directory.Delete(root,true);}
    }
    private static async Task<byte[]> Read(Stream stream,int count,CancellationToken ct){var b=new byte[count];await stream.ReadExactlyAsync(b,ct);return b;}
}
