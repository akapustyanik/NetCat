using System.Text.Json;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using Xunit;

namespace NetCat.Tests;

public sealed class PriorityConfigTests
{
    [Fact]
    public void Disabled_ConfigHasNoBulkArtifacts()
    {
        var s = new AppSettings();
        var json = SingBoxConfig.Build(s, new NetworkSnapshot("", 0, "", "", []), null, null, false);
        Assert.DoesNotContain("\"bulk\"", json.ToString());
        Assert.DoesNotContain("clash_api", json.ToString());
    }

    [Fact]
    public void Enabled_EmitsBulkOutboundCatchAllAndReturn()
    {
        var s = new AppSettings { PriorityEnabled = true };
        s.PriorityItems.Add(new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "youtube.com", 8));
        var json = SingBoxConfig.Build(s, new NetworkSnapshot("", 0, "", "", []), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc");
        var text = json.ToString();
        Assert.Contains("clash_api", text);
        Assert.Contains("bulk-return", text);
        // I1 fix: structural pins — substring checks alone would still pass if the
        // catch-all or the bulk outbound were deleted from SingBoxConfig.Build.
        var rules = json["route"]!["rules"]!.AsArray().OfType<JsonObject>().ToArray();
        // (a) the catch-all: a rule whose inbound contains BOTH tun and local → bulk.
        var catchAll = rules.Where(r => r["inbound"] is JsonArray ib
            && ib.OfType<JsonValue>().Any(n => n.GetValue<string>() == "tun")
            && ib.OfType<JsonValue>().Any(n => n.GetValue<string>() == "local")
            && r["outbound"]?.GetValue<string>() == "bulk").ToArray();
        Assert.Single(catchAll);
        // (b) the bulk outbound: socks to 127.0.0.1:<bulkReturnPort> (10809 here).
        var bulkOut = json["outbounds"]!.AsArray().OfType<JsonObject>()
            .Where(o => o["tag"]?.GetValue<string>() == "bulk").ToArray();
        Assert.Single(bulkOut);
        Assert.Equal("socks", bulkOut[0]!["type"]!.GetValue<string>());
        Assert.Equal("127.0.0.1", bulkOut[0]!["server"]!.GetValue<string>());
        Assert.Equal(10809, bulkOut[0]!["server_port"]!.GetValue<int>());
        // (c) the bulk-return route entry exists and targets the mode fallback ("direct"
        // here, since main == null) — NOT "bulk" again (that would re-enter the shaped path).
        var bulkReturn = rules.Where(r => r["inbound"] is JsonArray ib
            && ib.OfType<JsonValue>().Any(n => n.GetValue<string>() == "bulk-return")).ToArray();
        Assert.Single(bulkReturn);
        Assert.Equal("direct", bulkReturn[0]!["outbound"]!.GetValue<string>());
        Assert.NotEqual("bulk", bulkReturn[0]!["outbound"]!.GetValue<string>());
    }

    [Fact]
    public void CappedEntry_RoutesToDedicatedBulkCapOutbound()
    {
        var s = new AppSettings { PriorityEnabled = true };
        var id = System.Guid.NewGuid();
        s.PriorityItems.Add(new PriorityItem(id, PriorityItemType.Domain, "capped.com", 8, LimitMbit: 5));
        var json = SingBoxConfig.Build(s, new NetworkSnapshot("", 0, "", "", []), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc",
            bulkEndpoints: new[] { new PriorityBulkEndpoint(id, 21081) });
        var text = json.ToString();
        Assert.Contains("bulk-cap-", text); // dedicated shaped outbound exists for the capped entry
    }

    // T10 carry-over pins (controller-authorized addition; progress.md:70 — "placement-order /
    // OR-switch / defensive-fallback pins" deferred from the T4 review to T10). The I1 fix above
    // already pins the catch-all/bulk-outbound/bulk-return STRUCTURE; these pin the three
    // remaining structural contracts, verified absent from this file before being added.

