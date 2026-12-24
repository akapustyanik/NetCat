# PHASE 3 REVIEW PACKAGE (NO-COMMITS adaptation)
Generated: 2026-12-18 05:11. HEAD a734681 (unchanged; all work uncommitted by design).
Tree was dirty BEFORE phase 3 (~457 files from tasks 1-10 + fix wave).
(A) git diff a734681 for phase-3-modified tracked files. CAVEAT: diffs include earlier-task changes for files touched before phase 3 (notably RouterService.cs = tasks-7 + fix-wave :596 + phase-3 R1/R2). Phase-3 changes are named exactly in the task reports.
(B) Full content of NEW phase-3 files (100% phase-3).
(C) Read from disk directly: plan docs/superpowers/plans/2026-12-18-port-bindability-fix.md; spec .review/port-audit/design.md; reports .review/port-audit/phase3-task-0..5-report.md; findings.md section 2.

## (A) DIFF: src\NetCat.Network\RouterService.cs
diff --git a/src/NetCat.Network/RouterService.cs b/src/NetCat.Network/RouterService.cs
index 0aa6754..dad9571 100644
--- a/src/NetCat.Network/RouterService.cs
+++ b/src/NetCat.Network/RouterService.cs
@@ -13,6 +13,9 @@ public sealed class RouterService : IDisposable, IRouterRuntime
     public RouterService(string bin, string runtime)
     {
         this.bin = bin; this.runtime = runtime;
+        // ERR-10f: observer-???????????? ?????????? ???????????? (sing-box/xray) ??? ?? diagnostic.log ?? ????????????????.
+        core.LogObserverErrors("sing-box", line => Log?.Invoke(line));
+        xray.LogObserverErrors("Xray", line => Log?.Invoke(line));
         Tor=new(Path.Combine(bin,"tor"),Path.Combine(runtime,"tor"));
         Tor.Log=line=>Log?.Invoke(line);
         core.ResourcePressureDetected+=SignalResourcePressure;xray.ResourcePressureDetected+=SignalResourcePressure;
@@ -35,6 +38,13 @@ public sealed class RouterService : IDisposable, IRouterRuntime
             if (pid != core.Id || Reconfiguring || !routerRequested) return;
             Log?.Invoke($"MAIN_CORE_EXIT pid={pid} code={code} hex=0x{code:X8} session={SessionRevision} unexpected=true");
             Changed?.Invoke();
+            // T25: ?????????????? ???????????? ??? ?????????????? ???? process exit (exit code ??????
+            // ???????????????????????????? ????????????????????????; ???????????????????????? ?????????? ??????????????????
+            // ???????????????????????????? ?????????????????????? ???? ?????????? ??????????).
+            MainCoreExited?.Invoke(code);
+            // T26 C3: ?????????????????????? ???????????????????? ???????? ?????????????? ??????????-????????????????????
+            // (TUN-rebind) ??? ?????????????????? ????????-nudge ?????? ?????????? ??????????????.
+            MediaStall.RecordDisruption("core-exit");
         };
         xray.Exited += (pid, _) =>
         {
@@ -106,8 +116,34 @@ public sealed class RouterService : IDisposable, IRouterRuntime
     private GuardedDirectGateway? guardedDirect;
     private GuardedVpnGateway? guardedVpn;
     private StuckDialWatchdog? stuckDialWatchdog;
+    private MediaStallWatchdog? mediaStallWatchdog;
+    // T7: traffic-prioritization hosting cohort for the ACTIVE config (null = OFF).
+    // Rebuilt on every apply; the previous cohort stays alive until the new core owns
+    // its new return listener, so a rollback can restore a priority-ON config.
+    private PriorityRuntime? priorityRuntime;
+    // T7 test seam (brief Step 1): BulkRelay construction goes through this factory;
+    // the rollback test throws here on bind.
+    public Func<TokenBucket, int, string?, BulkRelay>? BulkRelayFactory { get; init; }
+    // T7 sizing (rulings 3/6 + T5 chunk contract): BulkRelay reads 16 KiB chunks and
+    // TryConsume(n) can never afford n > capacityBytes ??? every hosted bucket capacity
+    // stays well above 16 KiB. The PI loop's capacity bound uses a fixed conservative
+    // default (r9: a ProfileTrafficProbe per apply is too heavy); capacityBytes=0
+    // (constant-budget degraded mode) is a deliberate fallback, never the hosting default.
+    private const double PriorityBucketCapacityBytes = 65_536;            // 64 KiB ??? 16 KiB
+    private const double PriorityLinkCapacityBytesPerSecond = 12_500_000; // 100 Mbit/s conservative default
+    private const double PriorityBackgroundInitialRate = 1_000_000;       // default guarantee: 8 Mbit/s = 1 MB/s
+    private static readonly TimeSpan PriorityTickInterval = TimeSpan.FromSeconds(3); // rate-limit contract: 3-5 s
     public event Action<int>? StuckDialRecovery;
-    public void NotifyWatchdogReconcileCompleted() => stuckDialWatchdog?.NotifyReconcileCompleted();
+    public void NotifyWatchdogReconcileCompleted() { stuckDialWatchdog?.NotifyReconcileCompleted(); mediaStallWatchdog?.Heartbeat(); }
+    // T26 C3: media-stall watchdog + ????????-nudge. ?????????????? ???????????????? ??? ??????????????
+    // stuckDialWatchdog: TryNudge = kill voice-???????????????? Discord (????????????????????
+    // ??????????, HANDOFF-5000 ??3.6), voice ???? ?????????????????????????? ??? Notify-????????????.
+    private MediaStallWatchdog MediaStall => mediaStallWatchdog ??= new MediaStallWatchdog
+    {
+        Log = l => Log?.Invoke(l),
+        Notify = l => Log?.Invoke(l),
+        TryNudge = DiscordVoiceNudger.TryKill,
+    };
     private CorporateDnsGuard? corporateDns;
     private bool invalidateInternalPorts;
     private readonly HashSet<int> retiredVpnReturns = [];
@@ -204,6 +240,10 @@ public sealed class RouterService : IDisposable, IRouterRuntime
             // a listener without its accept loop or poison the next attempt.
             guardedDirect = nextDirect; corporateDns = nextDns; guardedVpn = nextVpn; openVpnSidecar = nextSidecar;
             openVpnSidecar.Log = line => Log?.Invoke(line);
+            // NET-2a: ?????????????????????? ???????????? DNS-???????????? (?? ????????????????) ??? ?? ?????????? ??????.
+            corporateDns.Log = line => Log?.Invoke(line);
+            // NET-3c: ?????????? accept-?????????? ?? ???????? ???????????????????????? direct-?????????????? ??? ?? ?????????? ??????.
+            guardedDirect.Log = line => Log?.Invoke(line);
             openVpnSidecar.OwnershipPrepared = (settings,link,ownership) => { domainGuard.Prepare(settings); corporateDns.Prepare(settings); guardedDirect.Update(settings,link,ownership); };
             openVpnSidecar.RoutingRequested = openVpnRoutingRequested;
             OpenVpn.CandidateGenerationPrepared += guardedDirect.Candidate;
@@ -274,14 +314,18 @@ public sealed class RouterService : IDisposable, IRouterRuntime
     private string? activeConfigFingerprint;
     public string? ActiveConfigFingerprint => activeConfigFingerprint;
     public int StartCount { get; private set; }
+    // T25: ?????????????????????????????? stack tun-inbound (gvisor-fallback ???? ????????????????
+    // TUN-failed); null = ??mixed?? (????????????). ???????????? ?? config fingerprint ???
+    // ???????????????????????? ?????????? ???????????????? ??????????????, ?? ???? ???????????????????????? ???? ????????????????????.
+    public string? TunStackOverride { get; set; }
 
-    public static string ComputeConfigFingerprint(AppSettings settings, NetworkSnapshot? physical, Profile? mainProfile, OpenVpnLink? openVpnLink)
+    public static string ComputeConfigFingerprint(AppSettings settings, NetworkSnapshot? physical, Profile? mainProfile, OpenVpnLink? openVpnLink, string? tunStack = null)
     {
         var desired = new DesiredRuntimeState { MainVpnEnabled = mainProfile != null, TorEnabled=settings.Tor.Enabled,TunEnabled = settings.Tun,
             SelectedVpnProfileId = mainProfile?.Id ?? settings.MainProfileId, OpenVpnEnabled = openVpnLink != null,
             SelectedOpenVpnProfileId = settings.OpenVpnProfileId };
         var effective = EffectiveRuntimeConfigBuilder.Build(settings, desired, physical, openVpnLink?.LearnedRoutes);
-        return $"{effective.VpnProfileId}|{effective.TunEnabled}|{effective.PhysicalBindingFingerprint}|{effective.RoutingRulesFingerprint}|{effective.DnsPolicyFingerprint}|{effective.OpenVpnEnabled}|{effective.LearnedOpenVpnRoutesFingerprint}";
+        return $"{effective.VpnProfileId}|{effective.TunEnabled}|{effective.PhysicalBindingFingerprint}|{effective.RoutingRulesFingerprint}|{effective.DnsPolicyFingerprint}|{effective.OpenVpnEnabled}|{effective.LearnedOpenVpnRoutesFingerprint}|{tunStack ?? "mixed"}";
     }
 
     public Task EnsureRunningAsync(AppSettings settings, NetworkSnapshot physical, string reason, CancellationToken ct)
@@ -291,7 +335,7 @@ public sealed class RouterService : IDisposable, IRouterRuntime
     {
         var profile = mainVpnEnabled ? settings.Profiles.FirstOrDefault(p => p.Id == settings.MainProfileId && !p.IsOpenVpn)
             ?? throw new InvalidOperationException("???????????????? ???????????????? VPN-??????????????.") : null;
-        var targetFingerprint = ComputeConfigFingerprint(settings, physical, profile, OpenVpn.Link);
+        var targetFingerprint = ComputeConfigFingerprint(settings, physical, profile, OpenVpn.Link, TunStackOverride);
 
         if (reason != "restart-structural-tun" && Running && (DependenciesHealthy||AwaitingTransport) && !Reconfiguring && activeConfigFingerprint == targetFingerprint)
         {
@@ -327,17 +371,25 @@ public sealed class RouterService : IDisposable, IRouterRuntime
             SessionRevision++;resources.SetGeneration(SessionRevision);
             await ReconfigureInternal(settings, ct, reason: reason);
             activeSettings = JsonSettings.Clone(settings);
-            activeConfigFingerprint = ComputeConfigFingerprint(settings, physical, settings.Profiles.FirstOrDefault(p => p.Id == ActiveProfileId), OpenVpn.Link);
+            activeConfigFingerprint = ComputeConfigFingerprint(settings, physical, settings.Profiles.FirstOrDefault(p => p.Id == ActiveProfileId), OpenVpn.Link, TunStackOverride);
         }
         finally { coordinatorBinding = null; gate.Release(); }
     }
     public event Action<string>? Log;
     public event Action? Changed;
+    // T25: ?????????????????????? ???????????????????? ???????? sing-box (???????????? pid/Reconfiguring ???
+    // ?? ?????????????????????? core.Exited ????????); ???????????????? ??? exit code.
+    public event Action<int>? MainCoreExited;
     public Action<ProcessHost,string,string[]>? StartProcessOverride { get; init; }
     public Func<Profile,AppSettings,CancellationToken,Task<DelayResult>>? PreflightOverride {get;init;}
     public Func<int> AllocatePort {get;init;} = OpenVpnService.FreePort;
     public Func<int> AllocateTcpUdpPort {get;init;} = OpenVpnService.FreeTcpUdpPort;
     public Func<int> AllocateInternalPort {get;init;} = OpenVpnService.FreeTcpUdpPort;
+    // port-audit phase 3 ??5.3: bindability ground truth (WinNAT/HNS reservations have no
+    // owning PID ??? the Owner-table check alone is blind to them). Same seam pattern as
+    // StartProcessOverride/PreflightOverride above; default = exclusive-bind probe.
+    // (lambda, not method group: the optional probe param blocks Func<int,bool> conversion ??? CS0123)
+    public Func<int,bool> BindableProbe {get;init;} = port => PortAllocator.IsBindableTcp(port);
     private void StartCore(string config) { if(StartProcessOverride is {} start) start(core,SingBox,["run","-c",config]); else core.Start(SingBox,["run","-c",config]); }
     private void ClearRuntimeState(bool clearRequest)
     {
@@ -463,6 +515,7 @@ public sealed class RouterService : IDisposable, IRouterRuntime
                 { Log = l => Log?.Invoke(l), Notify = l => Log?.Invoke(l) };
                 stuckDialWatchdog.GuardedPort = guardedVpn?.Port ?? 0;   // ?????????????????? ???? ???????????? ????????????; SetPort ???????????? ?????????? ???????????? ?????? ??????????
                 stuckDialWatchdog.Feed(line);
+                MediaStall.Observe(line);// T26 C3: ?????????????? EACCES-?????????? (?????????? bind/connect forbidden) ??? ???????????? media-stall
                 if (routingTrace?.Capture(line) != true) Log?.Invoke("sing-box: " + line);
             };
             xray.Line += line => Log?.Invoke("Xray: " + line);
@@ -471,7 +524,7 @@ public sealed class RouterService : IDisposable, IRouterRuntime
             logsAttached = true;
         }
         // A local router can own TUN for OpenVPN without enabling a main VPN outbound.
-        if (!routerRequested) { endpointCircuit.Reset(); endpointTransportFingerprint=null; activeFrontProfile=null; torOnlyActive=false; LastFrontProxyCheck=FrontProxyCheck.Direct; await core.StopAsync(); await xray.StopAsync(); if (!OpenVpn.Running && openVpnSidecar != null) await openVpnSidecar.DeactivateAsync(() => !OpenVpn.IsRunning); ClearRuntimeState(true); Changed?.Invoke(); return; }
+        if (!routerRequested) { endpointCircuit.Reset(); endpointTransportFingerprint=null; activeFrontProfile=null; torOnlyActive=false; LastFrontProxyCheck=FrontProxyCheck.Direct; await core.StopAsync(); await xray.StopAsync(); if (!OpenVpn.Running && openVpnSidecar != null) await openVpnSidecar.DeactivateAsync(() => !OpenVpn.IsRunning); DisposePriorityCohort(priorityRuntime); priorityRuntime=null; ClearRuntimeState(true); Changed?.Invoke(); return; }
         var physical = coordinatorBinding ?? await Task.Run(() => CaptureBinding(s.PhysicalInterface), ct);
         var stored = VpnRequested ? s.Profiles.FirstOrDefault(p => p.Id == s.MainProfileId && !p.IsOpenVpn) ?? throw new InvalidOperationException("???????????????? ???????????????? VPN-??????????????.") : null;
         var selected=stored==null?null:TorRoutingPolicy.VpnProfile(stored,s.Tor.Enabled);
