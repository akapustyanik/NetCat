# Предварительный roadmap Astra

Сроки намеренно не выдуманы: неизвестны доступность тестового сервера, устройство/Android SDK и объём совместимости. Порядок можно уточнить после A0/A2; этапы принимаются по доказательствам, а не по компиляции.

| Этап | Цель / зависимости | Основные артефакты | Gate / откат / владелец |
|---|---|---|---|
| A0 Bootstrap | Сначала; зафиксировать scope/toolchain/CI/API policy | project skeleton, dependency catalog, ADR, CI, licensing inventory | builds + reproducible toolchain + API37 permission plan; rollback dependency pins. Owner: distribution/minSdk |
| A1 VPN Foundation | A0; Android prepare/FGS/TUN lifecycle, network callbacks | service adapter, lifecycle state tests, notification UX | single owner, consent/revoke/stop, no plaintext gap in test; disable engine integration if lifecycle unstable |
| A2 Xray Core | A1; pinned Xray/libXray pair and test endpoint | engine adapter, protected dialer, TUN FD, VLESS profile | S23 bidirectional payload, DNS/IP evidence, no recursive sockets, 16 KB native checks; rollback to A1 mock/foundation |
| A3 Profiles | A0/A2 model contracts | Schema v1, vault, import preview, migration and encrypted export | secret scan, fuzz/limit tests, no silent loss; disable unsupported importer formats |
| A4 Routing | A2/A3 | DNS policy, app allowlist, domain/IP rules and UI | route precedence, v4/v6, direct/block explicit, capability report; feature flags |
| A5 Front Proxy | A2 transport boundary | SOCKS5, HTTP CONNECT and simple chains | TCP payload, auth handling, UDP claims independently proven; disable unsupported proxy type |
| A6 XHTTP/Yandex | A2 + written support + authorized budget/domain/origin | separate test deployment, XHTTP configs, cost report | full payload/stream/cache/end-to-end encryption GO; NO-GO leaves feature disabled. Owner approval required before cloud/server/DNS changes |
| A7 Recovery | A1-A5; stable state contract | health monitor, fallback queue, generation fencing | no unprotected Direct, flap/race/network tests; turn off auto-switch on defect |
| A8 Diagnostics | A1-A7 basics | event journal, support export, redaction | no secret leakage and only evidence-based diagnosis; disable export on leak |
| A9 Qwen assistance | endpoint details/security approval; independent of VPN | bounded task router, prompt policy, audit digest | offline fallback, no secret input/no file writes; omit module if not useful |
| A10 Stabilization | prior feature complete; S23 device and Android versions | performance/security report, release candidate, SBOM | full device/leak/16KB/battery matrix; defer release for any critical leak/crash |
| A11 Windows compatibility | A3 schema stable, Windows export approach separately authorized | import/export interoperability matrix and mapping report | round-trip supported fields + unsupported-field warnings; no Windows source modification unless separately requested |

## Параллельность

A0 and documentation/design may progress in parallel. A1 can build an isolated lifecycle foundation while A3 schema is reviewed, but A2 depends on A1 ownership guarantees. A6 must not block a useful direct Xray MVP. A9 is optional and may be omitted. A11 waits until schema and the Windows bridge owner have stable decisions.

## Definition of Done for every phase

Reviewed diff; source/license pins; tests and artifacts; target device/API details; security review for new network/data path; accepted known gaps; migration/rollback instructions; owner decisions recorded. No stage is “done” merely because Gradle builds.
