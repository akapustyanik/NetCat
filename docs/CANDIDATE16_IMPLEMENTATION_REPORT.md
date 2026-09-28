# NetCat 1.0.0-beta.1 Candidate16 — Astra

## Scope and root cause

Focused orchestration repair on the Candidate15 tree. No publication, tag, push, network takeover, or interruption of the user's running VPN was performed.

`RuntimePlanner.CreatePlan` previously had a post-processing block after OpenVPN action construction. When a main-router action and `FinalizeRouting` coexisted, it removed finalization, moved the OpenVPN link action before the router action, and assigned `routerAction.Prerequisite = linkAction.Type`.

Its intended invariant was one router configuration change for combined startup/profile changes: include the freshly learned OpenVPN routes in that configuration. The legacy tests `StartupFullStackUsesMinimalRouterReconfigurations`, `CombinedProfileAndOpenVpnChangePerformsOneRouterUpdate`, and `StartupVpnZapretOpenVpnProducesBoundedRouterReconfigs` encoded that optimization. The invariant incorrectly coupled independent components: the executor legitimately skipped Main VPN after OpenVPN failure and transitively skipped TUN readiness. This exactly matches the user-supplied Candidate15 log.

The post-processing block was removed rather than bypassed in the executor. Main-router readiness depends only on its own start/reconfigure action. OpenVPN finalization remains dependent on successful OpenVPN link start/stop. An already-running link may finalize routes directly.

## Plan and failure domains

Old combined plan: `StartZapret, StartOpenVpn, StartMainRouter, WaitTunReady`; MainRouter depended on StartOpenVpn.

New combined plan: `StartZapret, StartMainRouter, WaitTunReady, StartOpenVpn, FinalizeRouting`.

- Main-router start has no OpenVPN prerequisite.
- WaitTunReady depends only on the main-router action; no indirect OpenVPN prerequisite exists.
- OpenVPN link establishment has no main-router prerequisite, including when Main VPN is disabled or has failed.
- StartOpenVpn failure skips only FinalizeRouting, records OpenVpnLink failure, and leaves routes unsatisfied. Desired state is unchanged.
- Once Main VPN/TUN/Zapret are healthy, link retries produce `StartOpenVpn, FinalizeRouting`; failed links skip finalization. No router start/stop/overlay or Zapret restart occurs on these retries.
- Successful component observations are published before returning a degraded/pending overall convergence result. Main VPN is reported healthy even while OpenVPN is still awaiting readiness.
- Main-router startup no longer clears unrelated OpenVpnRoutes retry state.

Failure logs include:

```text
ACTION StartOpenVpn result=failed error=...
COMPONENT_FAILURE component=OpenVpn scope=local
DEPENDENCY_EFFECT blocked=[OpenVpnRoutes] unaffected=[MainVpn,Tun,Zapret]
```

## Lifecycle

Candidate15 lifecycle states and startup-aware health classification are preserved. Starting is entered for the main router's own startup/readiness work, leaves for Running after readiness, or FailedUnexpectedly on startup/readiness failure. Readiness-inspector exceptions now also record the main TUN failure and leave Starting. A skipped OpenVPN finalization cannot leave a successfully started main router in Starting; a skipped WaitTunReady after its own router failure leaves FailedUnexpectedly.

The OpenVPN overlay uses the existing router configuration replacement path. That actual transition is marked Starting, followed by TUN readiness and Running, preventing the watchdog from interpreting the temporary missing interface/process as an unexpected exit. Overlay errors leave FailedUnexpectedly rather than an indefinite Starting state.

## OpenVPN routes and timeout audit

`OpenVpnService` waits up to 60 seconds for readiness. This existing timeout was not increased. It now occurs after Main VPN/TUN startup in combined startup, so even a full timeout cannot block them.

Learned routes still originate in the selected profile/server PUSH. Exact-interface route verification, route-nopull/route-noexec, and the existing low-priority default fallback are unchanged. No product-wide corporate subnet or redirect-gateway was added.

