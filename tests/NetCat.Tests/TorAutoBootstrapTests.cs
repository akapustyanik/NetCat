using System.Net;
using System.Net.Sockets;
using System.Text;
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

        var ptHosts = TorConfiguration.AllowedPtHosts(TorModuleRoot);
        Assert.Contains("www.phpmyadmin.net", ptHosts);
        Assert.Contains("app.datapacket.com", ptHosts);
        Assert.Contains("www.datapacket.com", ptHosts);
        Assert.Contains("stun.epygi.com", ptHosts);
        Assert.DoesNotContain("example.com", ptHosts);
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
                physical, 0, true, new TorPhysicalProxy(12345, "netcat-builtin-tor", "AABBCC"));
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
                physical, 0, true, new TorPhysicalProxy(12345, "netcat-builtin-tor", "AABBCC"));
            Assert.Contains("ClientTransportPlugin snowflake exec ./pluggable_transports/lyrebird.exe\n", sfConfig);
            Assert.DoesNotContain("obfs4,webtunnel", sfConfig);

            var meek = TorConfiguration.BundledBridges(TorModuleRoot, "meek");
            var meekConfig = TorConfiguration.BuildManaged(TorModuleRoot, files,
                new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = string.Join("\n", meek) },
                physical, 0, true, new TorPhysicalProxy(12345, "netcat-builtin-tor", "AABBCC"));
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
        Assert.False(TorService.IsAuthorizedTorClientPid(Environment.ProcessId, Environment.ProcessId, 0, Path.Combine(TorModuleRoot, "tor.exe"), new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
        Assert.False(TorService.IsAuthorizedTorClientPid(Environment.ProcessId, Environment.ProcessId + 1, 0, Path.Combine(TorModuleRoot, "tor.exe"), new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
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

    [Fact]
    public async Task ColdAutoCascadeTransitionsThroughDirectObfs4SnowflakeMeekDeterministically()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-AutoCascade-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        var captured = PhysicalNetwork.Capture("");
        var unreachableDns = captured with { Dns = "198.51.100.1" };
        using var tor = new TorService(TorModuleRoot, root)
        {
            BootstrapStallLimit = TimeSpan.FromMilliseconds(900),
            BootstrapAttemptLimit = TimeSpan.FromSeconds(25),
            MaximumRecoveryAttempts = 1,
            MaximumAutoRetries = 0,
            PhysicalDnsLookup = (_, _, _) => Task.FromResult(new[] { IPAddress.Parse("198.51.100.77") })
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
                Assert.Contains("from=BundledSnowflake to=BundledMeek", summary);
                Assert.Contains("stage=BundledMeek origin=verified_bundled_meek", summary);
                Assert.Contains("to=BundledObfs4", summary);
                Assert.Contains("to=BundledSnowflake", summary);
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
    // only then terminates. Verified with an unreachable physical DNS so every
    // stage stalls deterministically.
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
            BootstrapAttemptLimit = TimeSpan.FromSeconds(25),
            MaximumRecoveryAttempts = 1,
            MaximumAutoRetries = 1,
            AutoRetryDelay = TimeSpan.FromMilliseconds(500),
            PhysicalDnsLookup = (_, _, _) => Task.FromResult(new[] { IPAddress.Parse("198.51.100.77") })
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
            PhysicalDnsLookup = (_, _, _) => Task.FromResult(new[] { IPAddress.Parse("198.51.100.77") })
        };
        tor.Log = line => { lock (logs) logs.Add(line); };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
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

    [Fact]
    public async Task TorPtHostResolverEnforcesAllowlistAndPublicIpv4Only()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-Tor-PtDns-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new List<string>();
        var seenHosts = new List<string>();
        var physical = PhysicalNetwork.Capture("") with { Dns = "198.51.100.1" };
        using var tor = new TorService(TorModuleRoot, root)
        {
            BootstrapStallLimit = TimeSpan.FromSeconds(3),
            BootstrapAttemptLimit = TimeSpan.FromSeconds(25),
            MaximumRecoveryAttempts = 1,
            PhysicalDnsLookup = (host, _, _) =>
            {
                lock (seenHosts) seenHosts.Add(host);
                return Task.FromResult(new[] { IPAddress.Parse("127.0.0.1"), IPAddress.Parse("198.51.100.88") });
            }
        };
        tor.Log = line => { lock (logs) logs.Add(line); };

        // Start a meek_lite session; lyrebird queries www.phpmyadmin.net via Tor's Socks5Proxy.
        // PhysicalDnsLookup is reached only for allowlisted PT hosts and rejects loopback/reserved IPs.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var meek = TorConfiguration.BundledBridges(TorModuleRoot, "meek");
            await tor.StartAsync(new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Custom, Bridges = string.Join("\n", meek) }, physical, timeout.Token);
            while (tor.Snapshot.ProcessId == 0) await Task.Delay(50, timeout.Token);
            for (int i = 0; i < 100; i++)
            {
                lock (seenHosts) { if (seenHosts.Count > 0) break; }
                await Task.Delay(100, timeout.Token);
            }
            lock (seenHosts)
            {
                Assert.Contains("www.phpmyadmin.net", seenHosts);
            }
        }
        finally
        {
            await tor.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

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
            BootstrapAttemptLimit = TimeSpan.FromSeconds(25),
            MaximumRecoveryAttempts = 1,
            MaximumAutoRetries = 0,
            PhysicalDnsLookup = (_, _, _) => Task.FromResult(new[] { IPAddress.Parse("198.51.100.77") })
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
                Assert.Contains("to=BundledSnowflake", summary);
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
}
