# NetCat 1.0.0-beta.1 — Candidate19 local review

## ROOT CAUSE

Candidate18 conflated process ownership with connectivity, published incomplete PUSH data, discarded route/DNS semantics, and relied on asynchronous native ownership reload for new-prefix safety. Independent relay, journal and coordinator races amplified these gaps. Findings and exact reproductions are indexed in `CANDIDATE19_ARCHITECTURE_AUDIT.md` and `verification/red-results.json` inside the review archive.

## CANDIDATE18 BASELINE

633 executed and passed, zero failed/skipped. Immutable source, review ZIP and EXE were hashed before work and checked again. RED workspace production files match that source byte for byte. EXE SHA256: `B22232713FD4AE27AFD4F4E8F0C174A471DFA422F6944EC9972414DC7CCF8F9B`. See `Candidate18-baseline.json`.

## INDEPENDENT AUDIT FINDINGS

The audit matrix records severity, Candidate18 call/data flow, root cause, RED suite, fix, regression boundary and process impact. Exact fully qualified test names, including theory arguments, are in `red-results.json`. Additional late regressions are explicitly distinguished from pre-fix RED evidence.

## CONFIRMED CANDIDATE18 DEFECTS

P0: OFF while reconnecting; gateway/metric and host-route loss; incomplete PUSH continuation; modern DNS loss and child DNS policy gap; new corporate prefix escaping through automatic direct routing. P1: UDP historical capacity exhaustion; TCP half-close; needless gateway invalidation on no-op/domain edit; incorrect route cleanup identity; observed TUN sample overwrite; stale suppressed convergence; extra preflight client. P2: corrupt journal diagnostic and incomplete terminal logging. See the audit table for the individual evidence and limitations.

## REJECTED / NARROWED FINDINGS

No reproduced redirect-gateway OS takeover in Candidate18, no unsupported PUSH_UPDATE implementation added, no blanket LPE claim for writable portable installs. Flush/atomic replacement is not proof against every power failure. Loopback tests are not real Wintun acceptance. Corrected half-close and late harmless preflight reproducers are disclosed in the audit.

## OPENVPN STATE MACHINE

Explicit ownership phases include Starting, Connected, Reconnecting, LongReconnect, Stopping, CleanupPending, FailedCleanup and FullyStopped. RequiresStop follows owned resources even when Link is invalid. OFF, deletion, switch, policy change and unexpected exit tests exercise coordinator planning and service cleanup. Long reconnect is explicitly degraded after 60 seconds.

## PUSH CONTINUATION

Continuation 2/1 is assembled into one bounded generation: 30-second deadline, 4096 options and 256 KiB maximum. Partial or malformed transactions cannot publish Ready. Restart/stop invalidates the generation; callbacks execute outside the monitor lock in ordered dispatch.

## PUSH ROUTE SEMANTICS

Typed IPv4 prefixes, host /32, masks, gateway mode and metric retain server intent. Default tunnel/vpn_gateway supported; unknown or unsupported semantics reject the generation with a diagnostic. Unsupported IPv6/full-tunnel intent is not silently approximated.

## NET_GATEWAY / PHYSICAL BYPASS

net_gateway, remote_host and explicit route gateway/metric are rejected, not inverted into VPN ownership. Physical sockets bind the selected physical interface/address. Explicit user Direct rules keep priority through a separate direct-user outbound.

## OPENVPN DNS

Legacy DNS and modern dns server IDs/address/IPv4:port are parsed. Modern declarations supersede legacy; lowest supported server ID is preferred deterministically. Resolver tests use real bundled sing-box and custom UDP/TCP loopback DNS endpoints. Unsupported encrypted/IPv6/split-resolver semantics reject explicitly.

## SYSTEM DNS OWNERSHIP

NetCat consumes the control transcript while OpenVPN child pull filters exclude both modern dns and legacy dhcp-option. Local modern DNS directives are rejected. Real Windows DNS/interface/NRPT snapshots were not tested; they remain a release gate.

## FAIL-CLOSED ACTIVATION

A stable authenticated automatic-direct gateway checks candidate and known corporate prefixes synchronously before OS route activation or asynchronous file reload. Candidate preparation blocks new matching TCP/UDP sends and closes affected automatic-direct TCP sessions. Frozen and failed native reload tests keep main/Xray PIDs and SessionRevision unchanged. This is not an OS-wide no-leak proof for arbitrary traffic or user overrides.

## GATEWAY UDP

Per-generation peers expire after 30 seconds idle, with a 256 simultaneous-peer limit and identity-checked replies. A 300-client real UDP regression and deterministic expiry tests pass. Gateway failure is contained to its session/packet.

## GATEWAY TCP

Directional EOF performs Shutdown(Send), preserving the opposite direction until it drains. Cancellation, fatal error, generation end or two-minute idle timeout terminate the relay. Real sockets test both half-close directions, no-op and domain-edit continuity.

## ROUTE VERIFICATION

Exact checks include interface, prefix, next hop and metric for corporate routes and the helper default. Missing unambiguous owned entries can be repaired locally; foreign conflicts fail closed. Checks do not depend on unrelated main-core restart.

## ROUTE JOURNAL

Schema 3 records explicit metrics and intent before mutation; write-through, flush and atomic replace improve crash durability. Pre-existing equivalent routes are not adopted. Cleanup uses exact metric identity. Corrupt/old-schema evidence is retained with quarantine diagnostics. Route commands have bounded cancellation/termination and retain cleanup evidence on failure.

## TUN / COORDINATOR CONCURRENCY

Observed state mutations are serialized and newer TUN samples survive awaited work. Event publication is queued outside internal state locks. Deterministic barrier regressions reproduce Candidate18's overwrite and validate the fix; they do not measure a real Windows TUN GUID.

