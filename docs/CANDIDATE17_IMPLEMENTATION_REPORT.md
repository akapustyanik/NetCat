# NetCat 1.0.0-beta.1 Candidate17 — Astra

## ROOT CAUSE

Candidate16 finalized OpenVPN by calling the main router's RefreshPhysicalAsync → ReconfigureInternal → ReconfigureCore. That stopped sing-box and Xray and released/recreated NetCat-TUN. Its independent component startup fix was correct, but successful link ON/OFF still interrupted the main datapath.

The dependency audit is in `CANDIDATE17_ARCHITECTURE_AUDIT.md`.

## ARCHITECTURE

Chosen approach: a separate owned sing-box sidecar with authenticated loopback SOCKS and a loopback DNS forwarding listener. The main router receives their stable endpoints when its own configuration is created. OpenVPN ON/OFF updates only the sidecar and the local ownership rule-set. Main sing-box, Xray, their runtime snapshot, and main configuration file remain unchanged.

The sidecar owns the changing OpenVPN interface name, IPv4 bind address and PUSH/override DNS. It has no TUN, auto-route, system DNS mutation or default-route mutation. Windows Job Object ownership terminates the sidecar on application exit/crash. Unexpected OpenVPN exit deactivates the gateway and signals component reconciliation separately from physical-adapter notifications. Sidecar failure also triggers its own route-finalization retry.

`RuntimeCoordinator` no longer calls RefreshPhysicalAsync for OpenVPN. The former openvpn-routing-overlay helper and lifecycle transition were removed. It now calls the required IRouterRuntime.ApplyOpenVpnOverlayAsync operation. RouterService implements that operation solely through OpenVpnSidecar. OpenVPN-only operation no longer needs a helper main TUN.

