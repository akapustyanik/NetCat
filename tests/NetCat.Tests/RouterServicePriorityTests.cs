using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 7: RouterService hosting, lifecycle, and rollback for traffic prioritization.
// Test 1 is the brief's required seam: an injectable relay factory that throws on bind
// ⇒ the last-written config carries NO bulk artifacts and the failure is logged.
// Test 2 pins ruling 4's "a failed capped relay must not leave a half-applied config"
// (partial cohort disposed, last-good config byte-identical, no port leaks).
// Test 3 pins the happy-path hosting plus ruling 1 (the bulk outbound targets the
// relay's OWN port, distinct from the bulk-return listen port) and the ON→OFF
// lifecycle (config regenerates without artifacts; disposed relays release ports).
public sealed class RouterServicePriorityTests
{
    [Fact]
    public async Task RelayFactoryThrows_RollsBackToLastGoodConfig_And_LogsFailure()
    {
        var root = RoutingTests.TestArtifacts("t7-rollback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); // TestArtifacts creates only the parent.
        var logs = new ConcurrentQueue<string>();
        var fail = false;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BulkRelayFactory = (bucket, returnPort, password) =>
            {
                if (fail) throw new SocketException((int)SocketError.AccessDenied);
                return new BulkRelay(bucket, returnPort, password: password);
            },
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = deadline.Token;
        try
        {
            // Last-good baseline: priority OFF applies cleanly (pre-feature config).
            var settings = new AppSettings { Tun = false, SocksPort = OpenVpnService.FreePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            var lastGood = await File.ReadAllBytesAsync(Path.Combine(root, "router.json"), ct);
            Assert.DoesNotContain("\"bulk\"", System.Text.Encoding.UTF8.GetString(lastGood));

            // priority ON + factory throws on bind ⇒ apply fails ⇒ the last-good config
            // stays active and byte-identical, and the failure is logged (Russian).
            fail = true;
            settings.PriorityEnabled = true;
            await Assert.ThrowsAsync<SocketException>(() => router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false));
            Assert.True(router.Running); // the last-good core was never stopped
            Assert.Equal(lastGood, await File.ReadAllBytesAsync(Path.Combine(root, "router.json"), ct));
            Assert.Contains(logs, l => l.Contains("Приоритизация"));
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task CappedRelayFactoryThrows_NoHalfAppliedConfig_And_ReleasesPartialRelay()
    {
        var root = RoutingTests.TestArtifacts("t7-capped-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); // TestArtifacts creates only the parent.
        var logs = new ConcurrentQueue<string>();
        var createdPorts = new List<int>();
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BulkRelayFactory = (bucket, returnPort, password) =>
            {
                // Background relay binds fine; the CAPPED relay fails — ruling 4's
                // "a failed capped relay must not leave a half-applied config".
                if (createdPorts.Count > 0) throw new SocketException((int)SocketError.AccessDenied);
                var relay = new BulkRelay(bucket, returnPort, password: password);
                createdPorts.Add(relay.Port);
                return relay;
            },
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = OpenVpnService.FreePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            var lastGood = await File.ReadAllBytesAsync(Path.Combine(root, "router.json"), ct);

            settings.PriorityEnabled = true;
            settings.PriorityItems.Add(new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, "capped.example", 8, LimitMbit: 5));
            await Assert.ThrowsAsync<SocketException>(() => router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false));
            Assert.True(router.Running);
            // No half-applied config: router.json is byte-identical to the last-good one.
            Assert.Equal(lastGood, await File.ReadAllBytesAsync(Path.Combine(root, "router.json"), ct));
            Assert.Contains(logs, l => l.Contains("Приоритизация"));
            // The partial cohort (the successfully bound background relay) must be disposed,
            // not leaked: its port is released again.
            Assert.Single(createdPorts);
            await WaitForPortReleaseAsync(createdPorts[0], ct);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task PriorityOn_HostsRelays_TargetingDistinctPorts_Then_Off_RegeneratesBaseConfig()
    {
        var root = RoutingTests.TestArtifacts("t7-hosting-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); // TestArtifacts creates only the parent.
        var createdPorts = new List<int>();
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BulkRelayFactory = (bucket, returnPort, password) =>
            {
                var relay = new BulkRelay(bucket, returnPort, password: password);
                createdPorts.Add(relay.Port);
                return relay;
            },
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var cappedId = Guid.NewGuid();
            var settings = new AppSettings { Tun = false, SocksPort = OpenVpnService.FreePort(), Mode = RoutingMode.Rules, PriorityEnabled = true };
            settings.PriorityItems.Add(new PriorityItem(Guid.NewGuid(), PriorityItemType.Domain, "protected.example", 8));
            settings.PriorityItems.Add(new PriorityItem(cappedId, PriorityItemType.Domain, "capped.example", 8, LimitMbit: 5));
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            // Background + one capped relay; a PortCollision retry would add another cohort —
            // the LIVE cohort is always the last (1 + cappedCount) factory calls.
            Assert.Equal(2, createdPorts.Count);
            var config = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, "router.json"), ct))!;
            var outbounds = config["outbounds"]!.AsArray().OfType<JsonObject>().ToArray();
            var bulk = Assert.Single(outbounds, o => o["tag"]?.GetValue<string>() == "bulk");
            // Ruling 1: the bulk outbound targets the relay's OWN port — NOT the return port.
            Assert.Equal(createdPorts[^2], bulk["server_port"]!.GetValue<int>());
            var bulkReturn = Assert.Single(config["inbounds"]!.AsArray().OfType<JsonObject>(), i => i["tag"]?.GetValue<string>() == "bulk-return");
            var returnPort = bulkReturn["listen_port"]!.GetValue<int>();
            Assert.True(returnPort > 0);
            Assert.NotEqual(returnPort, bulk["server_port"]!.GetValue<int>()); // two distinct ports
            // sing-box 1.14.3 SOCKS outbound schema: top-level username/password (users is inbound-only).
            Assert.Equal("netcat-bulk", bulk["username"]!.GetValue<string>());
            Assert.NotEmpty(bulk["password"]!.GetValue<string>());
            // The capped entry detours through its own shaped outbound at the capped relay's port.
            var cap = Assert.Single(outbounds, o => o["tag"]?.GetValue<string>() == "bulk-cap-" + cappedId);
            Assert.Equal(createdPorts[^1], cap["server_port"]!.GetValue<int>());
            // clash_api is present with a real port, and the SAME secret protects
            // bulk outbound / bulk-return inbound / clash_api (ruling 5).
            var clashApi = config["experimental"]!["clash_api"]!;
            Assert.Matches(@"^127\.0\.0\.1:[1-9]\d*$", clashApi["external_controller"]!.GetValue<string>());
            Assert.NotEmpty(clashApi["secret"]!.GetValue<string>());
            var inboundUser = bulkReturn["users"]!.AsArray().Single()!.AsObject();
            Assert.Equal(inboundUser["password"]!.GetValue<string>(), bulk["password"]!.GetValue<string>());
            Assert.Equal(inboundUser["password"]!.GetValue<string>(), clashApi["secret"]!.GetValue<string>());
            // Protected entries bypass shaping: their rule keeps the mode fallback, not "bulk".
            var protectedRule = config["route"]!["rules"]!.AsArray().OfType<JsonObject>()
                .Single(r => r["domain_suffix"]?.AsArray().Any(n => n?.GetValue<string>() == "protected.example") == true);
            Assert.Equal("direct", protectedRule["outbound"]!.GetValue<string>()); // main == null ⇒ fallback = direct

            // ON→OFF lifecycle: every relay/bucket/loop is stopped and disposed; the config
            // regenerates without bulk artifacts (OFF = byte-identical pre-feature shape).
            settings.PriorityEnabled = false;
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            var off = await File.ReadAllTextAsync(Path.Combine(root, "router.json"), ct);
            Assert.DoesNotContain("\"bulk\"", off);
            Assert.DoesNotContain("clash_api", off);
            // Disposed relays release their own ports (bounded; no leaks).
            foreach (var port in createdPorts) await WaitForPortReleaseAsync(port, ct);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // Bounded wait so a disposed relay's port is observed released (no test can hang).
    private static async Task WaitForPortReleaseAsync(int port, CancellationToken ct)
    {
        for (var i = 0; i < 50; i++)
        {
            if (LocalListener.Owner(port) == 0) return;
            await Task.Delay(100, ct);
        }
        Assert.True(LocalListener.Owner(port) == 0, $"Port {port} was not released after disposal.");
    }
}