    [Fact]
    public void PlacementOrder_PriorityRulesPrecedeCatchAll_AfterIpIsPrivate()
    {
        var s = new AppSettings { PriorityEnabled = true };
        var id = System.Guid.NewGuid();
        s.PriorityItems.Add(new PriorityItem(id, PriorityItemType.Process, "aria2c.exe", 8, LimitMbit: 8));
        s.PriorityItems.Add(new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "protected.example", 8));
        var json = SingBoxConfig.Build(s, new NetworkSnapshot("", 0, "", "", []), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc",
            bulkEndpoints: new[] { new PriorityBulkEndpoint(id, 21081) });
        var rules = json["route"]!["rules"]!.AsArray();
        int IndexOf(Func<JsonNode?, bool> predicate)
        {
            for (var i = 0; i < rules.Count; i++) if (predicate(rules[i])) return i;
            return -1;
        }
        int catchAll = IndexOf(n => n?["inbound"] is JsonArray ib
            && ib.OfType<JsonValue>().Any(v => v.GetValue<string>() == "tun")
            && ib.OfType<JsonValue>().Any(v => v.GetValue<string>() == "local")
            && n?["outbound"]?.GetValue<string>() == "bulk");
        int ipPrivate = IndexOf(n => n?["ip_is_private"]?.GetValue<bool>() == true);
        int protectedRule = IndexOf(n => n?["domain_suffix"] is JsonArray ds && ds.OfType<JsonValue>().Any(v => v.GetValue<string>() == "protected.example"));
        int cappedRule = IndexOf(n => n?["process_name"] is JsonArray pn && pn.OfType<JsonValue>().Any(v => v.GetValue<string>() == "aria2c.exe"));
        Assert.True(catchAll >= 0 && ipPrivate >= 0 && protectedRule >= 0 && cappedRule >= 0, "catch-all, ip_is_private and both priority rules must all be present");
        // Contract (T4 brief Step 3): the catch-all MUST follow ip_is_private→direct …
        Assert.True(ipPrivate < catchAll, "catch-all must follow the ip_is_private→direct rule");
        // … and the priority-list rules MUST be placed BEFORE the catch-all.
        Assert.True(protectedRule < catchAll, "protected-entry rule must precede the catch-all");
        Assert.True(cappedRule < catchAll, "capped-entry rule must precede the catch-all");
    }

    [Theory]
    [InlineData(false, true)] // parameter-only enable
    [InlineData(true, false)] // saved-setting-only enable (the validate/preview call-site direction)
    public void OrSwitch_EitherSideAloneEnablesPriorityArtifacts(bool settingEnabled, bool parameterEnabled)
    {
        var s = new AppSettings { PriorityEnabled = settingEnabled };
        var json = SingBoxConfig.Build(s, new NetworkSnapshot("", 0, "", "", []), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: parameterEnabled, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc");
        var text = json.ToString();
        Assert.Contains("clash_api", text);
        Assert.Contains("bulk-return", text);
        var bulkOut = json["outbounds"]!.AsArray().OfType<JsonObject>()
            .Where(o => o["tag"]?.GetValue<string>() == "bulk").ToArray();
        Assert.Single(bulkOut);
    }

    [Fact]
    public void CappedEntryWithoutEndpoint_DefensivelyFallsBackToModeTarget()
    {
        var s = new AppSettings { PriorityEnabled = true };
        var id = System.Guid.NewGuid();
        s.PriorityItems.Add(new PriorityItem(id, PriorityItemType.Domain, "capped.com", 8, LimitMbit: 5));
        var json = SingBoxConfig.Build(s, new NetworkSnapshot("", 0, "", "", []), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc"); // bulkEndpoints omitted → no endpoint
        // No dedicated outbound may be emitted without a matching endpoint …
        Assert.DoesNotContain("bulk-cap-", json.ToString());
        // … the entry's rule defensively falls back to the mode target ("direct" here, since main == null).
        var rule = json["route"]!["rules"]!.AsArray().OfType<JsonObject>()
            .Single(r => r["domain_suffix"] is JsonArray ds && ds.OfType<JsonValue>().Any(v => v.GetValue<string>() == "capped.com"));
        Assert.Equal("direct", rule["outbound"]?.GetValue<string>());
    }
}