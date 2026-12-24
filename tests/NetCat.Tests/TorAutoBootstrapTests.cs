using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

[Collection("Candidate18 native resources")]
public sealed class TorAutoBootstrapTests
{
    private static string TorModuleRoot => Path.Combine(RoutingTests.ModuleRoot, "tor");

    [Fact]
    public void BundledPtConfigBridgesAreValidAndAllPtTransportsParseCleanly()
    {
        var obfs4 = TorConfiguration.BundledBridges(TorModuleRoot, "obfs4");
        var snowflake = TorConfiguration.BundledBridges(TorModuleRoot, "snowflake");
        var meek = TorConfiguration.BundledBridges(TorModuleRoot, "meek");

        Assert.NotEmpty(obfs4);
        Assert.NotEmpty(snowflake);
        Assert.NotEmpty(meek);
        Assert.All(obfs4, line => Assert.StartsWith("obfs4 ", line));
        Assert.All(snowflake, line => Assert.StartsWith("snowflake ", line));
        Assert.All(meek, line => Assert.StartsWith("meek_lite ", line));

        Assert.All(snowflake, line => Assert.Contains("ice=stun:stun.", line));
    }

    [Theory]
    [InlineData("snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=http://insecure.example/ front=app.datapacket.com")]
    [InlineData("snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://broker.example/")]
    [InlineData("snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://broker.example/ front=localhost")]
    [InlineData("snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://broker.example/ front=app.datapacket.com ice=stun:127.0.0.1:3478")]
    [InlineData("snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://broker.example/ front=app.datapacket.com SocksPort=9050")]
    [InlineData("meek_lite 192.0.2.20:80 url=https://cdn.example/ front=bad_host")]
    [InlineData("meek_lite 127.0.0.1:80 url=https://cdn.example/ front=www.phpmyadmin.net")]
    [InlineData("snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://broker.example/ front=a.b#injected")]
    public void UnsafeOrMalformedPtBridgeLinesAreRejected(string line)
        => Assert.Throws<FormatException>(() => TorOptions.BridgeLines(new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = line }));

    [Fact]
    public void CascadeUsesWebTunnelWhenOnlyThatTransportIsAvailable()
    {
        var stage = TorService.AutoTransportStage.BundledObfs4;
        Assert.True(TorService.TryAdvanceAutoStage(ref stage, [], ["webtunnel-line"]));
        Assert.Equal(TorService.AutoTransportStage.BundledWebTunnel, stage);
    }

    [Fact]
    public void ExhaustedBudgetCanStillEnterTheFinalMeekStage()
    {
        var stage = TorService.AutoTransportStage.BundledSnowflake;

        Assert.True(TorService.TryAdvanceAutoStage(ref stage, [], []));
        Assert.Equal(TorService.AutoTransportStage.BundledMeek, stage);
    }

    [Fact]
    public void WebTunnelUsesDedicatedPluginAndGeneratedBridges()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-WebTunnelConfig-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = new TorRuntimeFiles(root, Path.Combine(root, "data"), Path.Combine(root, "torrc"), Path.Combine(root, "cookie"), Path.Combine(root, "control"));
            var physical = new NetworkSnapshot("Ethernet", 7, "192.0.2.10", "192.0.2.1", []);
            var bridge = "webtunnel [2001:db8::1]:443 " + new string('B', 40) + " url=https://bridge.example/path ver=0.0.7";
            var config = TorConfiguration.BuildManaged(TorModuleRoot, files,
                new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = bridge },
                physical, 0, true);
            Assert.Contains("ClientTransportPlugin webtunnel exec ./pluggable_transports/webtunnel-client.exe\n", config);
            Assert.Contains("Bridge " + bridge + "\n", config);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void BuildManagedEmitsExactTransportPluginForSnowflakeAndMeek()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-PTConfig-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = new TorRuntimeFiles(root, Path.Combine(root, "data"), Path.Combine(root, "torrc"), Path.Combine(root, "cookie"), Path.Combine(root, "control"));
            var physical = new NetworkSnapshot("Ethernet", 7, "192.0.2.10", "192.0.2.1", []);

            var snowflake = TorConfiguration.BundledBridges(TorModuleRoot, "snowflake");
            var sfConfig = TorConfiguration.BuildManaged(TorModuleRoot, files,
                new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = string.Join("\n", snowflake) },
                physical, 0, true);
            Assert.Contains("ClientTransportPlugin snowflake exec ./pluggable_transports/lyrebird.exe\n", sfConfig);
            Assert.DoesNotContain("obfs4,webtunnel", sfConfig);

            var meek = TorConfiguration.BundledBridges(TorModuleRoot, "meek");
            var meekConfig = TorConfiguration.BuildManaged(TorModuleRoot, files,
                new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = string.Join("\n", meek) },
                physical, 0, true);
            Assert.Contains("ClientTransportPlugin meek_lite exec ./pluggable_transports/lyrebird.exe\n", meekConfig);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task GuardedDirectGatewayUdpAssociationSkipsIpv6OnIpv4OnlyPhysicalAndRelaysIpv4()
    {
        var physical = new NetworkSnapshot("Loopback", 1, "127.0.0.1", "127.0.0.1", [], HasIpv6DefaultRoute: false);
        using var echo = TestSockets.CreateSafeUdpClient(IPAddress.Loopback);
        using var gateway = new GuardedDirectGateway();
        gateway.SetProtectionEnabled(false);
        gateway.DomainGuard.SetEnabled(false);
        gateway.Bind(physical);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        using var control = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, ct);
        var s = control.GetStream();
        await s.WriteAsync(new byte[] { 5, 1, 2 }, ct);
        var greeting = new byte[2]; await s.ReadExactlyAsync(greeting, ct);
        Assert.Equal(new byte[] { 5, 2 }, greeting);

        var user = Encoding.ASCII.GetBytes(gateway.Username);
        var pass = Encoding.ASCII.GetBytes(gateway.Password);
        await s.WriteAsync(new byte[] { 1, (byte)user.Length }.Concat(user).Concat([(byte)pass.Length]).Concat(pass).ToArray(), ct);
        var auth = new byte[2]; await s.ReadExactlyAsync(auth, ct);
        Assert.Equal(new byte[] { 1, 0 }, auth);

        await s.WriteAsync(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, ct);
        var reply = new byte[10]; await s.ReadExactlyAsync(reply, ct);
        Assert.Equal(0, reply[1]);
        int relayPort = reply[8] * 256 + reply[9];
        var relay = new IPEndPoint(IPAddress.Loopback, relayPort);

        using var client = TestSockets.CreateSafeUdpClient(IPAddress.Loopback);
        // Send an IPv6 datagram while HasIpv6DefaultRoute=false; association must stay alive!
        var v6Target = IPAddress.Parse("2001:4860:4860::8888").GetAddressBytes();
        var v6Pkt = new byte[] { 0, 0, 0, 4 }.Concat(v6Target).Concat(new byte[] { 0x00, 0x35, 1, 2, 3 }).ToArray();
        await client.SendAsync(v6Pkt, relay, ct);

        // Now send a valid IPv4 datagram over the same UDP association; must NOT be dead!
        int echoPort = ((IPEndPoint)echo.Client.LocalEndPoint!).Port;
        var v4Pkt = new byte[] { 0, 0, 0, 1, 127, 0, 0, 1, (byte)(echoPort >> 8), (byte)(echoPort & 255), 42, 43 };
        await client.SendAsync(v4Pkt, relay, ct);

        var recvd = await echo.ReceiveAsync(ct);
        Assert.Equal(new byte[] { 42, 43 }, recvd.Buffer);
    }

    [Fact]
    public async Task GuardedDirectGatewayRejectsUnauthorizedClientPidEvenWithValidCredentials()
    {
        var physical = new NetworkSnapshot("Loopback", 1, "127.0.0.1", "127.0.0.1", [], HasIpv6DefaultRoute: false);
        using var echo = TestSockets.CreateSafeListener(IPAddress.Loopback);
        int echoPort = ((IPEndPoint)echo.LocalEndpoint).Port;
        using var gateway = new GuardedDirectGateway
        {
            AuthorizeClientPid = pid => pid != Environment.ProcessId
        };
        gateway.SetProtectionEnabled(false);
        gateway.DomainGuard.SetEnabled(false);
        gateway.Bind(physical);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var client = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, timeout.Token);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 2 }, timeout.Token);
        int readOrRejected;
        try { readOrRejected = await stream.ReadAsync(new byte[1], timeout.Token); }
        catch (Exception ex) when (ex is IOException or SocketException) { readOrRejected = 0; }
        Assert.Equal(0, readOrRejected);
        Assert.False(echo.Pending());
        Assert.True(echoPort > 0);
    }

    [Fact]
    public async Task GuardedDirectGatewayUdpAssociationPinsSourceAndRejectsForeignUdpSocket()
    {
        var physical = new NetworkSnapshot("Loopback", 1, "127.0.0.1", "127.0.0.1", [], HasIpv6DefaultRoute: false);
        using var echo = TestSockets.CreateSafeUdpClient(IPAddress.Loopback);
        int echoPort = ((IPEndPoint)echo.Client.LocalEndPoint!).Port;
        using var gateway = new GuardedDirectGateway
        {
            AuthorizeClientPid = pid => pid == Environment.ProcessId
        };
        gateway.SetProtectionEnabled(false);
        gateway.DomainGuard.SetEnabled(false);
        gateway.Bind(physical);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = timeout.Token;
        using var control = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, ct);
        var s = control.GetStream();
        await s.WriteAsync(new byte[] { 5, 1, 2 }, ct);
        var greeting = new byte[2]; await s.ReadExactlyAsync(greeting, ct);
        var user = Encoding.ASCII.GetBytes(gateway.Username);
        var pass = Encoding.ASCII.GetBytes(gateway.Password);
        await s.WriteAsync(new byte[] { 1, (byte)user.Length }.Concat(user).Concat([(byte)pass.Length]).Concat(pass).ToArray(), ct);
        var auth = new byte[2]; await s.ReadExactlyAsync(auth, ct);
        Assert.Equal(new byte[] { 1, 0 }, auth);

        await s.WriteAsync(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, ct);
        var reply = new byte[10]; await s.ReadExactlyAsync(reply, ct);
        Assert.Equal(0, reply[1]);
        var relay = new IPEndPoint(IPAddress.Loopback, reply[8] * 256 + reply[9]);

        using var legitimate = TestSockets.CreateSafeUdpClient(IPAddress.Loopback);
        using var secondSocket = TestSockets.CreateSafeUdpClient(IPAddress.Loopback);
        byte[] BuildUdp(byte payload) => new byte[] { 0, 0, 0, 1, 127, 0, 0, 1, (byte)(echoPort >> 8), (byte)(echoPort & 255), payload };

        await legitimate.SendAsync(BuildUdp(0x11), relay, ct);
        Assert.Equal(new byte[] { 0x11 }, (await echo.ReceiveAsync(ct)).Buffer);

        await secondSocket.SendAsync(BuildUdp(0x99), relay, ct);
        using var waitSecond = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waitSecond.CancelAfter(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await echo.ReceiveAsync(waitSecond.Token));

        await legitimate.SendAsync(BuildUdp(0x22), relay, ct);
        Assert.Equal(new byte[] { 0x22 }, (await echo.ReceiveAsync(ct)).Buffer);
    }

    // Audit 2026-12-23 (D1/D1b fix): with NetCat's embedded WebTunnel fallback the
    // cascade is Direct -> BundledObfs4 -> BundledWebTunnel -> BundledMeek. Snowflake
    // is only reached when no WebTunnel bridges exist at all (pre-existing preference
    // in TryAdvanceAutoStage), so the old Snowflake assertions below are replaced by
    // the WebTunnel ones. The WebTunnel bridge origin depends on whether the external
    // collector is reachable from the test machine (external_webtunnel vs
    // verified_bundled_webtunnel), so the origin is deliberately not asserted here;
    // the bundled fallback itself is covered deterministically by
    // BundledWebTunnelBridgesPreferPtConfigThenFallBackToEmbedded.
    [Fact]
    public async Task ColdAutoCascadeTransitionsThroughDirectObfs4WebTunnelMeekDeterministically()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-AutoCascade-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        var captured = PhysicalNetwork.Capture("");
        var unreachableDns = captured with { Dns = "198.51.100.1" };
        using var tor = new TorService(TorModuleRoot, root)
        {
            BootstrapStallLimit = TimeSpan.FromMilliseconds(900),
            BootstrapAttemptLimit = TimeSpan.FromSeconds(8),
            FinalStageReservation = TimeSpan.FromSeconds(2),
            MaximumRecoveryAttempts = 1,
            MaximumAutoRetries = 0,
        };
        tor.Log = line => { lock (logs) logs.Add(line); };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct = timeout.Token;
        try
        {
            // Loopback cannot be used as physical source for Tor
            var loopbackPhysical = new NetworkSnapshot("Loopback", 1, "127.0.0.1", "127.0.0.1", []);
            await Assert.ThrowsAsync<IOException>(() => tor.EnsureReadyAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto }, loopbackPhysical, ct));
            await tor.StopAsync();

            await tor.StartAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto }, unreachableDns, ct);
            while (tor.Snapshot.State != TorState.Error) await Task.Delay(100, ct);
            await tor.StopAsync();

            lock (logs)
            {
                var summary = string.Join("\n", logs);
                Assert.Contains("from=BundledWebTunnel to=BundledMeek", summary);
                Assert.Contains("stage=BundledMeek origin=verified_bundled_meek", summary);
                Assert.Contains("to=BundledObfs4", summary);
                Assert.Contains("to=BundledWebTunnel", summary);
                Assert.Contains("stage=BundledWebTunnel", summary);
                Assert.Contains("TOR_TERMINAL", summary);
            }
            Assert.Null(TorTransportCache.Load(root, unreachableDns));
        }
        finally
        {
            await tor.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // NET-6: a fully exhausted Auto cascade is not immediately terminal — it earns
    // a bounded slow background retry that restarts the cascade from Direct, and
    // only then terminates. The unreachable physical DNS fails the Moat discovery,
    // and the small BootstrapAttemptLimit (8s) plus FinalStageReservation (2s) keep
    // every PT stage below its bootstrap time, so no stage can reach Ready inside
    // the window — the cascade exhausts deterministically on any host.
    [Fact]
    public async Task AutoCascadeExhaustionSchedulesBoundedRetryThenTerminates()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-AutoRetry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        var captured = PhysicalNetwork.Capture("");
        var unreachableDns = captured with { Dns = "198.51.100.1" };
        using var tor = new TorService(TorModuleRoot, root)
        {
            BootstrapStallLimit = TimeSpan.FromMilliseconds(900),
            BootstrapAttemptLimit = TimeSpan.FromSeconds(8),
            FinalStageReservation = TimeSpan.FromSeconds(2),
            MaximumRecoveryAttempts = 1,
            MaximumAutoRetries = 1,
            AutoRetryDelay = TimeSpan.FromMilliseconds(500),
        };
        tor.Log = line => { lock (logs) logs.Add(line); };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        try
        {
            await tor.StartAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto }, unreachableDns, ct);
            while (tor.Snapshot.State != TorState.Error) await Task.Delay(100, ct);
            await tor.StopAsync();

            lock (logs)
            {
                var summary = string.Join("\n", logs);
                Assert.Contains("TOR_AUTO_RETRY attempt=1/1", summary);
                Assert.Contains("TOR_TERMINAL", summary);
                Assert.True(summary.IndexOf("TOR_AUTO_RETRY", StringComparison.Ordinal) < summary.IndexOf("TOR_TERMINAL", StringComparison.Ordinal));
                // The retry must have restarted the cascade from Direct a second time.
                Assert.Equal(2, summary.Split("from=Direct to=BundledObfs4").Length - 1);
            }
        }
        finally
        {
            await tor.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // NET-6b: the retry pause must NOT be charged against the retried cascade's overall
    // budget. The buggy code set autoAttemptStarted at schedule time, so the AutoRetryDelay
    // pause (consumed at the end of the loop iteration, before the retried cascade starts)
    // ate into BootstrapAttemptLimit. With AutoRetryDelay >= BootstrapAttemptLimit the retry
    // cascade was guillotined by overallExhausted almost immediately (meek killed at ~60s in
    // VM11). The fix anchors the budget to the moment the cascade actually runs, so the retry
    // phase lasts at least AutoRetryDelay + a healthy fraction of BootstrapAttemptLimit.
    [Fact]
    public async Task AutoRetryDelayDoesNotEatTheRetriedCascadesAttemptBudget()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-RetryBudget-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        var unreachableDns = PhysicalNetwork.Capture("") with { Dns = "198.51.100.1" };
        var stallLimit = TimeSpan.FromSeconds(14);
        var attemptLimit = TimeSpan.FromSeconds(12);
        var retryDelay = TimeSpan.FromSeconds(9);
        using var tor = new TorService(TorModuleRoot, root)
        {
            BootstrapStallLimit = stallLimit,
            BootstrapAttemptLimit = attemptLimit,
            MaximumRecoveryAttempts = 1,
            MaximumAutoRetries = 1,
            AutoRetryDelay = retryDelay,
        };
        tor.Log = line => { lock (logs) logs.Add(line); };
        // Audit 2026-12-23: the fix gives the final stage its stall window instead of
        // an instant kill, so both cascades plus the retry pause take longer (~75s
        // worst case observed). Keep headroom above that.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = timeout.Token;
        try
        {
            await tor.StartAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto }, unreachableDns, ct);
            DateTime? retryAt = null, terminalAt = null;
            while (terminalAt == null)
            {
                await Task.Delay(100, ct);
                lock (logs)
                {
                    if (retryAt == null && logs.Any(l => l.Contains("TOR_AUTO_RETRY", StringComparison.Ordinal)))
                        retryAt = DateTime.UtcNow;
                    if (logs.Any(l => l.Contains("TOR_TERMINAL", StringComparison.Ordinal)))
                    {
                        terminalAt = DateTime.UtcNow;
                        break;
                    }
                }
            }
            await tor.StopAsync();

            lock (logs) Assert.Contains("TOR_AUTO_RETRY attempt=1/1", string.Join("\n", logs));
            Assert.NotNull(retryAt);
            Assert.NotNull(terminalAt);
            // The retry phase = pause + retried cascade. Both the buggy and fixed retried
            // cascades carry the same per-generation process overhead, so the phase gap between
            // them is exactly retryDelay. Buggy phase ~= attemptLimit + overhead; fixed phase ~=
            // retryDelay + attemptLimit + overhead. A threshold of retryDelay + attemptLimit sits
            // above the buggy phase and below the fixed one in both directions (verified by
            // reverting the fix and watching this test fail with the buggy phase under threshold).
            var retryPhase = terminalAt.Value - retryAt.Value;
            var minimum = retryDelay + attemptLimit;
            Assert.True(retryPhase > minimum,
                $"Retry phase {retryPhase.TotalSeconds:0.#}s should exceed {minimum.TotalSeconds:0.#}s; the retry pause is eating the attempt budget.");
        }
        finally
        {
            await tor.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // 2026-12-24 (carrier retirement): the former TorPtHostResolverEnforcesAllowlistAndPublicIpv4Only test exercised
    // ResolvePtHostAsync plus its PhysicalDnsLookup seam, removed together with the Socks5Proxy carrier. PT front-host
    // resolution now happens inside the transport process and is pinned to the physical NIC by the torProcesses
    // dns-direct rule and the TUN process-bypass in SingBoxConfig; end-to-end WebTunnel bootstrap is validated by the
    // ExternalTorAcceptance run and the real-network checks.

    [Fact]
    public async Task StaleCachedBridgesInAutoModeClearCacheAndAdvanceToBundledCascade()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-StaleCache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        var physical = PhysicalNetwork.Capture("") with { Dns = "198.51.100.1" };
        var sig = TorTransportCache.ComputeSignature(physical);
        TorTransportCache.Save(root, new TorTransportRecord(
            "bridges",
            "Custom",
            ["obfs4 198.51.100.55:443 1111111111111111111111111111111111111111 cert=AAAA iat-mode=0"],
            "moat_discovery",
            DateTimeOffset.UtcNow,
            TimeSpan.FromDays(7),
            sig,
            true));

        using var tor = new TorService(TorModuleRoot, root)
        {
            BootstrapStallLimit = TimeSpan.FromMilliseconds(900),
            BootstrapAttemptLimit = TimeSpan.FromSeconds(8),
            FinalStageReservation = TimeSpan.FromSeconds(2),
            MaximumRecoveryAttempts = 1,
            MaximumAutoRetries = 0,
        };
        tor.Log = line => { lock (logs) logs.Add(line); };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            await tor.StartAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto }, physical, timeout.Token);
            while (tor.Snapshot.State != TorState.Error) await Task.Delay(100, timeout.Token);
            await tor.StopAsync();

            lock (logs)
            {
                var summary = string.Join("\n", logs);
                Assert.Contains("staleCacheCleared=true", summary);
                Assert.Contains("from=CachedBridges to=BundledObfs4", summary);
                // Audit 2026-12-23 (D1/D1b fix): the bundled WebTunnel fallback makes the
                // cascade go Obfs4 -> WebTunnel -> Meek; Snowflake only when no WebTunnel
                // bridges exist at all.
                Assert.Contains("to=BundledWebTunnel", summary);
                Assert.Contains("stage=BundledMeek origin=verified_bundled_meek", summary);
            }
            Assert.Null(TorTransportCache.Load(root, physical));
        }
        finally
        {
            await tor.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void CachedBridgesAutoStageMatchesTransportStallBudget()
    {
        var stallLimit = TimeSpan.FromSeconds(90);
        string[] obfs4 = ["obfs4 198.51.100.55:443 1111111111111111111111111111111111111111 cert=AAAA iat-mode=0"];
        string[] snowflake = ["snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 fingerprint=2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://1098762253.rsc.cdn77.org/ fronts=www.cdn77.com ice=stun:stun.epygi.com:3478"];
        string[] meek = ["meek_lite 192.0.2.20:80 url=https://1723001065.rsc.cdn77.org/ front=www.phpmyadmin.net"];

        Assert.False(TorService.ShouldAdvanceAutoStage(TorService.AutoTransportStage.CachedBridges, obfs4, 10, TimeSpan.FromSeconds(24), TimeSpan.FromSeconds(24), stallLimit));
        Assert.True(TorService.ShouldAdvanceAutoStage(TorService.AutoTransportStage.CachedBridges, obfs4, 10, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(25), stallLimit));

        Assert.False(TorService.ShouldAdvanceAutoStage(TorService.AutoTransportStage.CachedBridges, snowflake, 10, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(25), stallLimit));
        Assert.False(TorService.ShouldAdvanceAutoStage(TorService.AutoTransportStage.CachedBridges, snowflake, 14, TimeSpan.FromSeconds(59), TimeSpan.FromSeconds(59), stallLimit));
        Assert.True(TorService.ShouldAdvanceAutoStage(TorService.AutoTransportStage.CachedBridges, snowflake, 10, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60), stallLimit));
        Assert.False(TorService.ShouldAdvanceAutoStage(TorService.AutoTransportStage.CachedBridges, snowflake, 50, TimeSpan.FromSeconds(44), TimeSpan.FromSeconds(119), stallLimit));
        Assert.True(TorService.ShouldAdvanceAutoStage(TorService.AutoTransportStage.CachedBridges, snowflake, 50, TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(60), stallLimit));

        Assert.False(TorService.ShouldAdvanceAutoStage(TorService.AutoTransportStage.CachedBridges, meek, 10, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(25), stallLimit));
        Assert.True(TorService.ShouldAdvanceAutoStage(TorService.AutoTransportStage.CachedBridges, meek, 15, TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(45), stallLimit));
    }

    // =============================================================
    // Regression tests for the 2026-12-23 auto-connect audit
    // (artifacts/tor-auto-audit-20261223/plan.md, journal.md).
    // Each test below encodes the FIXED behavior and failed before the
    // fix (artifacts/tor-auto-audit-20261223/red-phase.log). Tests marked
    // "guard" pass before and after by design — they pin behavior the
    // fix must not change.
    // =============================================================

    [Fact]
    public void EmbeddedWebTunnelBridgesAreRealValidWebtunnelLines()
    {
        var bridges = TorConfiguration.EmbeddedWebTunnelBridges();
        Assert.NotEmpty(bridges);
        Assert.InRange(bridges.Length, 1, 64);
        foreach (var line in bridges)
        {
            Assert.StartsWith("webtunnel ", line);
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(tokens.Length >= 4, $"webtunnel line must carry fingerprint and url: {line}");
            Assert.Equal(40, tokens[2].Length);
            var endpoint = IPEndPoint.Parse(tokens[1]);
            Assert.False(IPAddress.IsLoopback(endpoint.Address));
            Assert.False(endpoint.Address.Equals(IPAddress.Any) || endpoint.Address.Equals(IPAddress.IPv6Any));
            Assert.Single(TorOptions.BridgeLines(new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = line }));
        }
        // Provenance: the embedded list must stay attributable to a verifiable source.
        using var stream = typeof(TorConfiguration).Assembly.GetManifestResourceStream("NetCat.TorWebTunnelBridges");
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream!);
        var json = JsonNode.Parse(reader.ReadToEnd());
        var source = json?["_source"]?.GetValue<string>() ?? "";
        Assert.StartsWith("https://", source);
        Assert.Contains("OnionHop-Bridges-Collector", source);
        Assert.Contains("webtunnel_tested.txt", source);
    }

    [Fact]
    public void BundledWebTunnelBridgesPreferPtConfigThenFallBackToEmbedded()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-WebTunnelFallback-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "pluggable_transports"));
            var config = Path.Combine(root, "pluggable_transports", "pt_config.json");
            // TB 16.0.4 shape: no "webtunnel" key -> NetCat's embedded fallback must take over.
            File.WriteAllText(config, """{"bridges":{"obfs4":["obfs4 198.51.100.1:1 1111111111111111111111111111111111111111 cert=AAAA iat-mode=0"]}}""");
            Assert.NotEmpty(TorConfiguration.EmbeddedWebTunnelBridges());
            Assert.Equal(TorConfiguration.EmbeddedWebTunnelBridges(), TorConfiguration.BundledWebTunnelBridges(root));
            // When pt_config.json ships a webtunnel list, the official list wins.
            var official = "webtunnel [2001:db8::1]:443 " + new string('C', 40) + " url=https://official.example/tunnel";
            File.WriteAllText(config, "{\"bridges\":{\"webtunnel\":[\"" + official + "\"]}}");
            var preferred = TorConfiguration.BundledWebTunnelBridges(root);
            Assert.Single(preferred);
            Assert.Equal(official, preferred[0]);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void EmbeddedWebTunnelBridgesExposeResolvableFrontHosts()
    {
        // WebTunnel fronts embedded in NetCat must be extractable so webtunnel-client can
        // resolve and reach them at runtime; this guards the integrity of the embedded data.
        var embeddedHosts = TorConfiguration.EmbeddedWebTunnelBridges()
            .SelectMany(TorOptions.ExtractPluggableTransportHosts).ToList();
        Assert.NotEmpty(embeddedHosts);
    }

    [Fact]
    public void EffectiveWebTunnelBridgesPrefersExternalThenBundledFallback()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-Effective-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "pluggable_transports"));
            File.WriteAllText(Path.Combine(root, "pluggable_transports", "pt_config.json"), """{"bridges":{}}""");
            var external = "webtunnel [2001:db8::9]:443 " + new string('D', 40) + " url=https://external.example/x";
            // External source reachable: its list wins.
            Assert.Equal(new[] { external }, TorService.EffectiveWebTunnelBridges(new[] { external }, root));
            // External source down/unusable: the bundled (embedded) fallback serves the stage.
            var fallback = TorService.EffectiveWebTunnelBridges([], root);
            Assert.Equal(TorConfiguration.EmbeddedWebTunnelBridges(), fallback);
            Assert.NotEmpty(fallback);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void ValidTransportLinesKeepsValidDropsInvalid()
    {
        // D1b: one malformed line (loopback endpoint — exactly what the live collector
        // list starts with) used to void the ENTIRE external list via the all-or-nothing
        // BridgeLines validation. Per-line validation must keep the valid lines.
        var valid = "webtunnel [2001:db8:1171:a490:ea16:fbba:e327:8c48]:443 1508F567C54ECF5373CE2EF3BF02C62EEA1B320E url=https://tor.jmrp.eu/7Zkw18j2NWGK9X7PiiPUQRJB ver=0.0.7";
        var loopbackEndpoint = "webtunnel 127.0.0.1:15000 " + new string('E', 40) + " url=https://tunnel.sandale.saarland/x";
        const string garbage = "this is not a bridge";
        var result = TorBridgeDiscovery.ValidTransportLines(new[] { valid, loopbackEndpoint, garbage });
        Assert.Single(result);
        Assert.Equal(valid, result[0]);
    }

    // ---- Decision-level tests for the budget/termination logic (defects D2, D3) ----

    [Fact]
    public void ReadyOnTheExhaustionTickIsNotTerminated()
    {
        // D3: the old code threw here even though the current tick was Ready.
        Assert.False(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: true, hadReady: false, readyNow: true, overallExhausted: true,
            canAdvanceAutoStage: false, stallElapsed: TimeSpan.Zero,
            stageElapsed: TimeSpan.FromMinutes(5), stallLimit: TimeSpan.FromSeconds(90),
            attemptLimit: TimeSpan.FromMinutes(6), finalStageReservation: TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void ExhaustedBudgetGivesTheFinalStageItsReservationWindow()
    {
        // D2: Meek is the last stage; after overall exhaustion it keeps its reservation
        // window instead of being guillotined on its first tick.
        Assert.False(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: true, hadReady: false, readyNow: false, overallExhausted: true,
            canAdvanceAutoStage: false, stallElapsed: TimeSpan.FromMilliseconds(500),
            stageElapsed: TimeSpan.FromSeconds(10), stallLimit: TimeSpan.FromSeconds(90),
            attemptLimit: TimeSpan.FromMinutes(6), finalStageReservation: TimeSpan.FromMinutes(2)));
        // ...and terminates once the reservation is consumed.
        Assert.True(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: true, hadReady: false, readyNow: false, overallExhausted: true,
            canAdvanceAutoStage: false, stallElapsed: TimeSpan.FromMilliseconds(500),
            stageElapsed: TimeSpan.FromMinutes(2).Add(TimeSpan.FromSeconds(1)),
            stallLimit: TimeSpan.FromSeconds(90), attemptLimit: TimeSpan.FromMinutes(6),
            finalStageReservation: TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void NonFinalStagesAreRushedNotTerminatedOnExhaustion()
    {
        // Guard: stages with a successor must not terminate on exhaustion (the rush
        // transition handles them); this pins the division of labour with ShouldRushExhaustedCascade.
        Assert.False(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: true, hadReady: false, readyNow: false, overallExhausted: true,
            canAdvanceAutoStage: true, stallElapsed: TimeSpan.Zero,
            stageElapsed: TimeSpan.FromMinutes(7), stallLimit: TimeSpan.FromSeconds(90),
            attemptLimit: TimeSpan.FromMinutes(6), finalStageReservation: TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void HadReadyNeverTerminatesOnBudget()
    {
        // Guard: a previously Ready generation never terminates on the budget decision.
        Assert.False(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: true, hadReady: true, readyNow: false, overallExhausted: true,
            canAdvanceAutoStage: false, stallElapsed: TimeSpan.FromMinutes(9),
            stageElapsed: TimeSpan.FromMinutes(9), stallLimit: TimeSpan.FromSeconds(90),
            attemptLimit: TimeSpan.FromMinutes(6), finalStageReservation: TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void NonAutoModesKeepTheirStallAndAttemptLimitsButRespectReady()
    {
        // Stall limit exceeded (non-Auto).
        Assert.True(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: false, hadReady: false, readyNow: false, overallExhausted: false,
            canAdvanceAutoStage: false, stallElapsed: TimeSpan.FromSeconds(91),
            stageElapsed: TimeSpan.Zero, stallLimit: TimeSpan.FromSeconds(90),
            attemptLimit: TimeSpan.FromMinutes(6), finalStageReservation: TimeSpan.FromMinutes(2)));
        // Attempt limit exceeded (non-Auto).
        Assert.True(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: false, hadReady: false, readyNow: false, overallExhausted: false,
            canAdvanceAutoStage: false, stallElapsed: TimeSpan.Zero,
            stageElapsed: TimeSpan.FromMinutes(6).Add(TimeSpan.FromSeconds(1)),
            stallLimit: TimeSpan.FromSeconds(90), attemptLimit: TimeSpan.FromMinutes(6),
            finalStageReservation: TimeSpan.FromMinutes(2)));
        // D3 (non-Auto branch): Ready on the limit tick wins over the throw.
        Assert.False(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: false, hadReady: false, readyNow: true, overallExhausted: false,
            canAdvanceAutoStage: false, stallElapsed: TimeSpan.FromSeconds(200),
            stageElapsed: TimeSpan.FromSeconds(400), stallLimit: TimeSpan.FromSeconds(90),
            attemptLimit: TimeSpan.FromMinutes(6), finalStageReservation: TimeSpan.FromMinutes(2)));
        // Within limits.
        Assert.False(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: false, hadReady: false, readyNow: false, overallExhausted: false,
            canAdvanceAutoStage: false, stallElapsed: TimeSpan.FromSeconds(10),
            stageElapsed: TimeSpan.FromSeconds(10), stallLimit: TimeSpan.FromSeconds(90),
            attemptLimit: TimeSpan.FromMinutes(6), finalStageReservation: TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void UnexhaustedAutoCascadeNeverTerminatesOnBudget()
    {
        // Guard against over-fixing: a non-exhausted Auto cascade is never terminated by
        // the budget decision (per-stage caps handle advancement elsewhere).
        Assert.False(TorService.ShouldTerminateOnBootstrapTimeout(
            autoMode: true, hadReady: false, readyNow: false, overallExhausted: false,
            canAdvanceAutoStage: false, stallElapsed: TimeSpan.FromMinutes(9),
            stageElapsed: TimeSpan.FromMinutes(9), stallLimit: TimeSpan.FromSeconds(90),
            attemptLimit: TimeSpan.FromMinutes(6), finalStageReservation: TimeSpan.FromMinutes(2)));
    }

    [Fact]
    public void ExhaustedCascadeRushesOnlyWhileStagesRemain()
    {
        // D2: the old code forced a transition for EVERY stage once the budget expired —
        // including the last one, which then died on the next tick. Only stages with a
        // successor may be rushed.
        Assert.True(TorService.ShouldRushExhaustedCascade(overallExhausted: true, canAdvanceAutoStage: true));
        Assert.False(TorService.ShouldRushExhaustedCascade(overallExhausted: true, canAdvanceAutoStage: false));
        Assert.False(TorService.ShouldRushExhaustedCascade(overallExhausted: false, canAdvanceAutoStage: true));
        Assert.False(TorService.ShouldRushExhaustedCascade(overallExhausted: false, canAdvanceAutoStage: false));
    }

    // Scenario 5/8: after overall exhaustion the final stage gets a bounded reservation
    // window instead of an instant kill. Old behavior: termination ≈ attemptLimit plus
    // the process-startup chain (< ~11s with these limits); fixed behavior adds the
    // 10s reservation window (>= ~16s). The threshold separates the two in both
    // directions; calibrated by reverting the fix and watching this test fail.
    [Fact]
    public async Task FinalStageReservationBoundsTheExhaustedCascadeTermination()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-Reservation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        var unreachableDns = PhysicalNetwork.Capture("") with { Dns = "198.51.100.1" };
        using var tor = new TorService(TorModuleRoot, root)
        {
            BootstrapStallLimit = TimeSpan.FromSeconds(30),  // stage stall caps stay above the reservation
            BootstrapAttemptLimit = TimeSpan.FromSeconds(4), // budget expires quickly
            MaximumRecoveryAttempts = 1,
            MaximumAutoRetries = 0,
            FinalStageReservation = TimeSpan.FromSeconds(10),
        };
        tor.Log = line => { lock (logs) logs.Add(line); };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;
        try
        {
            var started = DateTime.UtcNow;
            await tor.StartAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto }, unreachableDns, ct);
            DateTime? terminalAt = null;
            while (terminalAt == null)
            {
                await Task.Delay(100, ct);
                if (tor.Snapshot.State == TorState.Error) { terminalAt = DateTime.UtcNow; break; }
            }
            await tor.StopAsync();
            var elapsed = terminalAt.Value - started;
            Assert.True(elapsed > TimeSpan.FromSeconds(13),
                $"Termination at {elapsed.TotalSeconds:0.#}s suggests the final stage was guillotined without its reservation window.");
            lock (logs)
            {
                var summary = string.Join("\n", logs);
                Assert.Contains("from=BundledWebTunnel to=BundledMeek", summary);
                Assert.Contains("stage=BundledWebTunnel", summary);
                Assert.Contains("TOR_TERMINAL", summary);
                Assert.Empty(Directory.GetDirectories(root, "run-*"));
            }
        }
        finally
        {
            await tor.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // Scenario 9 (cleanup/cancellation audit): user cancellation during bootstrap must
    // surface as OperationCanceledException from EnsureReadyAsync, StopAsync must drain
    // the worker without hanging, and the generation's run directory must be cleaned up.
    [Fact]
    public async Task CancellationDuringBootstrapStopsWorkerAndCleansGenerationDirectories()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-Cancel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var unreachableDns = PhysicalNetwork.Capture("") with { Dns = "198.51.100.1" };
        using var tor = new TorService(TorModuleRoot, root)
        {
            // Keep the first stage running well past the cancellation point so the test
            // cancels a live bootstrap, not a finished cascade.
            BootstrapStallLimit = TimeSpan.FromSeconds(30),
            BootstrapAttemptLimit = TimeSpan.FromSeconds(60),
            MaximumRecoveryAttempts = 1
        };
        using var cts = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            var ensure = tor.EnsureReadyAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto }, unreachableDns, cts.Token);
            var spin = 0;
            while (tor.Snapshot.ProcessId == 0 && spin++ < 300) await Task.Delay(100, timeout.Token);
            Assert.True(tor.Snapshot.ProcessId > 0, "tor.exe never started; cannot test cancellation mid-bootstrap.");
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ensure);
            using var stopTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await tor.StopAsync().WaitAsync(stopTimeout.Token);
            Assert.Equal(TorState.Off, tor.Snapshot.State);
            Assert.Empty(Directory.GetDirectories(root, "run-*"));
        }
        finally
        {
            await tor.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // Scenario 2 (audit): external WebTunnel source unavailable, embedded fallback available.
    // The cascade must still enter the WebTunnel stage — served by the EMBEDDED bridges —
    // instead of skipping to Snowflake. The source URL is redirected to a closed loopback
    // port so the external fetch fails fast and deterministically on any machine; the
    // origin assertion (verified_bundled_webtunnel) is only reachable through the fallback.
    [Fact]
    public async Task ExternalWebTunnelSourceDownFallsBackToEmbeddedBridgesInCascade()
    {
        var previousUrl = TorBridgeDiscovery.ExternalWebTunnelUrl;
        TorBridgeDiscovery.ExternalWebTunnelUrl = "https://127.0.0.1:9/webtunnel_tested.txt";
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-ExternalDown-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        var unreachableDns = PhysicalNetwork.Capture("") with { Dns = "198.51.100.1" };
        try
        {
            using var tor = new TorService(TorModuleRoot, root)
            {
                BootstrapStallLimit = TimeSpan.FromMilliseconds(900),
                BootstrapAttemptLimit = TimeSpan.FromSeconds(8),
                FinalStageReservation = TimeSpan.FromSeconds(2),
                MaximumRecoveryAttempts = 1,
                MaximumAutoRetries = 0,
            };
            tor.Log = line => { lock (logs) logs.Add(line); };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var ct = timeout.Token;
            await tor.StartAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto }, unreachableDns, ct);
            while (tor.Snapshot.State != TorState.Error) await Task.Delay(100, ct);
            await tor.StopAsync();

            lock (logs)
            {
                var summary = string.Join("\n", logs);
                Assert.Contains("to=BundledWebTunnel", summary);
                Assert.Contains("stage=BundledWebTunnel origin=verified_bundled_webtunnel", summary);
                Assert.Contains("from=BundledWebTunnel to=BundledMeek", summary);
            }
        }
        finally
        {
            TorBridgeDiscovery.ExternalWebTunnelUrl = previousUrl;
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