Known route ownership uses a local source rule-set. The main rule remains directed at the stable gateway in both ON and OFF states. File reload support is [documented by sing-box](https://sing-box.sagernet.org/configuration/rule-set/) and was also verified with the actual bundled 1.14.0 executable. Dynamic DNS forwarding uses the supported [direct inbound](https://sing-box.sagernet.org/configuration/inbound/direct/).

A stable outbound bound to an absent interface was separately probed: the binary starts. That alone does not establish safe live adapter recreation or solve changing PUSH DNS; the chosen sidecar confines those uncertainties to OpenVPN. No live user adapter was created or removed for that probe.

The legacy no-gateway SingBoxConfig.Build overload still supports static standalone/probe configurations and their regression tests. The production main-router path always supplies OpenVpnGateway and never embeds the dynamic OpenVPN interface/address/DNS in its configuration.

## ROUTING AND DNS

- PUSH/profile-derived route installation and exact interface/gateway verification remain in OpenVpnService.
- OFF removes only the journaled profile-owned prefixes and the exact existing metric-9999 fallback, using their interface/gateway. No global RFC1918 deletion/blocking or hardcoded corporate subnet was introduced.
- Known prefixes remain in the gateway rule-set on OFF or failure. The gateway rejects/has no active listener instead of falling back to direct. User-authored rules retain their previous priority.
- Unrelated private networks retain the direct rule.
- Corporate DNS names use the stable dedicated local DNS listener, with no ordinary-resolver fallback. Its upstream exists only in an active sidecar configuration and is bound to the OpenVPN interface/address. Corporate DNS rule caching is disabled so OFF does not continue serving prior cached corporate answers.
- OpenVPN DNS changes affect the OpenVPN-specific fingerprint, not the main router's DNS fingerprint.
- Gateway ports are excluded from main, Xray, latency and health listener allocation.

## NETWORK EVENTS

NetCat-OpenVPN remains excluded by PhysicalNetwork's existing virtual-adapter filter. OS notifications now wake observation without incrementing generation. PhysicalNetworkMonitor compares the complete newly observed physical binding with the last capture; unchanged binding returns without reconcile. Real Ethernet loss, DNS/binding changes and Wi-Fi failover still reconcile. Independent OpenVPN process-exit signals preserve reconnect even when virtual-interface notifications are filtered.

## VERIFICATION AND LIMITS

Clean build: zero warnings/errors. Fresh discovery and final TRX: 581 discovered, 581 executed, 581 passed, 0 failed, 0 skipped. New Candidate17 tests: 26. All 555 Candidate16 baseline test names are retained and verified against its final TRX.

Native tests, all isolated to loopback and owned test processes:

1. MainSingBoxPidStableAcrossOpenVpnOnOff runs bundled main sing-box plus the production OpenVpnSidecar. A TCP session opened before ON survives ON and OFF and still transfers bytes. Main PID and config bytes remain unchanged. A newly learned /32 is loaded by the running main process and goes through the authenticated sidecar; after OFF it closes without reaching the direct echo listener.
2. ProductionRouterAndXrayPidsStayStableDuringGatewayUpdates starts the actual RouterService with the bundled sing-box and Xray, calls its real gateway update API for ON/OFF, and verifies both PIDs, SessionRevision and main config bytes are unchanged.
3. NativeCorporateDnsForwarderUsesOnlyDedicatedResolver exercises the complete main DNS → sidecar → isolated UDP resolver path, using the actual physical binding in the main configuration. Replies traverse the dedicated resolver, and OFF sends no further queries to it; the main PID remains unchanged. A high test port substitutes for upstream 53 to avoid taking over any user listener. The final suite containing this strengthened test is Candidate17-final-verified.trx.

Coordinator tests verify unchanged main start/stop counts, no full refresh, unchanged TUN session revision/readiness, lifecycle Running, independent retries, and no Zapret restart. Event tests verify unchanged-binding bursts create no reconcile storm while physical loss/Wi-Fi replacement still work.

**Actual OS NetCat-TUN identity and user traffic across real OpenVPN ON/OFF remain manual acceptance items.** The native tests deliberately use no TUN to avoid altering the user's active VPN. TUN preservation is covered by production coordinator tests and the absence of any main stop/reconfigure call in the OpenVPN path, not by killing/recreating the user's adapter.

Existing Candidate12/Candidate16 fake-router assertions now distinguish gateway updates from full RefreshPhysical updates; disruptive overlay expectations were updated, not deleted. A legacy rollback check was restricted to old direct-bound OpenVPN outbounds so a stable SOCKS gateway does not prevent rollback of an unrelated failed main-profile change. Other Candidate15/16 lifecycle and independent-start behavior is preserved.

One exploratory full run hit the pre-existing isolated IPC SHOW timing assertion. Its immediate isolated rerun passed both Local/Global cases, and the fresh final full suite passed. No IPC behavior was changed.

## BUILD

Artifact: `artifacts/NetCat-1.0.0-beta.1-Candidate17/`.

FileVersion: `1.0.0.1`; ProductVersion: `1.0.0-beta.1`; candidate metadata: Candidate17.

Exact-artifact smoke uses isolated `--smoke` with RunAsInvoker. Its exit status, EXE hash and actual APP_START candidate/version/path are retained in verification evidence. The review ZIP contains source, fresh TRX, exact artifact, this report, architecture audit, logs and a delta against Candidate16. All ZIP entries are compared by SHA256 and checked by ZIP CRC. EXE/ZIP hashes are recorded in archive-verification.json and the ZIP SHA256 sidecar.

No publication, tag or push. The user's running VPN was not stopped or reconfigured.

## MANUAL ACCEPTANCE STILL REQUIRED

yes

A. Main VPN ON + TUN Healthy. Start continuous ping/download/stream. Toggle OpenVPN ON.
Expected:
- no several-second freeze
- main sing-box PID unchanged
- TUN stays present/Healthy
- OpenVPN route appears
- unrelated traffic continues

B. Toggle OpenVPN OFF.
Expected:
- no MainRouter restart
- main traffic continues
- OpenVPN route removed
- known OpenVPN-only route becomes fail-closed

C. Force OpenVPN disconnect/reconnect.
Expected:
- retry independent
- Main VPN/TUN stay healthy
- routes/DNS reactivate with no main restart

D. Verify Ethernet -> Wi-Fi -> Ethernet still works.

## NOT PUBLISHED
