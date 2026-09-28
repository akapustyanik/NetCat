# NetCat 1.0.0-beta.1 Candidate15 — Luna

## INITIAL PHYSICAL STATE

state model: `PhysicalNetworkAvailability.Unknown`, `Ready`, `Unavailable`.

initial state: `Unknown`; it is stored separately from the legacy readiness boolean.

initial capture: `PhysicalNetworkMonitor.Start()` schedules an app-lifetime initial capture independently of VPN/TUN desired state and `MainWindow`. This read-only capture does not request reconcile or implicitly restore connections; the startup-restore setting remains authoritative.

UI before capture: `Определяю состояние сети…`; the unavailable message is reserved for an authoritative failed capture.

Ready transition: a usable physical Ethernet/Wi-Fi binding publishes `Ready` before convergence is projected.

Unavailable transition: only a completed capture with no usable physical binding publishes `Unavailable` and may enter `WaitingForPhysicalNetwork`.

## TUN LIFECYCLE

router lifecycle model: `StoppedByDesired`, `Starting`, `Running`, `Stopping`, `FailedUnexpectedly`, owned by `RuntimeCoordinator`.

startup classification: missing process, interface, or routes while `Starting` is `Starting`; topology with a weak local probe is `TransientDegraded`.

stopping classification: missing TUN while `Stopping` is expected (`Unknown`) and cannot emit a structural signal.

unexpected-exit classification: a process exit after `Running` is `StructuralFailure`.

structural trigger rule: `TunStructuralFailure` requires lifecycle-aware classification and fresh structural evidence; raw `processAlive=false` is insufficient during startup or stopping.

false startup trigger removed: `TunHealthTracker`, `TunnelInspection`, `RuntimeCoordinator`, `WaitTunReady`, and `PhysicalNetworkMonitor` now carry the lifecycle context through one classifier boundary.

WaitTunReady integration: startup polling uses `Starting` and the existing readiness timeout, including when the process has not appeared yet. Success immediately publishes fresh Healthy observed state and transitions to Running. Timeout or a router-start exception transitions to FailedUnexpectedly with normal retry/backoff. Real unexpected exit remains recoverable even when VpnRunning has already become false.

## SECONDARY TUN DIAGNOSTICS

weak probe policy: `TunHealthPolicy.WeakDiagnosticConfirmationCount` is the named threshold; weak local SOCKS/probe failures remain diagnostic only.

healthy UI: an authoritative `Healthy` TUN keeps `VPN подключён` and hides one-off weak local probe text from the secondary line.

persistent weak diagnostic: repeated weak failures use `Дополнительная проверка TUN временно недоступна` without implying loss of access.

structural UI: confirmed structural failure keeps the recovery message `TUN недоступен · восстанавливаю…`.

runtime convergence independence: the secondary projection never requests reconcile and cannot change `RuntimeConvergenceState`.

## BUILD IDENTITY

authoritative source: `Directory.Build.props` emits `NetCatCandidate` assembly metadata; `NetCat.Core.BuildIdentity` reads that metadata and the informational version.

APP_START candidate: `Candidate15` in the Candidate15 artifact; version `1.0.0-beta.1`.

hardcoded stale candidate refs removed: the runtime `Candidate13` APP_START literal was removed; the UI now logs `BuildIdentity.Candidate`.

## REGRESSION

All 507 baseline test names are compared against the fresh TRX by the archive verification script. Items below are covered by automated regression tests and source review; live network acceptance remains required.

Ethernet->WiFi: preserved Candidate14 physical-provider selection and coordinator rebind.

WiFi->Ethernet: preserved deterministic healthy-binding preference and fresh capture.

Zapret rebind: preserved `EnsureMainRouterForPhysicalBinding` and Zapret physical fingerprint flow.

tray: Candidate13 single-left-click activation and right-click menu remain unchanged.

profile switch: live profile selection continues through `RuntimeCoordinator`.

hidden autostart: hidden presentation and runtime restore remain unchanged.

OpenVPN: route validation and separate link/routes satisfaction remain unchanged.

traffic: physical-interface traffic sampling remains unchanged.

## TESTS

discovered: **534**

executed: **534**

passed: **534**

failed: **0**

skipped: **0**

new Candidate15 tests: **27**, covering initial physical state, app-lifetime capture, startup/stopping/unexpected-exit TUN semantics, weak diagnostic filtering, lifecycle ownership, build identity, and Candidate14 regressions.

Evidence: `artifacts/Candidate15-verification/Candidate15-final-verified.trx`, fresh discovery, and a clean build with zero warnings/errors. Added executable tests exercise the production coordinator/monitor startup barrier, capture independence, successful readiness publication, unexpected process exit, startup exception retries, and weak diagnostic projection.

## BUILD

artifact: `artifacts/NetCat-1.0.0-beta.1-Candidate15/`

artifact exists: yes

artifact in review ZIP: yes

NetCat.exe SHA256: `528E013468A466A6A034BF83832E2BD234637FE2D2400D6569D2B3A1E03C8FE3`

review ZIP SHA256: recorded in `artifacts/Candidate15-verification/archive-verification.json` and the `.zip.sha256` sidecar.

FileVersion: `1.0.0.1`

ProductVersion: `1.0.0-beta.1`

smoke: exact Candidate15 EXE, isolated `--smoke` with `RunAsInvoker`, exit code **0**.

## MANUAL ACCEPTANCE STILL REQUIRED

yes

Perform these checks on Candidate15 when interrupting the VPN is safe:

- A: open with Ethernet connected; before capture the status is neutral, then Ready. Repeat hidden autostart and with restore disabled.
- B: start VPN; missing startup process/interface/routes must log Starting without requesting TunStructuralFailure. WaitTunReady must reach Running/Healthy.
- C: leave a healthy VPN running for 5–10 minutes; occasional weak diagnostics must not change the primary connected status. Repeated weak failures may show only neutral secondary text.
- D: manually terminate the owned sing-box while VPN is desired ON; verify fresh structural detection and automatic recovery. This disruptive test was not run against the user session.
- E: Ethernet → Wi-Fi → Ethernet; verify automatic rebind and Zapret recovery.
- F: check tray single click/right click, live profile switching, hidden autostart, OpenVPN routes, and traffic counters.

The exact Candidate15 EXE passed isolated `--smoke`; its diagnostic log is included as evidence. No active user VPN was stopped, reconfigured, or used for destructive failure injection. No tags, push, or release publication.

## NOT PUBLISHED
