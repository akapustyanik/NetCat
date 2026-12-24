# Astra: исполнимый план работ

Каждая карточка выполняется отдельно; Astra не переходит к следующей при проваленном gate. До A0 получить явное отдельное распоряжение владельца о начале разработки. Этот документ — подготовка, не такое распоряжение.

## A0 — Project Bootstrap

**Цель:** создать отдельный Android workspace и заключить toolchain/API/license scope.  
**Задачи:** проверить актуальные Android Studio/Gradle/JDK/Kotlin/AGP/Compose release docs; выбрать target distribution и minSdk; зафиксировать compile/target SDK; провести dependency baseline, repository policy и CI; разработать архитектуру package/module; внести 16 KB и arm64 pipeline checks.  
**Артефакты:** пустая compilable app shell только после разрешения; architecture ADR; dependency lock/version catalog; CI; initial SBOM/license inventory; project setup guide.  
**Приёмка:** reproducible build, no proprietary secrets, SDK policy documented, Android17 local network decision recorded, CI verifies native packaging once engines appear.  
**Откат:** revert toolchain pins independently; no changes to Windows workspace.  
**Входы владельца:** OQ-01/OQ-02, app ID/signing identity and distribution.

## A1 — Android VPN Foundation

**Цель:** Android `VpnService` lifecycle without real engine.  
**Задачи:** consent, notification/FGS rules, service owner, Builder routes/DNS, `protect()` test socket, `onRevoke`, `ConnectivityManager` observation, single command queue, start/stop/cancellation and crash handling.  
**Артефакты:** service implementation, lifecycle state diagrams updated, instrumentation matrix, permission UX, failure/event record schema.  
**Приёмка:** repeated start/stop and permission revoke do not create concurrent TUN; no stale callbacks; state and notification agree; test route fail policy on target APIs.  
**Откат:** feature flag to stop service; avoid adding core until the lifecycle gate passes.

## A2 — Xray Core / VLESS

**Цель:** protected Xray endpoint and real payload.  
**Задачи:** select stable compatible Xray/libXray pair; verify license and release hashes; build `arm64-v8a` and optional `x86_64`; connect `XRAY_TUN_FD`; implement protect/dialer callback and network binding; test stop/close ordering, DNS, v4/v6, TCP and user traffic. Keep TUN owner Android service.  
**Артефакты:** engine adapter, locked build recipe, provenance/SBOM/notices, synthetic VLESS profile, test report, crash/restart evidence.  
**Приёмка:** physical S23 bidirectional payload via TUN; prove endpoint socket stays physical and does not recurse; verify incorrect auth/cert fails closed; test 16 KB alignment.  
**Откат:** disable engine and preserve A1 app; do not switch to unreviewed core.  
**Входы:** safe test endpoint/profile and server permission.

## A3 — Profiles

Schema v1, strict parser, secret vault, atomic migrations, encrypted portable export, URI/QR/file imports, subscription HTTP isolation and preview. Acceptance requires malicious/oversized/deep input tests, backups/log checks, no silent field loss and sanitized test fixtures. Scope only import types actually validated by pinned core.

## A4 — Routing

Define first-match precedence and route semantics; implement Android package UID allowlist and domain/IP rules supported by engine; DNS route and IPv6 policy. Test excluded apps and Direct/Block visually and with packet capture. Block unsupported Windows process/EXE rules and explain limitations. No domain routing claims without DNS/engine strategy evidence.

## A5 — Front Proxy

Implement SOCKS5 TCP CONNECT and HTTP CONNECT behind a uniform validated hop model; authentication in secret refs; DNS mode and TLS handling explicit; sequential chains only. Test local/remote DNS, auth failure, network change, proxy down; test UDP ASSOCIATE as a separate capability before claiming. Tor adapter only if Orbot SOCKS API and Android local network policy are verified; no Orbot VPN mode.

## A6 — XHTTP / Yandex CDN (conditional)

**Blocked until:** written Yandex support answer for HTTP methods/headers/streaming/limits/cache/timeouts, domain ownership and separate owner approval/budget for any resource/origin/DNS/server changes. Then run [YANDEX_CDN_FEASIBILITY.md](YANDEX_CDN_FEASIBILITY.md) sequence, beginning in isolated test environment. GO requires persistent bidirectional TUN payload, proper VLESS Encryption proof and cost report; otherwise keep disabled and choose alternate relay.

## A7 — Recovery

Implement state table, generation fencing, capped backoff/jitter, hysteresis, path/network event handling, explicit fallback candidates. Test simultaneous timeouts, stale callbacks, rapid Wi-Fi/LTE flaps, process death, server outage, no direct fallback and lockdown. Disable auto-switch if recovery can bypass VPN.

## A8 — Diagnostics

Structured privacy-safe journal, layered probes and export preview/redaction, bounded retention. Validate false-cause reporting and secrets scan. Do not emit private endpoint unless user opts in to a specific export.

## A9 — Local Qwen (optional)

Only after endpoint/model/auth/retention disclosed and private route confirmed. Build allowlisted sanitized tasks, context caps/timeouts/schema validator, one retry, audit digest and offline fallback. The model cannot write files, run commands, decide security or receive secrets. Prove workflow adds value; else omit.

## A10 — Stabilization

Run matrix in TEST_STRATEGY on S23 and supported Android versions; test Android 14–17 applicable FGS/permissions, 16 KB page, `arm64-v8a`, battery/thermal, long sessions, failover, crash/update and leak capture. Resolve critical/high findings; archive version/device evidence; define rollback/update signing. Owner approves release scope.

## A11 — Windows Compatibility

Implement separate export/import adapter after schema v1 settles. Compare fixtures from read-only Windows data and supported field round-trip; produce warnings for raw engine extensions and secret migration. No Windows code changes until separately authorized. Secret transfer uses encrypted portable package and explicit user action.
