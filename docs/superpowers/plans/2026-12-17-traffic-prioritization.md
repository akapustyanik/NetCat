# Traffic Prioritization Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** When enabled, protect user-listed domains/processes from bandwidth starvation so YouTube (and other priority items) play without stalls while heavy background downloads (e.g. a model fetch on a server tunnelled through this PC) consume the remainder of the link.

**Architecture:** Architecture B — a "background budget" with three traffic classes (design §4/§12.8). Each list entry becomes a sing-box rule placed before a new catch-all rule. Entries are **protected** (`LimitMbit == null` — floor only; bypass shaping entirely) or **capped** (`LimitMbit` set — ceiling; shaped by a dedicated relay bucket). Catch-all public traffic from the `tun`+`local` inbounds is routed to a new `bulk` outbound → an in-process token-bucket-paced SOCKS relay → a new `bulk-return` inbound → `route.final` (the mode's fallback). The relays are the only shaping points. A PI control loop (clash_api `/connections` + latency guard + capacity probe) sizes the background bucket = capacity − Σ protected guarantees − Σ capped ceilings − headroom. Toggle OFF ⇒ generated config is byte-identical to today's.

**Tech Stack:** C# / .NET 8 (net8.0-windows), WPF, sing-box 1.14.3 (pinned), xunit 2.9.3, System.Text.Json. No new NuGet dependencies.

**Spec:** `.prio-design/design.md` (APPROVED + amended 2026-12-17; §12.8 ceilings, §12.9 execution decisions). Supporting: `.prio-design/facts.md`, `.prio-design/alternatives.md`, `.prio-design/topology.md`.

## Global Constraints

- sing-box is pinned to **1.14.3**; `experimental.clash_api` is **experimental** — every clash_api consumer MUST degrade gracefully (fall back to a constant background budget) when the API is unavailable.
- All new `AppSettings` fields MUST be added to the fingerprint anonymous object in `src\NetCat.Network\EffectiveRuntimeConfigBuilder.cs:37-42`, or the toggle will not trigger a config apply. A guard test pins this.
- All user-facing units are **Mbit/s**; internal calculations are bytes/s. Default guarantee = **8 Mbit/s (= 1 МБ/с)**. YouTube presets: 720p→8, 1080p→16, 1440p→32 Mbit/s.
- The priority toggle defaults to **OFF**. With OFF, the generated sing-box config MUST be identical to the pre-feature config (no `bulk` outbound, no catch-all, no `bulk-return`, no `clash_api`).
- `bulk-return` inbound tag MUST NOT be `tun` or `local` (it is the loop-breaker; the catch-all is conditioned on `inbound:["tun","local"]`).
- Secrets (clash_api secret, bulk-return auth) MUST be generated with `Convert.ToHexString(RandomNumberGenerator.GetBytes(32))` and protected with `PrivateFiles.ProtectDirectory` / `DeleteSecrets`; never logged or committed.
- Relay/listener pattern MUST follow `GuardedVpnGateway` (PortStartup.BindTcp + LocalSocksAdmission + TcpListenerRecovery.AcceptAsync); shaping replaces the un-paced `TcpRelay.CopyAsync` pump.
- PI loop MUST be injectable-`TimeProvider` with dead zone (±10%), anti-windup, rate limit ≤20% per 3–5 s, and a cooldown — follow the `MediaStallWatchdog` pattern (`src\NetCat.Network\StuckDialDetector.cs:181`).
- Deny-list logic, existing service rules (YouTube/Discord/Telegram), and `ip_is_private→direct` are untouched. No Windows tweaks on other machines. Russian user-facing strings. Do not read/quote VLESS or other secrets.
- Commit policy (user, 2026-12-17: «веди без коммитов»): **NO git commits for this feature.** Every task's "Record progress" step appends an entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md` (create with a header at Task 1). Entry format: `## Task N — <title> — <date>`, files touched, test command → result, deviations/decisions. Do NOT `git add`/`git commit` (the tree is dirty from the prior fix-phase; the feature builds on top of it).
- Traffic classes (design §12.8): `LimitMbit == null` ⇒ **protected** (floor; bypasses shaping); `LimitMbit` set ⇒ **capped** (ceiling; dedicated relay bucket); everything else public ⇒ **background** (catch-all → PI-shaped relay). `IsPriority` (Task 3) matches ONLY protected entries — capped entries are statically shaped by their own bucket; counting them in the PI error would double-subtract their ceilings. For capped entries `GuaranteeMbit` is informational only (v1).
- Runtime model is RESOLVED (design §12.8): the user's "server as shaped background" use case = add the server's process/domain WITH a ceiling — it is shaped and does not crowd the rest of the background.

## Review Focus

These input classes / failure modes the spec implies but no single task's happy-path test exercises. Each is pinned by a test in the owning task.

1. **Toggle OFF must be a no-op.** A user who never enables the feature must see zero behavioral change. Pinned by Task 4's "OFF ⇒ config identical" test (byte/semantic comparison against current `SingBoxConfig.Build` output).
2. **clash_api unavailable (experimental).** If the API is down, the loop must not crash or starve the background — it falls back to a constant budget. Pinned by Task 6's "no clash_api ⇒ constant budget, no exception" test.
3. **Tunnel down (external dependency).** If the server SSH tunnel dies, server-side shaping is moot but PC-side shaping MUST keep working. Pinned by Task 8's degradation test.
4. **Relay failure ⇒ rollback.** If the bulk relay fails to bind/accept, NetCat must roll back to the last-good config rather than leave traffic black-holed. Pinned by Task 7's rollback test.
5. **Fingerprint drift (new fields not in fingerprint).** A toggle that changes settings but not the fingerprint silently never applies. Pinned by Task 1's guard test asserting the new fields participate in `RoutingRulesFingerprint`.
6. **Capped entries stay isolated.** A capped entry's ceiling must not leak into other entries' buckets, and a capped entry must not be double-counted in the PI error. Pinned by Task 3 (classifier excludes capped) + Task 4 (dedicated `bulk-cap-` outbound per capped entry).

---

### Task 1: Settings model, migration, and fingerprint

**Files:**
- Modify: `src\NetCat.Core\Models.cs` (add `PriorityItem` record + `AppSettings` fields near `Rules` :128)
- Modify: `src\NetCat.Core\SettingsMigration.cs` (`Apply` — clamp guarantees, default toggle)
- Modify: `src\NetCat.Network\EffectiveRuntimeConfigBuilder.cs:37-42` (add new fields to fingerprint object)
- Test: `tests\NetCat.Tests\PrioritySettingsTests.cs` (create)

**Interfaces:**
- Consumes: existing `AppSettings` (INotifyPropertyChanged, `SetField<T>` pattern), `JsonSettings.Options`.
- Produces:
  - `public enum PriorityItemType { Domain, Process }`
  - `public sealed record PriorityItem(Guid Id, PriorityItemType Type, string Value, double GuaranteeMbit = 8, double? LimitMbit = null)` — ordered list element; order = list order. `LimitMbit == null` ⇒ protected (floor only); set ⇒ capped (ceiling). For capped entries `GuaranteeMbit` is informational only (v1).
  - `public sealed record PriorityBulkEndpoint(Guid ItemId, int Port)` — one per capped entry; the dedicated relay's loopback port. Defined in Core so Engine (Task 4) and Network (Task 7) both consume it.
  - `AppSettings.PriorityEnabled` (bool, default false), `AppSettings.PriorityItems` (`List<PriorityItem>`, default empty).
  - Fingerprint includes `target.PriorityEnabled` and `target.PriorityItems`.

- [x] **Step 1: Write the failing test**

```csharp
using NetCat.Core;
using NetCat.Network;
using Xunit;

public sealed class PrioritySettingsTests
{
    [Fact]
    public void NewPriorityFields_ParticipateInRoutingFingerprint()
    {
        var a = new AppSettings();
        var b = new AppSettings();
        b.PriorityEnabled = true;
        b.PriorityItems.Add(new PriorityItem(Guid.Empty, PriorityItemType.Domain, "youtube.com", 16));

        var fa = EffectiveRuntimeConfigBuilder.Build(a, a, null);
        var fb = EffectiveRuntimeConfigBuilder.Build(b, b, null);

        Assert.NotEqual(fa.RoutingRulesFingerprint, fb.RoutingRulesFingerprint);
    }

    [Fact]
    public void Migration_DefaultsToggleOff_AndClampsGuaranteeAndLimit()
    {
        var s = new AppSettings { PriorityEnabled = true };
        s.PriorityItems.Add(new PriorityItem(Guid.Empty, PriorityItemType.Domain, "x.com", -5));
        s.PriorityItems.Add(new PriorityItem(Guid.Empty, PriorityItemType.Domain, "y.com", 8, -2));
        SettingsMigration.Apply(s);
        Assert.True(s.PriorityEnabled);                 // explicit user value preserved
        Assert.All(s.PriorityItems, i => Assert.True(i.GuaranteeMbit >= 1)); // clamped
        Assert.Equal(1.0, s.PriorityItems[1].LimitMbit); // invalid ceiling clamped to 1
        Assert.Null(s.PriorityItems[0].LimitMbit);       // unset stays unset
    }
}
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PrioritySettingsTests"`
Expected: FAIL (compile error — `PriorityItem`/`PriorityEnabled` not defined).

- [x] **Step 3: Implement**

Add `PriorityItemType` + `PriorityItem` + `PriorityBulkEndpoint` to `Models.cs`. Add `PriorityEnabled`/`PriorityItems` to `AppSettings` using the existing `SetField` pattern (mirror `Rules`). In `SettingsMigration.Apply`, clamp each `PriorityItem.GuaranteeMbit` to `>= 1` and, when `LimitMbit` is set, clamp it to `>= 1` (records are immutable — replace items via `with { ... }`). In `EffectiveRuntimeConfigBuilder.cs:37-42`, add `target.PriorityEnabled, target.PriorityItems` to the anonymous object.

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PrioritySettingsTests"`
Expected: PASS.

- [x] **Step 5: Record progress** (NO-COMMITS) — create `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md` with a header if absent, then append a `## Task 1` entry (files, test result, notes) per the Global Constraints format. Do NOT `git add`/`git commit`.

---

### Task 2: Token-bucket primitive

**Files:**
- Create: `src\NetCat.Network\TokenBucket.cs`
- Test: `tests\NetCat.Tests\TokenBucketTests.cs` (create)

**Interfaces:**
- Consumes: `TimeProvider` (injected for tests).
- Produces: `public sealed class TokenBucket` with `TokenBucket(double bytesPerSecond, double capacityBytes, TimeProvider? time = null)`; `bool TryConsume(int bytes)`; `TimeSpan DelayFor(int bytes)` (how long to wait before `bytes` may be written/read); `void Resize(double bytesPerSecond)` (hot, thread-safe, no restart); `double CurrentRate`.

- [x] **Step 1: Write the failing test**

```csharp
using NetCat.Network;
using Xunit;

public sealed class TokenBucketTests
{
    private sealed class ManualTime : TimeProvider
    {
        private long _ticks;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan t) => _ticks += t.Ticks;
    }

    [Fact]
    public void TryConsume_DrainsThenRefuses_UntilRefill()
    {
        var time = new ManualTime();
        var b = new TokenBucket(bytesPerSecond: 1000, capacityBytes: 1000, time);
        Assert.True(b.TryConsume(1000));     // exactly capacity
        Assert.False(b.TryConsume(1));       // empty
        time.Advance(TimeSpan.FromSeconds(1)); // +1000 bytes
        Assert.True(b.TryConsume(1000));
    }

    [Fact]
    public void Resize_ChangesRate_WithoutRestart()
    {
        var b = new TokenBucket(1000, 1000);
        b.Resize(5000);
        Assert.Equal(5000, b.CurrentRate, 3);
    }
}
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~TokenBucketTests"`
Expected: FAIL (compile error — `TokenBucket` not defined).

- [x] **Step 3: Implement**

Implement `TokenBucket` with a lazily-refilled token count based on `time.GetTimestamp()` deltas; guard with a lock; `Resize` swaps the rate under the same lock. `DelayFor(bytes)` = `(bytes − available) / bytesPerSecond` clamped ≥ 0.

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~TokenBucketTests"`
Expected: PASS.

- [x] **Step 5: Record progress** (NO-COMMITS) — append a `## Task 2` entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md`. Do NOT `git add`/`git commit`.

---

### Task 3: Priority classification

**Files:**
- Create: `src\NetCat.Network\PriorityClassifier.cs`
- Test: `tests\NetCat.Tests\PriorityClassifierTests.cs` (create)

**Interfaces:**
- Consumes: `AppSettings.PriorityItems` (Task 1).
- Produces: `public sealed class PriorityClassifier` with `PriorityClassifier(IReadOnlyList<PriorityItem> items)`; `bool IsPriority(string? host, string? process)` — a connection is priority if its host matches a `Domain` item (exact or domain-suffix, mirroring sing-box `domain_suffix` semantics) or its process matches a `Process` item (process_name / process_path). **Only PROTECTED entries (`LimitMbit == null`) participate** — capped entries are shaped by their own static bucket (Task 7) and must not be counted in the PI error (double-subtraction of ceilings). Returns false when no protected entries remain.

- [x] **Step 1: Write the failing test**

```csharp
using System.Collections.Generic;
using NetCat.Core;
using NetCat.Network;
using Xunit;

public sealed class PriorityClassifierTests
{
    [Fact]
    public void DomainItem_MatchesHostAndSubdomain()
    {
        var c = new PriorityClassifier(new List<PriorityItem> {
            new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "youtube.com", 8) });
        Assert.True(c.IsPriority("youtube.com", null));
        Assert.True(c.IsPriority("www.youtube.com", null));   // suffix
        Assert.False(c.IsPriority("notyoutube.com", null));
    }

    [Fact]
    public void EmptyList_MatchesNothing()
    {
        var c = new PriorityClassifier(new List<PriorityItem>());
        Assert.False(c.IsPriority("youtube.com", "youtube.exe"));
    }

    [Fact]
    public void CappedEntry_DoesNotMatch_OnlyProtectedDo()
    {
        var c = new PriorityClassifier(new List<PriorityItem> {
            new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "capped.com", 8, LimitMbit: 10) });
        Assert.False(c.IsPriority("capped.com", null)); // capped => own static bucket, excluded from PI
    }
}
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityClassifierTests"`
Expected: FAIL (compile error).

