# Candidate18 — isolated Windows/VM acceptance

Status: NOT EXECUTED. Automated native tests use loopback and no TUN. Run this only in a disposable Windows VM with controlled OpenVPN servers A/B, main VPN, and Ethernet/Wi-Fi connectivity. Do not run it against the user's active NetCat or connection used for this conversation.

## Setup and snapshots

Use the packaged Candidate18 EXE. Export VM settings and take a VM snapshot first. Use a controlled long-lived TCP echo/stream server outside the corporate networks, corporate HTTP/DNS servers behind A and B, and an unrelated reachable LAN host. Assign disjoint corporate prefixes; record actual addresses rather than copying synthetic addresses from unit tests. DNS responses should have a positive TTL (600 seconds) and distinguish A from B.

Run an elevated PowerShell in the VM. The following snapshot is read-only; execute it before and after each action and save output under a new stage name:

```powershell
$stage = 'A-baseline'
$output = Join-Path $env:TEMP ('NetCat-C18-' + $stage)
New-Item -ItemType Directory -Path $output -Force | Out-Null
Get-CimInstance Win32_Process |
    Where-Object { $_.Name -in @('NetCat.exe','sing-box.exe','xray.exe','openvpn.exe','winws.exe') } |
    Select-Object Name,ProcessId,ParentProcessId,ExecutablePath,CreationDate |
    ConvertTo-Json -Depth 4 | Set-Content (Join-Path $output 'processes.json')
Get-NetAdapter -IncludeHidden |
    Select-Object Name,InterfaceDescription,InterfaceGuid,ifIndex,Status |
    ConvertTo-Json -Depth 4 | Set-Content (Join-Path $output 'adapters.json')
Get-NetIPAddress -AddressFamily IPv4 |
    Select-Object InterfaceAlias,InterfaceIndex,IPAddress,PrefixLength |
    ConvertTo-Json -Depth 4 | Set-Content (Join-Path $output 'addresses.json')
Get-NetRoute -AddressFamily IPv4 -PolicyStore ActiveStore |
    Select-Object InterfaceAlias,InterfaceIndex,DestinationPrefix,NextHop,RouteMetric |
    ConvertTo-Json -Depth 4 | Set-Content (Join-Path $output 'routes.json')
Get-DnsClientServerAddress |
    Select-Object InterfaceAlias,InterfaceIndex,AddressFamily,ServerAddresses |
    ConvertTo-Json -Depth 4 | Set-Content (Join-Path $output 'dns.json')
```

Record main SessionRevision and lifecycle from NetCat diagnostics at each stage. Record hashes of the main runtime `router.json` and Xray configuration using `Get-FileHash -Algorithm SHA256` with their actual diagnostic paths; do not copy credential-bearing configs into a public report. Identify main sing-box versus gateway sing-box by their owned executable/config path in the local process inspector; do not infer identity solely from the process name.

Keep one TCP socket open to the controlled external echo server throughout B–F. The review includes `verification/Measure-ContinuousTcp.ps1`. Run `./Measure-ContinuousTcp.ps1 -Server <controlled-external-ip> -Port <echo-port> -LogPath ./continuous-tcp.csv -Seconds 1800`; the controlled server must echo UTF-8 lines. This writes a numbered line and reads its echo once per second, records UTC/latency, has bounded I/O timeout and never reconnects. In parallel run `curl.exe --output NUL --limit-rate 256K <controlled-large-stream-url>` and `ping.exe -t <controlled-external-ip>`; save output. A sequence of fresh HTTP requests alone does not establish connection continuity.

## A — main baseline

Main VPN ON, TUN Healthy. Capture main/Xray PID, TUN GUID/index/name, SessionRevision, default routes, DNS, TCP socket and stream progress. Zapret may be ON; record its PID. Import A/B and leave OpenVPN OFF. Check unrelated LAN access. Record the main config hashes.

## B — OpenVPN ON

