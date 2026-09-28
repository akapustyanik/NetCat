# Candidate26 — destination-aware OpenVPN egress handoff

Version: 1.0.0-beta.1. Local review build only; no publication or VM acceptance by Astra.
This document supersedes the earlier Candidate26 STOP report. The user subsequently authorized destination-aware routing after Gemini rejected the default-route flag workaround.

## A. Final architecture

```text
main sing-box: unchanged user-rule matching and explicit/owned keys
  -> existing AEAD-2022 authenticated encrypted loopback relay
  -> native OpenVPN sidecar: auth_user authorization, DNS hijack
     -> corp / corp-owned authenticated loopback SOCKS5 outbounds
     -> managed OpenVpnDestinationGateway
        -> current generation + route class authorization
        -> corporate DNS when target is a hostname
        -> OpenVpnDestinationLeases -> durable OpenVpnRouteJournal
        -> verify PUSH coverage or install/verify exact destination /32
        -> socket bound to OpenVPN source + IP_UNICAST_IF
        -> final TCP connect / UDP send
```

The encrypted main-to-sidecar leg is preserved. No Shadowsocks cryptography was implemented in managed code. The managed gateway is AFTER the native sidecar's authorization decision and BEFORE the external socket, rather than the illustrative order in the request. This exposes the destination without decrypting opaque relay bytes or making a second native outbound connection.

## B. Visibility and the removed invariant

The former helper supplied a route on the OpenVPN interface to every out-of-PUSH destination used by a bound native socket. A gateway host route alone could not satisfy that invariant. Metric 9999 was not isolation: removing the physical default or raising its effective metric could make the helper the system default. Gemini's experiment further showed that DisableDefaultRoutes also removes the helper from bound-socket lookups.

The new SOCKS boundary receives the destination address and port before opening a corporate socket. PUSH prefixes remain validated static routes. Corporate DNS gets a static /32 where necessary. Every other selected IPv4 address receives a /32 before external use. No new OpenVPN 0/0 is created. Legacy schema-3 helper deletion remains for crash cleanup only.

## C. TCP

Authenticate exact native peer and role; capture a Ready generation; parse CONNECT. Literal IPv4 bypasses DNS. Hostnames resolve using only corporate DNS. For each returned A record, acquire and verify the route, bind source/interface, then connect with a bounded timeout. A failed dial releases its reference before the next concrete address. The successful reference remains until relay termination. TCP bytes, including TLS SNI, are unchanged. Half-close preserves the reverse stream. Invalidating the service generation or sidecar activation cancels the relay.

## D. UDP

An authenticated UDP ASSOCIATE owns a loopback relay for the TCP control connection's lifetime. Each actual datagram destination is parsed before send. The UDP sender must belong to the exact native sidecar PID; IPv4 and dual-stack IPv6 ownership tables are supported. IPv6 wildcard in the ASSOCIATE control message is supported, while corporate destinations remain IPv4.

Sessions are keyed by concrete address/port, hold independent route references and expire after 30 seconds of outgoing inactivity. A timer removes idle sockets and releases references. Each send revalidates the destination route. Maximum 256 destinations per association, 512 authenticated control connections. Full associations reject additional destinations until idle expiry; there is no permanent historical-256 latch. OFF/generation switch cancels control/receive/send and clears sessions. DNS answers are refreshed after TTL, with a maximum 300-second UDP cache; old address sessions expire normally.

## E. DNS

Generation setup installs an exact corporate DNS host route unless PUSH already covers the DNS server. Readiness's existing bound TCP DNS probe runs after static routes are installed. The destination resolver verifies its DNS route, sends UDP with source/interface binding, and uses bound corporate TCP on truncation/timeout. It validates transaction, question, response flags, lengths and compression, follows bounded CNAME chains, uses the minimum TTL in the chain and accepts only A records owned by the final name. TCP resolutions are not cached. Neither resolver fallback nor socket fallback uses ordinary/system DNS or main VPN.