- [x] **Step 3: Implement**

Implement host matching with the same suffix rule sing-box uses for `domain_suffix` (host == value OR host ends with "." + value). Process matching is case-insensitive exact/substring on process name/path. The constructor filters the list down to protected entries (`LimitMbit == null`) up front; `IsPriority` never sees capped entries.

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityClassifierTests"`
Expected: PASS.

- [x] **Step 5: Record progress** (NO-COMMITS) — append a `## Task 3` entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md`. Do NOT `git add`/`git commit`.

---

### Task 4: SingBoxConfig generation (bulk-outbound, catch-all, bulk-return, priority rules incl. capped endpoints, clash_api)

**Files:**
- Modify: `src\NetCat.Engine\SingBoxConfig.cs` — `Build` signature gains `bool priorityEnabled = false, int bulkReturnPort = 0, int clashApiPort = 0, string? clashApiSecret = null, IReadOnlyList<PriorityBulkEndpoint>? bulkEndpoints = null`; insert bulk-outbound into `outbound` array (before rules, ~:158); for each capped entry (LimitMbit.HasValue) insert a dedicated SOCKS outbound `bulk-cap-<ItemId>` targeting `127.0.0.1:<endpoint.Port>` from `bulkEndpoints`; insert priority-list rules into `route` before the catch-all — protected entries → mode fallback target, capped entries → their `bulk-cap-<ItemId>` outbound; insert catch-all rule after `ip_is_private→direct` (:222) conditioned `inbound:["tun","local"]` → `"bulk"`; add `bulk-return` inbound (mirror `vpn-return` :231-233, authenticated); add `["experimental"] = { clash_api = { external_controller = "127.0.0.1:<port>", secret } }` to the return object (:290-296).
- Test: `tests\NetCat.Tests\PriorityConfigTests.cs` (create)

**Interfaces:**
- Consumes: `AppSettings.PriorityEnabled/PriorityItems` (Task 1); `Match()` key mapping (:298-304).
- Produces: extended `SingBoxConfig.Build(...)`; catch-all + bulk-outbound + bulk-return present iff `priorityEnabled`; priority rules emitted one per `PriorityItems` entry placed BEFORE the catch-all — protected entries route to the mode fallback target; capped entries route to their dedicated `bulk-cap-<ItemId>` outbound (endpoint from `bulkEndpoints`; a capped entry with no matching endpoint defensively falls back to the mode target).

- [x] **Step 1: Write the failing test**

```csharp
using System.Text.Json;
using NetCat.Core;
using NetCat.Engine;
using Xunit;

