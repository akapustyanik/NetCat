# NetCat 1.0.0-beta.1 — Candidate20 local review

## ROOT CAUSE

Candidate19 resolved process ownership, continuation, and prefix boundaries, but left architectural gaps around corporate domain activation:
1. In `GuardedDirectGateway`, host resolution via `Dns.GetHostAddressesAsync` leaked corporate queries to System DNS, and unhandled domain requests could fall back to Main VPN / automatic direct before native domain rule reload.
2. In `OpenVpnSidecar`, asynchronous `ApplyAsync` lacked transactional boundary guards, allowing stale apply passes (`stillCurrent == false`) to overwrite domain/prefix rule files and tear down running backends.
3. In `CorporateDnsGuard`, dynamic return ports risked collisions with router listeners without explicit exclusion.
4. In `RuntimeCoordinator`, stale TUN diagnostic reasons suppressed independent desired work during reconcile passes.
5. In LAN policy, the Option A contract required strict fail-closed rejection of any corporate/physical prefix overlap without user-rule overrides.

Findings, architecture details, and reproductions are indexed in `CANDIDATE20_ARCHITECTURE_AUDIT.md` and `artifacts/Candidate20-verification`.

## CANDIDATE19 BASELINE

Candidate19 executed 722 tests with 0 failed and 0 skipped. Immutable source, review ZIP (`3DAE0EB20E160BD600DCA271B6AFBED54D58289A5270789CF265812AED585506`), and EXE (`5B2676F5D5B8BE30CFB759966BD352539B6620C72E5BEFA8DDB23A4DAB89D3D7`) were verified before Candidate20 development. All 722 baseline test names are preserved without modification. RED workspace production files match baseline source byte-for-byte. See `Candidate19-baseline.json`.

## CONFIRMED CANDIDATE20 DEFECTS AND RESOLUTIONS

- **P0: Corporate Domain Leak via GuardedDirectGateway & System DNS**: `GuardedDirectGateway` now consults `CorporateDomainGuard` synchronously across `ServeAsync`, `Resolve`, and `UdpAssociation`. Matching corporate domains immediately throw `IOException("Corporate destination cannot use automatic direct.")` before any DNS query or connection attempt, eliminating the leak.
- **P0: Unified Synchronous Domain Guard (`CorporateDomainGuard`)**: Canonicalizes domain names (IDN punycode, case-insensitivity, trailing dots, suffix matching), supports candidate lifecycle (`(ProfileId, Generation)`), provides thread-safe snapshot reads, and tracks `Revision`. Integrated into `RouterService`, `CorporateDnsGuard`, `GuardedDirectGateway`, and `RuntimeCoordinator`.
- **P0: Reconcile Coalescing Without Dropping Desired Work**: Removed early return on suppressed structural repair in `RuntimeCoordinator`. The planner evaluates fresh observed and desired state, ensuring independent OFF/switch/settings actions execute while diagnostic reasons only select logs.
- **P1: Transactional Sidecar Apply (`OpenVpnSidecar.cs`)**: Stale checks (`stillCurrent`) precede file mutation and backend process modification. Cancelled or stale applications throw `OperationCanceledException` without destroying active valid backends or overwriting rule files.
- **P1: Collision-Free Return Ports (`CorporateDnsGuard.cs`)**: Allocates four mutually unique ports (`DirectPort`, `DirectReturnPort`, `VpnPort`, `VpnReturnPort`), guarantees exclusion of main router listeners (`localPort`, `bridge`, `latencyPort`, `socksPort`, `dnsPort`), and handles idempotent teardown.
- **P1: LAN Overlap Contract (Option A)**: Any corporate/physical connected-prefix overlap rejects the entire OpenVPN generation before route installation. Direct router priority does not override service admission.

## OPENVPN 2.6.23 BUILD BLOCKER

The build of OpenVPN 2.6.23 from official signed source (`4041C709162BEC1325ABF5AA8CF27A255CC477C634B15EE310411C701FC40A96`) was attempted via MSVC toolset 14.44.35207 and CMake 3.31.6. The build is **BLOCKED** by compiler error `MSB8040: Spectre-mitigated libraries are required`. Because the current environment is non-elevated, MSVC Spectre libraries cannot be installed without administrator rights. In accordance with security requirements, Spectre mitigation flags were NOT disabled. Pinned OpenVPN 2.6.22 is retained for local review; publication is blocked. See `CANDIDATE20_OPENVPN_BUILD.md`.

## TESTS AND BASELINE PRESERVATION

- **Fresh Discovery**: **792** tests.
- **Executed**: **792**, **Passed**: **792**, **Failed**: **0**, **Skipped**: **0**.
- **Candidate19 Baseline Tests Preserved**: Exactly **722** preserved, **0** missing.
- **New Candidate20 Tests**: **70** tests covering domain leak prevention, candidate lifecycle, transactional apply, DNS guard return ports, LAN overlap Option A, and reconcile coalescing.
- **All 7 Targeted Suites Green**:
  1. `Candidate20-reconcile-coalescing.trx` (12 passed)
  2. `Candidate20-domain-activation.trx` (7 passed)
  3. `Candidate20-domain-route-guard.trx` (9 passed)
  4. `Candidate20-candidate-lifecycle.trx` (23 passed)
  5. `Candidate20-lan-overlap.trx` (5 passed)
  6. `Candidate20-stale-overlay.trx` (9 passed)
  7. `Candidate20-openvpn-module.trx` (2 passed)
- Comprehensive test results recorded in `artifacts/Candidate20-verification/Candidate20-final-verified.trx`.

## BUILD

Clean Release build with warnings-as-errors: **0 warnings, 0 errors**.
- ProductVersion: `1.0.0-beta.1`
- FileVersion: `1.0.0.1`
- CandidateName: `Candidate20`
- Target: `net8.0-windows`, `win-x64`, self-contained single-file binary.

## ARTIFACT INTEGRITY & SMOKE TEST

- Single-file binary: `artifacts/NetCat-1.0.0-beta.1-Candidate20/NetCat.exe`
- File size: 168,128,986 bytes
- SHA256: `FFE70C0ADD8A2A78C5DBA818E00CFFB30F882EB154B5FDD3003FA44332299AF6`
- Exact smoke test: PID 30308 exited with code `0`.
- Zero unexpected owned child processes remaining.
- Packaged modules verified:
  - OpenVPN: 2.6.22
  - sing-box: 1.14.0
  - Xray: 26.3.27
  - wintun: 0.14.1

## MANUAL ACCEPTANCE REQUIREMENTS

`CANDIDATE20_MANUAL_ACCEPTANCE.md` documents required disposable Windows VM tests (real Wintun adapter lifecycle, remote OpenVPN server authentication, fragmented PUSH, physical NIC failovers, system DNS/NRPT verification, and long-lived TCP streams). Candidate20 remains designated for local review only.

## NOT PUBLISHED

Local review only. No git commit, no git push, no git tag, no release, and no update-channel publication performed.