@@ -503,10 +556,28 @@ public sealed class RouterService : IDisposable, IRouterRuntime
             corporateDns.DirectReturnPort,corporateDns.VpnReturnPort,guardedDirect!.Port,guardedVpn!.Port,guardedVpn.ReturnPort,
             candidate?.Dns.Direct, candidate?.Dns.Vpn, candidate?.Vpn];
         var owner = LocalListener.Owner(localPort);
-        if (reserved.Contains(localPort) || owner != 0 && (!core.Running || owner != core.Id))
+        var selfOwned = core.Running && owner == core.Id;
+        // Bindability, not just ownership: WinNAT/HNS-reserved ports have NO owning PID
+        // (GetExtendedTcpTable ??? 0), so a free-looking port can still be forbidden (10013).
+        // A real bind probe is the only ground truth. (port-audit design ??5.3)
+        bool blocked = reserved.Contains(localPort)
+            || owner != 0 && !selfOwned                  // ??? old condition: owner!=0 && (!core.Running || owner!=core.Id)
+            || !selfOwned && !BindableProbe(localPort);  // new: forbidden ??? reallocate; never against a self-owned port
+        if (blocked)
         {
-            localPort = PortStartup.Distinct(AllocatePort, reserved);
-            Log?.Invoke($"???????? {s.SocksPort} ?????????? ???????????? ?????????????????? (PID {owner}). ?????? ???????? ???????????? ???????????? 127.0.0.1:{localPort}.");
+            if (core.Running && ListenPort > 0 && ListenPort != s.SocksPort && !reserved.Contains(ListenPort)
+                && LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, ListenPort)) == core.Id)
+            {
+                localPort = ListenPort; // session stability ??? no churn on every apply (CALL C3)
+                Log?.Invoke($"???????? {s.SocksPort} ????????????????????. ???????????? ???????????????????? ???? 127.0.0.1:{localPort}.");
+            }
+            else
+            {
+                localPort = PortStartup.Distinct(AllocatePort, reserved);
+                Log?.Invoke(owner != 0
+                    ? $"???????? {s.SocksPort} ?????????? ???????????? ?????????????????? (PID {owner}). ?????? ???????? ???????????? ???????????? 127.0.0.1:{localPort}."
+                    : $"???????? {s.SocksPort} ???????????????????????????? ???????????????? ?????? ???????????????? (Winsock 10013). ?????? ???????? ???????????? ???????????? 127.0.0.1:{localPort}.");
+            }
         }
         int? bridge = selected?.Core == "Xray" ? PortStartup.Distinct(AllocateTcpUdpPort, reserved.Append(localPort).ToArray()) : null;
         int? latencyPort = null;
@@ -526,24 +597,50 @@ public sealed class RouterService : IDisposable, IRouterRuntime
         }
         gateway.RememberRoutes(s, ovpnRunning ? OpenVpn.Link : null);
         guardedDirect!.Bind(physical);
-        var stableGateway = gateway.Gateway with { GuardedDirectPort = guardedDirect.Port, GuardedDirectUsername = guardedDirect.Username, GuardedDirectPassword = guardedDirect.Password,
-            GuardedVpnPort=guardedVpn!.Port,VpnReturnPort=candidate?.Vpn ?? guardedVpn.ReturnPort,GuardedVpnUsername=guardedVpn.Username,GuardedVpnPassword=guardedVpn.Password,
-            GuardedDirectDnsPort=corporateDns!.DirectPort,GuardedVpnDnsPort=corporateDns.VpnPort,DirectDnsReturnPort=candidate?.Dns.Direct ?? corporateDns.DirectReturnPort,VpnDnsReturnPort=candidate?.Dns.Vpn ?? corporateDns.VpnReturnPort };
-        var config = await Task.Run(() => SingBoxConfig.Build(s, physical, selected, null, s.Tun, port: localPort, xrayPort: bridge, zapretRunning: ZapretAvailable, latencyPort: latencyPort, healthSourcePort: healthPort, geodataDirectory: bin, openVpnGateway: stableGateway), ct);
-        routingTrace?.Configure(config);
+        // T7: priority hosting is all-or-nothing BEFORE the config is built ??? Build
+        // references the relays' OWN ports. Any failure inside this transaction disposes
+        // the partial cohort and rethrows, so the last-good config stays active (the
+        // rollback mirrors the start-failure catch below).
+        PriorityRuntime? nextPriority = null;
+        var previousPriority = priorityRuntime;
+        // Rollback snapshots, hoisted: the start-failure catch below (and File.Move /
+        // StartCore after it) reference them even when the transaction fails before
+        // the snapshots were taken.
         var next = Path.Combine(runtime, "router.next.json");
-        OpenVpnRouteJournal.CheckPath(next); OpenVpnRouteJournal.CheckPath(Path.Combine(runtime, "router.json"));
-        await File.WriteAllTextAsync(next, config.ToJsonString(JsonSettings.Options), ct);
-        await ValidateAsync(next, ct);
-        var active = Path.Combine(runtime, "router.json"); var old = File.Exists(active) ? await File.ReadAllTextAsync(active, ct) : null;
-        var oldRunning = core.Running; var oldXrayRunning = xray.Running;
-        var previousFront = activeFrontProfile; var previousFrontCheck = LastFrontProxyCheck;
-        var previousTorOnly=torOnlyActive;
-        var previousTransport = endpointTransportFingerprint;
+        var active = Path.Combine(runtime, "router.json");
         var xrayFile = Path.Combine(runtime, "xray.json");
-        var oldXray = File.Exists(xrayFile) ? await File.ReadAllTextAsync(xrayFile, ct) : null;
-        await core.StopAsync(); await xray.StopAsync(); LatencyPort = 0;
-        if (previousState.TunActive && StartProcessOverride == null) await TunnelInspection.WaitReleasedAsync(ct);
+        string? old = null, oldXray = null;
+        bool oldRunning = false, oldXrayRunning = false, previousTorOnly = false;
+        Profile? previousFront = null;
+        FrontProxyCheck previousFrontCheck = LastFrontProxyCheck;
+        string? previousTransport = endpointTransportFingerprint;
+        try
+        {
+            if (s.PriorityEnabled) nextPriority = StartPriorityRuntime(s, localPort, [.. reserved, localPort, bridge, latencyPort, healthPort]);
+            var stableGateway = gateway.Gateway with { GuardedDirectPort = guardedDirect.Port, GuardedDirectUsername = guardedDirect.Username, GuardedDirectPassword = guardedDirect.Password,
+                GuardedVpnPort=guardedVpn!.Port,VpnReturnPort=candidate?.Vpn ?? guardedVpn.ReturnPort,GuardedVpnUsername=guardedVpn.Username,GuardedVpnPassword=guardedVpn.Password,
+                GuardedDirectDnsPort=corporateDns!.DirectPort,GuardedVpnDnsPort=corporateDns.VpnPort,DirectDnsReturnPort=candidate?.Dns.Direct ?? corporateDns.DirectReturnPort,VpnDnsReturnPort=candidate?.Dns.Vpn ?? corporateDns.VpnReturnPort };
+            var config = await Task.Run(() => SingBoxConfig.Build(s, physical, selected, null, s.Tun, port: localPort, xrayPort: bridge, zapretRunning: ZapretAvailable, latencyPort: latencyPort, healthSourcePort: healthPort, geodataDirectory: bin, openVpnGateway: stableGateway, tunStack: TunStackOverride,
+                priorityEnabled: s.PriorityEnabled, bulkReturnPort: nextPriority?.BulkReturnPort ?? 0, clashApiPort: nextPriority?.ClashApiPort ?? 0, clashApiSecret: nextPriority?.Secret, bulkEndpoints: nextPriority?.Endpoints, bulkRelayPort: nextPriority?.BackgroundRelay?.Port ?? 0), ct);
+            routingTrace?.Configure(config);
+            OpenVpnRouteJournal.CheckPath(next); OpenVpnRouteJournal.CheckPath(active);
+            await File.WriteAllTextAsync(next, config.ToJsonString(JsonSettings.Options), ct);
+            await ValidateAsync(next, ct);
+            old = File.Exists(active) ? await File.ReadAllTextAsync(active, ct) : null;
+            oldRunning = core.Running; oldXrayRunning = xray.Running;
+            previousFront = activeFrontProfile; previousFrontCheck = LastFrontProxyCheck;
+            previousTorOnly = torOnlyActive;
+            previousTransport = endpointTransportFingerprint;
+            oldXray = File.Exists(xrayFile) ? await File.ReadAllTextAsync(xrayFile, ct) : null;
+            await core.StopAsync(); await xray.StopAsync(); LatencyPort = 0;
+            if (previousState.TunActive && StartProcessOverride == null) await TunnelInspection.WaitReleasedAsync(ct);
+        }
+        catch (Exception e)
+        {
+            DisposePriorityCohort(nextPriority);
+            if (e is not OperationCanceledException && s.PriorityEnabled) Log?.Invoke("?????????????????????????? ?????????????? ???? ??????????????????????. ?????????????????????????? ???????????????????? ?????????????? ????????????????????????. " + ProcessHost.Redact(e.Message));
+            throw;
+        }
         try
         {
             if (bridge.HasValue) await StartXrayAsync(selected!, bridge.Value, physical, xray, Path.Combine(runtime, "xray.json"), ct, RuleValidation.Domains(s.LocalDomains));
@@ -583,9 +680,19 @@ public sealed class RouterService : IDisposable, IRouterRuntime
             HealthSourcePort = healthPort; TunActive = s.Tun; ActivePhysical = physical; NetworkRevision++; RecoveryStatus = "";
             Log?.Invoke($"?????????????????????????? ??????????????; ???????????????????? ??????????????: {physical.Name}; DNS: {physical.Dns}; OpenVPN: {(OpenVpn.Running ? "??????????????????" : "????????????????")}");
             if(!s.Tor.Enabled&&Tor.Snapshot.State!=TorState.Off)await Tor.StopAsync().ConfigureAwait(false);
+            // T7: commit the new cohort ??? the new core owns its new return listener and
+            // clash_api. The previous cohort belonged to the replaced config (its return
+            // listener died with the old core) and is disposed here, never on the failure
+            // paths: a rolled-back config still needs its own cohort.
+            priorityRuntime = nextPriority;
+            DisposePriorityCohort(previousPriority);
         }
         catch(Exception startError)
         {
+            // T7: a failed start must not leave the partial priority cohort bound ???
+            // the rollback below restores the last-good config (old cohort, if any,
+            // stays alive: it still serves the restored config's return listener).
+            DisposePriorityCohort(nextPriority);
             await core.StopAsync(); await xray.StopAsync();
             VpnRequested = false;
             // Resource exhaustion is not a bad configuration. Immediately
@@ -623,6 +730,106 @@ public sealed class RouterService : IDisposable, IRouterRuntime
         }
         finally { Changed?.Invoke(); }
     }