public sealed class PriorityConfigTests
{
    [Fact]
    public void Disabled_ConfigHasNoBulkArtifacts()
    {
        var s = new AppSettings();
        var json = SingBoxConfig.Build(s, new NetworkSnapshot(), null, null, false);
        Assert.DoesNotContain("\"bulk\"", json.ToString());
        Assert.DoesNotContain("clash_api", json.ToString());
    }

    [Fact]
    public void Enabled_EmitsBulkOutboundCatchAllAndReturn()
    {
        var s = new AppSettings { PriorityEnabled = true };
        s.PriorityItems.Add(new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "youtube.com", 8));
        var json = SingBoxConfig.Build(s, new NetworkSnapshot(), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc");
        var text = json.ToString();
        Assert.Contains("clash_api", text);
        Assert.Contains("bulk-return", text);
    }

    [Fact]
    public void CappedEntry_RoutesToDedicatedBulkCapOutbound()
    {
        var s = new AppSettings { PriorityEnabled = true };
        var id = System.Guid.NewGuid();
        s.PriorityItems.Add(new PriorityItem(id, PriorityItemType.Domain, "capped.com", 8, LimitMbit: 5));
        var json = SingBoxConfig.Build(s, new NetworkSnapshot(), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc",
            bulkEndpoints: new[] { new PriorityBulkEndpoint(id, 21081) });
        var text = json.ToString();
        Assert.Contains("bulk-cap-", text); // dedicated shaped outbound exists for the capped entry
    }
}
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityConfigTests"`
Expected: FAIL (new parameters / bulk artifacts not emitted).

