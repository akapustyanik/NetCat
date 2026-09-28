# Candidate19 independent architecture audit

Scope: immutable Candidate18 → local Candidate19 review. No publication, production replacement, or active user VPN manipulation. Evidence lives in `artifacts/Candidate19-verification`; Candidate18 source/evidence is separately retained in `artifacts/Candidate19-baseline`.

## Baseline and method

Candidate18 exact EXE SHA256: `B22232713FD4AE27AFD4F4E8F0C174A471DFA422F6944EC9972414DC7CCF8F9B`.
Candidate18 exact review ZIP SHA256: `88EC58C9F2AAF991F9C4F8C8A1417A44C4A29EA8E3B3EACC3DF9FDDBAE47D5F6`.
Baseline: 633 executed/passed, zero failed/skipped. Complete theory names, source hashes and counters were captured before production edits. RED runs use a separate working copy of those source files; they do not change the immutable copy.

| Finding | Severity, Candidate18 production flow / root cause | RED evidence | Candidate19 change and verification |
|---|---|---|---|
| OFF during reconnect | P0: CancelPendingConnection → IsRunning/Reconnecting false → planner Stopped despite owned process | initial-red: three state tests fail | Explicit phase + RequiresStop feeds coordinator/planner. State suite traverses desired → planner → service; owns only a stdout fixture process and fake adapter/routes. OFF/deletion/switch/policy/exit covered. |
| Route semantics | P0: monitor regex drops gateway/metric and host route | initial-red parser cases | Typed route model; host /32; default/vpn_gateway accepted, net_gateway/remote_host/explicit gateway/metric rejected as a generation, never silently inverted. |
| PUSH fragments | P0: monitor clears route/DNS data per line | initial-red continuation cases | Bounded transaction, continuation 2/1, timeout, no partial Ready, generation reset. |
| Modern DNS | P0: parser recognizes legacy DHCP DNS only | initial-red modern DNS cases | Typed IPv4/port/server ID, stable lowest-ID selection; native custom-port tests. IPv6/DoH/DoT/DNSSEC/SNI/split-resolver directives explicitly rejected. |
| Child DNS control | P0 policy gap: local modern dns and pushed modern DNS survive sanitizer | security-relay-red (security cases only) | Supported-directive allowlist, local dns reject, child pull filters for modern dns and all dhcp-option; raw control transcript remains available to NetCat before filtering. Real OS DNS unchanged acceptance remains VM-only. |
| New ownership activation | P0: new private prefix missing in native watcher → private/direct physical egress | native-red: real bundled sing-box, frozen initial ownership file, echo receives forbidden connection | Stable authenticated direct gateway checks in-process candidate+known ownership. Synchronous candidate preparation precedes Ready/OS routes. File write is not an acknowledgement. Frozen/failed reload, reconnect/switch and explicit user override tests. |
| UDP historical exhaustion | P1: no expiry, 256 historical client entries occupy generation forever | udp-red: 300 sequential clients fail after 256 | Idle expiry, activity clock, bounded table and identity-checked return path; 300 real UDP clients and manual-time expiry test. |
| TCP half-close | P1: WhenAny closes both pumps on first EOF | halfclose-red: client and server FIN tests fail | Per-direction EOF shuts down peer send; reverse stream drains. Both EOF/error/idle/generation end complete the relay. |
| No-op/domain edit | P1: SetBackend(null) before equality check kills sessions | native-red: both continuity tests fail | Config+generation equality checked before destructive invalidation. Real long-lived loopback sockets survive. |
| Route journal identity | P1: cleanup omits metric, deletes demonstrably different duplicate | journal-red: missing metric predicate | Schema 3 with explicit 7777 corporate/9999 helper metric; journal before mutation; skip pre-existing exact equivalent; conflicts fail closed; cleanup predicates include metric. |
| Corruption | P2: malformed journal has no quarantine diagnostic | journal-red: missing quarantine | Preserve original plus `.corrupt` copy; reject malformed and old unqualified schema; no speculative deletion. |
| Observed-state race | P1: reconcile overwrites newer TUN sample after await | concurrency-red deterministic barrier test | One mutation lock, sample sequence comparison, immutable snapshots and ordered callbacks outside lock. |
| Suppressed convergence/log | P1/P2: early return skips convergence and terminal record | concurrency-red: two tests fail | Fresh planner evaluation without repair actions, all pending components accounted for; begin/terminal finally pairing. |
| Networked preflight | P1: second client launched for three seconds; timeout treated as success | offline-preflight-red with harmless executable records launch | Offline policy validation only. Legacy fallback remains inside actual startup transaction. |

Impact for every row: no intentional main sing-box/Xray/Zapret restart or TUN recreation is added by OpenVPN-only actions. Native gateway cases assert actual main/Xray PID and SessionRevision stability. Coordinator state cases assert fake main/Zapret start/stop counts and SessionRevision. These are different evidence boundaries: none proves real TUN GUID stability or uninterrupted external traffic. Every row requiring real OS/server behavior remains on the VM acceptance list.

## Additional audited fixes without pre-fix native RED

Exact periodic route health now checks interface, prefix, gateway and metrics including the helper default even with empty learned routes. Deterministic route tests were added after implementation. Missing expected routes can be reinstalled locally; ambiguous foreign conflicts are diagnosed and kept closed, not deleted under the guise of repair.

Route commands get a 20-second cancellation deadline and bounded termination grace. ProcessHost cancels/kills its owned Job Object; journal remains when cleanup fails. Save uses write-through, flush and atomic replacement; this is not a guarantee against every Windows power-loss scenario.

