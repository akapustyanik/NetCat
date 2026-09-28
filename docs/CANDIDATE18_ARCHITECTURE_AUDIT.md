# Candidate18 independent audit of Candidate17

Audit baseline: Candidate17 EXE SHA256 `17F14AEAC97CFDFC0BDEE3A9A6578B6ABE46E36CAE6CD0F6BA41AD0B545183C8`, review ZIP `52C9870E51F17B15B749F512722690442ACD6369192495EBE78F5173E690A5F1`. Baseline files were read, not rebuilt or overwritten. The verification directory contains copied baseline TRX and hashes. Prior reports overstated ownership persistence and process-exit coverage: those did not cover cross-profile forwarding or internal reconnect.

## Production call and data flow

UI `UserSelectedOpenVpnProfile`, `UserToggledOpenVpn`, routing settings → serialized `RuntimeConfigurationRepository` and desired-state repository → `DesiredRuntimeState` → `RuntimeCoordinator` → `EffectiveRuntimeConfigBuilder` → `RuntimePlanner`.

OpenVPN link actions call `OpenVpnService.EnsureRunningAsync/EnsureStoppedAsync`. The service owns one `ProcessHost` (Windows kill-on-close Job Object), its `WintunAdapter` handle, process-lifetime output monitor, and exact route journal. `OpenVpnGenerationMonitor` consumes PUSH/ready/restart/failure lines throughout the child lifetime. `OpenVpnLink` is published only after capture, route installation and verification; it carries profile identity and connection generation.

`OpenVpnService.LinkChanged` synchronously invalidates the forwarding lease, then signals coordinator reconciliation. This signal is independent of `PhysicalNetworkMonitor`; unchanged virtual-adapter notifications cannot suppress it. Main lifecycle stays Running. `FinalizeRouting` repairs/verifies owned routes, persists the latest route set, and calls `RouterService.ApplyOpenVpnOverlayAsync` only. That operation calls `OpenVpnSidecar.ApplyAsync`; it cannot call `RefreshPhysicalAsync`, `ReconfigureInternal`, `ReconfigureCore`, or Zapret.

Main-router startup creates the stable gateway lease before generating its configuration. `SingBoxConfig.Build` includes stable encrypted loopback outbounds and local rule-set paths. OpenVPN interface, IP, PUSH and DNS never become dynamic main-core configuration. A failed gateway startup leaves its public sockets owned and rejecting and raises an OpenVPN-local retry; it does not prevent main startup.

`PhysicalNetworkMonitor` retains Candidate17 complete-binding comparison. Real physical changes remain main-router reasons; OpenVPN-only signals do not pretend to be physical changes. `RouteTable` native observations remain read-only. Windows mutation remains in validated exact-interface/gateway/prefix PowerShell operations, now journaled before mutation.

## Findings and reproduction

| Finding | Candidate17 evidence | Candidate18 correction / tests |
|---|---|---|
| Cross-profile forwarding | `RememberRoutes(all profiles)` → one rule-set → sidecar final corp. Isolated native baseline test actually reaches echo A through B and fails the no-leak assertion. | Current-generation allowlist behind authenticated `owned` channel; other known prefixes reject. `InactiveProfileRoutesAreFailClosedWhileAnotherProfileIsActive`, `ProfileSwitchDoesNotRouteOldProfileThroughNewTunnel`. |
| Unbounded persistence | `LearnedRoutes.Concat(routes)` and never-cleared HashSet. Initial red tests fail replacement, deletion and public-policy revocation. | Repository replaces, including empty generation; ownership rebuilt from current profiles with current policy. |
| Same-PID reconnect | `host.Line -= ParseLine` in startup finally. Baseline process transcript retains PID and stale DNS; red test expects D2 and sees D1. | Process-lifetime monitor, independent invalidation and ready signals. 11 reconnect tests exercise the actual service with an owned stdout process and substituted adapter/route boundary. |
| Silent static route loss | Prepare strips `route`, `route-ipv6`. Three initial red tests fail. | Explicit import/validation rejection with Russian explanation. No weakening of script/plugin restrictions. |
| Unowned gateway ports | Free-port probes close before main references them. Initial exclusive-bind test fails. | Lifetime socket lease in NetCat, plus AEAD-2022 authenticated native transport. TCP/UDP reservations persist through OFF/crash. |
| Profile mismatch | Planner Start while service rejects another running profile. Initial stop-count test fails. | Stop/fail-close/cleanup A → Start B → verify → overlay, all local. Failed B remains closed. |
| Partial route install | Startup wrote journal only after all prefixes were installed. | Schema-2 intent before every mutation, exact rollback including verification/cancellation, atomic journal replacement, repair preserves ownership. |
| Standalone DNS | No main interception when main OFF, so dedicated listener alone cannot route system DNS. | Explicit IP-only standalone contract in visible status and routing-page description. No global DNS changes introduced. |
| Unexpected exit cleanup | C17 only deactivated sidecar; route cleanup awaited a later stop/start and had no process-lifetime generation invalidation. | Immediate link invalidation, serialized exact cleanup; persisted journal recovery on subsequent launch. |
| Domains edit disruption | C17 OpenVpnDomains included in main routing fingerprint/config. | Reloadable dedicated domain rule-set and OpenVPN-only fingerprint; native byte-identical main-config test. |

Initial eight red tests ran on the untouched working Candidate17 before the first production edits. Additional baseline native reproductions ran later in an isolated extraction of the immutable Candidate17 review ZIP. That extraction substitutes only process launch and adapter capture for the reconnect test; the seam patch is packaged. This is not a claim that every later test preceded its production edit. No baseline artifact was modified. Test seams do not replace parser lifetime or route journal ordering.

## Ownership policy and priority

