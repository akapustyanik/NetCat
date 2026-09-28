# Candidate20 — disposable Windows VM acceptance

Status: **NOT EXECUTED**. Do not use the user's active VPN. Candidate19's matrix remains required, with the LAN wording corrected below. Green loopback tests do not satisfy this matrix.

Record before/after: main sing-box and Xray PID/start time, Zapret PID, TUN GUID/ifIndex/name, SessionRevision, main configuration SHA256, route table and system DNS/NRPT. Maintain an external TCP socket, stream/download and ping across every OpenVPN-only operation.

1. Race a stale TUN structural signal with OpenVPN OFF, main VPN OFF, profile switch, Zapret change and physical settings. Each desired state must converge without another event; only independently required main changes may restart it.
2. While OpenVPN is active and main stable, add a corporate domain and flood DNS queries while delaying/failing native domain rule loading. Ordinary/direct and main-VPN public resolvers must receive zero newly issued corporate questions after guard preparation. Corporate-only resolution must recover after activation. Verify explicit user domain Direct/VPN/Block priority, old cached answers, removal, UDP and TCP DNS. Record unavoidable pre-edit in-flight queries separately.
3. Push a new prefix then fail before Ready; test reconnect, OFF and NetCat restart. The pending prefix must cease to be temporary ownership after invalidation. Previously committed/persisted routes must remain fail-closed when inactive. Test overlapping pending generations and profile changes.
4. LAN Option A: any corporate/physical prefix overlap rejects the whole generation before route installation, even with a user Direct rule. Unrelated LAN remains reachable. Repeat on Ethernet/Wi-Fi failover.
5. Deliberately raise physical default-route/interface metrics above the helper route's effective metric. Confirm the OpenVPN helper never captures global traffic. If reproduced, replace the helper mechanism; do not waive based on metric 9999.
6. Validate built OpenVPN 2.6.23: Wintun loading/adapter lifecycle, real credentials, management interface, same-PID SIGUSR1, fragmented PUSH, host routes, gateway rejections, modern DNS/custom port, child DNS suppression, Job Object stop, OFF during reconnect, switch and exact route cleanup. Compare system DNS before/during/after and inspect package integrity checks.
7. Repeat Candidate19 TCP half-close, long-lived external TCP, >300 sequential UDP clients, foreign-route identity, crash/corrupt-journal/timeout cleanup, sidecar failure, backend-port collision and credential/config security cases.

No release, update channel, production replacement or publication-ready claim until module provenance/security and the complete VM acceptance pass. OpenVPN 2.7's driver migration remains outside Candidate20 scope.
