# NetCat 1.0.0-beta.1 Candidate18 — local review

## ROOT CAUSE

Candidate17 isolated ordinary OpenVPN ON/OFF from the main router, but treated all learned prefixes as one forwarding set and treated the first OpenVPN initialization as the whole process lifetime. Its gateway ports were released after probing. These independent gaps caused cross-profile forwarding, stale reconnect state, and an endpoint ownership race.

## INDEPENDENT AUDIT FINDINGS

The production UI → repository → desired state → planner/coordinator → OpenVPN → sidecar → main config flow was traced against immutable Candidate17 source and evidence. See `CANDIDATE18_ARCHITECTURE_AUDIT.md` for the per-finding call/data flow, reproduction, correction and race matrix. The review includes exact baseline source, baseline TRX and the test-boundary patch for independent reproduction.

Eight red tests ran before production edits. Two later independent reproductions used an isolated Candidate17 extraction: a real native gateway forwarded an inactive prefix, and one owned process retained stale DNS after a same-PID reconnect transcript. The later reproductions were not run before their corresponding production fixes; this chronology is explicitly preserved. Other regression tests must not be mistaken for pre-fix red evidence.

## CONFIRMED CANDIDATE17 DEFECTS

| Defect and original flow | Red evidence | Correction / regression evidence |
|---|---|---|
| All-profile learned routes → one outbound → current corp | Baseline native echo leaks A through B | Authenticated owned channel allowlists current generation; native inactive/profile-switch/delayed-watcher tests |
| Repository concatenation and sidecar HashSet retain old/deleted routes | Initial replacement, deletion, public-policy tests | Replace latest generation; rebuild ownership from live profiles; ownership suite |
| Startup finally detaches stdout parser | Baseline same-PID DNS remains D1 after D2 | Lifetime monitor and generation publication gate; 11 reconnect tests |
| Static directives silently removed by Prepare | Three initial static-route tests | Explicit Russian validation rejection; original sanitization retained |
| Free-port probe closes sockets before main config uses them | Initial exclusive-bind test | NetCat-owned TCP/UDP lease and native authenticated backend; native collision/crash tests |
| Planner starts B while service still runs A | Initial mismatch stop-count test | Local Stop A → Start B → verify overlay; failure/coordinator tests |
| Partial route writes precede journal persistence | Audited install/save ordering; later injected failures | Intent journal before mutation, exact verification/rollback; reconnect and failure tests |
| OpenVPN domains edit enters main fingerprint | Audited builder/fingerprint flow | Reloadable domain rule-set; native byte-identical config test |
| Unexpected exit leaves current link/routes until later cleanup | Audited process-exit flow; owned-process regression | Immediate invalidation and serialized journal cleanup |

Every main stability claim is bounded below: native tests cover real core PIDs/config and loopback traffic; TUN/SessionRevision/Zapret assertions also use injected coordinator boundaries. They do not prove a real Windows TUN transition.

## REJECTED / NOT REPRODUCED FINDINGS

The original Candidate16 full-refresh path is not present in ordinary Candidate17 OpenVPN ON/OFF. It was preserved as an independent sidecar path. Real Ethernet/Wi-Fi recovery, real server-driven reconnect, and Wintun continuity were not executed on the user's network. Standalone domain split DNS was never implemented by the sidecar alone; its supported contract is now explicit rather than claiming full DNS support.

## ARCHITECTURE

`FinalizeRouting` updates only verified OpenVPN routes, ownership files and sidecar. Main config references stable authenticated endpoints and reloadable files. Interface, source address, gateway, PUSH and DNS remain sidecar-local. OpenVPN-only actions never call main `RefreshPhysicalAsync`/`ReconfigureCore`, restart Xray/Zapret, or increment the main session.

## ROUTE OWNERSHIP