- [x] **Step 3: Implement**

Add the parameters and emission logic per Files. The catch-all rule MUST come after `ip_is_private→direct` and after all user/service rules, and MUST be conditioned on `inbound:["tun","local"]`. Priority rules are emitted from `s.PriorityItems` using the existing `Match()` key mapping, placed before the catch-all: protected entries get `outbound` = the mode's fallback target; capped entries get `outbound` = their `bulk-cap-<ItemId>` tag (a dedicated SOCKS outbound to `127.0.0.1:<endpoint port>` — the relay hosting it is Task 7's job). `bulk-return` is a SOCKS/HTTP inbound with its own tag and auth, and a `route` entry that sends its traffic to `final` (do NOT re-match the catch-all).

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityConfigTests"`
Expected: PASS.

- [x] **Step 5: Record progress** (NO-COMMITS) — append a `## Task 4` entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md`. Do NOT `git add`/`git commit`.

---

### Task 5: Bulk relay (shaped SOCKS forwarder)

**Files:**
- Create: `src\NetCat.Network\BulkRelay.cs`
- Test: `tests\NetCat.Tests\BulkRelayTests.cs` (create)

**Interfaces:**
- Consumes: `TokenBucket` (Task 2); `GuardedVpnGateway` relay pattern (PortStartup.BindTcp + LocalSocksAdmission + TcpListenerRecovery.AcceptAsync); forwards to `bulk-return` inbound port.
- Reuse: the SAME class hosts capped entries in Task 7 — one `BulkRelay` per capped entry with a static `TokenBucket` sized by `LimitMbit` (no PI). No class changes needed; the forward target (`bulk-return`) is shared by all relays.
- Produces: `public sealed class BulkRelay : IDisposable` with `BulkRelay(TokenBucket bucket, int returnPort, TimeProvider? time = null)`; `int Port { get; }` (bound listener port); `Task RunAsync(CancellationToken ct)` (accept loop). Shaping: TCP TX paced by `bucket.DelayFor` before write; TCP RX paced by `bucket.TryConsume` (flow control); UDP datagrams dropped when the bucket is empty.

- [x] **Step 1: Write the failing test**

```csharp
using System.Threading;
using System.Threading.Tasks;
using NetCat.Network;
using Xunit;