The native DNS hijack path retains its corporate resolver and uses the same generation-static DNS reachability. Existing custom DNS port tests are retained. The current link model uses one selected corporate DNS server; multi-server DNS failover was not introduced.

## F. Explicit / owned and loopback security

The native AEAD users remain independent. Explicit user rules (domain/IP/CIDR/process/executable/GeoIP) select the explicit channel. The owned channel is allowlisted to the current PUSH prefixes in both native routing and the managed lease manager. An owned hostname is rejected before DNS; corporate domain rules use the explicit channel as before.

The new local leg uses separate random 256-bit passwords, only 127.0.0.1 listeners, constant-time password comparison, exact TCP peer and UDP socket PID checks, and an exclusively held listener whose owner is verified before config publication. Credentials are stored only in the already ACL-protected runtime config. They are never CLI arguments or diagnostics. This leg is authenticated plaintext loopback, not a claim of encryption against privileged packet inspection. Same-user administrator compromise remains outside this boundary. The external native encrypted leg is unchanged.

## G. Lease lifetime

One manager per OpenVpnService, with serialized acquisition vs last-reference release. References are per generation/address: two hostnames, TCP+UDP, or multiple destination ports share one exact route but retain independent references. No PUSH-covered redundant host route is synthesized. Final close removes an owned dynamic route; a DNS repair remains generation-static. Pre-existing equivalent routes may satisfy reachability but are never adopted into the journal. Conflicting entries fail closed. A manually missing dynamic route is repaired before a new acquisition/send. Missing PUSH coverage fails closed and is repaired by the existing service route-repair path.

## H. Generation and cancellation

Generation captures profile, OpenVPN revision, interface, gateway and a unique in-memory lifetime token. OFF, physical change, reconnect and process invalidation revoke that token before cleanup. DNS completion is checked again before acquisition; route installation is checked again before publishing a lease. Old connection disposal cannot delete a new generation's route. No-op and domain-only sidecar Apply preserve live TCP when effective native config and generation are unchanged.

Journal mutation is serialized per path. Cancellation waits for the owned command to terminate. An operation which has not settled remains fenced: later install/cleanup must wait or fail closed with the journal retained. This prevents a late command from recreating a route after cleanup/new generation. Production uses ProcessHost's owned job cancellation; deterministic tests also cover a delayed command ignoring initial cancellation.

## I. Journal

Schema 4 contains pushed Prefixes, DnsPrefixes, DestinationPrefixes, profile/generation/interface/gateway and exact owned metric 7777. Schema 4 forbids HelperDefault. Intent is flushed before mutation. Creation failure restores the prior ownership record. Post-install stale completion rolls back its own entry. Removal matches exact prefix/interface/gateway/metric in ActiveStore. Verification no longer requires a helper default. Verification collectors understand schema 4; schema-3 recovery remains supported.

A privileged actor replacing an entry with an identical Windows route key is not distinguishable by the Windows route key alone. NetCat neither claims foreign entries at startup nor deletes merely by prefix/interface. Foreign metrics/gateways and foreign create-race winners are covered by tests. Hard-crash recovery on an actual Windows routing table remains a Gemini acceptance requirement.

## J. Crash and existing recovery

The durable intent covers death between create and dial. Existing startup/OpenVPN cleanup replays exact owned entries, including destination and DNS routes. Sidecar death cancels egress sessions and their leases without stopping main sing-box/Xray. OpenVPN process death invalidates the manager and cleans the generation journal.

Previous Candidate26 changes remain: dependency-aware Xray recovery using coordinator backoff; OpenVPN datapath-before-Ready with escalation after failed reconnect; physical-generation invalidation; bounded OpenVPN retry; thread-soak predicate accepting decreases and bounding positive growth. The native reason for the original OpenVPN TCP/TLS stall has not been diagnosed by these changes. Readiness proves bound TCP DNS round trip, not full corporate TLS service health.

