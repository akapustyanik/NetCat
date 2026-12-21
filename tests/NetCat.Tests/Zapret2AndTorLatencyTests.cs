using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.UI;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;

[Collection("Candidate18 native resources")]
public sealed class Zapret2AndTorLatencyTests : IDisposable
{
    private readonly string tempDir = Path.Combine(
        Path.GetTempPath(),
        "NetCat-Zapret2Tor-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    private sealed class ByteZipHandler(byte[] zipBytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(zipBytes)
            };
            return Task.FromResult(response);
        }
    }

    private sealed class StubProbeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    private sealed class ControlledZapretService(
        string bin,
        string runtime,
        StubProbeHandler probeHandler,
        IExecutableTrustPolicy trustPolicy) : ZapretService(bin, runtime, trustPolicy)
    {
        private readonly string testLeaseName = "Local\\NetCat.Test.Zapret2." + Guid.NewGuid().ToString("N");
        protected override void CheckOtherInstances() { }
        protected override string LeaseName => testLeaseName;
        public override Task WaitForZapretReadyAsync(TimeSpan timeout, CancellationToken ct) => Task.CompletedTask;
        protected override HttpClient CreateTestClient(int port, int timeout) => new(probeHandler) { Timeout = TimeSpan.FromSeconds(timeout) };
    }

    private sealed class DummyTrust : IExecutableTrustPolicy
    {
        public IDisposable AcquireExecutable(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        public IDisposable AcquirePackage(string key, string folder) => AcquireExecutable(ZapretArguments.ResolveExecutablePath(folder));
    }

    private static string CreateZapret2Directory(string root)
    {
        var bin = Path.Combine(root, "bin");
        var lists = Path.Combine(root, "lists");
        var lua = Path.Combine(root, "lua");
        Directory.CreateDirectory(bin);
        Directory.CreateDirectory(lists);
        Directory.CreateDirectory(lua);

        File.WriteAllText(Path.Combine(bin, "winws2.exe"), "synthetic-winws2");
        File.WriteAllText(Path.Combine(bin, "WinDivert.dll"), "synthetic-windivert");
        File.WriteAllText(Path.Combine(bin, "WinDivert64.sys"), "synthetic-sys");
        File.WriteAllText(Path.Combine(bin, "tls_clienthello_4pda_to.bin"), "tls4pda");
        File.WriteAllText(Path.Combine(bin, "quic_initial_www_google_com.bin"), "quicgoogle");
        File.WriteAllText(Path.Combine(bin, "ACTIVE_DISCORD_UDP.bin"), "discord");
        File.WriteAllText(Path.Combine(bin, "ACTIVE_GAME_UDP.bin"), "game");

        File.WriteAllText(Path.Combine(lua, "blobs.lua"), "return {}");
        File.WriteAllText(Path.Combine(lua, "zapret-lib.lua"), "return {}");
        File.WriteAllText(Path.Combine(lua, "zapret-antidpi.lua"), "return {}");
        File.WriteAllText(Path.Combine(lua, "wssize-compensate.lua"), "return {}");
        File.WriteAllText(Path.Combine(lua, "wssize-retry.lua"), "return {}");

        File.WriteAllText(Path.Combine(lists, "list-general.txt"), "youtube.com\ndiscord.com\n");
        File.WriteAllText(Path.Combine(lists, "list-google.txt"), "youtube.com\nyoutu.be\n");
        File.WriteAllText(Path.Combine(lists, "list-exclude.txt"), "example.invalid\n");
        File.WriteAllText(Path.Combine(lists, "ipset-all.txt"), "1.1.1.0/24\n");
        File.WriteAllText(Path.Combine(lists, "ipset-exclude.txt"), "10.0.0.0/8\n");

        const string altBatch = """
            @echo off
            chcp 65001 > nul
            set "BIN=%~dp0bin\"
            set "LISTS=%~dp0lists\"
            set "LUA=%~dp0lua\"
            start "zapret: %~n0" /min "%BIN%winws2.exe" --wf-tcp-out=80,443,2053,2083,2087,2096,8443,%GameFilterTCP% --wf-udp-out=443,19294-19344,50000-50100,%GameFilterUDP% %YoutubeWSOptions% ^

            --lua-init=@"%LUA%blobs.lua" ^
            --lua-init=@"%LUA%zapret-lib.lua" ^
            --lua-init=@"%LUA%zapret-antidpi.lua" ^

            --template=i ^
            --ipset-exclude="%LISTS%ipset-exclude.txt" --ipset-exclude="%LISTS%ipset-exclude-user.txt" ^
            --new ^

            --template=h ^
            --hostlist-exclude="%LISTS%list-exclude.txt" --hostlist-exclude="%LISTS%list-exclude-user.txt" ^
            --import=i ^
            --new ^

            %YoutubeWSProfile% ^
            --name="Domain Quic" ^
            --filter-udp=443 ^
            --hostlist="%LISTS%list-general.txt" --hostlist="%LISTS%list-general-user.txt" ^
            --import=h ^
            --payload=quic_initial ^
            --lua-desync=fake:blob=quic_google:repeats=6 ^
            --new ^

            --name="Discord Voice" ^
            --filter-udp=19294-19344,50000-50100 ^
            --filter-l7=discord,stun ^
            --payload=discord_ip_discovery,stun ^
            --lua-desync=fake:blob=ACTIVE_DISCORD:repeats=6 ^
            --new ^

            --name="IP TLS" ^
            --filter-tcp=80,443,8443 ^
            --ipset="%LISTS%ipset-all.txt" ^
            --import=h ^
            --payload=tls_client_hello,http_req ^
            --lua-desync=multisplit:pos=1:seqovl=568:seqovl_pattern=tls_4pda ^
            --new ^

            --name="GameFilter TCP" ^
            --filter-tcp=%GameFilterTCP% ^
            --ipset="%LISTS%ipset-all.txt" ^
            --import=i ^
            --lua-desync=multisplit:pos=1 ^
            --new ^

            --name="GameFilter UDP" ^
            --filter-udp=%GameFilterUDP% ^
            --ipset="%LISTS%ipset-all.txt" ^
            --import=i ^
            --lua-desync=fake:blob=ACTIVE_GAME
            """;

        File.WriteAllText(Path.Combine(root, "general (ALT).bat"), altBatch);
        return root;
    }

    private static byte[] PackZip(string sourceDir, string topFolder)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
                var entry = archive.CreateEntry($"{topFolder}/{rel}");
                using var input = File.OpenRead(file);
                using var output = entry.Open();
                input.CopyTo(output);
            }
        }
        return ms.ToArray();
    }

    [Fact]
    public async Task ModuleUpdater_InstallsZapret2ArchiveWithWinws2AndProtectsLuaScripts()
    {
        var stagingSource = Path.Combine(tempDir, "src-zapret2");
        CreateZapret2Directory(stagingSource);
        var zipBytes = PackZip(stagingSource, "zapret-discord-youtube-2.0.0");
        var sha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();

        var modules = Path.Combine(tempDir, "modules");
        Directory.CreateDirectory(modules);
        var release = new ModuleRelease(
            "zapret",
            "Flowseal/zapret-discord-youtube",
            "2.0.0",
            "zapret-discord-youtube-2.0.0.zip",
            "https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip",
            sha256);

        using var updater = new ModuleUpdater(
            modules,
            null,
            _ => new HttpClient(new ByteZipHandler(zipBytes)),
            () => WinDivertCleanupResult.NotInstalled,
            _ => true);

        await updater.InstallAsync(release, new AppSettings(), CancellationToken.None);

        var installedZapret = Path.Combine(modules, "zapret");
        var winws2 = Path.Combine(installedZapret, "bin", "winws2.exe");
        Assert.True(File.Exists(winws2));
        Assert.True(File.Exists(Path.Combine(installedZapret, "lua", "blobs.lua")));
        Assert.Equal("2.0.0", updater.InstalledVersion("zapret"));

        using (var lease = ModuleIntegrity.AcquireForExecutable(winws2))
        {
            Assert.NotNull(lease);
        }

        // Tampering with Lua scripts must invalidate UpstreamRuntimeTrust.
        File.AppendAllText(Path.Combine(installedZapret, "lua", "blobs.lua"), "\nos.execute('calc')");
        Assert.Throws<InvalidDataException>(() => ModuleIntegrity.AcquireForExecutable(winws2));
    }

    [Fact]
    public void ZapretArguments_BuildHandlesZapret2Winws2FlagsTemplatesAndYoutubeWs()
    {
        var root = Path.Combine(tempDir, "z2-args");
        CreateZapret2Directory(root);
        var batch = Path.Combine(root, "general (ALT).bat");

        Assert.Equal("winws2.exe", ZapretArguments.ResolveExecutableName(batch));
        Assert.Equal(Path.Combine(root, "bin", "winws2.exe"), ZapretArguments.ResolveExecutablePath(root, batch));

        var both = ZapretArguments.Build(batch, root, "scenario-hosts.txt", youtube: true, discord: true, physicalInterface: 24);
        Assert.Contains("--wf-tcp-out=80,443,2053,2083,2087,2096,8443", both);
        Assert.Contains("--wf-udp-out=443,19294-19344,50000-50100", both);
        Assert.Contains("--wf-iface=24", both);
        Assert.Contains("--wf-tcp-empty=1", both);
        Assert.Contains("--ipcache-hostname=1", both);
        Assert.Contains("--lua-init=@" + Path.Combine(root, "lua", "blobs.lua"), both);
        Assert.Contains("--lua-init=@" + Path.Combine(root, "lua", "wssize-compensate.lua"), both);
        Assert.Contains("--template=i", both);
        Assert.Contains("--template=h", both);
        Assert.Contains("--name=GooglevideoWS", both);
        Assert.Contains("--name=Domain Quic", both);
        Assert.Contains("--name=Discord Voice", both);
        Assert.Contains("--hostlist=scenario-hosts.txt", both);
        Assert.DoesNotContain(both, a => a.Contains('%'));
        Assert.DoesNotContain(both, a => a.StartsWith("--wf-tcp="));
        Assert.DoesNotContain("--name=GameFilter TCP", both);
        Assert.DoesNotContain("--name=GameFilter UDP", both);
        Assert.DoesNotContain("--filter-tcp=", both);
        Assert.DoesNotContain("--filter-udp=", both);

        var discordOnly = ZapretArguments.Build(batch, root, "scenario-hosts.txt", youtube: false, discord: true, physicalInterface: 24);
        Assert.DoesNotContain("--wf-tcp-empty=1", discordOnly);
        Assert.DoesNotContain("--name=GooglevideoWS", discordOnly);
        Assert.DoesNotContain(discordOnly, a => a.Contains("wssize-"));
        Assert.Contains("--name=Discord Voice", discordOnly);
        Assert.Contains("--name=Domain Quic", discordOnly);
    }

    [Fact]
    public void ZapretService_DetectsForeignAndOrphanedWinws2Processes()
    {
        var bin = Path.Combine(tempDir, "bin-check");
        var zapretDir = Path.Combine(bin, "zapret");
        Directory.CreateDirectory(zapretDir);
        var ownerFile = Path.Combine(zapretDir, "owner.json");

        var startTime = DateTimeOffset.UtcNow.AddMinutes(-3);
        var session = Process.GetCurrentProcess().SessionId;
        var ownedExe = Path.Combine(zapretDir, "bin", "winws2.exe");
        var record = new ZapretOwnerRecord(22222, startTime, session, ownedExe, "fp-winws2", "inst");
        File.WriteAllText(ownerFile, System.Text.Json.JsonSerializer.Serialize(record, JsonSettings.Options));

        var killed = new List<int>();
        using (var zapret = new ZapretService(bin, zapretDir)
        {
            OwnerFileOverride = () => ownerFile,
            KillProcessOverride = killed.Add,
            EnumerateProcessesOverride = () =>
            [
                new ZapretProcessInfo(22222, ownedExe, session, startTime, false, "fp-winws2")
            ]
        })
        {
            zapret.RunCheckOtherInstances();
            Assert.Contains(22222, killed);
        }

        using var foreign = new ZapretService(bin, zapretDir)
        {
            EnumerateProcessesOverride = () =>
            [
                new ZapretProcessInfo(33333, @"C:\Tools\winws2.exe", session, startTime, false, "other")
            ]
        };
        var ex = Assert.Throws<InvalidOperationException>(() => foreign.RunCheckOtherInstances());
        Assert.Contains("33333", ex.Message);
    }

    [Fact]
    public async Task ZapretStatus_ShowsProcessAndStrategyIndependentlyOfProbeResult()
    {
        var appRoot = Path.Combine(tempDir, "ui-status");
        var bin = Path.Combine(appRoot, "modules");
        var zapretDir = Path.Combine(bin, "zapret");
        var zapretBin = Path.Combine(zapretDir, "bin");
        Directory.CreateDirectory(zapretBin);

        var probeDir = Path.Combine(
            RoutingTests.FindRoot(),
            "tests",
            "NetCat.LifetimeProbe",
            "bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,
            "net8.0-windows");
        foreach (var file in Directory.GetFiles(probeDir))
        {
            var destName = Path.GetFileName(file) == "NetCat.LifetimeProbe.exe" ? "winws.exe" : Path.GetFileName(file);
            File.Copy(file, Path.Combine(zapretBin, destName), overwrite: true);
        }
        var singBoxSrc = Path.Combine(RoutingTests.ModuleRoot, "sing-box");
        var singBoxDest = Path.Combine(bin, "sing-box");
        Directory.CreateDirectory(singBoxDest);
        foreach (var file in Directory.GetFiles(singBoxSrc, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(singBoxDest, Path.GetRelativePath(singBoxSrc, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
        var batch = Path.Combine(zapretDir, "general (ALT).bat");
        File.WriteAllText(batch, "\"%BIN%winws.exe\" --filter-tcp=443 --dpi-desync=fake");

        var settings = new AppSettings
        {
            YouTube = ServiceRoute.Zapret,
            Discord = ServiceRoute.Zapret,
            ZapretStrategy = "general (ALT).bat",
            TestTimeoutSeconds = 2,
            ApplyBestZapret = true
        };

        var store = new SettingsStore(appRoot);
        var handler = new StubProbeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        using var zapret = new ControlledZapretService(bin, zapretDir, handler, new DummyTrust());
        using var vm = new MainViewModel(store, settings, zapret: zapret);

        // Fresh start without running a bypass test must NOT show "обход не подтверждён".
        await zapret.ApplyAsync(settings, batch, CancellationToken.None);
        Assert.True(zapret.Running);
        Assert.Null(zapret.FunctionalValidation);
        Assert.Equal("Запущен: general (ALT).bat", vm.ZapretStatus);

        // Keep validation evidence separate from the persistent process status.
        Assert.True(zapret.ConfirmValidatedStrategy(settings, batch));
        Assert.Contains("обход подтверждён", zapret.FunctionalValidation);
        Assert.Equal("Запущен: general (ALT).bat", vm.ZapretStatus);

        // Switching/restarting resets validation back to untested without "не подтверждён".
        await zapret.ApplyAsync(settings, batch, CancellationToken.None);
        Assert.Null(zapret.FunctionalValidation);
        Assert.Equal("Запущен: general (ALT).bat", vm.ZapretStatus);

        // The failure must still be recorded even when the process remains healthy.
        var row = new StrategyResult { File = batch, Scenario = settings.Scenario };
        await zapret.TestAsync(settings, [row], new Progress<StrategyResult>(), CancellationToken.None);
        Assert.False(row.Passed);
        Assert.True(zapret.Running);
        Assert.Equal("обход не подтверждён", zapret.FunctionalValidation);
        Assert.Equal("Запущен: general (ALT).bat", vm.ZapretStatus);

        await zapret.StopAsync();
        Assert.Equal("Zapret остановлен", vm.ZapretStatus);
    }

    [Fact]
    public async Task TorService_VerifyPayloadReusesPooledHandlerAndSkipsRedundantExitProbes()
    {
        var torRoot = Path.Combine(tempDir, "tor-payload-pool");
        Directory.CreateDirectory(torRoot);
        using var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        int pid = Environment.ProcessId;

        int handlerCreates = 0;
        int exitProbes = 0;
        var nextStatus = HttpStatusCode.NoContent;

        using var service = new TorService("tor.exe", torRoot)
        {
            HttpHandlerFactory = _ =>
            {
                Interlocked.Increment(ref handlerCreates);
                return new StubProbeHandler(_ => new HttpResponseMessage(nextStatus));
            },
            ExitProbe = (_, _, _) =>
            {
                Interlocked.Increment(ref exitProbes);
                return Task.FromResult(new TorExitObservation("198.51.100.42", true, DateTimeOffset.UtcNow));
            }
        };

        var field = typeof(TorService).GetField("snapshot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        field?.SetValue(service, new TorSnapshot(TorState.Ready, 100, pid, port, 1, "0.4.9.15", "Ready",
            ControlReady: true, SocksReady: true, CircuitEstablished: true));

        int confirmedCallbacks = 0;
        await service.TestVerifyPayloadAsync(1, pid, port, () => confirmedCallbacks++, CancellationToken.None);
        await service.TestVerifyPayloadAsync(1, pid, port, () => confirmedCallbacks++, CancellationToken.None);

        Assert.Equal(1, handlerCreates);
        Assert.Equal(1, exitProbes);
        Assert.Equal(2, confirmedCallbacks);
        Assert.True(service.Snapshot.NetworkMilliseconds >= 0);

        // Non-204 resets the cached HTTP client so the next probe allocates a fresh handler.
        nextStatus = HttpStatusCode.ServiceUnavailable;
        await service.TestVerifyPayloadAsync(1, pid, port, () => confirmedCallbacks++, CancellationToken.None);
        nextStatus = HttpStatusCode.NoContent;
        await service.TestVerifyPayloadAsync(1, pid, port, () => confirmedCallbacks++, CancellationToken.None);

        Assert.Equal(2, handlerCreates);
    }

    [Fact]
    public void TorConfiguration_PersistsDataDirectoryAndSetsKeepalive()
    {
        var root = Path.Combine(tempDir, "tor-cfg");
        var files = new TorRuntimeFiles(root, Path.Combine(root, "data"), Path.Combine(root, "torrc"), Path.Combine(root, "cookie"), Path.Combine(root, "control"));
        var config = TorConfiguration.Build(Path.Combine(RoutingTests.ModuleRoot, "tor"), files, new(), new("Ethernet", 7, "192.0.2.10", "192.0.2.1", []));

        Assert.Contains("AvoidDiskWrites 0", config);
        Assert.DoesNotContain("AvoidDiskWrites 1", config);
        Assert.Contains("KeepalivePeriod 60", config);
    }

    [Fact]
    public void TorTransportCache_SavesAndSingleConsumesMoatUpgradeCandidates()
    {
        var root = Path.Combine(tempDir, "tor-moat-cache");
        var physical = new NetworkSnapshot("Ethernet", 32, "192.168.1.105", "192.168.1.1", []);
        string[] bridges = ["obfs4 198.51.100.20:443 AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA cert=BBBBBBBB iat-mode=0"];

        TorTransportCache.SaveMoatCandidates(root, physical, bridges);
        var loaded = TorTransportCache.ConsumeMoatCandidates(root, physical);
        Assert.Equal(bridges, loaded);

        // Consumed candidates are deleted after first attempt so failures never loop.
        Assert.Empty(TorTransportCache.ConsumeMoatCandidates(root, physical));
    }

    [Fact]
    public async Task GuardedDirectGateway_RelaysHighRateUdpBurstAfterFirstPacketPidVerification()
    {
        var physical = new NetworkSnapshot("Loopback", 1, "127.0.0.1", "127.0.0.1", [], HasIpv6DefaultRoute: false);
        using var echo = TestSockets.CreateSafeUdpClient(IPAddress.Loopback);
        int echoPort = ((IPEndPoint)echo.Client.LocalEndPoint!).Port;
        int authorizeCalls = 0;
        using var gateway = new GuardedDirectGateway
        {
            AuthorizeClientPid = pid =>
            {
                Interlocked.Increment(ref authorizeCalls);
                return pid == Environment.ProcessId;
            }
        };
        gateway.SetProtectionEnabled(false);
        gateway.DomainGuard.SetEnabled(false);
        gateway.Bind(physical);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = cts.Token;
        using var control = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, ct);
        var s = control.GetStream();
        await s.WriteAsync(new byte[] { 5, 1, 2 }, ct);
        var g = new byte[2]; await s.ReadExactlyAsync(g, ct);
        Assert.Equal(new byte[] { 5, 2 }, g);
        var user = Encoding.ASCII.GetBytes(gateway.Username);
        var pass = Encoding.ASCII.GetBytes(gateway.Password);
        await s.WriteAsync(new byte[] { 1, (byte)user.Length }.Concat(user).Concat([(byte)pass.Length]).Concat(pass).ToArray(), ct);
        var a = new byte[2]; await s.ReadExactlyAsync(a, ct);
        Assert.Equal(new byte[] { 1, 0 }, a);
        await s.WriteAsync(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, ct);
        var reply = new byte[10]; await s.ReadExactlyAsync(reply, ct);
        Assert.Equal(0, reply[1]);
        var relay = new IPEndPoint(IPAddress.Loopback, reply[8] * 256 + reply[9]);

        using var client = TestSockets.CreateSafeUdpClient(IPAddress.Loopback);
        const int packetCount = 20;
        for (int i = 0; i < packetCount; i++)
        {
            var pkt = new byte[] { 0, 0, 0, 1, 127, 0, 0, 1, (byte)(echoPort >> 8), (byte)(echoPort & 255), (byte)i };
            await client.SendAsync(pkt, relay, ct);
            using var pktTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            pktTimeout.CancelAfter(TimeSpan.FromSeconds(2));
            UdpReceiveResult recvd;
            try { recvd = await echo.ReceiveAsync(pktTimeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"Timed out waiting for relayed UDP packet {i} (authorizeCalls={authorizeCalls}, client={client.Client.LocalEndPoint}, relay={relay}, echo={echo.Client.LocalEndPoint}).");
            }
            Assert.Equal((byte)i, recvd.Buffer[0]);
        }

        // TCP SOCKS handshake (1) + first UDP datagram (1) = 2 PID checks for 20 UDP packets (not 1+20=21).
        Assert.True(authorizeCalls <= 3, $"Expected cached UDP PID check, observed {authorizeCalls} calls.");
    }
}