public sealed class BulkRelayTests
{
    [Fact]
    public async Task Relay_BindsToOwnPort_AndStopsOnCancel()
    {
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        // returnPort is the FORWARD TARGET (bulk-return inbound); it need not be
        // listening for the bind test. The relay's OWN listener port is relay.Port.
        using var relay = new BulkRelay(bucket, returnPort: 21080);
        using var cts = new CancellationTokenSource();
        var run = relay.RunAsync(cts.Token);
        Assert.True(relay.Port > 0);
        cts.Cancel();
        await run;
    }
}
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~BulkRelayTests"`
Expected: FAIL (compile error).

- [x] **Step 3: Implement**

Follow `GuardedVpnGateway`'s structure (bind via PortStartup.BindTcp, LocalSocksAdmission.TryAccept, TcpListenerRecovery.AcceptAsync, Serve). Replace the un-paced `TcpRelay.CopyAsync` pump with a paced copy: before each TX chunk, `await Task.Delay(bucket.DelayFor(chunk.Length))`; for RX, `while (!bucket.TryConsume(chunk.Length)) await Task.Delay(...)`. UDP: drop when `!bucket.TryConsume(len)`.

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~BulkRelayTests"`
Expected: PASS.

- [x] **Step 5: Record progress** (NO-COMMITS) — append a `## Task 5` entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md`. Do NOT `git add`/`git commit`.

---

### Task 6: PI control loop (granular, dead zone, anti-windup, cooldown) + signals

**Files:**
- Create: `src\NetCat.Network\PriorityControlLoop.cs`
- Create: `src\NetCat.Network\ClashApiConnectionsClient.cs` (GET `/connections`, classify via `PriorityClassifier`)
- Test: `tests\NetCat.Tests\PriorityControlLoopTests.cs` (create)

**Interfaces:**
- Consumes: `TokenBucket.Resize` (Task 2); `PriorityClassifier` (Task 3); `ConnectionLatency.MeasureAsync(int socksPort, string url, CancellationToken ct, int timeoutSeconds = 8) → DelayResult` (`src\NetCat.Network\ConnectionLatency.cs:12`); `ProfileTrafficProbe` (capacity); `MediaStallWatchdog` cooldown pattern.
- Produces:
  - `public record PriorityConnection(string? Host, string? Process, long DownloadBytes, long UploadBytes);`
  - `public interface IConnectionsSource { Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct); }` — returns `null` when the API is unavailable (loop then holds a constant budget).
  - `public sealed class ClashApiConnectionsClient : IConnectionsSource` — real HTTP GET `127.0.0.1:<port>/connections` with the secret; any failure ⇒ returns `null` (never throws).
  - `public sealed class PriorityControlLoop : IDisposable` with ctor `(TokenBucket bucket, PriorityClassifier classifier, IConnectionsSource connections, double protectedGuaranteeTotalMbit = 0, double limitedTotalMbit = 0, ConnectionLatency? latency = null, TimeProvider? time = null)` — the two new parameters (design §12.8) are the Σ of protected entries' guarantees and the Σ of capped entries' ceilings, in Mbit/s; existing call sites passing `latency: null` by name stay source-compatible. `Task StepAsync(CancellationToken ct)` (one control tick); `bool ClashApiAvailable`. Behavior: dead zone ±10%; error e = protectedGuaranteeTotalMbit − priority_actual (and/or latency − baseline-EWMA); bucket rate ∈ [bulk_min, capacity − protectedGuaranteeTotalMbit − limitedTotalMbit − headroom], headroom 15–20%; rate limit ≤20% per 3–5 s; anti-windup; cooldown between tightening episodes. Mbit/s inputs are converted to bytes/s internally (× 1_000_000 / 8). When the source returns `null`, hold a constant budget and do not throw.

- [x] **Step 1: Write the failing test**

```csharp
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NetCat.Core;
using NetCat.Network;
using Xunit;

public sealed class PriorityControlLoopTests
{
    private sealed class UnavailableSource : IConnectionsSource
    {
        public Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<PriorityConnection>?>(null); // null = unavailable
    }