Current verified profile/generation owns its accepted routes. Known inactive prefixes reject. User rules remain above automatic ownership, which precedes service/private defaults. Latest successful PUSH replaces stored prefixes, including an empty set. Deletion and public-policy changes remove obsolete ownership. A stale main rule-set cannot authorize an old prefix in a new sidecar: the owned channel independently rejects it. No global RFC1918 blacklist is introduced. Native unrelated-network checks use loopback substitutes; actual LAN acceptance remains manual.

## OPENVPN RECONNECT GENERATIONS

The process-lifetime monitor invalidates on restart/failure, clears generation data, and publishes a profile-tagged link only after interface capture and exact route verification. The coordinator receives an independent link-change signal. Stale async completion cannot reactivate an invalidated gateway. Same-PID tests use an owned PowerShell stdout transcript with real service/parser logic and fake adapter/route boundaries; they are not a real OpenVPN-server reconnect.

## STATIC PROFILE ROUTES

Chosen contract B: static `route`, `route-ipv6`, `route-gateway`, and `route-metric` are explicitly rejected during validation/import. No silent discard and no delegation of OS route installation to OpenVPN. Scripts/plugins remain prohibited.

## OPENVPN DNS

Corporate DNS travels through authenticated main-to-gateway transport and only the active sidecar's bound resolver. Cache is disabled on that path. Real native tests with TTL 600 prove OFF cannot return the old answer and B/reconnect use the replacement DNS without contacting the controlled ordinary resolver. A server must supply a valid IPv4 DNS or the user must supply an explicit corporate DNS override; missing DNS is an error, not ordinary-resolver fallback. Main OFF is explicitly IP-only: no standalone domain split DNS, global DNS changes, or system-wide kill-switch guarantee.

## STABLE GATEWAY OWNERSHIP

NetCat retains exclusive public TCP and UDP sockets throughout gateway lifetime, including OFF and child failure. Payload uses bundled sing-box AEAD-2022 with random server and separate owned/explicit user keys. A private backend impostor cannot decrypt/authenticate corporate payload. Invalidation closes existing corporate connections; recovery changes only the backend sidecar. The nominal DNS port is owned/rejecting; effective DNS is a virtual target inside authenticated transport.

## PROFILE SWITCHING

Active profile selection is enabled in the UI. Planner dependencies stop/clean A before starting B and apply B only after verification. Failed B leaves corporate paths closed and main running; retry remains local. OFF/cancellation/deletion/policy changes are checked against fresh desired state before publication.

## NETWORK EVENTS

Candidate17 complete physical binding comparison is retained. NetCat-OpenVPN and no-op notifications do not become main physical restarts. Real physical changes retain their existing recovery path. Reconnect uses its own signal so filtering virtual notifications cannot hide it.

## FAILURE DOMAIN

Sidecar validation/start/crash, OpenVPN start/reconnect/exit, profile switch and journal faults stay in the OpenVPN domain. Journal writes precede mutations and preserve exact ownership during repair. Failed rollback retains the journal. Corrupt journal data is rejected. Startup recovery verifies adapter name/index before removing exact tuples; hard process death is recovered at next startup, not by pretending cleanup can run after death.

## SECURITY

Loopback-only public/backend listeners, authenticated encrypted payload, private runtime ACLs, reparse-path rejection, redacted logs, validated IPv4/CIDR and literalized PowerShell arguments remain enforced. Owned process Job Objects terminate children with NetCat. Tests/evidence contain synthetic data, not user profile credentials. Release/updater code is unchanged relative to Candidate17; packaging asserts this delta restriction.

## ZERO-DISRUPTION EVIDENCE

Retained native tests: `MainSingBoxPidStableAcrossOpenVpnOnOff`, `ProductionRouterAndXrayPidsStayStableDuringGatewayUpdates`, `NativeCorporateDnsForwarderUsesOnlyDedicatedResolver`. New native tests cover profile switching, inactive-prefix rejection, delayed rule reload, ON/OFF gateway crash, stable endpoints, existing corporate connection invalidation, DNS generation replacement and domain edits with identical main config bytes. Coordinator tests assert no main start/stop/refresh increase, stable SessionRevision, Running lifecycle and no Zapret restart. Real TUN identity and external long-lived connection survival remain manual.