1. Existing infrastructure exceptions needed to avoid recursive core traffic, then user-authored rules.
2. Automatic corporate ownership before service defaults/private-direct: `openvpn-owned` interception.
3. On the authenticated owned channel: only prefixes of the current verified profile/generation can use corp; everything else rejects, including stale main-file matches.
4. Explicit user OpenVPN rules use a separately authenticated explicit channel, preserving intentional overrides. Explicit user Direct/VPN/Block rules stay above ownership in main.
5. Unrelated private traffic keeps its direct path. No global RFC1918 deletion or blackholes.

Profile persistence stores last successful generation, not historical union. Successful empty PUSH clears previous ownership. Deleting a profile removes its recorded ownership. Disabling public PUSH policy removes public ownership and restarts only the OpenVPN link when necessary. Runtime test/probe links without profile identity remain compatible with old native fixtures; production service links always carry profile identity and generation.

The main intercept file is an asynchronously reloaded sing-box local rule-set. Native tests exercise actual reload; stale interception is safe because the owned channel independently checks the active generation. Newly discovered prefixes become main policy through the watcher and exact Windows routes. Actual Wintun/kernel route timing must still be checked in the VM acceptance; no atomic cross-process/OS route transaction is claimed.

## Gateway and DNS security

The public endpoint is an exclusive NetCat-owned TCP+UDP lease, not a free-port promise. The sidecar may restart on a private backend port. Native cores use Shadowsocks AEAD-2022 with a random 32-byte server key and separate random user keys; this is an internal local transport, not a change of user VPN protocol. An impostor at the private backend cannot authenticate/decrypt data. Main DNS uses the same authenticated transport to a virtual DNS target, not unauthenticated UDP to a reclaimable child listener. The nominal DNS TCP/UDP port is held by the lease and rejects external traffic.

The relay closes existing corporate connections on generation invalidation, bounds UDP sessions, and never decodes user payload or implements its own cipher. Secrets exist only in protected runtime config; source/evidence use synthetic endpoints and no user credentials. Logs redact secret-bearing lines. Runtime paths, journal and next/config files reject reparse traversal. ProcessHost Job Objects terminate owned children on app crash; route recovery journal remains for the next start because dead code cannot execute cleanup after a hard crash.

Protocol support was checked against official [Shadowsocks inbound documentation](https://sing-box.sagernet.org/configuration/inbound/shadowsocks/) and actual bundled binaries. Native coverage is authoritative for the bundled version; documentation alone was not used as evidence of runtime behavior.

Corporate DNS forwards only through current sidecar interface/address and current PUSH or override. Main corporate rules and sidecar cache are disabled; positive-TTL tests verify OFF and A→B/reconnect do not reuse old answers or contact the controlled ordinary resolver.

## Race/failure matrix

| Scenario | Handling / automated boundary | Remaining real-system check |
|---|---|---|
| OpenVPN unexpected exit | Synchronous invalidation, async journal cleanup; owned-process test | Real driver removal timing |
| Sidecar exit ON/OFF | Lease rejects, independent coordinator retry; native crash/recovery and fake-planner tests | Actual TUN long-lived traffic |
| Both exits / stale exit callback | Link invalidation is idempotent; published PID prevents old exit invalidating replacement | Stress VM with real OpenVPN |
| Same PID PUSH/DNS/IP changes | Monitor clears each generation, publishes only current after route verification; transcript tests | Real server SIGUSR1, changed PUSH |
| OFF during reconnect | Cancel pending readiness, generation invalidation, stop/cleanup; test | Driver shutdown latency |
| ON/OFF storm / profile-switch retry | Serialized coordinator, fresh intent checks, local dependencies and failure counts | Extended interactive stress |
| DNS edit during reconnect | Effective current override applied only at overlay, no main fingerprint change | Real corporate DNS |
| Domains edit | Reload local domain set; native main bytes/PIDs unchanged | OS resolver/application caches |
| Public policy change/deletion | Current-profile policy filter and local stop/restart; ownership tests | Public route Windows priority |
| Partial install/verify/write failure | Intent journal before mutation; exact rollback; injected boundary tests | PowerShell/driver fault injection VM |
| Corrupt/stale journal | Validate schema/IP/CIDR, refuse malformed cleanup; verify adapter name+index on startup | Index reuse across reboot |
| Shutdown while sidecar restart | Lifetime/invalidated generation checked at locked publication; Job Object owns child | Hard app termination VM |
| Physical failover during reconnect | Independent physical binding signal remains functional; existing Candidate17 tests retained | Ethernet→Wi-Fi→Ethernet |
| TCP/UDP collision | Exclusive public sockets, private collision causes closed path; native tests | Host-specific endpoint security software |
| Async cancellation | Readiness, journal operations, sidecar validation and publication check tokens; cleanup uses uncancelled exact rollback | Exhaustive external OS scheduling not claimed |

## Rejected / narrowed claims

- Candidate17 normal OpenVPN ON/OFF did not call the old full-router refresh; its three real native tests already establish that narrow case. That fix is retained.
- Fake no-TUN tests do not prove real NetCat-TUN GUID/index continuity. Manual/VM acceptance remains mandatory.
- Killing openvpn.exe is not an internal reconnect. Transcript test keeps one PID; actual server-driven reconnect remains separate.
- Standalone OpenVPN does not implement split DNS or a system-wide kill switch. It supports installed IP routes while connected. Domain interception/fail-closed DNS requires main VPN/TUN; the UI now says so.
- Windows crash cleanup cannot run after process death. Job Object kills children; exact persistent journal is the recovery mechanism on next start. No claim of synchronous PowerShell cleanup after a hard OS/app crash.

Updater, release signing, and update channel code are unchanged relative to Candidate17.