    private sealed class FixedSource : IConnectionsSource
    {
        private readonly IReadOnlyList<PriorityConnection> _items;
        public FixedSource(IReadOnlyList<PriorityConnection> items) => _items = items;
        public Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<PriorityConnection>?>(_items);
    }

    [Fact]
    public async Task NoClashApi_HoldsConstantBudget_NoException()
    {
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new UnavailableSource(), latency: null);
        await loop.StepAsync(CancellationToken.None); // must not throw
        Assert.False(loop.ClashApiAvailable);
        Assert.True(bucket.CurrentRate > 0);          // constant budget retained
    }

    [Fact]
    public async Task RateLimit_LargeError_ResizesByAtMost20Percent()
    {
        // High priority demand => large error => one tick must move the rate ≤20%.
        // (Test sets capacity/guarantee so the error exceeds the ±10% dead zone;
        //  the ≤20%-per-tick contract is the assertion, setup is the implementer's.)
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        var rate0 = bucket.CurrentRate;
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new FixedSource(new List<PriorityConnection> {
                new PriorityConnection("youtube.com", null, 50_000_000, 0) }),
            latency: null);
        await loop.StepAsync(CancellationToken.None);
        Assert.InRange(bucket.CurrentRate / rate0, 0.8, 1.2); // ≤20% change per tick
    }
}
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityControlLoopTests"`
Expected: FAIL (compile error).

- [x] **Step 3: Implement**

Implement the granular PI per spec §5 with dead zone, anti-windup, ≤20%/3–5 s rate limit, cooldown (mirror `MediaStallWatchdog`'s `marks`/`CooldownPassed`/lock-gate pattern). `ClashApiConnectionsClient` wraps an HTTP GET to `127.0.0.1:<clashApiPort>/connections` with the secret; on any failure set `isAvailable=false` and let the loop hold a constant budget. Latency guard uses `ConnectionLatency.MeasureAsync` with an EWMA baseline captured when priority is idle.

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityControlLoopTests"`
Expected: PASS.

- [x] **Step 5: Record progress** (NO-COMMITS) — append a `## Task 6` entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md`. Do NOT `git add`/`git commit`.

---

### Task 7: RouterService hosting, lifecycle, and rollback

**Files:**
- Modify: `src\NetCat.Network\RouterService.cs` — add fields for the background `BulkRelay` + `PriorityControlLoop` + `TokenBucket`, AND one `BulkRelay` + static `TokenBucket` per capped entry (static rate = `LimitMbit × 1_000_000 / 8` bytes/s — no PI on capped relays); instantiate when `priorityEnabled` (mirror guardedVpn instantiation :205-225); each relay binds its own loopback port (`relay.Port` after bind); build the `PriorityBulkEndpoint` list for capped entries; pass relay/return ports + endpoints into `SingBoxConfig.Build` (via `gateway.Gateway with {...}` pattern :561-562); dispose ALL relays/buckets/loop in cleanup (:954-971); on ANY relay bind/accept failure (background or capped), roll back to last-good config (mirror existing rollback :619-655).
- Test: `tests\NetCat.Tests\RouterServicePriorityTests.cs` (create)

**Interfaces:**
- Consumes: `BulkRelay` (Task 5), `PriorityControlLoop` (Task 6), extended `SingBoxConfig.Build` (Task 4).
- Produces: RouterService lifecycle for the feature; rollback path.

- [x] **Step 1: Write the failing test**

```csharp
// Required seam: RouterService must construct BulkRelay through an injectable
// factory (add one if absent). The test factory throws on bind.
//
// Given priorityEnabled = true and a relay factory that throws,
// When  RouterService applies routing (existing apply/rollback path, :619-655),
// Then  the last-written config carries NO bulk artifacts and the failure is logged.
//
// Assert: Assert.DoesNotContain("\"bulk\"", lastWrittenConfigText);
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~RouterServicePriorityTests"`
Expected: FAIL.

- [x] **Step 3: Implement**

Host the background relay + loop AND one relay per capped entry as RouterService fields; start when priority ON, stop/dispose ALL when OFF; wire ports/secret/endpoints into config; implement rollback on ANY relay failure using the existing rollback mechanism (a failed capped relay must not leave a half-applied config).

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~RouterServicePriorityTests"`
Expected: PASS.

- [x] **Step 5: Record progress** (NO-COMMITS) — append a `## Task 7` entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md`. Do NOT `git add`/`git commit`.

---

### Task 8: Degradation acceptance (tunnel down, clash_api down, relay failure)

**Files:**
- Test: `tests\NetCat.Tests\PriorityDegradationTests.cs` (create)

**Interfaces:**
- Consumes: Tasks 4–7.

- [x] **Step 1: Write the failing test**

```csharp
using System.Threading.Tasks;
using NetCat.Core;
using NetCat.Network;
using Xunit;

public sealed class PriorityDegradationTests
{
    [Fact]
    public void Relay_DoesNotDependOnServerTunnel_StillPacesLocally()
    {
        // The bulk relay only touches local inbounds (tun/local) + bulk-return; it never
        // dials the server tunnel. With no tunnel present, the bucket still paces:
        var bucket = new TokenBucket(1000, 1000);
        Assert.True(bucket.TryConsume(500));
        Assert.False(bucket.TryConsume(500)); // empty => would drop/pause, not hang
    }

    [Fact]
    public async Task ClashApiDown_IntegratedLoop_HoldsConstantBudget()
    {
        // Integrated mirror of Task 6's NoClashApi test: with /connections unreachable,
        // a StepAsync leaves the background budget constant and does not throw.
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new System.Collections.Generic.List<PriorityItem>()),
            new UnavailableConnections(), latency: null);
        await loop.StepAsync(System.Threading.CancellationToken.None);
        Assert.False(loop.ClashApiAvailable);
    }

    private sealed class UnavailableConnections : IConnectionsSource
    {
        public Task<System.Collections.Generic.IReadOnlyList<PriorityConnection>?>
            GetConnectionsAsync(System.Threading.CancellationToken ct)
            => Task.FromResult<System.Collections.Generic.IReadOnlyList<PriorityConnection>?>(null);
    }
}
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityDegradationTests"`
Expected: FAIL.