## K. Production files for Candidate26

- Directory.Build.props
- src/NetCat.Network/RouterService.cs
- src/NetCat.Network/RuntimeInterfaces.cs
- src/NetCat.Network/RuntimeCoordinator.cs
- src/NetCat.Network/VpnHealthMonitorService.cs
- src/NetCat.Network/PhysicalNetworkMonitor.cs
- src/NetCat.Network/OpenVpnService.cs
- src/NetCat.Network/OpenVpnDataPathProbe.cs
- src/NetCat.Network/OpenVpnDestinationGateway.cs (new)
- src/NetCat.Network/OpenVpnDestinationDns.cs (new)
- src/NetCat.Network/OpenVpnDestinationLeases.cs (new)
- src/NetCat.Network/OpenVpnSidecar.cs
- src/NetCat.Network/OpenVpnRouteJournal.cs
- src/NetCat.Network/RouteTable.cs
- src/NetCat.Network/LocalListener.cs

Main SingBoxConfig user/domain routing, updater, UI, settings schema and OpenVPN native version are unchanged by this pass. The workspace contains substantial earlier uncommitted work; its entire git diff is not a Candidate26-only diff.

## L. Tests and fixture changes

New Candidate26DestinationTests, Candidate26EgressTests, Candidate26ResolverTests and Candidate26NativeEgressTests cover the requested route/lease cases, TCP/UDP before-send gates, actual native encrypted TCP/UDP, real native matching of IP/process/executable/GeoIP rules, DNS chains/TTL/rotation, auth separation, cancellation, foreign ownership, crash journal and 256 simultaneous / over-300 sequential UDP destinations.

Candidate26RouteFixture and Candidate26NativeRoutes fake ONLY privileged route-table mutation/capture. They do not install routes on this host. Existing native fixtures now publish that verified route generation before exercising real sing-box traffic. Existing TCP/DNS/PID/generation assertions are retained. Two obsolete Candidate19 helper-required test names are updated to the corporate DNS host-route contract; a separate legacy-helper crash-cleanup regression remains. VerificationCollectors.Tests.ps1 also checks schema-4 DNS/destination keys. The prior Xray/OpenVPN/soak targeted classes are rerun.

## M. Results and evidence

Final results are recorded in artifacts/Candidate26-targeted/results-summary.json and the referenced TRX/build logs. Earlier RED runs are deliberately retained, including the native UDP ASSOCIATE incompatibility. A passing direct gateway test alone did not prove native UDP; the native failure drove the IPv6-wildcard control-address fix. Full suite and Windows VM acceptance were not run in this pass.

CONFIRMED: former helper default is a production routing risk (Gemini experiment supplied by user).
FIXED IN SOURCE: permanent helper creation removed, destination-aware TCP/UDP egress and route lifetimes implemented.
TESTED: see exact scoped results, not a full-suite/publication claim.
MANUAL VM VERIFIED: none by Astra.
NOT VERIFIED: real OpenVPN routing, NIC/metric changes, actual Site-A and VM crash/soak.
BLOCKED FOR RELEASE: Gemini must complete the acceptance below.

## N–O. Immutable artifacts

Candidate25 before: 2671DB7C363C9ACBD3FCC9F6E1C992C2F92E8509063133DBFBC9EB8682A8D5B3.
After hash and Candidate26 executable hash: artifacts/Candidate26-targeted/artifact-hashes.json.
Candidate26 output: artifacts/NetCat-1.0.0-beta.1-Candidate26. Never overwrite Candidate25. No release publication or review ZIP is performed in this pass.

## P. Limits and risks