Physical connected-prefix overlap is re-evaluated on generation activation, runtime verification and route repair. The whole conflicting OpenVPN generation is rejected by default; only known/candidate corporate ownership is intercepted. This is conservative and may make nonoverlapping prefixes in the same corporate generation unavailable. It is not a global private-address blacklist. Explicit user Direct rules bypass automatic ownership.

Monitor state and event dispatch are separated: queued immutable notifications execute outside the monitor lock in order, including candidate barrier before Ready. Duplicate restart invalidation is idempotent, failed PUSH can recover on a subsequent restart, and long reconnect has a 60-second degraded status with a local notification timer. Private backend collision fails the current operation closed and reselects on the coordinator's next local retry; public ports and main config remain stable. LocalListener retries table resize a bounded number of times.

Profile settings merge is three-way by profile ID/field. Concurrent learned routes survive an unrelated rename; conflicting same-field credentials reject rather than overwrite. Stored incompatible OpenVPN config gets a profile-named diagnostic on projection; no silent migration/rewriting.

## Security boundary

Dead-code audit: `ConnectionHealth` is already explicitly marked legacy in its source and retained for baseline diagnostic tests. `MainViewModel.Recovering` has a production reader in MainWindow's automatic-test timer, so it was not removed. `isStartupRestoring` / `IsStartupRestoring` are a legacy startup projection with a writer but no current production reader; retain only for compatibility, not as runtime authority. Coordinator startup/convergence state remains authoritative. This inventory does not claim a behavior-changing cleanup of these low-priority members.

OpenVPN config is a supported allowlist, with strict inline blocks and controlled import materialization. Scripts, plugins, unknown file/system/execution options and local modern DNS are rejected. Compatibility is intentionally narrower than arbitrary OpenVPN configs; users must reimport a compatible TUN client profile. Local redirect/DHCP options already stripped by Candidate18 stay stripped; pushed redirect/full-tunnel intent is now explicitly unsupported.

`TrustedModules.json` is embedded in NetCat.Engine, not loaded from a writable adjacent manifest. Before privileged module launch, executable/DLL/sys paths and hashes of OpenVPN, sing-box and Xray are checked; held read handles exclude write/delete while the process runs. OpenVPN bundle verification precedes Wintun loading. Reparse components are rejected. Legacy provider lookup stays inside the verified OpenVPN directory. Runtime and secret ACLs, Job Object ownership and signed Ed25519 application updates are retained.

This review pins privileged module versions. Independently installed replacements and rollback of OpenVPN/sing-box/Xray/Wintun are refused; a signed complete NetCat package must embed the replacement hashes. The module updater reports that policy explicitly. This is a deliberate compatibility restriction, not a claim that a writable `modules.lock.json` is trustworthy. The application's own trusted installation/EXE is the trust root; protect installation from other users using Windows ACLs. Portable same-user writable installs do not become immune to replacement of the entire application. No generic LPE claim is made. Third-party binary signature checks on fetch and release signature checks remain separate mechanisms.

## Evidence limitations and corrected reproducers

The initial native preflight attempts passed because the real client exited before a connection; they did not reproduce a network attempt. The later harmless-client reproducer fails on unchanged Candidate18 and is explicitly late relative to the production offline fix. It proves an extra child launch, not an observed remote authentication or Wintun creation.

The first half-close fixture used GetStream after Shutdown and failed in fixture code. `Candidate19-halfclose-red.trx` is the corrected pre-fix run (cached streams, real relay EOF failure). The combined security-relay RED must not be cited as half-close evidence.

Candidate18ReconnectTests' fake command interpreter was updated to parse the newly explicit route metric instead of hardcoding zero. Assertions/names remain unchanged. CurrentConvergenceState retains its private setter for an existing reflection fixture. An unscoped generation-zero synthetic Link remains usable only with no monitor; production links are scoped and checked against their live monitor generation.

Early full runs exposed these integration issues; their failing logs are retained. One owned testhost was stopped after the synthetic Link fixture hung; no user NetCat/core was killed. Failed and overlapping progress runs are not added to unique final counts.

## Narrowed/rejected findings and upstream review

* Candidate18 redirect-gateway/def1 was not reproduced as OS route takeover: route-noexec/nopull and filters already exist. Remaining issue is split-route compatibility/diagnostics.
* Log pairing is diagnostic, not network-critical. Journal flush is durability improvement, not proof against all power loss.
* Bundled OpenVPN 2.6.22 source does not implement PUSH_UPDATE in push.c; no speculative protocol extension was added.
* OpenVPN 2.6.23 was released with security fixes. It is **not bundled here**: its required real Windows Wintun/auth/DNS/reconnect/Job Object acceptance cannot be run safely against the user's active VPN, and no disposable VM/server was available. 2.6.22 is retained for this unpublished review, **not represented as a current security baseline**. Upgrade and VM validation remain release gates.

Primary sources checked: [OpenVPN 2.6 manual](https://openvpn.net/community-docs/community-articles/openvpn-2-6-manual.html), [2.6.22 PUSH transaction source](https://raw.githubusercontent.com/OpenVPN/openvpn/v2.6.22/src/openvpn/push.c), [D_PUSH logging at verbosity 3](https://raw.githubusercontent.com/OpenVPN/openvpn/v2.6.22/src/openvpn/errlevel.h), [2.6.23 release](https://github.com/OpenVPN/openvpn/releases/tag/v2.6.23). PUSH logging precedes option import/filtering in incoming_push_message, allowing NetCat parsing while blocking the child's own DNS mutation path.

No changes were pushed, tagged, published, or installed over the running application.