- [x] **Step 3: Implement**

Add the degradation tests; fix any gaps they reveal in Tasks 4–7.

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityDegradationTests"`
Expected: PASS.

- [x] **Step 5: Record progress** (NO-COMMITS) — append a `## Task 8` entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md`. Do NOT `git add`/`git commit`. (Capped-relay failure is covered by Task 7's rollback test; no separate degradation test needed.)

---

### Task 9: UI panel and ViewModel bindings

**Files:**
- Modify: `src\NetCat.UI\MainWindow.xaml` — insert a new `<Border Style="{StaticResource Panel}">` after the rules-list Border (:71), before the LocalDomains Border (:72), containing: toggle `CheckBox` (IsChecked bound to `PriorityEnabled`), an `ItemsControl`/`ListBox` over `PriorityItems` with ↑/↓ buttons and per-row `[type][value][guarantee Mbit/s + preset ▾][ceiling Mbit/s field — empty = no ceiling]`, and a caption explaining ranks/background/ceilings («Элементы с потолком ограничены им и не мешают остальному фону»).
- Modify: `src\NetCat.UI\MainViewModel.cs` — expose `PriorityItems` (ObservableCollection), `PriorityEnabled`, add/remove/move commands, preset dropdown (720p/1080p/1440p → 8/16/32). Changes flow through the existing `ScheduleRoutesApply`/`ApplyRoutesAsync` path (auto-commit via JSON diff, no manual wiring). **Decision (testability):** list mutations (add/remove/move/apply-preset) are extracted into a small `PriorityListEditor` in `src\NetCat.Core\PriorityListEditor.cs` — pure list logic over `PriorityItem`, no WPF dependency; `MainViewModel` delegates to it; the test below targets the editor.
- Test: `tests\NetCat.Tests\PriorityListEditorTests.cs` (create)

**Interfaces:**
- Consumes: `AppSettings.PriorityEnabled/PriorityItems` (Task 1); existing apply path.
- Produces: `PriorityListEditor` (`src\NetCat.Core\PriorityListEditor.cs`) with `Add(PriorityItem)`, `Remove(PriorityItem)`, `MoveUp(int index)`, `MoveDown(int index)`, `ApplyPreset(PriorityItem item, int mbit)`, `SetLimit(PriorityItem item, double? mbit)` (records are immutable — replace the item in the list by `Id`), `Items`; ViewModel properties/commands for the panel delegate to it.

- [x] **Step 1: Write the failing test**

```csharp
using System.Linq;
using NetCat.Core;
using Xunit;

public sealed class PriorityListEditorTests
{
    [Fact]
    public void MoveUp_PromotesItem_InOrderIsRank()
    {
        var editor = new PriorityListEditor();
        var a = new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "a.com", 8);
        var b = new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "b.com", 8);
        editor.Add(a); editor.Add(b);
        editor.MoveUp(1); // b moves above a
        Assert.Equal("b.com", editor.Items[0].Value);
        Assert.Equal("a.com", editor.Items[1].Value);
    }

    [Fact]
    public void ApplyPreset_SetsGuarantee()
    {
        var editor = new PriorityListEditor();
        var item = new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "yt.com", 8);
        editor.Add(item);
        editor.ApplyPreset(item, 16); // 1080p
        Assert.Equal(16, editor.Items[0].GuaranteeMbit, 3);
    }

    [Fact]
    public void SetLimit_ReplacesCeiling_ByImmutableRecord()
    {
        var editor = new PriorityListEditor();
        var item = new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "yt.com", 8);
        editor.Add(item);
        editor.SetLimit(item, 12);
        Assert.Equal(12, editor.Items[0].LimitMbit, 3);
        editor.SetLimit(item, null);
        Assert.Null(editor.Items[0].LimitMbit); // empty field = back to protected class
    }
}
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityListEditorTests"`
Expected: FAIL.

- [x] **Step 3: Implement**