+    // T7: builds one hosting cohort of the feature (all-or-nothing, the GuardedVpnGateway
+    // cohort pattern): any relay bind failure disposes EVERY partial resource
+    // and propagates, so the caller keeps the last-good config active (rollback).
+    // The background bucket starts at the default guarantee (8 Mbit/s = 1 MB/s) and is
+    // resized by the PI loop; capped relays get a STATIC bucket (LimitMbit ?? 1_000_000 / 8
+    // bytes/s ??? no PI on capped relays, ruling 6). All bucket capacities are ??? 16 KiB
+    // (r9/T5 chunk contract). The secret is generated per cohort (ruling 5) and lives
+    // only in the wire handshakes and the protected config file ??? never logged.
+    private PriorityRuntime StartPriorityRuntime(AppSettings s, int socksPort, int?[] reserved)
+    {
+        var secret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
+        // The previous cohort's ports are still owned by the old core until it stops ???
+        // never reuse them for the new config.
+        var occupied = reserved.Concat([priorityRuntime?.BulkReturnPort ?? 0, priorityRuntime?.ClashApiPort ?? 0]).ToArray();
+        var bulkReturnPort = PortStartup.Distinct(AllocateInternalPort, occupied);
+        var clashApiPort = PortStartup.Distinct(AllocateInternalPort, [.. occupied, bulkReturnPort]);
+        var lifetime = new CancellationTokenSource();
+        TokenBucket? backgroundBucket = null;
+        BulkRelay? backgroundRelay = null;
+        PriorityControlLoop? loop = null;
+        var capped = new List<BulkRelay>();
+        var endpoints = new List<PriorityBulkEndpoint>();
+        try
+        {
+            backgroundBucket = new TokenBucket(PriorityBackgroundInitialRate, PriorityBucketCapacityBytes);
+            backgroundRelay = CreateBulkRelay(backgroundBucket, bulkReturnPort, secret);
+            ObserveAcceptLoop(backgroundRelay, lifetime);
+            foreach (var item in s.PriorityItems.Where(i => i.LimitMbit.HasValue))
+            {
+                // Ruling 6: a capped relay is statically shaped ??? its bucket never sees PI.
+                var relay = CreateBulkRelay(new TokenBucket(item.LimitMbit!.Value * 1_000_000 / 8, PriorityBucketCapacityBytes), bulkReturnPort, secret);
+                capped.Add(relay);
+                endpoints.Add(new PriorityBulkEndpoint(item.Id, relay.Port));
+                ObserveAcceptLoop(relay, lifetime);
+            }
+            // Sensor: experimental.clash_api (degrades to a constant budget when
+            // unavailable ??? global constraint). Capacity bound: fixed conservative
+            // default (r9). Latency guard: ConnectionLatency.MeasureAsync behind the
+            // SOCKS port (the loop's documented latency-degradation path).
+            loop = new PriorityControlLoop(backgroundBucket, new PriorityClassifier(s.PriorityItems),
+                new ClashApiConnectionsClient(clashApiPort, secret),
+                s.PriorityItems.Where(i => i.LimitMbit == null).Sum(i => i.GuaranteeMbit),
+                s.PriorityItems.Where(i => i.LimitMbit.HasValue).Sum(i => i.LimitMbit!.Value),
+                ct => ConnectionLatency.MeasureAsync(socksPort, s.TestUrl, ct, s.TestTimeoutSeconds),
+                time: null, capacityBytes: PriorityLinkCapacityBytesPerSecond);
+            RunControlTicks(loop, lifetime);
+        }
+        catch
+        {
+            // All-or-nothing: a failed capped relay must not leave a half-applied cohort.
+            lifetime.Cancel();
+            lifetime.Dispose();
+            foreach (var relay in new[] { backgroundRelay }.Concat(capped)) try { relay?.Dispose(); } catch (Exception error) when (error is not ObjectDisposedException) { }
+            try { loop?.Dispose(); } catch (Exception error) when (error is not ObjectDisposedException) { }
+            throw;
+        }
+        return new PriorityRuntime(backgroundBucket!, backgroundRelay, capped, bulkReturnPort, clashApiPort, secret, endpoints, loop!, lifetime);
+    }
+    private BulkRelay CreateBulkRelay(TokenBucket bucket, int returnPort, string password)
+        => BulkRelayFactory?.Invoke(bucket, returnPort, password) ?? new BulkRelay(bucket, returnPort, password: password);
+    // T7: accept-loop supervision (ruling 4's "accept" half). BulkRelay's accept loop
+    // retries transient failures (TcpListenerRecovery) and exits when the listener dies.
+    // The codebase pattern for gateway accept crashes (NET-3c) is log-only: the next
+    // apply/restart rebuilds every relay from scratch. The secret is never logged.
+    private void ObserveAcceptLoop(BulkRelay relay, CancellationTokenSource lifetime)
+    {
+        var port = relay.Port;
+        _ = relay.RunAsync(lifetime.Token).ContinueWith(_ =>
+        {
+            if (!lifetime.IsCancellationRequested)
+                Log?.Invoke($"???????????????????????? ???????????????????????? (???????? {port}) ?????????????????? ?????????? ????????????????????; ?????????????? ?????????????? ?????????????????????????? ?????? ?????????????????? ???????????????????? ????????????????????????.");
+        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
+    }
+    // T7: tick pacing for the PI loop (rate-limit contract: one tick per 3-5 s). The loop
+    // never throws from steady state; cancellation is shutdown (its documented contract).
+    private void RunControlTicks(PriorityControlLoop loop, CancellationTokenSource lifetime)
+    {
+        _ = Task.Run(async () =>
+        {
+            try
+            {
+                while (!lifetime.IsCancellationRequested)
+                {
+                    await loop.StepAsync(lifetime.Token);
+                    await Task.Delay(PriorityTickInterval, lifetime.Token);
+                }
+            }
+            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
+            catch (ObjectDisposedException) { }
+        });
+    }
+    // T7: cohort disposal that never throws ??? a cleanup failure must not mask the
+    // operation that caused it (the error is logged in Russian, like the other
+    // cleanup paths).
+    private void DisposePriorityCohort(PriorityRuntime? cohort)
+    {
+        if (cohort == null) return;
+        try { cohort.Dispose(); }
+        catch (Exception error) { Log?.Invoke("?????????????? ???????????????? ??????????????????????????: " + ProcessHost.Redact(error.Message)); }
+    }
     public static async Task<bool> SocksAvailableAsync(string host,int port,CancellationToken ct)
     {
         using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(2));
@@ -919,10 +1126,10 @@ public sealed class RouterService : IDisposable, IRouterRuntime
                     OpenVpn.CandidateGenerationInvalidated-=guardedDirect.ClearCandidate;
                 }
                 var errors=new List<Exception>();
-                foreach(var owned in new IDisposable?[]{openVpnSidecar,corporateDns,guardedDirect,guardedVpn})
+                foreach(var owned in new IDisposable?[]{openVpnSidecar,corporateDns,guardedDirect,guardedVpn,priorityRuntime})
                     try{owned?.Dispose();}catch(Exception error){errors.Add(error);}
                 if(errors.Count>0)throw new AggregateException("???? ?????? ?????????? ?????????????? ????????????????????.",errors);
-                openVpnSidecar=null;corporateDns=null;guardedDirect=null;guardedVpn=null;
+                openVpnSidecar=null;corporateDns=null;guardedDirect=null;guardedVpn=null;priorityRuntime=null;
             }
         }
         finally{gate.Release();}
@@ -936,11 +1143,48 @@ public sealed class RouterService : IDisposable, IRouterRuntime
         resources.Dispose();
         try{resourceOperations.Cancel();}catch(ObjectDisposedException){}
         try{resourceOperations.Dispose();}catch(ObjectDisposedException){}
-        foreach (var item in new IDisposable?[] { routingTrace, corporateDns, guardedDirect, guardedVpn, openVpnSidecar, core, xray, OpenVpn,Tor })
+        foreach (var item in new IDisposable?[] { routingTrace, corporateDns, guardedDirect, guardedVpn, openVpnSidecar, priorityRuntime, core, xray, OpenVpn,Tor })
             try { item?.Dispose(); } catch (Exception error) { errors.Add(error); }
         ClearRuntimeState(true);
         if (errors.Count > 0) throw new AggregateException("???? ?????? ?????????????? ???????????????????????????? ?????????????? ????????????????????.", errors);
     }
+    // T7: one hosting instance of traffic prioritization for one active config. The
+    // cohort dies as a unit (GuardedVpnGateway cohort pattern): relays, the control
+    // loop and the lifetime token. Buckets need no disposal (plain state). Disposal is
+    // idempotent; the accept/tick tasks end on their own (they treat cancellation as
+    // shutdown ??? BulkRelay.RunAsync / PriorityControlLoop.StepAsync contracts).
+    private sealed class PriorityRuntime : IDisposable
+    {
+        private readonly List<IDisposable> owned = [];
+        private int disposed;
+        private readonly CancellationTokenSource lifetime;
+        public TokenBucket BackgroundBucket { get; }
+        public BulkRelay? BackgroundRelay { get; }
+        public IReadOnlyList<BulkRelay> CappedRelays { get; }
+        public IReadOnlyList<PriorityBulkEndpoint> Endpoints { get; }
+        public int BulkReturnPort { get; }
+        public int ClashApiPort { get; }
+        public string Secret { get; }
+        public PriorityRuntime(TokenBucket backgroundBucket, BulkRelay? backgroundRelay, IReadOnlyList<BulkRelay> cappedRelays,
+            int bulkReturnPort, int clashApiPort, string secret, IReadOnlyList<PriorityBulkEndpoint> endpoints,
+            PriorityControlLoop loop, CancellationTokenSource lifetime)
+        {
+            BackgroundBucket = backgroundBucket; BackgroundRelay = backgroundRelay; CappedRelays = cappedRelays;
+            BulkReturnPort = bulkReturnPort; ClashApiPort = clashApiPort; Secret = secret; Endpoints = endpoints;
+            this.lifetime = lifetime;
+            foreach (var relay in new[] { backgroundRelay }.Concat(cappedRelays)) if (relay != null) owned.Add(relay);
+            owned.Add(loop);
+            owned.Add(lifetime);
+        }
+        public void Dispose()
+        {
+            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
+            var errors = new List<Exception>();
+            try { lifetime.Cancel(); } catch (ObjectDisposedException) { }
+            foreach (var item in owned) try { item.Dispose(); } catch (Exception error) when (error is not ObjectDisposedException) { errors.Add(error); }
+            if (errors.Count > 0) throw new AggregateException("???? ?????? ?????????????? ?????????????????????????? ?????????????? ????????????????????.", errors);
+        }
+    }
 }
 public static class XrayConfig
 {

## (A) DIFF: src\NetCat.Network\TelegramService.cs
diff --git a/src/NetCat.Network/TelegramService.cs b/src/NetCat.Network/TelegramService.cs
index d40f627..3582751 100644
--- a/src/NetCat.Network/TelegramService.cs
+++ b/src/NetCat.Network/TelegramService.cs
@@ -1,25 +1,69 @@
-using System.Security.Cryptography;
+???using System.Security.Cryptography;
 using System.Text.Json;
 using NetCat.Core;
 using NetCat.Engine;
 namespace NetCat.Network;
-public sealed class TelegramService(string bin, string runtime) : IDisposable
+public sealed class TelegramService : IDisposable
 {
+    private readonly string bin, runtime;
     private readonly ProcessHost process = new();
     private readonly List<FileStream> launchFiles = [];
+    // T8-minor(3)/CONC-2a(??): serializes Start/Stop ??? a second start must not slip in
+    // between the Running check and process launch, and Stop must not race an in-flight
+    // Start (delayed start after Stop).
+    private readonly SemaphoreSlim gate = new(1, 1);
+    // Let upstream choose its connection-pool default. v1.11 uses the pool
+    // for the primary DC WebSocket path, so forcing zero disables that path.
+    private const string RunnerScript = "import sys, json\nfrom proxy.tg_ws_proxy import main\nwith open(sys.argv[1], encoding='utf-8') as f: c=json.load(f)\nsys.argv=['tg-ws-proxy','--host','127.0.0.1','--port',str(c['port']),'--secret',c['secret']]\nmain()\n";
+    public TelegramService(string bin, string runtime)
+    {
+        this.bin = bin; this.runtime = runtime;
+        process.LogObserverErrors("Telegram", line => Log?.Invoke(line));
+    }
     public bool Running => process.Running;
+    public int OwnedProcessId=>process.Id;
+    private sealed record ProxyConnection(int Port, string Link);
+    private volatile ProxyConnection? connection;
+    public bool Ready => Running && connection != null;
     public int Port { get; private set; }
-    public string Link { get; private set; } = "";
+    public string Link => Running ? connection?.Link ?? "" : "";
+    public bool TryGetProxyLink(out string link, out int port)
+    {
+        // Read a single published generation: Stop/update may clear readiness
+        // between the button binding and its already queued click handler.
+        var current = connection;
+        if (current == null || !Running) { link = ""; port = 0; return false; }
+        link = current.Link; port = current.Port; return true;
+    }
     public event Action<string>? Log;
+    // port-audit phase 3 ??5.3: bindability seam (R1 pattern; testability requirement ??7.6).
+    // Lambda form ??? method-group conversion of IsBindableTcp to Func<int,bool> is blocked
+    // by its optional probe param (CS0123; same finding as RouterService.BindableProbe).
+    public Func<int,bool> BindableProbe { get; init; } = port => PortAllocator.IsBindableTcp(port);
     public async Task StartAsync(AppSettings settings, CancellationToken ct)
+    {
+        await gate.WaitAsync(ct);
+        try { await StartCoreAsync(settings, ct); }
+        finally { gate.Release(); }
+    }
+    private async Task StartCoreAsync(AppSettings settings, CancellationToken ct)
     {
         if (Running) return;
-        if (!System.Text.RegularExpressions.Regex.IsMatch(settings.TelegramWsSecret, "^[a-fA-F0-9]{32}$")) settings.TelegramWsSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
+        connection = null;
         Port = settings.TelegramWsPort;
         if (Port is < 1 or > 65535) throw new FormatException("???????? Telegram: ???? 1 ???? 65535.");
         if (LocalListener.Owner(Port) != 0) throw new IOException($"???????? Telegram {Port} ??????????. ???????????????? ???????????? ???????? WS proxy.");
+        // port-audit phase 3 ??5.3: the Owner table is blind to WinNAT/HNS reservations (no
+        // owning PID) ??? the exclusive-bind probe is the only ground truth. NO reallocation
+        // (CALL C7 ??? tg://-link stability): a clear, actionable error instead.
+        if (!BindableProbe(Port)) throw new IOException($"???????? Telegram {Port} ???????????????????????????? ???????????????? ?????? ???????????????? (Winsock 10013). ?????????????? ???????????? ???????? WS proxy ?? ????????????????????.");
         using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();
         PrivateFiles.ProtectDirectory(runtime,new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator));
+        // NET-6a: secret policy ??? an explicit settings secret wins and is mirrored to the
+        // file; otherwise the file (ACL ??? ProtectDirectory above) is the source of truth;
+        // otherwise generate once. The file survives Stop/Dispose and startup cleanup and
+        // is never logged or written to the settings store.
+        settings.TelegramWsSecret = ResolveSecret(settings);
         try
         {
         var config = Path.Combine(runtime, "telegram.json");
@@ -27,18 +71,55 @@ public sealed class TelegramService(string bin, string runtime) : IDisposable
         await WriteLockedAsync(config, JsonSerializer.Serialize(new { port = Port, secret = settings.TelegramWsSecret }), ct);
         var runner = Path.Combine(runtime, "telegram_runner.py");
         // Upstream CLI only; no tray/UI modules are imported. Secret is not placed in the process command line.
-        await WriteLockedAsync(runner, "import sys, json\nfrom proxy.tg_ws_proxy import main\nwith open(sys.argv[1], encoding='utf-8') as f: c=json.load(f)\nsys.argv=['tg-ws-proxy','--host','127.0.0.1','--port',str(c['port']),'--secret',c['secret'],'--pool-size','0']\nmain()\n", ct);
-            process.Start(Path.Combine(bin,"tg-runtime","NetCat.Telegram.exe"), ["-I","-B","-u",runner,config]);
-            await RouterService.WaitPortAsync(Port,process,ct);
-            Link = $"tg://proxy?server=127.0.0.1&port={Port}&secret=dd{settings.TelegramWsSecret}";
+        await WriteLockedAsync(runner, RunnerScript, ct);
+            await PortStartup.RetryAsync(async attempt =>
+            {
+                try
+                {
+                    process.Start(Path.Combine(bin,"tg-runtime","NetCat.Telegram.exe"), ["-I","-B","-u",runner,config]);
+                    await RouterService.WaitPortAsync(Port,process,ct);
+                    return true;
+                }
+                catch (Exception ex) when (attempt < 2 && (ex.Message.Contains("10013") || ex.Message.Contains("WinError 10013")))
+                {
+                    await process.StopAsync();
+                    await Task.Delay(100, ct);
+                    throw new PortCollisionException("Tg-runtime socketpair collision: " + ex.Message);
+                }
+            }, ct, attempts: 3);
+            connection = new(Port, $"tg://proxy?server=127.0.0.1&port={Port}&secret=dd{settings.TelegramWsSecret}");
             Log?.Invoke($"Telegram WS proxy ?????????????? ?? ????????: 127.0.0.1:{Port}");
         }
-        catch { await StopAsync(); throw; }
+        catch { await StopCoreAsync(); throw; }
+    }
+    private string ResolveSecret(AppSettings settings)
+    {
+        var path = Path.Combine(runtime, "telegram-secret.txt");
+        if (System.Text.RegularExpressions.Regex.IsMatch(settings.TelegramWsSecret, "^[a-fA-F0-9]{32}$"))
+        {
+            File.WriteAllText(path, settings.TelegramWsSecret);
+            return settings.TelegramWsSecret;
+        }
+        if (File.Exists(path))
+        {
+            var stored = File.ReadAllText(path).Trim();
+            if (System.Text.RegularExpressions.Regex.IsMatch(stored, "^[a-fA-F0-9]{32}$")) return stored;
+        }
+        var generated = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
+        File.WriteAllText(path, generated);
+        return generated;
     }
     public async Task StopAsync()
     {
+        await gate.WaitAsync();
+        try { await StopCoreAsync(); }
+        finally { gate.Release(); }
+    }
+    private async Task StopCoreAsync()
+    {
+        connection = null;
         try { await process.StopAsync(); }
-        finally { Link=""; ReleaseLaunchFiles(); PrivateFiles.DeleteSecrets(runtime,"telegram.json","telegram_runner.py"); }
+        finally { ReleaseLaunchFiles(); PrivateFiles.DeleteSecrets(runtime,"telegram.json","telegram_runner.py"); }
     }
     private async Task WriteLockedAsync(string path,string text,CancellationToken ct)
     {
@@ -47,5 +128,5 @@ public sealed class TelegramService(string bin, string runtime) : IDisposable
         await file.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text),ct);await file.FlushAsync(ct);
     }
     private void ReleaseLaunchFiles(){foreach(var file in launchFiles)file.Dispose();launchFiles.Clear();}
