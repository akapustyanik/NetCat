# Candidate20 targeted audit

Immutable baseline: Candidate19, 722 complete test-case names including theory arguments. Source, exact EXE, review ZIP and every ZIP entry were checked before production edits and copied into Candidate20-baseline. A separate Candidate20-red-workspace retains unchanged Candidate19 production code. Neither the Candidate19 archive nor its artifact directory is modified.

## Confirmed findings and chronology

| Finding | Severity / exact Candidate19 path | RED | Root cause / Candidate20 fix |
|---|---|---|---|
| Stale TUN reason consumes independent desired work | P0: RequestReconcile → pendingReason last-wins → ExecuteReconcilePass → suppressed early return | Candidate20-reconcile-red.trx: 9 failed, 1 passed | Complete canonical plan was discarded. Removed the early return: reasons are diagnostic, planner uses fresh observed/desired state. Healthy TUN creates no structural-repair action, independent OFF/switch/settings actions still execute. |
| New corporate domain reaches ordinary resolver | P0/P1: ApplyOpenVpnOverlay → RememberRoutes writes domains file → native main watcher still uses old file → dns-direct/dns-vpn fallback | Candidate20-native-red.trx: six domain tests failed against actual bundled sing-box and controlled DNS | File write was mistaken for activation. Stable local DNS transports synchronously reject corporate suffixes on automatic ordinary-resolver paths. Existing authenticated corporate path works once native rules match. No fixed sleep and no main restart. |
| Uncommitted IP declaration lives until process restart | P1: monitor CandidatePrepared → Router → GuardedDirectGateway.candidates[profile] → no generation retirement | Candidate20-lifecycle-red.trx: five failures, one successful-commit pass; reconnect case additionally rerun with explicit notification barrier in lifecycle-reconnect-red | Candidate entries are now keyed by profile/generation and explicitly retired on invalidation/failure/OFF/LAN rejection. Committed learned ownership remains through the existing persisted route model. |
| Stale apply writes obsolete ownership and disrupts backend | P1/P2: ApplyAsync → RememberRoutes → stillCurrent check → catch clears backend | Candidate20-native-red.trx: four stale apply failures; pre-cancelled case already passed | Early cancellation/currency check precedes mutation, backend reallocation and file writes. Pre-mutation cancellation does not enter destructive cleanup; publication still checks currency/invalidation again. Real transition failure keeps fail-closed behavior. |
| LAN Direct-override claim exceeds implementation | P1 documentation/contract: OpenVpnService.CompleteGenerationAsync → OpenVpnLanPolicy.Validate before InstallAsync | Production service tests pass with and without Direct rule | Option A retained: any overlap rejects the entire generation. Direct router priority does not override service admission. Diagnostic and acceptance contract corrected; old baseline test name retained with scope comment. |

Each row has the following impact boundary: OpenVPN-only work adds no main sing-box or Xray restart, TUN recreation, main SessionRevision change, or Zapret restart. Native domain/stale tests assert actual main/Xray PID and SessionRevision; coordinator tests assert main/Zapret counters and revision; service tests own harmless stdout fixture processes and fake OS routes/adapters. Real TUN GUID, physical NIC, external sockets and real server acceptance are **not executed**. These are explicit limitations, not inferred native proof.

Tests added after implementation extend the regressions but are not presented as pre-fix RED: activated-domain success, cache/removal/user-rule priority, exact candidate-key isolation, LAN rejection cleanup and production LAN admission. The initial reconnect lifecycle test observed `Reconnecting`, which is also true during incomplete startup; it was corrected to wait on the production LinkChanged notification and rerun against unchanged Candidate19. Original logs remain available.

## Reconcile design

The planner already used fresh TUN health and did not take a trigger reason. Removing the all-plan veto is sufficient; a reason bitmask is unnecessary for correctness. The remaining pending reason selects diagnostic text and retry scheduling only. A deterministic test holds the actual reconcile semaphore while enqueuing user settings and stale TUN signals. A real-service fixture verifies desired OFF terminates its owned child and releases fake adapter ownership with unchanged main/Zapret state.

## Domain activation design and limits

Main starts with fixed loopback DNS transports for automatic direct and VPN resolution. CorporateDnsGuard owns those sockets for RouterService lifetime. It snapshots domain suffixes synchronously in OwnershipPrepared before any file write. Names matching that snapshot receive a refusal on ordinary paths. Once sing-box's corporate rule matches, its existing authenticated OpenVPN DNS path bypasses ordinary transports. Unrelated names are relayed to separate fixed main-core DNS inbounds selecting the original direct UDP or VPN DoH resolver, preserving their intended path.