Enable A. Capture snapshots and route journal (redact unrelated local details). Check exact routes on NetCat-OpenVPN: prefix, gateway, interface and helper default metric 9999. Main default-route ownership must not be taken over. Corporate A HTTP and DNS work; known B rejects. Query the actual controlled corporate hostname through the application/TUN, and verify server-side resolver logs show only A. Unrelated LAN works.

Expected: main/Xray/Zapret PIDs, TUN identity, main SessionRevision and config hashes unchanged; original TCP connection and stream survive without a multi-second pause. Gateway process may change.

## C — OpenVPN OFF

Disable A. A/B known prefixes and corporate DNS must fail closed; no old positive-TTL answer and no query at ordinary DNS. Exact NetCat-owned corporate routes/helper default disappear; unrelated routes remain. Main, TUN, SessionRevision and long-lived traffic remain as in B.

## D — same-process reconnect

Enable A; record openvpn.exe PID. Change controlled server PUSH from R1/D1 to R2/D2; change assigned address/gateway if supported by the lab. Trigger an internal restart using the owned OpenVPN management connection (`signal SIGUSR1`) or a controlled server/network interruption that causes the existing client to reconnect. Discover the actual management port from private runtime configuration; authenticate locally using its private management password without printing/storing it in the report. Never kill openvpn.exe for this case.

During reconnect, corporate traffic rejects and old link is no longer active. After `Initialization Sequence Completed`, prove the PID is identical, generation increased, new address/gateway/DNS captured and new routes verified. R1 is no longer active; the latest successful generation replaces its saved route set. The old DNS must not answer, including from positive cache. Check exact old route removal and new journal content. Repeat at least five times, including empty PUSH. Main/Xray/TUN/SessionRevision/Zapret and long-lived external TCP remain unchanged. Repeat with OFF while awaiting reconnect and with DNS override edited during reconnect.

## E — profile A to B and failure

With main and A ON, select B once; no manual OFF/ON. Verify local A stop/cleanup then B start. A's known prefixes reject through B; B works with B DNS. Main identities unchanged. Repeat with deliberately unavailable B: corporate paths remain closed, main works, then restore B and verify local retry. Delete an inactive profile and verify its ownership disappears. Revoke public PUSH policy and verify previously permitted public routes are removed from ownership. Add user Direct/Block/VPN/OpenVPN overrides and verify their priority over automatic corporate/service rules.

## F — sidecar failure and races

Identify the gateway PID by its private `gateway.json` argument and verify it is a child owned by this VM NetCat. Stop only that exact PID using `Stop-Process -Id <verified-gateway-pid>`; never use a process-name wildcard. Repeat ON and OFF. Public TCP/UDP gateway endpoints remain owned by NetCat, corporate path rejects until recovery, replacement gateway uses the same public endpoints. Main/Xray/TUN/SessionRevision/Zapret remain unchanged. Repeat while switching profiles and while exiting the disposable NetCat. Verify no owned child remains after normal exit or a controlled crash; journal recovery on next launch removes only exact previously owned routes. Do not claim OS route cleanup can run after the parent is dead.

## G — physical recovery

In this VM only: Ethernet loss → Wi-Fi fallback → Ethernet return, with OpenVPN reconnect in progress. Capture before/after complete bindings and logs. Real physical changes may legitimately restart main and change SessionRevision; distinguish these from OpenVPN-only changes. Confirm ordinary recovery still converges. Virtual NetCat-OpenVPN and no-op notifications alone must not cause a physical main restart.

## Standalone and import contract

With main VPN/TUN OFF, verify the visible OpenVPN IP-only notice. Only installed IP routes are supported; domain split DNS and system-wide fail-closed interception are not promised. OS DNS must remain unchanged. Static `route`, `route-ipv6`, `route-gateway`, and `route-metric` directives must receive explicit validation errors; no silent deletion or default-route takeover.

Attach stage snapshots, redacted diagnostics, same-PID proof, TCP sequence evidence, resolver logs and pass/fail notes. Any failure is a release blocker until investigated. Candidate18 is a local review candidate, not publication approval.