**Late-success limitation, explicitly verified:** `SingBoxConfig.Build` has no OpenVPN outbound or DNS server before the link exists and uses rejecting routes for unavailable OpenVPN targets. After link establishment it adds a direct outbound bound to the actual OpenVPN interface/address and its DNS server. Installing Windows routes alone cannot change that already-running static sing-box configuration. `RouterService.RefreshPhysicalAsync → ReconfigureInternal → ReconfigureCore` currently validates and replaces that configuration by restarting core processes. Candidate16 retains this necessary single overlay replacement and checks TUN readiness afterwards. It does not add a new hot-reload architecture.

Therefore the required test named `OpenVpnSuccessAfterMainVpnHealthyFinalizesRoutesWithoutFullRouterRestart` verifies the coordinator boundary: no second StartMainRouter/EnsureRunning action, one explicit overlay, and no repeated overlay after convergence. It does **not** claim the real sing-box PID survives this necessary configuration replacement. `LateOpenVpnLinkRequiresNewStaticOutboundAndDnsConfiguration` tests the actual generated config that necessitates it. Failed OpenVPN retries perform neither replacement nor restart.

## Regression and tests

Fresh clean build: zero warnings, zero errors.

Discovered/executed/passed: 555 / 555 / 555. Failed: 0. Skipped: 0. Candidate16 tests: 21.

All 534 Candidate15 baseline test names are retained and compared programmatically with the fresh TRX. Three old combined-start optimization assertions were updated to expect independent Main VPN startup followed by one successful OpenVPN overlay. Their bounded-update and learned-route checks remain. The Candidate15 build-identity test now checks the authoritative candidate metadata rather than hardcoding the previous candidate.

The new tests exercise production planner/coordinator APIs with fake OS/component boundaries: timeout while OpenVPN is still blocked, independent startup in both directions, actual backoff retry, observed-state satisfaction, route finalization sequencing, failure isolation, lifecycle cleanup, structured logs, and a planner matrix across component states. The original initial-physical-state, TUN lifecycle, Ethernet/Wi-Fi, tray, profile switching, hidden autostart, OpenVPN route safety, and traffic tests remain in the suite.

Evidence: `artifacts/Candidate16-verification/Candidate16-final.trx`, discovery, build/test logs, static audit, exact-EXE smoke log, and archive verification JSON. Physical network switching and disruptive process-failure tests against the user session were not run.

## Build and review package

Artifact: `artifacts/NetCat-1.0.0-beta.1-Candidate16/`.

FileVersion: `1.0.0.1`. ProductVersion: `1.0.0-beta.1`. Candidate metadata: `Candidate16`.

Exact artifact EXE and review ZIP SHA256 values are recorded in `artifacts/Candidate16-verification/archive-verification.json` and the ZIP `.sha256` sidecar. Review ZIP contains source, fresh final TRX, exact portable artifact, report, and verification evidence. Every archived file is compared against its source bytes by SHA256, with ZIP CRC verification as well.

Smoke: isolated exact-artifact `--smoke`, RunAsInvoker, exit code 0; APP_START candidate/version/path checked in its diagnostic log. No second live network owner is started by this smoke mode.

## MANUAL ACCEPTANCE STILL REQUIRED

yes

A. Main VPN with broken/unavailable OpenVPN
- keep Main VPN ON;
- keep OpenVPN ON;
- make OpenVPN fail or allow it to timeout;
- Main VPN must still start;
- TUN must reach ready;
- Internet through Main VPN must work.

B. OpenVPN retry
- leave Main VPN/TUN healthy;
- OpenVPN retries must not restart sing-box or Zapret.

C. OpenVPN later succeeds
- once OpenVPN becomes reachable, it should connect;
- learned/pushed route(s) should be applied;
- Main VPN should not be fully restarted unless strictly required.

D. OpenVPN only
- Main VPN OFF;
- OpenVPN ON;
- OpenVPN still attempts/works independently.

E. regressions
- tray,
- profile switch,
- hidden autostart,
- Ethernet->WiFi->Ethernet.

## NOT PUBLISHED