The return inbounds precede user/service DNS matching so they cannot recurse back into the guard. Explicit user domain Direct/VPN/Block rules retain priority and deliberately choose original resolvers/reject. Corporate domain removal releases the guard at the next accepted Apply; a lagging old native domain rule can temporarily retain corporate routing until reloaded, but newly added names cannot use ordinary DNS. Failed writes retain the new guard and invalidate the corporate backend. A domain-only successful apply with identical backend config does not reset existing corporate TCP.

Main DNS cache is disabled while this guard is installed; otherwise a cached ordinary answer could bypass the guard after adding a domain. This costs an extra local hop and forfeits main DNS caching. DNS upstream/cache behavior remains that of the intended resolver. Guard handles UDP and framed TCP, bounds active requests to 256, and limits request lifetime. Ambiguous/malformed/compressed question encodings are refused instead of bypassing name classification. It covers DNS questions sent through NetCat's native DNS engine; it does not claim control over application-owned encrypted DNS or independent resolver recursion/CNAME behavior.

The atomic boundary is synchronous Prepare versus guard send initiation. Already-issued ordinary queries cannot be recalled. Late answers are checked again against current domain ownership; cached earlier answers in an external application cannot be erased by NetCat. Real packet-capture activation tests remain mandatory.

## Candidate IP lifecycle

Pending declarations are temporary per `(profileId, generation)`. Reconnect, parser failure, explicit stop and route/LAN activation failure clear only that candidate. A valid Link passed to ownership publication replaces its pending entry with learned ownership; the coordinator's existing learned-route persistence remains authoritative for restart. Stop and candidate publication share a lifecycle gate so OFF cannot clear immediately before a late candidate insert. Successfully learned routes stay closed while inactive; a never-committed declaration is not retained after OFF or application restart.

## LAN contract

**Option A:** any corporate/physical connected-prefix overlap rejects the whole OpenVPN generation before OS route installation. A user Direct rule does not admit the generation. The historical `ExplicitUserDirectRuleCanResolveLanOverlap` test uses a synthetic Link and proves router priority only; its name is preserved solely for baseline continuity. Physical failover repeats validation. The helper default metric 9999 remains an unconfirmed Windows route-selection risk requiring VM testing with deliberately high physical metrics.

## Rejected/narrowed

Baseline compatibility: the old unscoped Apply API supplies only a global validity predicate. If that predicate is false, its legacy lease remains fail-closed (without obsolete file writes). Production profile/generation-scoped stale calls preserve a valid independently identified backend. This preserves `Candidate18NativeTests.CancelledOrStaleOverlayCannotPublishGateway` unchanged while the new scoped stale tests prove continuity. The distinction is explicit; no baseline assertion or fixture was weakened.

Same-profile NeedsRestart was already handled by production coordinator local stop/start; its Candidate19 regression passed. No rewrite of that state machine was needed. The helper default route is not called a confirmed defect without an effective Windows route-selection reproduction. No OpenVPN 2.7 migration is attempted. Candidate19 module pins, typed PUSH/DNS, relay behavior, route journal and zero-disruption boundaries remain mandatory regressions.

## Upstream build evidence

Official 2.6.23 source archive SHA256: `4041C709162BEC1325ABF5AA8CF27A255CC477C634B15EE310411C701FC40A96`.
Tag commit: `49620843c487a7fee58e3030b7c88681c115e24e`.
Signature verified with primary fingerprint `F554A3687412CFFEBDEFE0A312F5F7B42F2B01E7`, signing subkey `33DA8C9EAE0EAE8C73172C10822F6DF096D04874`. The primary fingerprint is independently documented by [OpenVPN](https://openvpn.net/community-docs/sig.html). GnuPG's unknown owner-trust is not used as provenance; the published fingerprint is pinned. Expired historical subkey notices do not invalidate the successful current VALIDSIG.

[Upstream downloads](https://community.openvpn.net/Downloads) confirms no future 2.6 Windows installer builds after 2.6.22. Build follows the [2.6.23 CMake instructions](https://raw.githubusercontent.com/OpenVPN/openvpn/v2.6.23/README.cmake.md). The signed source remains unchanged; exact upstream Git metadata is present for git-version.py to avoid accidentally identifying the parent NetCat repository. Detailed source hashes, compiler/dependency records and build outcomes are retained in verification/openvpn-provenance. Real Wintun/auth/DNS/reconnect compatibility remains a separate VM gate, regardless of build success.
