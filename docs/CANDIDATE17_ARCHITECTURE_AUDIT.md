# Candidate17 pre-implementation audit

Candidate16 path: RuntimeCoordinator.FinalizeRouting → ApplyOpenVpnOverlayAsync → RouterService.RefreshPhysicalAsync → ReconfigureInternal → ReconfigureCore → core.StopAsync + xray.StopAsync → WaitReleasedAsync → new core/TUN. This is a real datapath replacement.

| Value | Candidate16 consumer | Candidate17 boundary |
|---|---|---|
| OpenVPN name/index | outbound bind_interface; exact Windows route verification | isolated sidecar binding; unchanged exact route verification |
| OpenVPN IPv4 | outbound inet4_bind_address | isolated sidecar only |
| PUSH/profile routes | generated static ip_cidr routing rules | retained local rule-set, live reload |
| PUSH/override DNS | generated dns-openvpn server | sidecar DNS listener, stable loopback address in main |
| OpenVPN outbound | absent/reject when link missing; added when ready | permanent authenticated loopback SOCKS outbound |
| fail-closed ownership | reject only known learned/explicit targets | permanent gateway route for owned prefixes; gateway rejects when unavailable |

Design A was probed against bundled sing-box 1.14.0 (revision 0b899587): an outbound bound to a missing interface can start. This alone does not verify safe adapter removal/recreation or solve changing PUSH DNS. Creating/removing live adapters would risk the user's active VPN. Choose B: isolate all changing bindings in an owned sidecar with no TUN, routes, or DNS system changes. Only that process may restart. Verify its configuration and local rule-set live reload with actual native loopback tests.

Local rule-set reload is documented at https://sing-box.sagernet.org/configuration/rule-set/ (automatic file reload since 1.10). Direct inbound supports the DNS forwarding destination at https://sing-box.sagernet.org/configuration/inbound/direct/ . Native evidence is required in addition to these docs.

The main config keeps stable loopback SOCKS/DNS endpoints. Known owned prefixes are retained on OFF/failure, not removed from interception. Dynamic PUSH adds only profile-owned prefixes; unrelated RFC1918 keeps its previous route. User rule priority remains unchanged. OpenVPN-specific DNS has no fallback to ordinary DNS. Main lifecycle is never changed by gateway updates.

Network notifications become observation wakeups; only a changed physical binding increments monitor generation and requests PhysicalNetworkChanged. OpenVPN exit has a separate component signal so filtering virtual events cannot suppress reconnect or cleanup.
