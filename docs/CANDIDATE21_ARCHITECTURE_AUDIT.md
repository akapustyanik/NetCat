# Candidate21 — verified scope and remaining release gates

## Baseline and source identity

Branch `codex/candidate21` starts from HEAD `72c5ee356983e439c9f58fab787d41a3c4b0e012` with the inherited dirty Candidate20 source tree preserved. No reset, commit, tag or publication. Candidate20 build inputs were byte-identical to its recorded source input hashes before changes; 213 source files were copied to `artifacts/Candidate21-baseline/source` with SHA256 in `Candidate20-source-baseline.json`.

The new baseline run executed all **792** tests: **739 passed, 53 failed, 0 skipped**. It is not the historical 792/792 green run. Failures include Windows dual-transport binds in the DNS guard and gateway lease. Both runs are retained; no existing test file or assertion was modified. Candidate20 immutable artifacts remain:

- EXE `FFE70C0ADD8A2A78C5DBA818E00CFFB30F882EB154B5FDD3003FA44332299AF6`.
- ZIP `46650BEFDAC7B2354FEBB02C6A3581D8F6BA6CA7F87D6CC66A57BA323F308E70`.

## CONFIRMED — listener allocation

Windows TCP and UDP dynamic/excluded ranges are independent. A TCP allocation says nothing about availability of the same numeric UDP port. In a read-only native reproduction, TCP allocated consecutive ports 62355–62360 while binding UDP on these numbers returned WSAEACCES (10013). `netsh ... excludedportrange protocol=udp` showed 62352–62451 excluded. This is not evidence of incorrect OS allocation.

NetCat requires one numeric port for both transports in several places:

| Listener/allocation | Actual transport and lifetime | Candidate21 treatment |
|---|---|---|
| CorporateDnsGuard DirectPort/VpnPort | Managed TCP DNS + UDP DNS, same number, held until Dispose | Bind both exclusively before publishing; release both on partial failure |
| OpenVpnGatewayLease SOCKS/DNS public ports | Managed TCP + UDP, same number, retained through child OFF/reconnect | Shared dual-transport allocator; public leases never handed to child |
| dns-direct-return/dns-vpn-return | Native sing-box `direct` inbound, no `network` restriction: TCP and UDP | Mutable private allocation; failed numbers retired, config regenerated, at most three immediate starts |
| Native Xray SOCKS bridge | Xray TCP SOCKS + UDP enabled | Dual-transport candidate validated; existing bounded child-start retry retained |
| OpenVPN sidecar private AEAD backend | Native TCP + UDP | Existing local retry/reallocation and stable public lease retained |
| Main/latency mixed inbound | Native TCP listener; UDP associations get native ephemeral sockets | Existing owner check and three-attempt startup retry; main allocations exclude guard/return endpoints |
| OpenVPN management | TCP only | Existing owner check, local retry before adapter creation, random auth |
| GuardedDirect / GuardedVpn public control | Managed TCP, lifetime-owned; UDP associations own separate OS-bound sockets | No probe-to-bind handoff |
| GuardedVpn native return | Authenticated native SOCKS TCP + UDP association | Dual-transport candidate; reallocate after collision, retained failed-number set |
| Profile/Zapret disposable proxy tests | Temporary native mixed TCP | Existing per-test allocation and failure handling; never owns main runtime |
| TUN secondary diagnostic | Outbound TCP source socket, not a listener | Actual socket binds source port 0; no fixed tuple reuse |

`BindTcpUdp` samples candidates in the same default ephemeral range (49152–65535), not a different fixed range. Actual exclusive TCP **and** UDP binds prove allocation. Sampling avoids walking a contiguous exclusion for 20/100 consecutive TCP allocations. Long-lived managed sockets retain ownership. `FreeTcpUdpPort` remains a probe, explicitly **not** a lifetime guarantee for child processes; native startup failures are classified and retried separately. Listener WSAEACCES classification requires `listen`, `bind:` and the Winsock access-permissions message; driver/config access denials are not reclassified.

New native tests hold UDP while proving TCP free, and hold TCP while proving UDP free. A bounded-failure test verifies partial TCP binds are released. DNS collision tests start the real bundled sing-box, stop it, occupy its actual return port, restart, and verify a different number/config. Another steals each attempt's new port to assert the three-attempt bound and later recovery in the same RouterService instance. These tests do not change host routes or interfaces.

## CONFIRMED — retry ownership

Candidate20 only delayed selected wake reasons in the reconciliation loop. `componentRetries.NextRetryAt` was not an execution gate; fresh TUN events could run `StartMainRouter` immediately. Main startup failure changes lifecycle to FailedUnexpectedly, then the monitor could report the expected missing TUN as an independent repair request.

Candidate21 gates main/TUN actions against the component deadline and the **failed target configuration**, independent of the trigger reason. Comparing to the last successful config would be wrong: an uncommitted failed config always differs and would bypass suppression forever. Actual new main configuration or manual retry releases suppression; unrelated OpenVPN/Zapret actions and desired OFF continue. Remaining delay comes from the deadline, not a newly restarted full backoff interval. The monitor does not emit structural repair during intentional Starting/Stopping/Stopped or pending main/TUN retry. Unexpected loss while Running still repairs. Regression tests use the production coordinator, fake component boundaries and a controlled clock.

