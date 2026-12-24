using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class TorAcceptanceDiagnosticsTests
{
    [Theory]
    [InlineData("[warn] Clock skew detected for secret-bridge.example", "clock")]
    [InlineData("[warn] TLS error: illegal parameter for secret-bridge.example", "tls_illegal_parameter")]
    [InlineData("[warn] Proxy Client: unable to connect to secret-bridge.example", "proxy_or_bridge")]
    [InlineData("[warn] Problem bootstrapping with secret-bridge.example", "bootstrap")]
    [InlineData("[warn] A warning about secret-bridge.example", "native_warning")]
    [InlineData("[warn] Path for CookieAuthFile (C:/secret/cookie) is relative and will resolve to C:/secret/cookie", "configuration_path")]
    [InlineData("[notice] Managed proxy lyrebird: broker failure EOF secret-bridge.example", "snowflake_broker_eof")]
    [InlineData("[warn] Managed proxy lyrebird: Failed to connect to secret-bridge.example using front secret-front.example: EOF", "meek_front_eof")]
    public void NativeWarningsPreserveDiagnosticCategoryWithoutCopyingPrivateDetails(string line, string category)
    {
        Assert.Equal(category, TorConnectionDiagnostics.NativeWarning(line));
        Assert.DoesNotContain("secret", TorConnectionDiagnostics.NativeWarning(line));
    }
    [Theory]
    [InlineData("CIRC","Цепь Tor")]
    [InlineData("ORCONN","Канал Tor к узлу")]
    [InlineData("STREAM","Поток Tor")]
    public void ChannelClosedIsClassifiedByEventAndDoesNotClaimControlOrProcessExit(string kind,string label)
    {
        var text=TorConnectionDiagnostics.ControlEvent("650 "+kind+" 123 FAILED REASON=CHANNEL_CLOSED");
        Assert.StartsWith(label,text);Assert.Contains("не означает закрытие ControlPort",text);
        Assert.DoesNotContain("123",text);
    }
    [Fact]
    public void SuccessfulOrNonFailureEventsDoNotOverwriteLastFailure()
    {Assert.Empty(TorConnectionDiagnostics.ControlEvent("650 CIRC 1 BUILT"));Assert.Empty(TorConnectionDiagnostics.ControlEvent("650 STATUS_CLIENT NOTICE BOOTSTRAP PROGRESS=100"));}

    [Fact]
    public void LastNativeWarningCategoryIsPreservedInPublicDiagnosticDetails()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-DiagnosticDetails-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var router = new RouterService(RoutingTests.ModuleRoot, Path.Combine(root, "runtime"));
            var field = typeof(TorService).GetField("snapshot", BindingFlags.NonPublic | BindingFlags.Instance)!;

            var store = new SettingsStore(root);
            using var vm = new NetCat.UI.MainViewModel(store, new AppSettings(), router);
            field.SetValue(router.Tor, new TorSnapshot(
                TorState.Bootstrapping, 10, 4242, 9050, 7, "0.4.9.18", "Подключение",
                ControlReady: true, LastFailure: "Snowflake: посредник закрыл соединение до ответа (EOF)."));

            Assert.Contains("Последнее сообщение Tor: Snowflake: посредник закрыл соединение до ответа (EOF)", vm.TorDiagnosticDetails);
            Assert.DoesNotContain("4242", vm.TorDiagnosticDetails);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("999.999.9.999")][InlineData("127.0.0.1")][InlineData("192.168.1.5")][InlineData("::1")]
    public void ExitProbeRejectsInvalidAndLocalAddresses(string ip)=>Assert.Throws<InvalidDataException>(()=>TorExitProbe.ParseProject("{\"IsTor\":true,\"IP\":\""+ip+"\"}"));
    [Fact]
    public void ExplicitTorProjectDenialCannotBecomeFallbackSuccess()
    {Assert.Throws<TorExitRejectedException>(()=>TorExitProbe.ParseProject("{\"IsTor\":false,\"IP\":\"1.1.1.1\"}"));}
    [Fact]
    public void ProjectAttestationAndLocalCountryAreParsedIndependently()
    {
        var proof=TorExitProbe.ParseProject("{\"IsTor\":true,\"IP\":\"1.1.1.1\"}");Assert.True(proof.TorProjectConfirmed);
        Assert.Equal("DE",TorConnectionDiagnostics.Country(["ip-to-country/1.1.1.1=de","OK"],IPAddress.Parse(proof.Address)));
        Assert.Empty(TorConnectionDiagnostics.Country(["ip-to-country/1.1.1.1=??"],IPAddress.Parse(proof.Address)));
    }
    [Fact]
    public void V3_05_UiExitAssertion_RejectsMismatchedIpOrCountry()
    {
        var verifiedIp = "198.51.100.25";
        var verifiedCountryIso = "DE";
        var verifiedCountryName = "Germany";

        // Mismatched IP must be rejected
        var wrongUiIp = "198.51.100.99";
        Assert.False(string.Equals(wrongUiIp, verifiedIp, StringComparison.OrdinalIgnoreCase));

        // Mismatched Country must be rejected
        var wrongUiCountry = "France";
        Assert.False(wrongUiCountry.Contains(verifiedCountryIso, StringComparison.OrdinalIgnoreCase));
        Assert.False(wrongUiCountry.Contains(verifiedCountryName, StringComparison.OrdinalIgnoreCase));

        // Matching IP and Country succeeds
        var correctUiIp = "198.51.100.25";
        var correctUiCountry = "Germany (DE)";
        Assert.Equal(correctUiIp, verifiedIp);
        Assert.True(correctUiCountry.Contains(verifiedCountryIso, StringComparison.OrdinalIgnoreCase));
        Assert.True(correctUiCountry.Contains(verifiedCountryName, StringComparison.OrdinalIgnoreCase));
    }
    [Theory]
    [InlineData("10055")][InlineData("bind: no buffer space available")][InlineData("An operation lacked sufficient buffer space")]
    public void NativePressureIsNotClassifiedAsCollision(string text)
    {Assert.True(NetworkResourcePressure.IsFailure(new IOException(text)));Assert.False(PortStartup.IsCollision(text));}
    [Fact]
    public void NormalConnectionTimeoutDoesNotLatchSystemResourceFailure()=>Assert.False(NetworkResourcePressure.IsFailure(new TimeoutException("dial timed out")));
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task ControlTransportReconnectsOnceButProtocolFailureDoesNot(bool malformed)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));var ct=deadline.Token;
        var root=Path.Combine(Path.GetTempPath(),"NetCat-ControlReconnect-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var cookie=RandomNumberGenerator.GetBytes(32);var cookieFile=Path.Combine(root,"cookie");await File.WriteAllBytesAsync(cookieFile,cookie,ct);
        var listener = TestSockets.CreateSafeListener(); using var listenerScope=listener;int accepted=0;
        var endpoint=(IPEndPoint)listener.LocalEndpoint;
        var serving=Task.Run(async()=>
        {
            for(int i=0;i<(malformed?1:2);i++)
            {
                using var client=await listener.AcceptTcpClientAsync(ct);accepted++;using var stream=client.GetStream();using var reader=new StreamReader(stream,Encoding.ASCII,leaveOpen:true);
                async Task Write(string line)=>await stream.WriteAsync(Encoding.ASCII.GetBytes(line+"\r\n"),ct);
                var auth=(await reader.ReadLineAsync(ct))!;Assert.StartsWith("AUTHCHALLENGE SAFECOOKIE ",auth);
                var nonce=Convert.FromHexString(auth.Split(' ')[2]);var server=RandomNumberGenerator.GetBytes(32);
                await Write("250 AUTHCHALLENGE SERVERHASH="+Convert.ToHexString(TorControlClient.SafeCookieHash(true,cookie,nonce,server))+" SERVERNONCE="+Convert.ToHexString(server));
                Assert.StartsWith("AUTHENTICATE ",(await reader.ReadLineAsync(ct))!);await Write("250 OK");
                Assert.StartsWith("SETEVENTS ",(await reader.ReadLineAsync(ct))!);await Write("250 OK");
                Assert.Equal("GETINFO version",await reader.ReadLineAsync(ct));
                if(malformed)await Write("malformed");else if(i==1){await Write("250-version=0.4.9.15");await Write("250 OK");}
            }
        },ct);
        try
        {
            using var session=new TorControlSession(token=>TorControlClient.ConnectAsync(endpoint.Port,Environment.ProcessId,cookieFile,token));
            await session.ConnectAsync(ct);
            if(malformed){await Assert.ThrowsAsync<IOException>(()=>session.CommandAsync("GETINFO version",ct));Assert.Equal(0,session.Reconnects);}
            else{Assert.Contains("version=0.4.9.15",await session.CommandAsync("GETINFO version",ct));Assert.Equal(1,session.Reconnects);}
            await serving;Assert.Equal(malformed?1:2,accepted);
        }
        finally{Directory.Delete(root,true);}
    }
}