-    public void Dispose() { process.Dispose(); ReleaseLaunchFiles(); PrivateFiles.DeleteSecrets(runtime,"telegram.json","telegram_runner.py"); }
+    public void Dispose() { connection = null; process.Dispose(); ReleaseLaunchFiles(); PrivateFiles.DeleteSecrets(runtime,"telegram.json","telegram_runner.py"); }
 }

## (A) DIFF: src\NetCat.Network\TorService.cs
(no diff vs HEAD - untracked or unchanged)

## (A) DIFF: src\NetCat.Network\PortStartup.cs
diff --git a/src/NetCat.Network/PortStartup.cs b/src/NetCat.Network/PortStartup.cs
index 8ae10a4..6d9ddc9 100644
--- a/src/NetCat.Network/PortStartup.cs
+++ b/src/NetCat.Network/PortStartup.cs
@@ -1,29 +1,175 @@
 using System.Net.Sockets;
 using System.Net;
-using System.Security.Cryptography;
 namespace NetCat.Network;
 
-public sealed class PortCollisionException(string message):IOException(message);
+public sealed class PortCollisionException(string message):IOException(message)
+{
+    public int Attempts { get; init; }
+    public SocketError LastSocketError { get; init; }
+    public int NativeErrorCode { get; init; }
+}
+public sealed class SocketResourceExhaustedException : IOException
+{
+    public SocketError SocketErrorCode { get; }
+    public int NativeErrorCode { get; }
+    public string Operation { get; }
+    public int Attempts { get; }
+    public SocketResourceExhaustedException(SocketException cause, string operation, int attempts)
+        : base($"?????????????????? ?????????????? ?????????????? ?????????????????? ({operation}; Winsock {cause.NativeErrorCode}). ?????????????????? ?????????? ?????????????? ???????????? ??????????????????; ?????????????????? ?????????????????? ???????????? ???? ??????????????????????.", cause)
+    { SocketErrorCode = cause.SocketErrorCode; NativeErrorCode = cause.NativeErrorCode; Operation = operation; Attempts = attempts; }
+}
 public static class PortStartup
 {
+    public static TcpListener BindTcp(Func<int>? choosePort = null)
+    {
+        for (int attempt = 0; attempt < 50; attempt++)
+        {
+            TcpListener? t = null;
+            try
+            {
+                int p = choosePort?.Invoke() ?? PortAllocator.NextCandidate();
+                t = new TcpListener(IPAddress.Loopback, p) { ExclusiveAddressUse = true };
+                t.Start();
+                return t;
+            }
+            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
+            {
+                t?.Stop();
+            }
+        }
+        // port-audit phase 3 ??5.4 (R3): bounded picker-retry ??FallbackAttempts ??? twin of
+        // BindLoopbackUdpFallback (T26 C1 precedent) ??? instead of single-shot bind(:0).
+        // No wide tier for TCP-only (C5 asymmetry, documented not fixed): BindTcp callers
+        // already sit under Distinct(8)/cohort-rollback/RetryAsync.
+        return PortAllocator.BindTcpPickerFallback();
+    }
+
+    public static async Task<TcpClient> ConnectLoopbackAsync(IPEndPoint endpoint, CancellationToken ct)
+    {
+        for (int attempt = 0; attempt < 30; attempt++)
+        {
+            var tcp = new TcpClient(AddressFamily.InterNetwork);
+            try
+            {
+                // Explicit random bind avoids sequential OS ephemeral ports hitting Hyper-V/WinNAT excluded ranges (WSAEACCES).
+                if (attempt > 0)
+                {
+                    int localPort = PortAllocator.NextCandidate();
+                    tcp.Client.Bind(new IPEndPoint(IPAddress.Loopback, localPort));
+                }
+                await tcp.ConnectAsync(endpoint, ct).ConfigureAwait(false);
+                return tcp;
+            }
+            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse && attempt < 29)
+            {
+                tcp.Dispose();
+            }
+            catch
+            {
+                tcp.Dispose();
+                throw;
+            }
+        }
+        throw new SocketException((int)SocketError.AccessDenied);
+    }
+
+    public static UdpClient BindLoopbackUdp(Func<int>? choosePort = null)
+    {
+        for (int attempt = 0; attempt < 50; attempt++)
+        {
+            UdpClient? u = null;
+            try
+            {
+                int p = choosePort?.Invoke() ?? PortAllocator.NextCandidate();
+                u = new UdpClient(AddressFamily.InterNetwork);
+                u.Client.ExclusiveAddressUse = true;
+                u.Client.Bind(new IPEndPoint(IPAddress.Loopback, p));
+                return u;
+            }
+            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
+            {
+                u?.Dispose();
+            }
+        }
+        // T26 C1 (HANDOFF-5000 ??6.1): the last-resort bind(:0) used to be a
+        // single shot ??? the OS picker cursor can sit inside an HNS reserved
+        // chunk (WSAEACCES bursts), so the fallback was the remaining single
+        // point of failure on the UDP-relay path. Now bounded like the rest.
+        return BindLoopbackUdpFallbackCore(
+            () => new UdpClient(AddressFamily.InterNetwork),
+            (client, endpoint) => client.Client.Bind(endpoint),
+            FallbackAttempts);
+    }
+
+    internal const int FallbackAttempts = 10;
+    internal static UdpClient BindLoopbackUdpFallbackCore(Func<UdpClient> create, Action<UdpClient, IPEndPoint> bind, int attempts)
+    {
+        SocketException? lastDenied = null;
+        for (int attempt = 0; attempt < attempts; attempt++)
+        {
+            UdpClient? client = null;
+            try
+            {
+                client = create();
+                client.Client.ExclusiveAddressUse = true;
+                bind(client, new IPEndPoint(IPAddress.Loopback, 0));
+                return client;
+            }
+            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
+            {
+                client?.Dispose();
+                lastDenied = e;
+            }
+            catch
+            {
+                client?.Dispose();
+                throw;
+            }
+        }
+        throw lastDenied ?? new SocketException((int)SocketError.AccessDenied);
+    }
+
     // TCP and UDP have independent allocation/exclusion tables. These listeners
     // require the same numerical port for BOTH transports; retain both leases.
-    // Random sampling avoids walking a long contiguous exclusion in one protocol;
-    // the actual exclusive binds, not the candidate number/range, establish ownership.
+    // The OS selects a UDP candidate; the actual exclusive binds in both
+    // protocols, not a previously observed free number, establish ownership.
+    // port-audit phase 3 ??5.2: raw allocator ??? pinned semantics (Candidate21AllocatorTests),
+    // kept for tests/explicit candidates. Production: use PortAllocator.BindTcpUdpStaged
+    // (staged tiers random-high ??? OS-picker ??? wide + Discord-range avoidance).
     public static (TcpListener Tcp, UdpClient Udp) BindTcpUdp(Func<int>? choosePort = null)
+        => BindTcpUdpCore(choosePort ?? (() => PortAllocator.NextCandidate()),
+            (client, endpoint) => client.Client.Bind(endpoint), listener => listener.Start());
+
+    internal static (TcpListener Tcp, UdpClient Udp) BindTcpUdpCore(Func<int>? choosePort,
+        Action<UdpClient, IPEndPoint> bindUdp, Action<TcpListener> startTcp)
     {
+        SocketException? last = null;
+        int denied = 0, occupied = 0;
         for (int attempt = 0; attempt < 100; attempt++)
         {
-            int port = choosePort?.Invoke() ?? RandomNumberGenerator.GetInt32(49152, 65536);
-            var tcp = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
-            var udp = new UdpClient(AddressFamily.InterNetwork);
-            udp.Client.ExclusiveAddressUse = true;
-            try { tcp.Start(); udp.Client.Bind(tcp.LocalEndpoint); return (tcp, udp); }
+            TcpListener? tcp = null; UdpClient? udp = null; bool transferred = false;
+            string operation = "UDP socket";
+            try
+            {
+                int candidate = choosePort?.Invoke() ?? PortAllocator.NextCandidate();
+                udp = new UdpClient(AddressFamily.InterNetwork);
+                udp.Client.ExclusiveAddressUse = true;
+                operation = "UDP bind";
+                bindUdp(udp, new IPEndPoint(IPAddress.Loopback, candidate));
+                operation = "TCP bind";
+                tcp = new TcpListener((IPEndPoint)udp.Client.LocalEndPoint!) { ExclusiveAddressUse = true };
+                startTcp(tcp);
+                transferred = true;
+                return (tcp, udp);
+            }
+            catch (SocketException e) when (e.SocketErrorCode is SocketError.NoBufferSpaceAvailable or SocketError.TooManyOpenSockets)
+            { throw new SocketResourceExhaustedException(e, operation, attempt + 1); }
             catch (SocketException e) when (e.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
-            { tcp.Stop(); udp.Dispose(); }
-            catch { tcp.Stop(); udp.Dispose(); throw; }
+            { last = e; if (e.SocketErrorCode == SocketError.AccessDenied) denied++; else occupied++; }
+            finally { if (!transferred) { tcp?.Stop(); udp?.Dispose(); } }
         }
-        throw new PortCollisionException("???? ?????????????? ?????????????????? ???????????????????? TCP/UDP-???????? ?????????? 100 ??????????????.");
+        throw new PortCollisionException($"???? ?????????????? ?????????????????? ???????????????????? TCP/UDP-???????? ?????????? 100 ?????????????? (????????????: {occupied}; ??????????????????: {denied}; Winsock {last?.NativeErrorCode}).")
+            { Attempts = 100, LastSocketError = last?.SocketErrorCode ?? SocketError.SocketError, NativeErrorCode = last?.NativeErrorCode ?? 0 };
     }
     public static int Distinct(Func<int> allocate,params int?[] excluded)
     {
@@ -42,8 +188,8 @@ public static class PortStartup
         {
             ct.ThrowIfCancellationRequested();
             try{return await start(i);}
-            catch(PortCollisionException)when(i+1<attempts) { }
-            catch(SocketException e)when(e.SocketErrorCode==SocketError.AddressAlreadyInUse && i+1<attempts) { }
+            catch(PortCollisionException)when(i+1<attempts) { await Task.Delay(100, ct); }
+            catch(SocketException e)when(e.SocketErrorCode==SocketError.AddressAlreadyInUse && i+1<attempts) { await Task.Delay(100, ct); }
         }
     }
 }

## (A) DIFF: src\NetCat.Network\OpenVpnService.cs
diff --git a/src/NetCat.Network/OpenVpnService.cs b/src/NetCat.Network/OpenVpnService.cs
index 5e2dbc9..d390d0e 100644
--- a/src/NetCat.Network/OpenVpnService.cs
+++ b/src/NetCat.Network/OpenVpnService.cs
@@ -12,9 +12,15 @@ namespace NetCat.Network;
 public sealed record OpenVpnPreflightResult(bool Success, bool LegacyUsed, string? Warning, string? Error);
 public sealed class OpenVpnLegacyCryptoException(string message) : InvalidOperationException(message);
 