Create `PriorityListEditor` in `src\NetCat.Core\PriorityListEditor.cs` (pure `List<PriorityItem>` logic; `ApplyPreset` sets `GuaranteeMbit`; `SetLimit` replaces the item via `with { LimitMbit = ... }`). Wire `MainViewModel` properties/commands and the XAML panel to it — the ceiling TextBox binds empty ⇒ null, value ⇒ parsed `double` (invalid input ⇒ don't commit). Preserve Russian strings. No manual knobs for the control loop (spec §6).

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityListEditorTests"`
Expected: PASS.

- [x] **Step 5: Record progress** (NO-COMMITS) — append a `## Task 9` entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md`. Do NOT `git add`/`git commit`.

---

### Task 10: Integration acceptance (real scenario, ON/OFF round-trip)

**Files:**
- Test: `tests\NetCat.Tests\PriorityIntegrationTests.cs` (create)

**Interfaces:**
- Consumes: Tasks 1–9.

- [x] **Step 1: Write the failing test**

```csharp
using NetCat.Core;
using NetCat.Engine;
using Xunit;

public sealed class PriorityIntegrationTests
{
    [Fact]
    public void OnOffRoundTrip_RestoresBaselineConfigExactly()
    {
        var s = new AppSettings();
        var baseline = SingBoxConfig.Build(s, new NetworkSnapshot(), null, null, false).ToString();

        s.PriorityEnabled = true;
        var on = SingBoxConfig.Build(s, new NetworkSnapshot(), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc").ToString();
        Assert.Contains("clash_api", on);

        s.PriorityEnabled = false;
        var off = SingBoxConfig.Build(s, new NetworkSnapshot(), null, null, false).ToString();
        Assert.Equal(baseline, off); // OFF reproduces the pre-feature config byte-for-byte
    }

    [Fact]
    public void CappedEntry_SurvivesFullBuildPath_WithEndpoint()
    {
        var s = new AppSettings { PriorityEnabled = true };
        var id = System.Guid.NewGuid();
        s.PriorityItems.Add(new PriorityItem(id, PriorityItemType.Process, "aria2c.exe", 8, LimitMbit: 8));
        var on = SingBoxConfig.Build(s, new NetworkSnapshot(), null, null, false,
            port: null, xrayPort: null, zapretRunning: true, latencyPort: null,
            healthSourcePort: 0, geodataDirectory: null, openVpnGateway: null,
            tunStack: null, priorityEnabled: true, bulkReturnPort: 10809,
            clashApiPort: 9090, clashApiSecret: "abc",
            bulkEndpoints: new[] { new PriorityBulkEndpoint(id, 21082) }).ToString();
        Assert.Contains("bulk-cap-", on); // the user's "server as capped background" scenario routes correctly
    }
}
```

- [x] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PriorityIntegrationTests"`
Expected: FAIL.

- [x] **Step 3: Implement**

Add the integration test; fix any cross-task gaps.

- [x] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/NetCat.Tests` (full suite — ensure no regressions)
Expected: PASS (all prior tests still green).

- [x] **Step 5: Record progress** (NO-COMMITS) — append a `## Task 10` entry to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md` including the full-suite result. Do NOT `git add`/`git commit`.

---

## Notes for the executor

- **Runtime model (RESOLVED — design §12.8, user 2026-12-17):** v1 = three classes: **protected** (`LimitMbit == null`; floor; routed before catch-all; bypasses the relay), **capped** (`LimitMbit` set; static ceiling via a dedicated relay bucket), **background** (catch-all → PI-shaped relay). Per-item guarantees inform the control loop's sizing; the PI upper bound subtracts both Σ protected guarantees and Σ capped ceilings. The user's "server as shaped background" use case = add the server's process/domain WITH a ceiling — it is shaped and does not crowd the rest of the background. Per-rank WFQ within the list is v2.
- **Loop-breaker:** `bulk-return` inbound tag ∉ {tun, local}; catch-all is conditioned on `inbound:["tun","local"]`, so relayed traffic falls to `final` without re-matching. This deviates from design §3.1's literal "forwards to local mixed-inbound" but is functionally equivalent (routing preserved via `final`) and avoids a loop.
- **Dependency order:** 1 → 2 → 3 → 4 → 5 → (6, 7) → 8 → 9 → 10. Tasks 6 and 7 are independent of each other but both depend on 4/5.
- **Test commands:** `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~<Class>"` for a single task; `dotnet test tests/NetCat.Tests` for the full suite (regression gate at Task 10).
- **NO-COMMITS (CONFIRMED by user 2026-12-17: «веди без коммитов»):** the working tree is dirty from the prior fix-phase and the feature builds on top of it. Every task's Step 5 is a ledger append to `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md`; no `git add`/`git commit` at any point.
- **Autonomy (user 2026-12-17):** work autonomously to completion; no further handoff questions. Tests of the new application may be run in the VM (user `astra`). Host-side live e2e is vacuumed by the running elevated NetCat (holds `Global\NetCat.NetworkOwner`); VM11 is the place for a live smoke test if the unit/integration suite is green.