- IPv4 corporate egress only; IPv6 external destinations fail closed.
- Route changes use privileged Windows APIs through the existing PowerShell boundary. First contact can be slower; established TCP avoids per-packet route mutations, UDP verifies before sending. Real latency/CPU must be measured in VM.
- /32 routes are visible in Windows's shared route table for that authorized destination; they are not per-process routes. Confirm competing explicit Direct/VPN paths remain correct with socket binding. No general default can be synthesized by the lease path.
- Capacity limits intentionally fail closed. UDP timeout/cache/256-per-association behavior must be included in VM soak.
- Primary corporate DNS TCP support and the existing readiness budget need real-network verification.
- UI async exception handling remains outside this routing pass, as documented previously.
- No host NIC/DNS/routes were modified, host VPN was not stopped, and no VM was run. Secret configs/credentials were not read/copied/packaged. Privacy fixture is external and used only by the local scanner.

## Q. Exact Gemini VM acceptance

Use disposable VM_win11 and checkpoint 01-NetCat-Test-Ready; separate guest direct uplink. All disruptive route/NIC work is guest-only via PowerShell Direct. Keep credentials and real configs outside artifacts. Capture before/during/after PID+StartTime, TUN GUID/index, physical/OpenVPN interface+metrics, complete routes/DNS/NRPT, SessionRevision/config SHA, journal and generation. Keep one ordinary long-lived TCP connection during OpenVPN-only operations.

1. Main VPN ON, OpenVPN OFF: ordinary Internet and chosen main profile work. Turn OpenVPN ON; prove Site-A plus corporate DNS, PUSH prefix and an out-of-PUSH hostname. Check journal has PUSH/DNS/destination entries and zero OpenVPN defaults.
2. Prove out-of-PUSH literal-IP and hostname TCP/UDP through explicit IP/CIDR, process, executable and GeoIP rules. DNS lab must serve CNAME, multiple A, low TTL/address rotation, truncated UDP requiring TCP. Verify only exact concrete /32 routes, before first external packet; owned arbitrary target denied.
3. Hold TCP and UDP to the same IP and two hostnames to that IP. Close one connection; route must remain. Close all/expire UDP; dynamic route disappears, corporate DNS remains until OFF. Test 256 simultaneous and more than 300 sequential UDP destinations.
4. Raise ONLY guest physical metric beyond 9999, then separately remove ONLY its physical default, with restore in finally. Check best route for unrelated public destinations: no NetCat OpenVPN general default. Run scripts/verification/Test-Candidate26-DefaultRoute.ps1 using guest-private probe config. Restore route/metric and confirm main VPN + OpenVPN + Site-A recovery; restore checkpoint after DHCP route removal because recreation does not restore DHCP ownership metadata.
5. Repeat with two guest physical uplinks, DHCP default recreation, adapter down/up, same-PID OpenVPN reconnect, network loss and changed PUSH. Verify no transport-endpoint recursion and no main/TUN restart for OpenVPN-only actions.
6. Block route creation, remove a leased route, delay DNS/create while OFF/profile switch occurs, and disappear the OpenVPN adapter. Assert fail closed, no ordinary/main-VPN fallback, no stale publication or route resurrection. Restore and verify bounded recovery.
7. New corporate domain/prefix activation flood in Rules and Global: ordinary resolver, physical direct and main VPN corporate-target counters strictly zero before activation; then corporate-only success. Preserve explicit Direct/VPN user exceptions.
8. No-op Apply and domain-only edit must preserve corporate TCP. Generation switch must close old sessions; main external TCP stays alive when main restart is unnecessary. Include TCP half-close.
9. Crash sidecar, OpenVPN and NetCat separately; restart/recover journal. OFF must remove every owned destination/DNS/PUSH entry and leave foreign entries untouched. Record exact tuple ownership before deletion, including foreign metric/gateway conflicts.
10. Repeat Xray crash/backoff, OpenVPN control-ready-but-no-datapath escalation, and steady-state soak with the corrected thread predicate. Check real DNS/NRPT unchanged and no orphan owned process/route.

Any fallback leak, default takeover, stale generation mutation, orphan route, broken UDP, or unnecessary main/TUN restart is FAIL. Do not label Candidate26 PASS or publication-ready before Gemini completes these checks.