## TESTS

Fresh clean/build/discovery/full Release run: **633 discovered, 633 executed, 633 passed, 0 failed, 0 skipped** (`Candidate18-final-verified.trx`). Added: 52 tests; retained Candidate17-specific: 26. Separate final suites: regression **26/26**, native **19/19**, reconnect **11/11**, route ownership **15/15**; each has 0 failed and 0 skipped. Their TRXs and logs are included. These filtered counts overlap the complete 633-case run and must not be added to it.

Earlier diagnostic failures remain packaged. Parallel execution exposed IPC/DNS timing interference in old native fixtures; isolated recheck passed 4/4. Collections now run sequentially without changing deadlines/assertions. Sequential order exposed a second WPF STA in Candidate10 after tray tests created Application; its helper now uses the existing Application dispatcher. The resulting full clean run passed 633/633. No test was deleted, renamed or skipped to obtain green results.

## BASELINE TEST PRESERVATION

Baseline: 581 (26 Candidate17 + 555 older), preserved by full test name including theory arguments. Current discovery equals executed test names. New: 52. Missing baseline names: **0**. `baseline-preservation.json` contains both the baseline name list and additions; the copied baseline TRX is sufficient to repeat comparison independently.

Two existing assertions were adapted to intentionally stronger/new contracts: the static-route sanitization test now requires explicit rejection, then checks remaining sanitization; Candidate17 native corporate DNS now uses the actual lifetime-owned gateway instead of trying to bind a second process over reserved endpoints. Candidate10 changed only its STA helper. Their names and behavioral checks remain present.

## BUILD

ProductVersion `1.0.0-beta.1`; FileVersion `1.0.0.1`; default CandidateName `Candidate18`. Fresh Release solution build: **0 warnings, 0 errors**. Intended exact artifact: `D:\MyNetCat_v1.0\artifacts\NetCat-1.0.0-beta.1-Candidate18\NetCat.exe`. Package-build and exact smoke evidence are recorded in verification; see the final artifact result below.

## ARTIFACT INTEGRITY

The package includes exact build source, build-input SHA256, runnable artifact/modules, baseline source/TRX, Candidate17→18 patch, all verification logs/TRXs and a file SHA256 manifest. Independent ZIP readback checks every entry CRC and each file against staging SHA256. `archive-verification.json` and `.zip.sha256` are outside the ZIP because a ZIP cannot contain its own final hash. Smoke must reference the exact artifact path and contain APP_START with Candidate18 and the unchanged product/file versions.

Exact artifact smoke: exit 0, PID 36780, APP_START candidate=Candidate18, FileVersion 1.0.0.1, ProductVersion 1.0.0-beta.1. EXE SHA256 `B22232713FD4AE27AFD4F4E8F0C174A471DFA422F6944EC9972414DC7CCF8F9B`. The package-build gate repeated the full 633/633 test suite successfully; publish produced no warnings/errors.

## MANUAL ACCEPTANCE STILL REQUIRED

See `CANDIDATE18_MANUAL_ACCEPTANCE.md` and the supplied continuous TCP probe. Required: real NetCat-TUN GUID/index/revision continuity; actual OpenVPN SIGUSR1 same-PID reconnect with changed PUSH/DNS/IP; exact Windows routes and corporate DNS; long-lived external TCP/stream survival; LAN behavior; sidecar-only failure; crash recovery; Ethernet→Wi-Fi→Ethernet. These were deliberately not performed on the user's active VPN. Candidate18 is not declared publication-ready.

## NOT PUBLISHED

Local review only. No git push, tag, GitHub release, update-channel publication, production replacement, or shutdown/reconfiguration of the user's active NetCat/VPN. Candidate17 EXE, review ZIP and baseline TRX hashes remain immutable and are rechecked during packaging.
