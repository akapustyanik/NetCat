# Candidate19 — disposable Windows VM acceptance still required

Status: **NOT EXECUTED**. Loopback tests and faked OS seams are not Wintun/server/physical-network acceptance. Preserve Candidate18's acceptance plan and add the following. Never run on the user's active VPN.

Record main sing-box PID/start time, Xray PID/start time, Zapret PID, NetCat-TUN GUID/index/name, SessionRevision, main config SHA256, route table and DNS/NRPT snapshot. Keep one continuous external TCP download and independent direct/LAN probes running across each scenario.

| Scenario | Acceptance |
|---|---|
| OpenVPN ON/OFF and same-PID SIGUSR1 | Main/Xray/Zapret/TUN identity and external socket unchanged; corporate paths closed when invalid, exact routes cleaned; OpenVPN PID stable across internal reconnect. |
| OFF while reconnecting, profile deletion/switch/policy change, unexpected child exit | Owned child and management listener gone, adapter ownership released, pending generation invalid, exact old routes cleaned or explicit FailedCleanup; retry remains local. |
| Real server PUSH continuation 2/1 | Full routes/gateway/DNS assembled once, no partial publish; missing last fragment times out; duplicate restart lines invalidate once. |
| net_gateway, remote_host, explicit gateway/metric, /32 host | Unsupported semantics reject visibly; no inversion into corporate route. Supported host and vpn_gateway routes have exact prefix/interface/gateway/metric. |
| Modern DNS-only server, custom port, server IDs | Resolver traffic goes to chosen corporate IPv4:port; old generation cache not reused; raw PUSH still parsed despite child pull filters. |
| Windows DNS/NRPT before/during/after | OpenVPN itself does not change system/interface DNS. Verify modern and legacy PUSH and rejected local DNS directives. |
| Delayed/failed ownership reload with traffic flood | After candidate preparation no automatic physical-direct send to new corporate prefix; capture both physical and corporate endpoints. Test TCP and UDP under load, service routes, empty/nonempty, reconnect and A→B. |
| LAN overlap and physical Ethernet/Wi-Fi failover | Explicit conflict diagnostic and closed corporate generation; unrelated private LAN remains usable; deliberate user Direct override retains priority. |
| Corrupt route/helper metric/gateway | Mismatch detected; expected missing entries restored locally when unambiguous. Foreign conflicts must remain untouched and closed. No main restart. |
| Cleanup timeout/crash/corrupt or old-schema journal | Bounded owned PowerShell termination, original and .corrupt retained, no unsafe deletion; operator resolves exact ownership before removing stale evidence. Test process crash separately from power loss. |
| TCP duplex, both half-close directions, delayed reply, idle expiry | Reverse direction survives FIN; two-minute idle timeout closes idle relay; true generation invalidation aborts old sessions. |
| >300 sequential UDP clients and 256 simultaneous clients | Idle expiry permits continued service, concurrent limit holds, no old-generation return packet reaches a replacement session. |
| Sidecar no-op/domain edit/crash/port collision | Existing TCP survives no-op/edit; failure rejects corporate traffic; retry changes only private backend, main config/public gateway sockets unchanged. |
| OpenVPN preflight/legacy credentials | Only intended startup authenticates; legacy retry follows failed first client with no overlap; no preflight Wintun/login. |
| Stored profile migration | Name/directive visible, config not silently changed; reimport compatible .ovpn with controlled file dependencies. |
| Integrity/security | Tampered binary/DLL and reparse root rejected before native load; ACLs, redacted logs, authenticated loopback endpoints and owned Job Object verified. Signed full-package update supplies matching embedded hashes. |

OpenVPN 2.6.23 upgrade is pending this complete compatibility matrix. Bundled 2.6.22 is not the current security baseline. This local review must not be promoted to publication-ready based solely on green tests.
