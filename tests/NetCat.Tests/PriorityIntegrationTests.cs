using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using Xunit;

namespace NetCat.Tests;

public sealed class PriorityIntegrationTests
{
    [Fact]
    public void OnOffRoundTrip_RestoresBaselineConfigExactly()
    {
        var s = new AppSettings();
        var baseline = SingBoxConfig.Build(s, new("", 0, "", "", []), null, null, false).ToString();

        s.PriorityEnabled = true;
        var on = SingBoxConfig.Build(s, new("", 0, "", "", []), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc").ToString();
        Assert.Contains("clash_api", on);

        s.PriorityEnabled = false;
        var off = SingBoxConfig.Build(s, new("", 0, "", "", []), null, null, false).ToString();
        Assert.Equal(baseline, off); // OFF reproduces the pre-feature config byte-for-byte
    }

    [Fact]
    public void CappedEntry_SurvivesFullBuildPath_WithEndpoint()
    {
        var s = new AppSettings { PriorityEnabled = true };
        var id = System.Guid.NewGuid();
        s.PriorityItems.Add(new PriorityItem(id, PriorityItemType.Process, "aria2c.exe", 8, LimitMbit: 8));
        var on = SingBoxConfig.Build(s, new("", 0, "", "", []), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc",
            bulkEndpoints: new[] { new PriorityBulkEndpoint(id, 21082) }).ToString();
        Assert.Contains("bulk-cap-", on); // the user's "server as capped background" scenario routes correctly
    }

    // W1 smoke — controller-authorized addition (precedent T3 I1): an AUTOMATIC real sing-box
    // `check` against ON-generated configs, covering the reachable Build shapes (with/without
    // capped endpoints). "Both auth modes" (plan W1 wording, T5 review) maps to: (1) credentials
    // present — clashApiSecret set ⇒ bulk-outbound top-level username/password + bulk-return
    // inbound users array + clash_api secret; (2) credentials absent — secret null ⇒ no auth
    // fields anywhere (the preview/validate shape). Graceful conditional skip when the pinned
    // binary is not found (discovery identical to Build08Tests: RoutingTests.ModuleRoot):
    // early return, the suite's established mechanism (PinnedPackageCompatibilityTests.cs:15) —
    // xunit.runner.visualstudio 2.8.2 reports Xunit.Sdk.SkipException as a FAILURE, not a skip
    // (verified empirically during this task), so the v3-style dynamic-skip API is unusable here.
    [Fact]
    public async Task OnConfigs_PassRealSingBoxCheck_BothAuthModes_WithAndWithoutEndpoints()
    {
        var exe = Path.Combine(RoutingTests.ModuleRoot, "sing-box", "sing-box.exe");
        if (!File.Exists(exe)) return; // binary not fetched — smoke degrades gracefully
        var snapshot = new NetworkSnapshot("Ethernet", 1, "192.168.1.10", "192.168.1.1", []);
        var id = Guid.NewGuid();
        var settings = new AppSettings { PriorityEnabled = true };
        settings.PriorityItems.Add(new PriorityItem(id, PriorityItemType.Process, "aria2c.exe", 8, LimitMbit: 8));
        JsonObject On(string? secret, IReadOnlyList<PriorityBulkEndpoint>? endpoints) => SingBoxConfig.Build(settings, snapshot, null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: secret, bulkEndpoints: endpoints);
        var shapes = new (string Name, JsonObject Config)[]
        {
            ("auth-present + capped endpoint (apply shape)", On("abc", new[] { new PriorityBulkEndpoint(id, 21082) })),
            ("auth-absent + capped endpoint (preview/validate shape)", On(null, new[] { new PriorityBulkEndpoint(id, 21082) })),
            ("auth-present + endpoint-absent (defensive fallback)", On("abc", null)),
            // The validate path (RouterService.ValidateProfileConfigurationAsync) emits port-0
            // bulk placeholders while the toggle is on — T7 ruling (e) claimed `sing-box check`
            // accepts them; this shape verifies that claim empirically.
            ("port-0 placeholders (OR-gate via saved setting, no priority params)", SingBoxConfig.Build(new AppSettings { PriorityEnabled = true }, snapshot, null, null, false)),
        };
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        foreach (var (name, config) in shapes)
        {
            var file = RoutingTests.TestArtifacts("validation", "priority-w1-" + Guid.NewGuid().ToString("N") + ".json");
            await File.WriteAllTextAsync(file, config.ToJsonString());
            var result = await ProcessHost.RunAsync(exe, ["check", "-c", file], ct.Token);
            Assert.True(result.Code == 0, name + ": " + result.Output);
        }
    }
}