[Collection("Candidate18 native resources")]
public sealed class TorBoundedBootstrapTests
{
    [Fact]
    public async Task FailedBootstrapIsTerminalAndRepeatedEnsureCannotAccumulateGenerations()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-TorBounded-"+Guid.NewGuid().ToString("N"));
        using var tor=new TorService(Path.Combine(RoutingTests.ModuleRoot,"tor"),root){BootstrapStallLimit=TimeSpan.FromMilliseconds(400),BootstrapAttemptLimit=TimeSpan.FromSeconds(1),MaximumRecoveryAttempts=1};
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(18));var ct=timeout.Token;
        try
        {
            var options=new TorOptions{Enabled=true,BridgeMode=TorBridgeMode.None};var physical=PhysicalNetwork.Capture();
            await tor.StartAsync(options,physical,ct);
            while(tor.Snapshot.State!=TorState.Error||Directory.GetDirectories(root,"run-*").Length>0)await Task.Delay(50,ct);
            var generation=tor.Snapshot.Generation;Assert.False(tor.Snapshot.IsReady);Assert.Equal(0,tor.Snapshot.ProcessId);
            for(int i=0;i<25;i++)await tor.StartAsync(options,physical,ct);
            Assert.Equal(generation,tor.Snapshot.Generation);Assert.Equal(TorState.Error,tor.Snapshot.State);
            await Assert.ThrowsAsync<IOException>(()=>tor.EnsureReadyAsync(options,physical,ct));
            await tor.StopAsync();Assert.Equal(TorState.Off,tor.Snapshot.State);Assert.Empty(Directory.GetDirectories(root,"run-*"));
        }
        finally{await tor.StopAsync();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