-public sealed class OpenVpnService(string executable, string runtime) : IDisposable, IOpenVpnRuntime
+public sealed class OpenVpnService : IDisposable, IOpenVpnRuntime
 {
+    private readonly string executable, runtime;
     private readonly ProcessHost host = new();
+    public OpenVpnService(string executable, string runtime)
+    {
+        this.executable = executable; this.runtime = runtime;
+        host.LogObserverErrors("OpenVPN", line => Log?.Invoke(line));
+    }
     private OpenVpnDestinationLeases? destinationLeases;
     public OpenVpnDestinationLeases DestinationLeases
     {
@@ -477,9 +483,9 @@ public sealed class OpenVpnService(string executable, string runtime) : IDisposa
             processLifetime?.Cancel();
         }
         reconnectWatchdog?.Dispose(); reconnectWatchdog=null;
-        clearPendingCandidate?.Invoke();clearPendingCandidate=null;
         monitor?.Invalidate(); monitor?.Dispose(); monitor = null;
         if (parser != null) { host.Line -= parser; parser = null; }
+        clearPendingCandidate?.Invoke();clearPendingCandidate=null;
         host.Exited -= OnProcessExited; readyLink.TrySetCanceled();
         try
         {
@@ -569,11 +575,31 @@ public sealed class OpenVpnService(string executable, string runtime) : IDisposa
         return TryGetContiguousCidr(mask, out var cidr) ? cidr : 0;
     }
 
-    public static int FreePort() { var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return port; }
+    public static int FreePort()
+    {
+        for (int i = 0; i < 50; i++)
+        {
+            TcpListener? listener = null;
+            try
+            {
+                int candidate = PortAllocator.NextCandidate();
+                listener = new TcpListener(IPAddress.Loopback, candidate) { ExclusiveAddressUse = true };
+                listener.Start();
+                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
+                listener.Stop();
+                return port;
+            }
+            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
+            {
+                listener?.Stop();
+            }
+        }
+        return FreeTcpUdpPort();
+    }
 
     public static int FreeTcpUdpPort()
     {
-        var pair = PortStartup.BindTcpUdp();
+        var pair = PortAllocator.BindTcpUdpStaged();
         try { return ((IPEndPoint)pair.Tcp.LocalEndpoint).Port; }
         finally { pair.Tcp.Stop(); pair.Udp.Dispose(); }
     }

## (A) DIFF: src\NetCat.Network\CorporateDnsGuard.cs
diff --git a/src/NetCat.Network/CorporateDnsGuard.cs b/src/NetCat.Network/CorporateDnsGuard.cs
index d1ff170..ec063ff 100644
--- a/src/NetCat.Network/CorporateDnsGuard.cs
+++ b/src/NetCat.Network/CorporateDnsGuard.cs
@@ -2,6 +2,7 @@ using System.Net;
 using System.Net.Sockets;
 using System.Text;
 using NetCat.Core;
+using NetCat.Engine;
 
 namespace NetCat.Network;
 
@@ -14,7 +15,12 @@ public sealed class CorporateDnsGuard : IDisposable
     private readonly CancellationTokenSource lifetime = new();
     private readonly SemaphoreSlim capacity = new(256);
     private readonly Endpoint direct, vpn;
+    private readonly Func<UdpClient, CancellationToken, ValueTask<UdpReceiveResult>> receiveUdp;
+    private readonly Func<TcpListener, CancellationToken, ValueTask<TcpClient>> acceptTcp;
     public CorporateDomainGuard DomainGuard { get; }
+    // NET-2a: supervisory output ??? loop restarts with their reasons. Wired by
+    // RouterService into the shared diagnostic log; null keeps the guard quiet.
+    public Action<string>? Log { get; set; }
 
     private sealed class Endpoint(TcpListener tcp, UdpClient udp, int returnPort)
     {
@@ -24,18 +30,29 @@ public sealed class CorporateDnsGuard : IDisposable
         public int Port => ((IPEndPoint)Tcp.LocalEndpoint).Port;
     }
     private readonly HashSet<int> retiredReturns = [];
+    internal sealed record ReturnPorts(int Direct, int Vpn);
     public void RestoreReturnPorts(int directPort,int vpnPort)
     { lock(gate) { direct.ReturnPort=directPort;vpn.ReturnPort=vpnPort; } }
 
     public void ReallocateReturnPorts(params int[] excluded)
+        => CommitReturnPorts(PlanReturnPorts(OpenVpnService.FreeTcpUdpPort, excluded));
+
+    internal ReturnPorts PlanReturnPorts(Func<int> allocate, params int[] excluded)
+    {
+        lock (gate)
+        {
+            var taken = retiredReturns.Concat(excluded).Concat([DirectPort, VpnPort, direct.ReturnPort, vpn.ReturnPort]).Select(p => (int?)p).ToArray();
+            int nextDirect = PortStartup.Distinct(allocate, taken);
+            int nextVpn = PortStartup.Distinct(allocate, taken.Append(nextDirect).ToArray());
+            return new(nextDirect, nextVpn);
+        }
+    }
+    internal void CommitReturnPorts(ReturnPorts ports)
     {
         lock (gate)
         {
             retiredReturns.Add(direct.ReturnPort); retiredReturns.Add(vpn.ReturnPort);
-            var taken = retiredReturns.Concat(excluded).Append(DirectPort).Append(VpnPort).Select(p => (int?)p).ToArray();
-            int nextDirect = PortStartup.Distinct(OpenVpnService.FreeTcpUdpPort, taken);
-            int nextVpn = PortStartup.Distinct(OpenVpnService.FreeTcpUdpPort, taken.Append(nextDirect).ToArray());
-            direct.ReturnPort = nextDirect; vpn.ReturnPort = nextVpn;
+            direct.ReturnPort = ports.Direct; vpn.ReturnPort = ports.Vpn;
         }
     }
 
@@ -44,8 +61,12 @@ public sealed class CorporateDnsGuard : IDisposable
     public int DirectReturnPort => direct.ReturnPort;
     public int VpnReturnPort => vpn.ReturnPort;
 
-    public CorporateDnsGuard(CorporateDomainGuard? domainGuard = null, Func<int>? allocatePort = null, IReadOnlyCollection<int>? excludedPorts = null)
+    public CorporateDnsGuard(CorporateDomainGuard? domainGuard = null, Func<int>? allocatePort = null, IReadOnlyCollection<int>? excludedPorts = null,
+        Func<UdpClient, CancellationToken, ValueTask<UdpReceiveResult>>? receiveUdp = null,
+        Func<TcpListener, CancellationToken, ValueTask<TcpClient>>? acceptTcp = null)
     {
+        this.receiveUdp = receiveUdp ?? ((socket, ct) => socket.ReceiveAsync(ct));
+        this.acceptTcp = acceptTcp ?? ((listener, ct) => listener.AcceptTcpClientAsync(ct));
         DomainGuard = domainGuard ?? new();
         var excluded = excludedPorts ?? Array.Empty<int>();
         direct = Bind(allocatePort, excluded);
@@ -59,14 +80,46 @@ public sealed class CorporateDnsGuard : IDisposable
             direct.Udp.Dispose();
             throw;
         }
-        _ = UdpLoop(direct); _ = UdpLoop(vpn); _ = TcpLoop(direct); _ = TcpLoop(vpn);
+        _ = Supervise("udp-direct", () => UdpLoop(direct)); _ = Supervise("udp-vpn", () => UdpLoop(vpn));
+        _ = Supervise("tcp-direct", () => TcpLoop(direct)); _ = Supervise("tcp-vpn", () => TcpLoop(vpn));
+    }
+
+    // NET-2a: the four loops are fire-and-forget for the guard's lifetime. An
+    // unexpected failure used to end a loop silently: its port stayed bound but
+    // deaf and the reason reached no log. The supervisor owns that decision ???
+    // every crash is logged with its reason and the loop restarts with a
+    // bounded backoff; cancellation ends the supervision quietly.
+    private async Task Supervise(string loop, Func<Task> body)
+    {
+        var ct = lifetime.Token;
+        var delay = 100;
+        while (!ct.IsCancellationRequested)
+        {
+            var started = Environment.TickCount64;
+            try { await body().ConfigureAwait(false); return; }
+            catch (Exception e)
+            {
+                if (ct.IsCancellationRequested) return;
+                // A failing log slot must not fault the supervision itself.
+                try { Log?.Invoke($"DNS_GUARD_LOOP_RESTART loop={loop} error={e.GetType().Name} reason={Reason(e)}"); }
+                catch (Exception) { }
+                // A loop that served for a while restarts promptly; the growing
+                // delay applies to consecutive crashes only (cap 1 s).
+                delay = Environment.TickCount64 - started < 1000 ? Math.Min(delay * 2, 1000) : 100;
+                try { await Task.Delay(delay, ct).ConfigureAwait(false); }
+                catch (Exception shutdown) when (shutdown is OperationCanceledException or ObjectDisposedException) { return; }
+            }
+        }
     }
 