## CONVERGENCE

Suppressed structural repair still evaluates current desired state and every pending component, without running the suppressed actions. Every reconcile pass has terminal logging, including cancellation/failure. Long reconnect and pending cleanup remain visible.

## PREFLIGHT

Validation is offline and never launches a probe client. Legacy fallback belongs to actual startup. The harmless fixture reproduces Candidate18's extra child launch; two earlier real-client attempts did not establish a network attempt and are not counted as proof of one.

## LAN OVERLAP

Current connected physical prefixes are compared with corporate prefixes on activation, verification and repair. A conflicting generation is conservatively rejected; unrelated private LAN is not globally blocked. Explicit user Direct exceptions preserve priority.

## PROFILE COMPATIBILITY

Stored incompatible profiles get named migration diagnostics without silent rewriting. Three-way per-profile field merging preserves independently learned routes while rejecting competing edits to the same field. LocalListener retries bounded table resizes.

## CONFIG SECURITY

Supported directive and inline-block allowlists reject scripts, plugins, unknown external dependencies and local DNS control. Imported credentials/CA material remain under controlled storage. This deliberately restricts arbitrary .ovpn compatibility; rejected directives are explained.

## BINARY / MODULE SECURITY

Embedded hashes verify privileged OpenVPN/sing-box/Xray executable/DLL/sys files before process or Wintun loading; reparse components are rejected and held file handles prevent replacement during use. The trusted application image is the root of trust. Independent updates/rollback of pinned privileged modules are refused; signed full application packages must supply new embedded hashes. This restriction and same-user writable installation limits are documented in the audit.

## OPENVPN VERSION

Bundled 2.6.22 retained for this unpublished review. [2.6.23 contains security fixes](https://github.com/OpenVPN/openvpn/releases/tag/v2.6.23); upgrade plus disposable Windows VM/server compatibility validation is a publication gate. No disposable VM/server was available and the user's active VPN was not used for destructive acceptance.

## NETWORK EVENTS

Restart callbacks are idempotent, monitor dispatch preserves preparation-before-Ready ordering, and a failed PUSH can recover on a later restart. Physical overlap is rechecked. Private backend collision closes the current operation and retries on a new private port during local coordinator retry; public sockets stay stable.

## FAILURE DOMAIN

OpenVPN-only changes remain local to the corporate service/sidecar/gateway and exact owned routes. No new OpenVPN-only main refresh/reconfigure path is introduced. Cleanup errors remain visible instead of being represented as fully stopped.

## ZERO-DISRUPTION EVIDENCE

Native loopback tests assert actual main sing-box/Xray PID and SessionRevision stability and persistent TCP where applicable. State tests assert fake main/Zapret start/stop counters. No real TUN GUID, physical NIC failover, same-PID remote SIGUSR1 or external long-lived stream acceptance is claimed. Each confirmed finding inherits this explicit boundary; the manual matrix remains unexecuted.

## TESTS

Fresh discovery: **722**. Executed **722**, passed **722**, failed **0**, skipped **0**. Unique additions **89**. Full test names exactly match discovery, including theory parameters. Final TRX: `Candidate19-final-verified.trx`. Ten focused suites additionally produce the required state/parser/continuation/DNS/TCP/UDP/routes/activation/concurrency/security TRXs; overlapping counts are never added to 722. `targeted-summary.json` records their exact counters. RED and intermediate failures are retained as evidence, not presented as final results.

## BASELINE TEST PRESERVATION

All **633** baseline names preserved; missing **0**. Candidate18ReconnectTests' fake PowerShell interpreter now parses the explicit metric; assertions/names remain unchanged. A synthetic unscoped Link fixture and private convergence setter remain compatible. Immutable source and RED production hashes were checked separately from test fixture changes.

## BUILD

Clean Release build with warnings-as-errors: **0 warnings, 0 errors**. ProductVersion `1.0.0-beta.1`, FileVersion `1.0.0.1`, candidate metadata `Candidate19`. Packaged publish/test log is retained. Build input and bundled module hashes are captured before publishing and compared during archive verification.

## ARTIFACT INTEGRITY

NetCat.exe SHA256: `5B2676F5D5B8BE30CFB759966BD352539B6620C72E5BEFA8DDB23A4DAB89D3D7`. Exact packaged smoke PID 36216 exited 0; no unexpected owned child remained. Packaged version commands confirmed sing-box 1.14.0, Xray 26.3.27 and OpenVPN 2.6.22.

The exact packaged EXE is smoke-tested with isolated smoke state; identity, hash, version, PID, startup log and exit code are recorded in `smoke-final.json`. Final EXE and review ZIP SHA256, entry count, every-entry CRC and every-file comparison are recorded in the adjacent `archive-verification.json` and `.zip.sha256`. The ZIP hash cannot be embedded into that same ZIP; the final user report supplies both exact hashes.

## MANUAL ACCEPTANCE STILL REQUIRED

`CANDIDATE19_MANUAL_ACCEPTANCE.md` lists unexecuted disposable Windows VM tests: real Wintun identity/routes, OpenVPN server authentication and same-PID SIGUSR1, fragmented PUSH, physical NIC changes, system DNS/NRPT ownership, activation traffic flood, foreign-route conflicts, crash/power-loss cleanup, and long-lived external TCP. OpenVPN 2.6.23 upgrade acceptance is also outstanding. Green automated tests do not make Candidate19 publication-ready.

## NOT PUBLISHED

Local review only. No push, tag, release, update-channel publication, production replacement or deliberate shutdown/restart of the user's active VPN was performed.

