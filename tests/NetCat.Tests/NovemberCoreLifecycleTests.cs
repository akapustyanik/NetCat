using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Guest-only acceptance command selects these separately from the pure socket
// tests. Owned child cores listen on loopback; no client traffic, TUN or routes.
[Collection("Candidate18 native resources")]
public sealed class NovemberCoreLifecycleTests
{
    private static T Get<T>(RouterService router, string field) =>
        (T)typeof(RouterService).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(router)!;
    private static AppSettings Settings()
    {
        var profile = ProfileImporter.ParseLink("socks://127.0.0.1:9#offline-local-test");
        return new() { Tun = false, SocksPort = OpenVpnService.FreePort(), Profiles = [profile], MainProfileId = profile.Id };
    }

    [Fact]
    public async Task FailedPreparationPreservesLiveReturnTargetsThenCommitsReadyReplacement()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-ReturnTransaction-" + Guid.NewGuid().ToString("N"));
        bool fail = false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            AllocatePort = () => fail ? throw new PortCollisionException("Injected preparation failure") : OpenVpnService.FreePort()
        };
        try
        {
            var settings = Settings();
            await router.SetVpnAsync(settings, true, timeout.Token);
            var dns = Get<CorporateDnsGuard>(router, "corporateDns");
            var vpn = Get<GuardedVpnGateway>(router, "guardedVpn");
            var core = Get<ProcessHost>(router, "core");
            var before = (dns.DirectReturnPort, dns.VpnReturnPort, vpn.ReturnPort, core.Id);
            typeof(RouterService).GetField("invalidateInternalPorts", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(router, true);
            fail = true;
            await Assert.ThrowsAsync<PortCollisionException>(() => router.ApplyAsync(settings, timeout.Token));
            Assert.Equal(before, (dns.DirectReturnPort, dns.VpnReturnPort, vpn.ReturnPort, core.Id));
            Assert.True(router.VpnRunning);
            foreach (var port in new[] { before.DirectReturnPort, before.VpnReturnPort, before.ReturnPort })
                Assert.Equal(core.Id, LocalListener.Owner(port));
            fail = false;
            await router.ApplyAsync(settings, timeout.Token);
            Assert.NotEqual(before.Id, core.Id);
            foreach (var port in new[] { dns.DirectReturnPort, dns.VpnReturnPort, vpn.ReturnPort })
                Assert.Equal(core.Id, LocalListener.Owner(port));
            var config = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, "router.json"), timeout.Token))!;
            int Port(string tag) => (int)config["inbounds"]!.AsArray().Single(i => i!["tag"]!.ToString() == tag)!["listen_port"]!;
            Assert.Equal(vpn.ReturnPort, Port("vpn-return"));
            Assert.Equal(dns.DirectReturnPort, Port("dns-direct-return"));
            Assert.Equal(dns.VpnReturnPort, Port("dns-vpn-return"));
        }
        finally { await router.StopAllAsync(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MainCoreExitCodeIsRecordedOnlyForAnUnexpectedOwnedExit(bool unexpected)
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-CoreExit-" + Guid.NewGuid().ToString("N"));
        using var router = new RouterService(RoutingTests.ModuleRoot, root);
        var exit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        router.Log += line => { if (line.StartsWith("MAIN_CORE_EXIT ")) exit.TrySetResult(line); };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await router.SetVpnAsync(Settings(), true, timeout.Token);
            int ownedPid = Get<ProcessHost>(router, "core").Id;
            if (unexpected)
            {
                // Kill only this fixture's exact owned child inside the VM.
                using var owned = Process.GetProcessById(ownedPid);
                owned.Kill();
                var line = await exit.Task.WaitAsync(timeout.Token);
                Assert.Contains($"pid={ownedPid} ", line);
                Assert.Contains("code=", line);
                Assert.Contains("hex=0x", line);
                Assert.Contains("unexpected=true", line);
            }
            else
            {
                await router.EnsureStoppedAsync(timeout.Token);
                Assert.False(exit.Task.IsCompleted);
            }
        }
        finally { await router.StopAllAsync(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
