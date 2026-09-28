# NetCat 1.0.0-beta.1 Candidate14 — Luna

Candidate14 continues Candidate13. Candidate13 tray behavior remains intact. The
current user VPN and existing NetCat process were not stopped or reconfigured.

## Handoff audit

The partial working-tree edits were audited before implementation.

- KEEP: runtime coordinator ownership, `TunHealthTracker`, application-lifetime
  `PhysicalNetworkMonitor`, Candidate13 tray implementation, and the existing
  Desired/Observed separation.
- REWORK: the physical-provider interface was made backward-compatible with
  existing fakes; TUN diagnostics now use the actual `RouterHealth` fields;
  physical selection falls back from an unavailable preferred NIC to fresh
  candidates; virtual-adapter filtering and switch logging were completed.
- DROP: no arbitrary delays, no hardcoded Ethernet/Wi-Fi names, no UI string
  replacement, no second runtime coordinator or local probe as primary health.

## Candidate14 changes

The primary VPN headline is derived from `RuntimeCoordinator.CurrentObservedState`
and its `TunStructuralStatus`. A healthy authoritative TUN reports `VPN
подключён`; a local verification-port or SOCKS diagnostic remains secondary and
cannot downgrade it. Structural TUN reconciliation is emitted only from a fresh
inspection: process exit is structural, a missing interface and missing routes
require confirmation, route-query errors are `Unknown`, and local datapath
failures are transient. Structured `TUN_OBSERVE` and `TUN_SIGNAL` records are
written for coordinator and monitor observations.

Physical selection evaluates all currently usable Ethernet/Wi-Fi candidates with
an IPv4 route. A healthy current binding is preferred for stability; when it is
gone, the best fresh route metric is selected with interface-index tie breaking.
Virtual, VPN, Wintun/TAP, WireGuard, Tailscale, NetCat and Hyper-V adapters are
excluded. An unavailable configured preference no longer blocks failover. A
binding change increments the generation and logs `PHYSICAL_NETWORK_SWITCH` with
old/new interface index and name. Existing coordinator rebind and traffic
baseline behavior remain responsible for the component updates.

Primary and secondary status text now wrap inside bounded, centered containers in
the main window. The layout is suitable for long Russian status strings at the
normal 100–150% DPI range without shrinking the whole interface.

## Verification

38 Candidate14 tests cover TUN health classification, stale suppression, upstream
and DNS separation, fresh physical-interface selection, virtual filtering,
generation/event coalescing, responsive status markup, and Candidate13
regressions. The existing five tray interaction tests remain present.

Clean Release build: 0 warnings, 0 errors.

Full fresh suite: **507 discovered, 507 executed, 507 passed, 0 failed, 0
skipped**. Exact Candidate14 EXE smoke exit code: **0**. The smoke invocation was
isolated with `--smoke` and `RunAsInvoker`; it did not create a real user TUN or
WinDivert route.

Candidate14 artifact:
`artifacts/NetCat-1.0.0-beta.1-Candidate14/`

FileVersion remains **1.0.0.1** and ProductVersion remains **1.0.0-beta.1**.
The review ZIP contains the current source, final TRX, verification evidence,
implementation report and exact Candidate14 artifact. It is not published.

## Manual acceptance still required

A. Run VPN + TUN for five minutes and verify a healthy primary headline while a
busy local diagnostic port appears only as secondary detail.

B. Introduce a brief weak TUN probe glitch and verify that Router, Zapret and
OpenVPN are not restarted.

C. Keep Wi-Fi usable, unplug Ethernet, and verify automatic fresh Wi-Fi
selection, VPN/TUN/Zapret rebind and no prolonged false unavailable state.

D. Reconnect Ethernet and verify deterministic selection without interface
flip-flop.

E. Check long statuses at 100%, 125% and 150% Windows scaling.

F. Verify one left tray click opens/focuses once and right click opens the menu.

These real-machine checks remain manual and were not performed through the
connection used for this work.

**NOT PUBLISHED.**