## CONFIRMED — automatic main-VPN hostname fallback

The original domain test with a dead VPN endpoint did not prove zero fallback. The new reachable SOCKS echo VPN accepted the unrelated control connection and then received **12 new corporate hostname connections**, in both Global and Rules mode, while native ownership publication was withheld (`Candidate21-main-vpn-red.trx`).

`vpn-user` is now the native selected-profile transport. Explicit user VPN rules use it intentionally. Automatic `vpn` routes go through a lifetime-owned authenticated local guard. The guard does not resolve destination names. It checks CorporateDomainGuard before emitting SOCKS CONNECT / UDP destination data to an authenticated private native return inbound. Dispatch and ownership preparation share a lock/linearization point. Native return routes only to `vpn-user` and cannot recursively enter the automatic guard. Main VPN DNS uses the origin transport after the separate synchronous DNS guard (or explicit user DNS rule).

A corporate target is rejected by automatic VPN even if its old native rule-set has not reloaded. After the native corporate rule becomes active, that rule selects the existing corporate sidecar and bypasses automatic fallback. Explicit Direct/VPN/Block priority is preserved. No main config change, process restart, or SessionRevision increment is needed for domain ownership edits.

The controlled test counts ordinary DNS, physical echo, VPN TCP connections and SOCKS targets, verifies zero new fallback before activation, then observes corporate DNS/echo only after activation. Both routing modes run. Native UDP echo and new corporate UDP rejection have independent coverage. This is loopback component evidence, not real TUN/remote OpenVPN acceptance. Existing in-flight traffic emitted before the ownership linearization point cannot be recalled.

## TUN secondary diagnostic

Candidate20 allocated a TCP number by probing loopback, released it, then repeatedly bound outbound HTTPS to `172.29.255.1:<same number>` with ReuseAddress. Socket identity, TIME_WAIT and foreign use were not covered by that early probe. That fixed tuple could stay unavailable across repeated probes.

The diagnostic now binds its actual TUN-address source socket to port 0 with exclusive ownership. It uses a narrow production rule: TUN inbound, NetCat process, TUN source address, TCP, 1.1.1.1:443. The legacy source-port rule remains for compatibility with existing callers/tests. No system DNS change or bypass of the TUN route check. A concurrent socket test proves distinct actual source tuples and round-trip data. Secondary errors remain diagnostic; authoritative interface/route/process/data-path failure is not hidden or promoted from a weak probe.

## Hyper-V audit — no production policy change

Host management-OS `vEthernet` can represent an external physical uplink. A safe host model must join management-OS VM adapter identity → VMSwitch GUID/type External → underlying physical NIC GUID(s), confirm enabled/default-route/IP state, and handle teaming/SR-IOV/lifecycle invalidation. Names alone cannot establish this. Internal/Private/Default Switch, VPN/TUN, and nested virtualization must remain distinct. Zapret's WinDivert outbound ifIndex may be the management vNIC rather than the backing NIC; this requires capture validation before changing bind policy.

Guest synthetic NICs do not themselves disclose whether the host switch is External/Internal/NAT. The host verified VM_win11 uses `VM-Direct` on a dedicated Realtek USB GbE adapter; the guest presents `Microsoft Hyper-V Network Adapter` ifIndex 6. Current NetCat production filtering rejects that description. Therefore the full production startup/TUN matrix is blocked on this policy in the guest; no test override is counted as application acceptance.

Primary references: [Microsoft virtual switch configuration](https://learn.microsoft.com/en-us/windows-server/virtualization/hyper-v/get-started/create-a-virtual-switch-for-hyper-v-virtual-machines), [management-OS adapter inventory](https://learn.microsoft.com/en-us/powershell/module/hyper-v/get-vmnetworkadapter?view=windowsserver2025-ps), [guest synthetic adapter architecture](https://learn.microsoft.com/en-us/windows-hardware/drivers/network/virtual-machine-network-adapters). The proposed identity join is an engineering inference, not implemented policy.

## Evidence interpretation and security gates

`Candidate21-initial-red.trx` includes a new test fixture concurrent-list enumeration failure, later repaired to ConcurrentQueue; that failure is not claimed as a product defect. Initial port tests also encountered the independently confirmed dual-transport allocator failure. The later native green tests validate the actual collision/reallocation scenario. The diagnostic first RED failed on the missing ephemeral-source routing rule. Existing 792 test source files/assertions remain byte-for-byte preserved.

Credentials are imported into host PowerShell memory only for PowerShell Direct. They are never copied to guest or review evidence. Real profile files stay on the guest desktop. Runtime configs containing secrets are not packaged. All controlled test endpoints use synthetic fixture data. No production host VPN/route/DNS/NIC mutation is part of this work.

The existing OpenVPN 2.6.23 trusted-build blocker remains: packaged 2.6.22 is not described as current secure. No 2.7 migration, signing bypass or weakening of release trust. Candidate21 remains unpublished and not publication-ready until the complete real Windows matrix and inherited security gate are satisfied.