+    private static string Reason(Exception e) =>
+        e is SocketException se ? se.SocketErrorCode.ToString() : ProcessHost.Redact(e.Message);
+
     private static Endpoint Bind(Func<int>? allocatePort, IReadOnlyCollection<int> excluded)
     {
         for (int attempt = 0; attempt < 20; attempt++)
         {
-            var (tcp, udp) = PortStartup.BindTcpUdp();
+            var (tcp, udp) = PortAllocator.BindTcpUdpStaged();
             try
             {
                 int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
@@ -75,7 +128,7 @@ public sealed class CorporateDnsGuard : IDisposable
                 int returnPort = PortStartup.Distinct(allocatePort ?? OpenVpnService.FreeTcpUdpPort, excludedArray);
                 return new(tcp, udp, returnPort);
             }
-            catch (SocketException)
+            catch (SocketException e) when (e.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
             {
                 tcp.Stop();
                 udp.Dispose();
@@ -123,7 +176,7 @@ public sealed class CorporateDnsGuard : IDisposable
     {
         string name;
         try { name = Question(query); } catch (IOException) { return Refused(query); }
-        using var upstream = new UdpClient(AddressFamily.InterNetwork); upstream.Connect(IPAddress.Loopback, endpoint.ReturnPort);
+        using var upstream = SocketStartup.CreateLoopbackUdp(u => u.Connect(IPAddress.Loopback, endpoint.ReturnPort));
         using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(3));
         long started; ValueTask<int> send;
         lock (gate)
@@ -148,8 +201,42 @@ public sealed class CorporateDnsGuard : IDisposable
 
     private async Task UdpLoop(Endpoint endpoint)
     {
-        try { while (!lifetime.IsCancellationRequested) { var q = await endpoint.Udp.ReceiveAsync(lifetime.Token); if (!IPAddress.IsLoopback(q.RemoteEndPoint.Address) || !capacity.Wait(0)) continue; _ = AnswerUdp(endpoint, q); } }
-        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { }
+        var ct = lifetime.Token;
+        var retryDelay = 100;
+        try
+        {
+            while (!ct.IsCancellationRequested)
+            {
+                UdpReceiveResult q;
+                try
+                {
+                    q = await receiveUdp(endpoint.Udp, ct).ConfigureAwait(false);
+                    retryDelay = 100;
+                }
+                catch (SocketException e) when (e.SocketErrorCode is
+                    SocketError.NoBufferSpaceAvailable or SocketError.ConnectionAborted or SocketError.ConnectionReset or
+                    SocketError.ConnectionRefused or SocketError.NetworkReset or
+                    SocketError.NetworkDown or SocketError.Interrupted or SocketError.TryAgain or SocketError.TimedOut)
+                {
+                    // Resource exhaustion and UDP ICMP errors do not invalidate
+                    // this bound listener. Keep ownership and resume receiving
+                    // after resources recover; never spin or outlive disposal.
+                    await Task.Delay(retryDelay, ct).ConfigureAwait(false);
+                    retryDelay = Math.Min(retryDelay * 2, 1000);
+                    continue;
+                }
+                if (!IPAddress.IsLoopback(q.RemoteEndPoint.Address) || !capacity.Wait(0)) continue;
+                _ = AnswerUdp(endpoint, q);
+            }
+        }
+        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException)
+        {
+            // NET-2a: this family ends the loop on shutdown; anything else
+            // (e.g. HostUnreachable outside the retry filter) is rethrown so the
+            // supervisor logs the reason and restarts the loop instead of leaving
+            // the bound port deaf forever.
+            if (!ct.IsCancellationRequested) throw;
+        }
     }
 
     private async Task AnswerUdp(Endpoint endpoint, UdpReceiveResult q)
@@ -161,8 +248,13 @@ public sealed class CorporateDnsGuard : IDisposable
 
     private async Task TcpLoop(Endpoint endpoint)
     {
-        try { while (!lifetime.IsCancellationRequested) { var client = await endpoint.Tcp.AcceptTcpClientAsync(lifetime.Token); if (!capacity.Wait(0)) { client.Dispose(); continue; } _ = AnswerTcp(endpoint, client); } }
-        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { }
+        try { while (!lifetime.IsCancellationRequested) { var client = await TcpListenerRecovery.AcceptAsync(endpoint.Tcp, lifetime.Token, acceptTcp); if (!capacity.Wait(0)) { client.Dispose(); continue; } _ = AnswerTcp(endpoint, client); } }
+        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException)
+        {
+            // NET-2a: as in UdpLoop ??? shutdown ends the loop quietly; anything
+            // else is rethrown so the supervisor logs it and restarts the loop.
+            if (!lifetime.IsCancellationRequested) throw;
+        }
     }
 
     private async Task AnswerTcp(Endpoint endpoint, TcpClient client)

## (A) DIFF: src\NetCat.Network\OpenVpnGatewayLease.cs
diff --git a/src/NetCat.Network/OpenVpnGatewayLease.cs b/src/NetCat.Network/OpenVpnGatewayLease.cs
index 9c48f27..9710a6d 100644
--- a/src/NetCat.Network/OpenVpnGatewayLease.cs
+++ b/src/NetCat.Network/OpenVpnGatewayLease.cs
@@ -36,7 +36,7 @@ internal sealed class OpenVpnGatewayLease : IDisposable
     }
     private static (TcpListener, UdpClient) Bind()
     {
-        return PortStartup.BindTcpUdp();
+        return PortAllocator.BindTcpUdpStaged();
     }
     public OpenVpnGatewayLease()
     {
@@ -70,7 +70,7 @@ internal sealed class OpenVpnGatewayLease : IDisposable
         {
             while (!lifetime.IsCancellationRequested)
             {
-                var client = await listener.AcceptTcpClientAsync(lifetime.Token).ConfigureAwait(false);
+                var client = await TcpListenerRecovery.AcceptAsync(listener, lifetime.Token).ConfigureAwait(false);
                 RelayGeneration? target; lock (gate) target = current;
                 if (reject || target == null) client.Dispose(); else _ = RelayTcpAsync(client, target);
             }
@@ -80,15 +80,25 @@ internal sealed class OpenVpnGatewayLease : IDisposable
     private static async Task RelayTcpAsync(TcpClient client, RelayGeneration target)
     {
         using (client)
-        using (var backend = new TcpClient(AddressFamily.InterNetwork))
         using (var stop = CancellationTokenSource.CreateLinkedTokenSource(target.Stop.Token))
         {
+            TcpClient? backend = null;
             try
             {
-                await backend.ConnectAsync(IPAddress.Loopback, target.Port, stop.Token).ConfigureAwait(false);
-                await TcpRelay.CopyAsync(client,backend,stop.Token).ConfigureAwait(false);
+                backend = await PortStartup.ConnectLoopbackAsync(new IPEndPoint(IPAddress.Loopback, target.Port), stop.Token).ConfigureAwait(false);
+            }
+            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
+            {
+                return;
+            }
+            using (backend)
+            {
+                try
+                {
+                    await TcpRelay.CopyAsync(client, backend, stop.Token).ConfigureAwait(false);
+                }
+                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
             }
-            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
         }
     }
     private async Task ReadUdpAsync()
@@ -109,7 +119,7 @@ internal sealed class OpenVpnGatewayLease : IDisposable
                     {
                         // Bound resource use; overflow fails closed rather than leaking.
                         if (target.Clients.Count >= 256) continue;
-                        var backend = new UdpClient(AddressFamily.InterNetwork); backend.Connect(IPAddress.Loopback, target.Port);
+                        var backend = SocketStartup.CreateLoopbackUdp(c => c.Connect(IPAddress.Loopback, target.Port));
                         session = new(backend,TimeProvider.GetTimestamp());target.Clients[packet.RemoteEndPoint] = session;
                         _ = ReturnUdpAsync(target, session, packet.RemoteEndPoint);
                     }

## (A) DIFF: src\NetCat.Network\SocketStartup.cs
(no diff vs HEAD - untracked or unchanged)

## (B) NEW FILE: src\NetCat.Network\PortAllocator.cs
using System.Net;
using System.Net.Sockets;
namespace NetCat.Network;

// Port bindability + allocation (port-audit design §5.1, phase 3). Ground truth for port
// availability is an exclusive-bind probe: WinNAT/HNS reservations (excludedportrange) have
// NO owning process, so table-based LocalListener.Owner is blind to them. This file is the
// single home of all NEW phase-3 production code; raw PortStartup allocators stay untouched
// (pinned semantics - Candidate21AllocatorTests/NovemberSocketTests).
public static class PortAllocator
{
    // Discord voice/media range, protected by the routing rule (SingBoxConfig.cs:223) and
    // zapret arguments (ZapretArguments.cs:61,66). NetCat does not squat on it itself -
    // "port separation" lives in code, not in manual (non-persistent) host exclusions.
    public static readonly (int Lo, int Hi)[] AvoidedRanges = [(50000, 50100)];

    public static bool IsAvoided(int port)
    {
        foreach (var (lo, hi) in AvoidedRanges)
            if (port >= lo && port <= hi) return true;
        return false;
    }

    // Ground truth: exclusive bind on loopback - exactly what a single-shot consumer
    // (sing-box inbound) does. Stricter than the consumer (ExclusiveAddressUse=true):
    // probe success ? consumer success (except TOCTOU - covered by the retry path).
    // Bindability is NEVER cached - the probe runs per decision, so exclusion changes and
    // reboots are reflected immediately (configured-first auto-return).
    public static bool IsBindableTcp(int port, Func<int, bool>? probe = null)
    {
        try
        {
            return (probe ?? BindProbe)(port);
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
        {
            return false; // Reserved (WinNAT/excludedportrange) or held by another listener.
        }
        catch
        {
            // C9 fail-open: the lower safety net is the existing FATAL?WaitPortAsync?retry path;
            // fail-closed here would drive reallocations on false positives.
            return true;
        }
    }

    private static bool BindProbe(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        try
        {
            listener.Start();
            return true;
        }
        finally
        {
            listener.Stop();
        }
    }

    internal const int HighLo = 49152;
    internal const int HighHi = 65536; // exclusive
    internal const int WideLo = 1024;
    // Bounded reject-resample budget: a single draw hits the avoided range with ~0.6%
    // probability (101 of 16384 ports in the high range); ten consecutive draws ? 6e-22.
    internal const int MaxAvoidedRedraws = 10;

    // Candidate: random [49152,65536) minus avoided ranges, bounded reject-resample.
    internal static int NextCandidate(Func<int>? rng = null) => NextCandidateInRange(HighLo, HighHi, rng);

    // Same generation over an explicit range (tier 3 uses [1024,49152)); rng seam replaces
    // the raw draw (returns a candidate in-range) for deterministic tests. After the bound is
    // exhausted the last draw is returned as-is - documented, practically unreachable.
    internal static int NextCandidateInRange(int lo, int hi, Func<int>? rng = null)
    {
        for (int draw = 0; ; draw++)
        {
            int port = rng?.Invoke() ?? System.Security.Cryptography.RandomNumberGenerator.GetInt32(lo, hi);
            if (!IsAvoided(port) || draw + 1 >= MaxAvoidedRedraws) return port;
        }
    }

    // Staged TCP+UDP allocator: tier 1 random-high ? tier 2 OS-picker(:0) ? tier 3 wide.
    // Worst case under Distinct(8): 8×(100+100+300)=4000 binds ? <2 s, and only on a
    // pathological host; on a normal host tier 1 answers, exactly like today.
    public static (TcpListener Tcp, UdpClient Udp) BindTcpUdpStaged()
        => BindTcpUdpStagedCore(() => NextCandidate(), () => 0, () => NextCandidateInRange(WideLo, HighLo),
            (client, endpoint) => client.Client.Bind(endpoint), listener => listener.Start());

    // BindTcpUdpCore's attempt budget is NOT parameterized (pinned semantics - 100 attempts,
    // PortStartup.cs:143/:166/:167), so the tier budgets below describe Core's built-in loop;
    // tier 3 reaches its 300 budget via an outer ×3 wrap (minimal diff, Core untouched).
    internal const int CoreBudget = 100;
    internal const int Tier1Budget = CoreBudget; // tier 1: random [49152,65536) \ avoided - current behavior (5fcabf0)
    internal const int Tier2Budget = CoreBudget; // tier 2: OS-picker bind(:0) - the OS cursor walks through excluded chunks (T26 C1); avoids nothing (OS choice) - accepted residual, rare tier
    internal const int Tier3Budget = 300;        // tier 3: random [1024,49152) \ avoided - last resort on a pathological host
    internal const int Tier3Rounds = Tier3Budget / CoreBudget;

    internal static (TcpListener, UdpClient) BindTcpUdpStagedCore(Func<int> tier1Candidate, Func<int> tier2Candidate, Func<int> tier3Candidate, Action<UdpClient, IPEndPoint> bindUdp, Action<TcpListener> startTcp)
    {
        // Tier transitions happen ONLY on PortCollisionException; SocketResourceExhaustedException
        // (NoBufferSpace/TooManyOpenSockets) propagates immediately - extra binds only worsen it.
        try { return PortStartup.BindTcpUdpCore(tier1Candidate, bindUdp, startTcp); }
        catch (PortCollisionException) { }
        try { return PortStartup.BindTcpUdpCore(tier2Candidate, bindUdp, startTcp); }
        catch (PortCollisionException) { }
        PortCollisionException last = null!;
        for (int round = 0; round < Tier3Rounds; round++)
        {
            try { return PortStartup.BindTcpUdpCore(tier3Candidate, bindUdp, startTcp); }
            catch (PortCollisionException e) { last = e; }
        }
        // Terminal failure carries the diagnostics (closes findings §8.5) - without a netsh
        // subprocess: budgets/ranges interpolated from the tier CONSTANTS (diagnostics-consistency).
        throw new PortCollisionException(
            $"?? ??????? ????????? ?????????? TCP/UDP-????: ????????? ??? ????????? (????????? ???????? {HighLo}-{HighHi - 1} - {Tier1Budget} ???????; ????? ?? - {Tier2Budget}; ??????????? ???????? {WideLo}-{HighLo - 1} - {Tier3Budget}). ????????, ???? ??????????? ????? ????? ?????? - ?????????: netsh int ipv4 show excludedportrange protocol=tcp (? protocol=udp).")
        { Attempts = Tier1Budget + Tier2Budget + Tier3Budget, LastSocketError = last.LastSocketError, NativeErrorCode = last.NativeErrorCode };
    }

    // Bounded picker-retry for TCP (twin of BindLoopbackUdpFallbackCore, PortStartup.cs:103-128;
    // design §5.4 - R3 symmetry with T26 C1). No wide tier for TCP-only (C5): BindTcp already
    // has Distinct(8)/cohort-rollback/RetryAsync above it; the asymmetry is documented, not fixed.
    public static TcpListener BindTcpPickerFallback(int attempts = PortStartup.FallbackAttempts)
        => BindTcpPickerFallbackCore(() => new TcpListener(IPAddress.Loopback, 0), listener => listener.Start(), attempts);

    internal static TcpListener BindTcpPickerFallbackCore(Func<TcpListener> create, Action<TcpListener> bind, int attempts)
    {
        SocketException? lastDenied = null;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            TcpListener? listener = null;
            try
            {
                listener = create();
                listener.ExclusiveAddressUse = true;
                bind(listener);
                return listener;
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
            {
                listener?.Stop();
                lastDenied = e;
            }
            catch
            {
                listener?.Stop();
                throw;
            }
        }
        throw lastDenied ?? new SocketException((int)SocketError.AccessDenied);
    }
}

## (B) NEW FILE: tests\NetCat.Tests\PortAllocatorTests.cs
using System.Net;
using System.Net.Sockets;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Phase 3 task 1 (design §7.1/§7.2): bindability probe + candidate generation.
// Seams: injected probe / injected rng - deterministic on a stock host.
public sealed class PortAllocatorTests
{
    [Fact]
    public void IsAvoided_CoversDiscordRangeInclusive()
    {
        Assert.True(PortAllocator.IsAvoided(50000));
        Assert.True(PortAllocator.IsAvoided(50100));
        Assert.True(PortAllocator.IsAvoided(50050));
        Assert.False(PortAllocator.IsAvoided(49999));
        Assert.False(PortAllocator.IsAvoided(50101));
    }

    [Fact]
    public void IsBindableTcp_FreePort_RealProbeTrue()
    {
        int port = TestSockets.SafePort();
        Assert.True(PortAllocator.IsBindableTcp(port));
    }

    [Fact]
    public void IsBindableTcp_SelfHeldPort_False()
    {
        // A listener we hold makes the port not-bindable - the probe is stricter than
        // ownership tables: an exclusive bind fails even though the port "has an owner".
        using var holder = TestSockets.CreateSafeListener();
        int port = ((IPEndPoint)holder.LocalEndpoint).Port;
        Assert.False(PortAllocator.IsBindableTcp(port));
    }

    [Fact]
    public void IsBindableTcp_InjectedForbidden_False()
    {
        Assert.False(PortAllocator.IsBindableTcp(12345, probe: _ => false));
    }

    [Fact]
    public void IsBindableTcp_InjectedUnexpectedThrow_FailOpenTrue()
    {
        // C9 fail-open: the lower safety net is the existing FATAL?WaitPortAsync?retry path;
        // fail-closed here would drive reallocations on false positives.
        Assert.True(PortAllocator.IsBindableTcp(12345, probe: _ => throw new InvalidOperationException("boom")));
        // Non-AccessDenied/AddressAlreadyInUse SocketExceptions are also fail-open.
        Assert.True(PortAllocator.IsBindableTcp(12345, probe: _ => throw new SocketException((int)SocketError.NoBufferSpaceAvailable)));
    }

    [Fact]
    public void IsBindableTcp_ProbeReceivesPort()
    {
        int seen = -1;
        PortAllocator.IsBindableTcp(4242, probe: p => { seen = p; return true; });
        Assert.Equal(4242, seen);
    }

    [Fact]
    public void NextCandidate_ResamplesAvoidedDraws_DeterministicSeam()
    {
        int calls = 0;
        int result = PortAllocator.NextCandidate(() => { calls++; return calls == 1 ? 50050 : 60000; });
        Assert.Equal(60000, result);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void NextCandidate_200Draws_NeverAvoided_InHighRange()
    {
        for (int i = 0; i < 200; i++)
        {
            int p = PortAllocator.NextCandidate();
            Assert.False(PortAllocator.IsAvoided(p));
            Assert.InRange(p, 49152, 65535);
        }
    }

    [Fact]
    public void NextCandidateInRange_WideRange_NotAvoided()
    {
        // Tier-3 space: [1024,49152) - disjoint from the avoided range today, the check
        // keeps the separation invariant if AvoidedRanges ever grows downward.
        for (int i = 0; i < 50; i++)
        {
            int p = PortAllocator.NextCandidateInRange(1024, 49152);
            Assert.InRange(p, 1024, 49151);
            Assert.False(PortAllocator.IsAvoided(p));
        }
    }

    // ??? BindTcpUdpStagedCore (design §5.2, §7.3; Review Focus #3/#4) ???
    // Seams: injected tier candidate sources + bindUdp/startTcp actions with source counters.

    [Fact]
    public void StagedCore_Tier1Success_Tier2AndTier3NeverCalled()
    {
        int tier2SourceCalls = 0, tier3SourceCalls = 0;
        var (tcp, udp) = PortAllocator.BindTcpUdpStagedCore(
            () => TestSockets.SafePort(),
            () => { tier2SourceCalls++; return TestSockets.SafePort(); },
            () => { tier3SourceCalls++; return TestSockets.SafePort(); },
            (client, endpoint) => client.Client.Bind(endpoint),
            listener => listener.Start());
        using (tcp) using (udp)
        {
            Assert.Equal(0, tier2SourceCalls);
            Assert.Equal(0, tier3SourceCalls);
            // TCP+UDP same-number pair semantics (Core's contract).
            Assert.Equal(((IPEndPoint)udp.Client.LocalEndPoint!).Port, ((IPEndPoint)tcp.LocalEndpoint!).Port);
        }
    }

    [Fact]
    public void StagedCore_Tier1Exhausted_FallsToTier2()
    {
        int tier = 0, tier1SourceCalls = 0, tier3SourceCalls = 0;
        int freePort = TestSockets.SafePort();
        var (tcp, udp) = PortAllocator.BindTcpUdpStagedCore(
            () => { tier = 1; tier1SourceCalls++; return freePort; },
            () => { tier = 2; return freePort; },
            () => { tier = 3; tier3SourceCalls++; return freePort; },
            (client, endpoint) =>
            {
                if (tier == 1) throw new SocketException((int)SocketError.AddressAlreadyInUse); // simulated reservation
                client.Client.Bind(endpoint);
            },
            listener => listener.Start());
        using (tcp) using (udp)
        {
            Assert.Equal(100, tier1SourceCalls);   // Core's built-in budget exhausted at tier 1
            Assert.Equal(2, tier);                 // fell through to tier 2 (only tier transition)
            Assert.Equal(0, tier3SourceCalls);     // tier 3 not needed
            // LocalEndpoint (not .Server - a .NET 8 getter quirk throws on started listeners).
            Assert.Equal(((IPEndPoint)udp.Client.LocalEndPoint!).Port, ((IPEndPoint)tcp.LocalEndpoint!).Port);
        }
    }

    [Fact]
    public void StagedCore_Tier2Exhausted_FallsToTier3()
    {
        int tier = 0, tier3SourceCalls = 0;
        int freePort = TestSockets.SafePort();
        var (tcp, udp) = PortAllocator.BindTcpUdpStagedCore(
            () => { tier = 1; return freePort; },
            () => { tier = 2; return freePort; },
            () => { tier = 3; tier3SourceCalls++; return freePort; },
            (client, endpoint) =>
            {
                if (tier <= 2) throw new SocketException((int)SocketError.AddressAlreadyInUse);
                client.Client.Bind(endpoint);
            },
            listener => listener.Start());
        using (tcp) using (udp)
        {
            Assert.True(tier3SourceCalls > 0);
            Assert.Equal(3, tier);
        }
    }

    [Fact]
    public void StagedCore_AllTiersExhausted_ThrowsPortCollisionWithTierBudgets()
    {
        int[] sourceCalls = [0, 0, 0];
        var ex = Assert.Throws<PortCollisionException>(() => PortAllocator.BindTcpUdpStagedCore(
            () => { sourceCalls[0]++; return 49200; },
            () => { sourceCalls[1]++; return 0; },
            () => { sourceCalls[2]++; return 2000; },
            (_, _) => throw new SocketException((int)SocketError.AddressAlreadyInUse),
            _ => { }));
        // Diagnostics-consistency: the message interpolates the tier budget CONSTANTS
        // (changing a constant changes the message), never a separate hardcoded text.
        Assert.Contains("100", ex.Message);
        Assert.Contains("300", ex.Message);
        Assert.Contains("netsh", ex.Message); // actionable hint without a subprocess (C10)
        Assert.Equal(500, ex.Attempts);       // ????????: 100 + 100 + 300
        Assert.Equal(100, sourceCalls[0]);
        Assert.Equal(100, sourceCalls[1]);
        Assert.Equal(300, sourceCalls[2]);    // 3 rounds × Core's built-in 100 (Core not parameterized)
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void StagedCore_ResourceExhausted_AtAnyTier_PropagatesImmediately(int exhaustedTier)
    {
        // Review Focus #3: SocketResourceExhausted (NoBufferSpace/TooManyOpenSockets) on ANY
        // tier propagates immediately - binds of later tiers must NOT happen (each extra bind
        // only makes exhaustion worse). Tier transitions occur ONLY on PortCollisionException.
        int tier = 0;
        int[] sourceCalls = [0, 0, 0];
        var ex = Assert.Throws<SocketResourceExhaustedException>(() => PortAllocator.BindTcpUdpStagedCore(
            () => { tier = 1; sourceCalls[0]++; return 49200; },
            () => { tier = 2; sourceCalls[1]++; return 0; },
            () => { tier = 3; sourceCalls[2]++; return 2000; },
            (_, _) =>
            {
                if (tier < exhaustedTier) throw new SocketException((int)SocketError.AddressAlreadyInUse);
                if (tier == exhaustedTier) throw new SocketException((int)SocketError.NoBufferSpaceAvailable);
                throw new InvalidOperationException("later tier must not bind");
            },
            _ => { }));
        Assert.Equal(exhaustedTier, tier);
        for (int t = exhaustedTier; t < 3; t++) Assert.Equal(0, sourceCalls[t]);
    }

    // ??? BindTcpPickerFallback (design §5.4/§7.4 - twin of BindLoopbackUdpFallbackCore) ???

    [Fact]
    public void PickerFallback_TwoFailuresThenSuccess()
    {
        int binds = 0;
        var listener = PortAllocator.BindTcpPickerFallbackCore(
            () => new TcpListener(IPAddress.Loopback, 0),
            l => { if (++binds <= 2) throw new SocketException((int)SocketError.AccessDenied); l.Start(); },
            attempts: 10);
        using (listener)
        {
            Assert.Equal(3, binds);   // success on the third attempt
            Assert.NotEqual(0, ((IPEndPoint)listener.LocalEndpoint!).Port);
        }
    }

    [Fact]
    public void PickerFallback_AllFail_ThrowsLastAccessDenied()
    {
        // Twin semantics: the LAST denial propagates (like BindLoopbackUdpFallbackCore),
        // and the attempts budget is respected (no unbounded retry).
        int binds = 0;
        var ex = Assert.Throws<SocketException>(() => PortAllocator.BindTcpPickerFallbackCore(
            () => new TcpListener(IPAddress.Loopback, 0),
            _ => { binds++; throw new SocketException((int)SocketError.AccessDenied); },
            attempts: 3));
        Assert.Equal(SocketError.AccessDenied, ex.SocketErrorCode);
        Assert.Equal(3, binds);
    }

    [Fact]
    public void PickerFallback_Public_DefaultBudget_ReturnsStartedListener()
    {
        using var listener = PortAllocator.BindTcpPickerFallback();
        Assert.NotEqual(0, ((IPEndPoint)listener.LocalEndpoint!).Port);
    }
}

## (B) NEW FILE: tests\NetCat.Tests\RouterServicePortTests.cs
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Phase 3 Task 2 - SocksPort bindability decision matrix (plan Task 2 Step 1; design §5.3/§7.5).
// Cases (a)-(g) pin the R2 semantics: the old owner-based condition is preserved exactly
// (selfOwned ? core.Running && owner==core.Id ? (!core.Running || owner!=core.Id) via De Morgan),
// the bind probe joins ONLY as a third disjunct - never against a self-owned port (a probe of
// one's own listener would be a false InUse) and never after an owner/reserved hit (|| short-circuit)
// - and keepCurrent (CALL C3) stabilises the session port across applies (configured-first
// auto-return when the port becomes bindable again).
// Review Focus #1 ? case (g): a retry re-probes; the port is not blindly reused.
// Review Focus #2 ? case (f): keepCurrent must not hold a dead ListenPort.
// Harness: RouterServicePriorityTests pattern - real sing-box via RoutingTests.ModuleRoot +
// StartProcessOverride. (f)/(g) kill the core through the ownership-table PID; safe because
// RouterService has no auto-restart (core.Exited handler :33-48 only logs/announces;
// MainCoreExited subscribers are coordinator-level).
public sealed class RouterServicePortTests
{
    // (a) free port ? the configured port is kept (probe runs once, port not self-owned).
    [Fact]
    public async Task FreePort_ConfiguredKept()
    {
        var root = RoutingTests.TestArtifacts("t-port-free-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        var probeCalls = 0;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => { probeCalls++; return true; },
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.Equal(settings.SocksPort, router.ListenPort);
            Assert.Equal(1, probeCalls);
            Assert.DoesNotContain(logs, l => l.Contains("??? ???? ?????? ??????"));
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (b) forbidden (probe?false) ? reallocation via Distinct(AllocatePort, reserved)
    // + the «?????????????? ????????» log variant with the live port values.
    [Fact]
    public async Task ForbiddenProbe_Reallocates_SystemReservedLog()
    {
        var root = RoutingTests.TestArtifacts("t-port-forbidden-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => false,
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.NotEqual(settings.SocksPort, router.ListenPort);
            var log = Assert.Single(logs, l => l.Contains("?????????????? ????????"));
            Assert.Contains($"???? {settings.SocksPort} ?????????????? ???????? ??? ???????? (Winsock 10013).", log);
            Assert.Contains($"??? ???? ?????? ?????? 127.0.0.1:{router.ListenPort}.", log);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (c) held-by-other (owner?0, ?core.Id) ? reallocation + the PID log variant;
    // the owner disjunct fires first, so the probe is NOT called (short-circuit).
    [Fact]
    public async Task HeldByOtherProcess_Reallocates_PidLog_ProbeNotCalled()
    {
        using var held = TestSockets.CreateSafeListener();
        int heldPort = ((IPEndPoint)held.LocalEndpoint!).Port;
        var root = RoutingTests.TestArtifacts("t-port-held-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        var probeCalls = 0;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => { probeCalls++; return true; },
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = heldPort, Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.NotEqual(heldPort, router.ListenPort);
            Assert.Equal(0, probeCalls); // owner hit short-circuits the probe disjunct
            var log = Assert.Single(logs, l => l.Contains("????? ?????? ?????????"));
            Assert.Contains($"???? {heldPort} ????? ?????? ????????? (PID {Environment.ProcessId}).", log);
            Assert.Contains($"??? ???? ?????? ?????? 127.0.0.1:{router.ListenPort}.", log);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (d) self-owned (core.Running, owner==core.Id) ? port kept; the probe is NOT called
    // (short-circuit - probing one's own listener would return a false InUse).
    [Fact]
    public async Task SelfOwnedPort_Kept_ProbeNotCalled()
    {
        var root = RoutingTests.TestArtifacts("t-port-self-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var probeCalls = 0;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => { probeCalls++; return true; },
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            int firstPort = router.ListenPort;
            Assert.Equal(settings.SocksPort, firstPort);
            int callsAfterFirst = probeCalls; // first pass probed (port was not self-owned yet)
            // Second apply, same settings: the core now runs and owns the port ?
            // selfOwned ? blocked=false without ever consulting the probe.
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.Equal(firstPort, router.ListenPort);
            Assert.Equal(callsAfterFirst, probeCalls);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (e) forbidden + keepCurrent-eligible (core.Running + ListenPort>0 + ListenPort?s.SocksPort
    // + !reserved.Contains(ListenPort) + Owner(Loopback:ListenPort)==core.Id) ? ListenPort kept,
    // NO Distinct + the «?????? ??????????» log (CALL C3 session stability).
    [Fact]
    public async Task ForbiddenKeepCurrentEligible_KeepsListenPort()
    {
        var root = RoutingTests.TestArtifacts("t-port-keep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        var probeForbidden = false;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => !probeForbidden,
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            int p1 = router.ListenPort;
            // Second apply: a DIFFERENT configured port + probe?false ? blocked, but the
            // keepCurrent conditions hold (the old core still owns ListenPort at decision
            // time - the decision block runs BEFORE the old core stops) ? session continues
            // on p1; the working port does not churn on every apply.
            probeForbidden = true;
            settings.SocksPort = TestSockets.SafePort();
            Assert.NotEqual(p1, settings.SocksPort);
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.Equal(p1, router.ListenPort);
            var log = Assert.Single(logs, l => l.Contains("?????? ??????????"));
            Assert.Contains($"???? {settings.SocksPort} ??????????. ?????? ?????????? ?? 127.0.0.1:{p1}.", log);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (f) forbidden + keepCurrent NOT eligible (core dead ? core.Running=false) ?
    // fallthrough on Distinct ? new port. Review Focus #2: keepCurrent must not hold
    // a dead ListenPort (Owner?core.Id).
    [Fact]
    public async Task ForbiddenDeadCore_KeepCurrentIneligible_NewPort()
    {
        var root = RoutingTests.TestArtifacts("t-port-dead-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        var probeForbidden = false;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => !probeForbidden,
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            int p1 = router.ListenPort;
            await KillCoreAndAwaitAsync(router, ct); // simulate a core crash between applies
            probeForbidden = true;
            settings.SocksPort = TestSockets.SafePort();
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.NotEqual(p1, router.ListenPort); // the dead ListenPort was NOT kept
            var log = Assert.Single(logs, l => l.Contains("??? ???? ?????? ??????"));
            Assert.Contains($"???? {settings.SocksPort}", log);
            Assert.Contains("?????????????? ????????", log); // owner==0 ? reserved-variant log
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (g) Review Focus #1 (TOCTOU/re-probe): the core died leaving the configured port;
    // the second pass must re-probe (bindability is never cached) and pick a DIFFERENT
    // port - a retry never blindly reuses the same one.
    [Fact]
    public async Task ReProbe_AfterCoreDeath_PortChanged_NotReused()
    {
        var root = RoutingTests.TestArtifacts("t-port-reprobe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var probeCalls = 0;
        var probeForbidden = false;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => { probeCalls++; return !probeForbidden; },
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            int p1 = router.ListenPort;
            Assert.Equal(settings.SocksPort, p1);
            await KillCoreAndAwaitAsync(router, ct);
            probeForbidden = true;
            // SAME settings - same configured port p1, but the probe now fails and the
            // core is dead: the decision block must re-run the probe (not trust pass 1)
            // and reallocate away from p1.
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.True(probeCalls >= 2);           // the probe re-ran on the second pass
            Assert.NotEqual(p1, router.ListenPort); // port changed - not the same one
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (f)/(g) helper: kill the sing-box PID (found via the ownership table) and wait
    // until RouterService observes the death. Bounded - no test can hang here.
    private static async Task KillCoreAndAwaitAsync(RouterService router, CancellationToken ct)
    {
        int pid = LocalListener.Owner(router.ListenPort);
        Assert.NotEqual(0, pid);
        using var proc = Process.GetProcessById(pid);
        proc.Kill(entireProcessTree: true);
        for (var i = 0; i < 300 && router.Running; i++) await Task.Delay(100, ct);
        Assert.False(router.Running);
    }
}


## (B) NEW FILE: tests\NetCat.Tests\TelegramPortPreflightTests.cs
using System.Net;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Phase 3 Task 3 - Telegram preflight (plan Task 3 Step 1; design §5.3/§7.6).
// TelegramWsPort is a fixed listen port (1443) with the same blind spot as SocksPort:
// WinNAT/HNS reservations have no owning PID, so the Owner-table check alone misses them.
// NO reallocation here (CALL C7 - tg://-link stability): a clear, actionable error instead.
public sealed class TelegramPortPreflightTests
{
    // §7.6: forbidden port (probe?false) ? IOException BEFORE the process starts,
    // exact user-facing contract, live port value in the message (diagnostics-consistency,
    // Review Focus #4), no telegram.json written.
    [Fact]
    public async Task ForbiddenPort_ThrowsIOException_BeforeProcessStart()
    {
        var root = RoutingTests.TestArtifacts("t-tg-preflight-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var service = new TelegramService(RoutingTests.ModuleRoot, root) { BindableProbe = _ => false };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        int port = TestSockets.SafePort();
        try
        {
            var ex = await Assert.ThrowsAsync<IOException>(() =>
                service.StartAsync(new AppSettings { TelegramWsPort = port, TelegramWsSecret = new string('0', 32) }, deadline.Token));
            Assert.Contains($"???? Telegram {port} ?????????????? ???????? ??? ???????? (Winsock 10013). ??????? ?????? ???? WS proxy ? ??????????.", ex.Message);
            Assert.False(service.Running);   // the process never started
            Assert.False(File.Exists(Path.Combine(root, "telegram.json"))); // no config written
        }
        finally
        {
            await service.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // Ordering regression: the EXISTING owner check runs first - a port actually held by
    // another process must still produce the classic «?????» message (probe not consulted).
    [Fact]
    public async Task OwnerCheckStillFirst_HeldPort_ThrowsOccupiedMessage()
    {
        using var held = TestSockets.CreateSafeListener();
        int heldPort = ((IPEndPoint)held.LocalEndpoint!).Port;
        var root = RoutingTests.TestArtifacts("t-tg-held-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var service = new TelegramService(RoutingTests.ModuleRoot, root) { BindableProbe = _ => true };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            var ex = await Assert.ThrowsAsync<IOException>(() =>
                service.StartAsync(new AppSettings { TelegramWsPort = heldPort, TelegramWsSecret = new string('0', 32) }, deadline.Token));
            Assert.Contains($"???? Telegram {heldPort} ?????.", ex.Message);
            Assert.DoesNotContain("?????????????? ????????", ex.Message);
            Assert.False(service.Running);
        }
        finally
        {
            await service.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}


## (B) NEW FILE: tests\NetCat.Tests\TorPortProbeTests.cs
using System.Net;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Phase 3 Task 3 - Tor probe-???????? (plan Task 3 Step 1; design §5.3/§7.7).
// RULING (recorded per autonomous mode): the reallocation condition at TorService.cs:293-294
// is UNREACHABLE from unit tests via StartAsync - the worker is gated by the real tor.exe
// trust check (TorBundleTrust.Acquire, :122/:131). The condition is therefore extracted into
// internal SocksPortNeedsReallocation(port) with a BindableProbe seam (the file's existing
// PhysicalDnsLookup seam pattern, :64). Semantics identical to the design sketch:
//   port<=0 || Owner(Loopback:port)!=0 || !BindableProbe(port)
// - the probe joins the existing trigger class as a third disjunct; old condition preserved.
public sealed class TorPortProbeTests
{
    // §7.7 new trigger: owner==0 (the table is blind to WinNAT/HNS reservations) but the
    // bind probe says forbidden ? reallocation. This is the root-cause case.
    [Fact]
    public void FreePort_ForbiddenProbe_NeedsReallocation()
    {
        var root = RoutingTests.TestArtifacts("t-tor-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var tor = new TorService("tor", root) { BindableProbe = _ => false };
        try
        {
            Assert.True(tor.SocksPortNeedsReallocation(TestSockets.SafePort()));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FreePort_BindableProbe_NoReallocation()
    {
        var root = RoutingTests.TestArtifacts("t-tor-probe-free-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var tor = new TorService("tor", root) { BindableProbe = _ => true };
        try
        {
            Assert.False(tor.SocksPortNeedsReallocation(TestSockets.SafePort()));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // Old condition (regression): port<=0 fires first - probe not consulted (|| short-circuit).
    [Fact]
    public void NonPositivePort_NeedsReallocation_ProbeNotCalled()
    {
        var root = RoutingTests.TestArtifacts("t-tor-probe-neg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var probeCalls = 0;
        using var tor = new TorService("tor", root) { BindableProbe = _ => { probeCalls++; return true; } };
        try
        {
            Assert.True(tor.SocksPortNeedsReallocation(0));
            Assert.Equal(0, probeCalls);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // Old condition (regression): Owner!=0 fires before the probe (|| short-circuit).
    [Fact]
    public void HeldPort_NeedsReallocation_ProbeNotCalled()
    {
        using var held = TestSockets.CreateSafeListener();
        int heldPort = ((IPEndPoint)held.LocalEndpoint!).Port;
        var root = RoutingTests.TestArtifacts("t-tor-probe-held-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var probeCalls = 0;
        using var tor = new TorService("tor", root) { BindableProbe = _ => { probeCalls++; return true; } };
        try
        {
            Assert.True(tor.SocksPortNeedsReallocation(heldPort));
            Assert.Equal(0, probeCalls);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}


## (B) NEW FILE: .review\port-audit\vm-smoke.ps1
# VM-11 smoke - port bindability fix (port-audit design §7, ?????? a-d).
# Controller-owned deliverable (builder Q2): ??????????? ????? unit-green ???? ?????.
# VM: astra/<VM11_PASSWORD>; guest .NET: DOTNET_ROLL_FORWARD=LatestMajor.
#
# ??? netsh-???????? - ???????? (store=active, non-persistent), cleanup ????????????
# ? finally-??????. Production-??? ???? 3 ?? ???????? netsh/?????/elevation (acceptance 4).
#
# Usage (? elevated-?????? ????? VM-11, ?? ???????? ????):
#   powershell -ExecutionPolicy Bypass -File .review\port-audit\vm-smoke.ps1 -Item all
#   powershell -ExecutionPolicy Bypass -File .review\port-audit\vm-smoke.ps1 -Item a
# Exit code: 0 = ??? ????????? ?????? PASS; 1 = ???? ?? ???? FAIL.
# Evidence: .review\port-audit\evidence\vm-smoke-<item>-<timestamp>.log (+ snapshot-?????).

param(
    [ValidateSet('a', 'b', 'c', 'd', 'all')]
    [string]$Item = 'all',
    [string]$GuestAppDir = 'C:\NetCat-Audit\phase3\app',          # ??????? ???????????? NetCat ? ?????
    [string]$EvidenceDir = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) '.review\port-audit\evidence'),
    [int]$ConvergedTimeoutSec = 240,
    [int]$StabilizeSec = 20
)

$ErrorActionPreference = 'Stop'
$script:Failures = @()
$netsh = Join-Path $env:SystemDirectory 'netsh.exe'

function Write-Evidence {
    param([string]$Item, [string]$Message, [switch]$Fail)
    $line = "[{0}] [{1}] {2}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Item, $Message
    Write-Host $line
    if ($Fail) { $script:Failures += $line }
    if (-not (Test-Path $EvidenceDir)) { New-Item -ItemType Directory -Path $EvidenceDir -Force | Out-Null }
    Add-Content -LiteralPath (Join-Path $EvidenceDir "vm-smoke-latest.log") -Value $line -Encoding UTF8
}

function Stop-NetCat {
    foreach ($name in 'NetCat', 'sing-box', 'NetCat.Telegram') {
        Get-Process $name -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Seconds 3
}

function Start-NetCatAndWait {
    param([int]$TimeoutSec)
    Start-Process -FilePath (Join-Path $GuestAppDir 'NetCat.exe') -WorkingDirectory $GuestAppDir -WindowStyle Hidden
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    $logPath = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 5
        if (Test-Path $logPath) {
            $tail = Get-Content $logPath -Tail 200 -ErrorAction SilentlyContinue
            if ($tail | Select-String -Pattern 'phase=Converged' -Quiet) { return $true }
            if ($tail | Select-String -Pattern 'RETRY in=' -Quiet) { return $false }  # Degraded-????
        }
    }
    return $false
}

# ??? ????? (a): ????-???? 10808 ? excludedportrange ? ?????? + ???????? + ??????? ???
function Invoke-ItemA {
    Write-Evidence a '=== Item A: excludedportrange over 10808 ? reallocation ? Converged ? revert ? configured-first ==='
    $added = $false
    try {
        & $netsh interface ipv4 add excludedportrange protocol=tcp startport=10808 numberofports=8 store=active
        if ($LASTEXITCODE -ne 0) { throw 'netsh add excludedportrange failed (????? elevation)' }
        $added = $true
        & $netsh interface ipv4 show excludedportrange protocol=tcp | Out-String | Write-Evidence a
        Stop-NetCat
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        $log = Get-Content (Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log') -Tail 400 -ErrorAction SilentlyContinue | Out-String
        if (-not $ok) { Write-Evidence a 'CORE did not converge (Degraded/RETRY cycle)' -Fail }
        if ($log -notmatch '?????????????? ????????') { Write-Evidence a 'Expected log «?????????????? ????????...» missing' -Fail }
        $fatalCycle = ([regex]::Matches($log, 'forbidden')).Count
        if ($fatalCycle -gt 3) { Write-Evidence a "FATAL-????: forbidden×$fatalCycle ? ?????? ????" -Fail }
        # ListenPort ? 10808: ???? ??????? ?????? ???? (??????????? ??? keepCurrent)
        $listen10808 = Get-NetTCPConnection -State Listen -LocalPort 10808 -LocalAddress 127.0.0.1 -ErrorAction SilentlyContinue
        if ($listen10808) { Write-Evidence a 'Port 10808 still listening despite exclusion - reallocation did not happen' -Fail }
        else { Write-Evidence a 'OK: 10808 not bound; core recovered on a different port (no FATAL cycle)' }
        Start-Sleep -Seconds $StabilizeSec
    }
    catch { Write-Evidence a "ITEM A ERROR: $_" -Fail }
    finally {
        if ($added) {
            Stop-NetCat
            & $netsh interface ipv4 delete excludedportrange protocol=tcp startport=10808 numberofports=8 store=active
            Write-Evidence a "exclusion cleanup exit=$LASTEXITCODE"
        }
    }
    # ????? 2: ?????? ?????????? ? ??????? ? ??????? ?? 10808 (configured-first, probe per-decision)
    try {
        Stop-NetCat
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        if (-not $ok) { Write-Evidence a 'CORE did not converge after exclusion removal' -Fail }
        Start-Sleep -Seconds $StabilizeSec
        $back = Get-NetTCPConnection -State Listen -LocalPort 10808 -LocalAddress 127.0.0.1 -ErrorAction SilentlyContinue
        if ($back) { Write-Evidence a 'OK: configured-first restored 10808 after exclusion removal' }
        else { Write-Evidence a 'Expected return to configured 10808 after exclusion removal - not observed' -Fail }
    }
    catch { Write-Evidence a "ITEM A(part2) ERROR: $_" -Fail }
}

# ??? ????? (b): ?????? dynamic range [10000,49151] ? ???? ???????? (????? range-agnostic) ???
function Invoke-ItemB {
    Write-Evidence b '=== Item B: compressed dynamic range 10000/39152 ? core starts ? revert ==='
    $changed = $false
    try {
        & $netsh interface ipv4 set dynamicport tcp start=10000 num=39152
        & $netsh interface ipv4 set dynamicport udp start=10000 num=39152
        if ($LASTEXITCODE -ne 0) { throw 'netsh set dynamicport failed (????? elevation)' }
        $changed = $true
        Write-Evidence b ((& $netsh interface ipv4 show dynamicport tcp | Out-String))
        Stop-NetCat
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        if (-not $ok) { Write-Evidence b 'CORE did not converge under compressed dynamic range' -Fail }
        else { Write-Evidence b 'OK: core started with compressed dynamic range (probe is range-agnostic)' }
        Start-Sleep -Seconds $StabilizeSec
    }
    catch { Write-Evidence b "ITEM B ERROR: $_" -Fail }
    finally {
        if ($changed) {
            Stop-NetCat
            & $netsh interface ipv4 set dynamicport tcp start=49152 num=16384
            & $netsh interface ipv4 set dynamicport udp start=49152 num=16384
            Write-Evidence b "dynamicport revert exit=$LASTEXITCODE (?????? ????????????)"
        }
    }
}

# ??? ????? (c): discord-???????? [50000,50100] - NetCat/sing-box ?? ???????? ?????? ???
function Invoke-ItemC {
    Write-Evidence c '=== Item C: UDP exclusion over 50000-50100 ? load internal ports ? no NetCat/sing-box UDP sockets in range ==='
    $added = $false
    try {
        & $netsh interface ipv4 add excludedportrange protocol=udp startport=50000 numberofports=101 store=active
        if ($LASTEXITCODE -ne 0) { throw 'netsh add excludedportrange (udp) failed (????? elevation)' }
        $added = $true
        Stop-NetCat
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        if (-not $ok) { Write-Evidence c 'CORE did not converge under UDP exclusion' -Fail }
        # ???????? ?? internal-?????: ????????? ????????? internal-?????? (??? REALLOCATE/?????????? ?????)
        Start-Sleep -Seconds $StabilizeSec
        $singBoxPids = (Get-Process sing-box, NetCat -ErrorAction SilentlyContinue).Id
        $badUdp = Get-NetUDPEndpoint -ErrorAction SilentlyContinue | Where-Object {
            $singBoxPids -contains $_.OwningProcess -and $_.LocalPort -ge 50000 -and $_.LocalPort -le 50100
        }
        if ($badUdp) {
            $badUdp | ForEach-Object { Write-Evidence c "UDP socket in avoided range: $($_.LocalAddress):$($_.LocalPort) PID=$($_.OwningProcess)" -Fail }
        }
        else { Write-Evidence c 'OK: no NetCat/sing-box UDP sockets in [50000,50100] (avoidance ? ????)' }
    }
    catch { Write-Evidence c "ITEM C ERROR: $_" -Fail }
    finally {
        if ($added) {
            Stop-NetCat
            & $netsh interface ipv4 delete excludedportrange protocol=udp startport=50000 numberofports=101 store=active
            Write-Evidence c "exclusion cleanup exit=$LASTEXITCODE"
        }
    }
}

# ??? ????? (d): ???????? ???? ??? ???????? ???
function Invoke-ItemD {
    Write-Evidence d '=== Item D: stock host, no injections ==='
    try {
        $exclusions = & $netsh interface ipv4 show excludedportrange protocol=tcp | Out-String
        Write-Evidence d "TCP exclusions before: $exclusions"
        Stop-NetCat
        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        $watch.Stop()
        Write-Evidence d ("startup wall time: {0:N1}s" -f $watch.Elapsed.TotalSeconds)
        if (-not $ok) { Write-Evidence d 'CORE did not converge on stock host' -Fail }
        else { Write-Evidence d 'OK: stock host startup Converged; no new logs required host tuning' }
        $log = Get-Content (Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log') -Tail 200 -ErrorAction SilentlyContinue | Out-String
        if ($log -match 'forbidden|????? ?????? ?????????|?????????????? ????????') {
            Write-Evidence d 'WARN: recovery logs present on stock host - investigate (?? ?????????, ?? ??????????)'
        }
        Start-Sleep -Seconds $StabilizeSec
    }
    catch { Write-Evidence d "ITEM D ERROR: $_" -Fail }
}

# ??? ??????????? ???
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin -and $Item -in 'a', 'b', 'c', 'all') { Write-Evidence '-' 'WARNING: ??? elevation - netsh-???????? (a/b/c) ????? ??????; ????? (d) ???????? ??? elevation' }
switch ($Item) {
    'a' { Invoke-ItemA }
    'b' { Invoke-ItemB }
    'c' { Invoke-ItemC }
    'd' { Invoke-ItemD }
    'all' { Invoke-ItemA; Invoke-ItemB; Invoke-ItemC; Invoke-ItemD }
}
Stop-NetCat
if ($script:Failures.Count -gt 0) {
    Write-Evidence '-' "SMOKE RESULT: FAIL ($($script:Failures.Count) problem(s))"
    exit 1
}
Write-Evidence '-' 'SMOKE RESULT: PASS'
exit 0

## (C) findings.md git status: [?? .review/port-audit/findings.md] - read section 2 directly from disk
