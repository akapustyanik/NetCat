# Candidate21 Windows acceptance

Full production-networking acceptance is **NOT VERIFIED**. This file describes gates; observed results live in `artifacts/Candidate21-verification/vm` and the implementation report. A passing loopback harness must never be promoted to passing real TUN/remote OpenVPN acceptance.

## Environment

- VM_win11, D:\VM\VM_win11, Windows guest WIN-FMC6ISGUK3D.
- PowerShell Direct administrative access confirmed. Credential object used only in host process memory; credential file excluded from every copy/archive.
- Checkpoint `01-NetCat-Test-Ready` created before mutations.
- VM-Direct external switch backed by dedicated Realtek USB GbE; no changes to host uplink, VPN, DNS, routes or NICs.
- Guest Ethernet ifIndex 6, `Microsoft Hyper-V Network Adapter`. Production NetCat physical policy excludes it. The native runner reports this result without overrides.
- Secret profile inputs were located on the guest desktop. Only file existence/type counts were inspected on the host. Any main profile import is performed entirely within the guest and encrypted with its own DPAPI. No profile names, endpoints, UUIDs, passwords, private keys, configuration contents or credential file are evidence artifacts.

## Evidence allowed out of VM

Explicit allowlist only: test outcome JSON; numeric port old/new/attempts; counter values; process IDs/start times; adapter GUID/name/ifIndex; route/IP/DNS/NRPT/exclusion tables; config SHA256 without contents; bounded sanitized startup state. No recursive copy of guest evidence/runtime/user profile.

## Native component checks (record result separately)

1. Controlled real TCP-only and UDP-only occupancy; paired allocator must reject partially available numeric port.
2. Add an excluded UDP port, prove TCP still binds it, verify paired allocator chooses another port; remove exclusion in finally. Repeat with protocols reversed. VM only.
3. Native main sing-box ON/OFF, occupy actual dns-direct-return / dns-vpn-return UDP socket, ON; verify distinct regenerated port and bounded retries. No real TUN in this loopback test.
4. Corporate hostname before publication: controlled DNS + SOCKS hostname flood, Global and Rules; ordinary DNS / physical echo / main-VPN targets all zero. After sidecar publication corporate DNS/echo works. Compare SessionRevision.
5. Native UDP echo and corporate-domain UDP rejection; explicit user VPN override.
6. Component retry ownership and monitor storm regressions; clock/component seams are explicitly not real NIC loss.
7. Secondary probe concurrent actual socket ownership.

## Required full application matrix

All rows below remain BLOCKED / NOT VERIFIED until the production application has a supported guest uplink. No synthetic CaptureBinding override is used to label them passed.

| Scenario | Required evidence |
|---|---|
| Main VPN ON, OpenVPN OFF | NetCat/main/Xray PID + StartTime, TUN GUID/ifIndex, physical NIC, successful data path |
| OpenVPN ON/OFF, same-PID reconnect, OFF during reconnect | Stable main identity/revision/config SHA, no leftover OpenVPN, long-lived external TCP preserved |
| Fragmented PUSH, /32, vpn_gateway, net_gateway, remote_host, explicit gateway/metric | Real server PUSH plus effective route observations |
| Modern DNS-only server; DNS/NRPT | Before/during/after Windows tables unchanged; corporate DNS observed |
| New corporate IP/domain activation floods | Independent physical/DNS/main-VPN leak detectors zero before commit; corporate only afterward |
| Rules, Global, profile A→B | Correct route ownership and deliberate explicit user overrides |
| LAN overlap Option A | Entire overlapping generation rejected before route installation |
| Owned-route corruption/repair and foreign route preservation | Before/after full route tables, ownership journal |
| Helper metric 9999 | Physical interface metric sufficiently high; verify actual selected route, not just rule construction |
| TCP half-close; >300 sequential / 256 simultaneous UDP | Real corporate endpoint data validation |
| No-op/domain edit / generation switch | Existing corporate TCP retained for no-op; old generation sessions closed for switch |
| Sidecar crash / openvpn.exe crash | Scoped failure, stable main/TUN identities, recovery without leaks |
| NetCat hard crash + journal recovery | Process tree terminated, owned routes recovered, foreign routes unchanged |
| Internal port collision through actual app toggle | Before/after return numbers; no 300s wait/storm; app instance unchanged |

The inherited OpenVPN 2.6.23 signed-source build/security gate also remains unsatisfied. Candidate21 must not be published based on automatic tests or partial VM integration alone.
