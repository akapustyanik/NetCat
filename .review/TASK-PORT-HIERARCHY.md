# TASK — NetCat port-hierarchy audit + permanent fix for the fixed-port collision (core-down bug)

> **Handoff brief.** Prepared 2026-12-18.
> **For:** another engineer / AI implementing a permanent fix.
> **Status:** temporarily mitigated at the host level (workaround applied & verified). **The code is still fragile** — the bug will recur under the same host conditions.
> **Your task, in one line:** audit NetCat's entire port hierarchy, document exactly what sits on which ports, and fix the code so NetCat no longer depends on the host's TCP/UDP dynamic-port-range settings.

---

## 0. Background (short primer)

**NetCat** is a Windows VPN/proxy orchestrator (C#, .NET 8, WPF). Its core proxy engine is **sing-box**, run as a subprocess. sing-box binds local inbound ports (a mixed SOCKS/HTTP proxy, a TUN interface, DNS returns, etc.). NetCat also manages auxiliary **internal** ports (DNS guards, gateways, an Xray bridge, OpenVPN sidecar).

Ports come in two flavors:

- **Fixed** — a configured/default port number (e.g. the SOCKS port `10808`). sing-box binds these **single-shot** (no retry): if the bind fails, sing-box exits `FATAL` and the core is down.
- **Dynamic** — allocated at runtime by NetCat's port allocators (which *do* retry).

The bug class: a **fixed** port can land inside a block that Windows / Hyper-V / **WinNAT** has **reserved** (visible via `netsh int ipv4 show excludedportrange protocol=tcp|udp`). Binding a reserved port is **forbidden** → **WSAEACCES, Winsock error 10013** ("An attempt was made to access a socket in a way forbidden by its access permissions"). The port is *not* occupied by another process — it is reserved by the OS — so ownership-based checks think it's free.

---

## 1. Problem & symptoms

NetCat intermittently fails to start its core, leaving the user with **no connectivity** through NetCat.

**User-facing UI (screenshot, 2026-12-17):**

> **«Нет доступа · ядро остановлено»** — *"No access · core stopped"*
> **«MainRouter: Не удалось закрепить внутренний TCP/UDP-порт после 100 попыток (заняты: 0; запрещены: 100; Winsock 10013).»** — *"MainRouter: failed to pin an internal TCP/UDP port after 100 attempts (occupied: 0; forbidden: 100; Winsock 10013)."*

**`diagnostic.log` at failure time** (repeated every retry cycle):

```
sing-box: FATAL: start inbound/mixed[local]: listen tcp 127.0.0.1:10808: bind: ... forbidden ...
MAIN_ROUTER lifecycle=Starting -> FailedUnexpectedly
ACTION StartMainRouter result=failed
PENDING [MainRouter] ... RETRY in=299s
RECONCILE ... status=completed phase=Degraded
```

**Key facts about the error:**

- Winsock **10013 = WSAEACCES** = "forbidden by access permissions." The port is **reserved** (excludedportrange), not in use by a process.
- `заняты: 0` (occupied: 0) confirms no process held the port — it was purely a reservation conflict.
- The concrete fatal blocker observed in the log was the **fixed SOCKS port `10808`** (sing-box `mixed[local]` inbound).
- The UI's "after 100 attempts" text originates from a *different* code path (`PortStartup.BindTcpUdpCore`, a retry-based internal-port allocator). Its exhaustion (100/100 forbidden) shows the host's forbidden-port coverage can become **extreme** under some host states. Reconciling these two observations is part of the audit (see §5).

**Impact:** total loss of NetCat connectivity (TUN down, proxy ports down) until the conflict clears or NetCat is restarted.

---

## 2. Root cause (verified)

### 2.1 The precise mechanism — an ownership-vs-bindability gap

1. **The fixed port.** `SocksPort` defaults to **10808** — `src\NetCat.Core\Models.cs:172-173`:
   ```csharp
   private int _socksPort = 10808;
   public int SocksPort { get => _socksPort; set => SetField(...); }
   ```
   It is user-configurable (persisted, validated 1–65535 in `SettingsValidation.cs:23`).

2. **sing-box binds it single-shot.** `src\NetCat.Engine\SingBoxConfig.cs:265` — the `local` inbound:
   ```csharp
   ["type"] = "mixed", ["tag"] = "local", ["listen"] = "127.0.0.1",
   ["listen_port"] = port ?? s.SocksPort
   ```
   If that port is forbidden, sing-box `FATAL`s and the core never starts.

3. **NetCat *has* reallocation logic for this port — but it checks the wrong thing.** `src\NetCat.Network\RouterService.cs:549-558`:
   ```csharp
   var localPort = s.SocksPort;
   ...
   var owner = LocalListener.Owner(localPort);
   if (reserved.Contains(localPort)
       || owner != 0 && (!core.Running || owner != core.Id))
   {
       localPort = PortStartup.Distinct(AllocatePort, reserved);
   }
   ```
   Reallocation fires **only** if the port is (a) in an explicit `reserved` list, or (b) `owner != 0` — i.e. **owned by another process**.

4. **`LocalListener.Owner` is a process-ownership query, blind to reservations.** `src\NetCat.Network\LocalListener.cs:94-95` → `Owner(int, TableQuery)` at `:132-160` uses **`GetExtendedTcpTable`** (iphlpapi.dll). It returns the PID that *owns* the port, or **`0` if no process owns it**.

   > A WinNAT/HNS-reserved port (excludedportrange) has **no owning process** → `Owner` returns **0** → the port *looks free* → the reallocation condition `owner != 0` is **false** → **no reallocation** → sing-box binds the forbidden port → **WSAEACCES 10013 → FATAL**.

   **This ownership-vs-bindability gap is the verified root cause.** (`LocalListener` also exposes `UdpOwner` / `ConnectedOwner` / `EndpointOwner` — all table-based *ownership* queries with the same blind spot.)

### 2.2 Contrast — the allocators that *do* probe bindability

NetCat already contains robust port allocators that **actually attempt a bind** (and thus detect forbidden/reserved ports). The SocksPort path simply doesn't use them:

| Allocator | Location | Strategy | Detects reserved ports? |
|---|---|---|---|
| `PortStartup.BindTcp` | `PortStartup.cs:23-43` | random 49152–65535, 50 retries, catches AccessDenied/InUse, fallback `bind(:0)` | **Yes** |
| `PortStartup.BindTcpUdp` / `BindTcpUdpCore` | `PortStartup.cs:134-168` | random 49152–65535, 100 retries, binds UDP+TCP same number; throws `PortCollisionException` | **Yes** (but can exhaust — see §1) |
| `PortStartup.BindLoopbackUdp` | `PortStartup.cs:74-100` (+ `FallbackCore :103-128`) | 50 retries + bounded fallback (10) | **Yes** |
| `PortStartup.ConnectLoopbackAsync` | `PortStartup.cs:45-72` | 30 retries, random binds | **Yes** |
| `OpenVpnService.FreePort()` | `OpenVpnService.cs:578-598` | 50 retries, random 49152–65535, **actually binds**, fallback `FreeTcpUdpPort` | **Yes** — this *is* `RouterService.AllocatePort` (`RouterService.cs:385`) |
| **SocksPort reallocation** | `RouterService.cs:549-558` | **process-ownership check** (`LocalListener.Owner`) | **No — the bug** |

Helpers worth knowing: `PortStartup.Distinct` (`:169-173`, 8 attempts), `RetryAsync` (`:179-189`, 3 attempts on `PortCollision`/`AddressAlreadyInUse`), `IsCollision` (`:174-178`, string-matches sing-box output for *"forbidden by its access permissions"* / *"address already in use"* / WSAEADDRINUSE).

### 2.3 Evidence collected during diagnosis (2026-12-17)

- Explicit bind test: **TCP 10808 = AccessDenied**; UDP 10808 = OK. → 10808 was inside a WinNAT reservation block (TCP side).
- `netsh int ipv4 show excludedportrange protocol=tcp` at the time included a block **10543–11942** (covering 10808).
- `bind(:0)` picker probe: **0/50 failures** — the OS ephemeral picker was fine; the problem was specifically the **fixed** 10808.
- The host's dynamic range had been moved to **10000–49151** during earlier tuning, which **pulled 10808 inside the dynamic range** (default Windows range is 49152–65535, which would have kept 10808 safely outside).
- Log confirmed `sing-box: FATAL ... 127.0.0.1:10808 ... forbidden` on every retry; other internal ports (`INTERNAL_PORT_REALLOCATE direct=… vpn=…`) reallocated fine.

---

## 3. Current state — host workaround applied & verified (temporary)

On **2026-12-17** a host-level workaround was applied (with user UAC consent) and **verified**:

1. `netsh int ipv4 set dynamicport tcp start=49152 num=16384` (and same for `udp`) — revert the dynamic range to the Windows default, so fixed ports like 10808 sit **outside** the dynamic range.
2. `Restart-Service winnat -Force` — release the stale WinNAT reservations (the 10543–11942 block that covered 10808 disappeared immediately).

**Result (verified):** NetCat core recovered automatically on its next retry — `phase=Converged`, `StartMainRouter ok`, `WaitTunReady ready`; **NetCat-TUN adapter Up**; **10808 LISTENING** (sing-box); `youtube.com` and `discord.com` both return **HTTP 200**.

> ⚠️ **This is a workaround, not a fix.** The dynamic-range setting is persistent, but if anything moves the host range again (or WinNAT/HNS reserves a fixed port for another reason), the core breaks again. **No NetCat code was changed.** The permanent fix is the task below.

---

## 4. Known port mechanisms (audit starting point)

**Fixed / configured ports** (candidates for the same collision risk):

- `SocksPort` — default **10808** (`Models.cs:172`) — the mixed `local` inbound. **The confirmed victim.**
- `TelegramSocksPort` — default **1080** (`Models.cs:160`).
- `TelegramWsPort` — configured.
- `ListenPort`, `LatencyPort`, `HealthSourcePort` — see `RouterService.InternalPorts` (`RouterService.cs:444-447`).
- Any other hardcoded/defaulted ports — **enumerate during the audit.**

**Dynamic / reallocated ports** (allocated at runtime):

- `RouterService.InternalPorts` (`:444-447`): guardedDirect/guardedVpn ports + return ports, corporate-DNS Direct/Vpn/DirectReturn/VpnReturn ports, OpenVPN sidecar gateway Socks/Dns ports.
- DNS return ports — reallocated via `INTERNAL_PORT_REALLOCATE` (`RouterService.cs:485-494`, `corporateDns.PlanReturnPorts`).
- OpenVpnSidecar backend ports — reallocate on collision (`OpenVpnSidecar.cs:229-256`, `AllocateBackendPort`).
- Xray bridge — `AllocateTcpUdpPort` (`RouterService.cs:559`).

**Consumers of the robust allocators** (`BindTcp` / `BindTcpUdp`): `BulkRelay`, `GuardedDirectGateway`, `GuardedVpnGateway`, `ManagedTorGateway`, `OpenVpnDestinationGateway`, `CorporateDnsGuard`, `OpenVpnGatewayLease`, `OpenVpnService`.

> **Note:** line numbers are from the source tree as of 2026-12-17/18 and may drift — re-locate by symbol name.

---

## 5. The task

### (a) Audit the full port hierarchy
Enumerate **every** port NetCat binds: fixed vs dynamic, TCP vs UDP, which component/subprocess binds it (sing-box inbound? Xray? OpenVPN? TUN?), the default/configured value, and the allocation/reallocation logic guarding it. Produce a **complete port map**.

### (b) Document "what sits on which port"
Write a clear table/map: port (or range) → owner component → fixed/dynamic → TCP/UDP → allocated-by (which allocator / which check) → collision risk. This is an explicit deliverable the user asked for (*«чётко расписать что на каких портах будет сидеть»*).

### (c) Identify all collision risks
For each **fixed** port, assess: can it fall inside the host dynamic range? Can WinNAT/HNS reserve it? Is its availability checked by **bindability** or merely by **process ownership**? The SocksPort case (§2) is the confirmed instance — find the others.

### (d) Implement the permanent code fix
NetCat must **not depend on host port-range settings**. Concretely, the direction (verify & refine — you own the final design):

- **Test bindability, not just ownership.** The SocksPort availability check (and any similar fixed-port check) must attempt a bind (or consult the host's excludedportrange), like `FreePort`/`BindTcpUdp` already do — instead of relying on `LocalListener.Owner` (process table), which is blind to reservations.
- **Or route fixed ports through the robust allocator.** If a configured fixed port is forbidden, reallocate it (or a fallback) via the proven `FreePort`/`BindTcpUdp` path, rather than handing sing-box a port that single-shot FATALs.
- **Or validate at startup + recover.** Validate all fixed ports against the host's reserved ranges at startup; reallocate or surface a clear, recoverable error (not a silent `Degraded` loop).
- **Consider the extreme case.** Explain/reproduce the `BindTcpUdpCore` "100/100 forbidden" state from §1 and ensure no allocator can be exhausted into a hard failure without a recovery path.

### (e) Verify the user's Discord-UDP observation
The user observed that a **Discord UDP** port appeared to be **reassigned within the dynamic range** during the incident (*«в этом диапозоне портов недавно был передён discord udp»*). This is **unverified** — confirm during the audit whether any Discord-related port allocation (voice/RTC/media path, or a reallocated internal port) contributes to or results from the collision.

### Acceptance criteria
- [ ] NetCat core starts reliably **regardless** of the host dynamic-port-range setting (default **and** non-default values).
- [ ] If any fixed port lands in a host-reserved/forbidden block, NetCat **detects it and recovers** (reallocates or surfaces a clear actionable error) — no silent `Degraded` retry loop, no hard "core stopped."
- [ ] A documented **port map** exists (deliverable (b)) and matches the code.
- [ ] Normal operation requires **no manual host tuning** (no `netsh dynamicport` / service restarts by the user).
- [ ] The fix is verified on a host where the conflicting condition is reproduced (e.g. a fixed port placed inside a reserved block).

---

## 6. Constraints, gotchas & key files

**Constraints / environment facts:**

- Windows default dynamic range is **49152–65535**. The affected host had been moved to **10000–49151** (during earlier, unrelated tuning), which is what pulled `10808` into the dynamic range. **The product is expected to behave correctly on the DEFAULT range** — and, per the user, to be robust even when the range is non-default.
- WinNAT/HNS reservations (`excludedportrange`) are **invisible to process-ownership queries** (`GetExtendedTcpTable` etc.) — the core blind spot.
- **sing-box binds inbounds single-shot** (no retry). A forbidden port = `FATAL` = core down. Any fix must either guarantee a bindable port *before* sing-box starts, or handle the failure gracefully.
- Host-level changes (`netsh`, service restarts) require **UAC elevation** — fine for a workaround, but the permanent fix should live in **code**, not require the user to tune the host.
- This is a **C#/.NET 8** solution (WPF UI + Engine/Network/Core libraries). sing-box and winws are external subprocesses.

**Key files (verify line numbers against current source):**

- `src\NetCat.Core\Models.cs` — `SocksPort` (:172), `TelegramSocksPort` (:160), other port settings.
- `src\NetCat.Engine\SingBoxConfig.cs` — sing-box inbound generation; `local` mixed inbound `listen_port` (:265).
- `src\NetCat.Network\RouterService.cs` — port orchestration; the fragile SocksPort reallocation (:549-558); `InternalPorts` (:444-447); `AllocatePort` (:385); DNS-return realloc (:485-494).
- `src\NetCat.Network\LocalListener.cs` — `Owner` / `UdpOwner` / `ConnectedOwner` / `EndpointOwner` (process-ownership queries, :94-160).
- `src\NetCat.Network\PortStartup.cs` — the robust allocators (`BindTcp`, `BindTcpUdpCore`, `BindLoopbackUdp`, `ConnectLoopbackAsync`, `Distinct`, `RetryAsync`, `IsCollision`).
- `src\NetCat.OpenVpn\OpenVpnService.cs` — `FreePort()` (:578-598), the bindability-probing allocator.
- `src\NetCat.OpenVpn\OpenVpnSidecar.cs` — backend-port reallocation (:229-256).
- Diagnostic artifacts from the incident: host `diagnostic.log` / `diagnostic.log.1` (`%LOCALAPPDATA%\NetCat\`), the 2026-12-17 screenshot (UI "ядро остановлено"), and `netsh int ipv4 show excludedportrange` output.

**Suggested first steps for the receiver:**
1. Reproduce: set the host dynamic range to a value that covers a NetCat fixed port (or add an `excludedportrange` entry over `10808`), start NetCat, observe the `FATAL`/`Degraded` loop.
2. Trace the SocksPort path end-to-end (`RouterService.cs:549` → `LocalListener.Owner` → `SingBoxConfig.cs:265`) and confirm the ownership-vs-bindability gap in the current source.
3. Then design the fix (§5d) and implement it with tests that reproduce the forbidden-port condition.

---

*End of brief. The immediate user impact is resolved (host workaround, verified 2026-12-17); this task is about making the fix permanent in code.*