# Реестр рисков

Оценка: H/M/L — качественная приоритизация предпроектного этапа, не измеренная частота. Пересматривать в конце каждого gate.

| ID | Категория / риск | Вероятность / эффект | Меры и ранний сигнал | Владелец / gate |
|---|---|---|---|---|
| R-01 | Технический: libXray + Android TUN FD lifecycle не работает стабильно | M/H | A2 прототип на S23: protect, fd close/restart, payload; upstream API/version pair зафиксировать | Astra / A2 |
| R-02 | Технический: native `.so` не готов к 16 KB pages/arm64 | M/H | проверить все transitive libs, ELF/zip alignment на CI/device | Astra / A2,A10 |
| R-03 | Сетевой: XHTTP через Yandex CDN несовместим с method/timeouts/cache | H/H | письменная поддержка и полный payload gate; A6 блокирован до ответа | Owner + Astra / A6 |
| R-04 | Сетевой: handshake работает, TUN payload/DNS/UDP — нет | M/H | многослойные тесты и двусторонний payload; не считать HTTP 200 успехом | Astra / A2,A5,A6 |
| R-05 | Security: IPv6/DNS/перезапуск даёт обход VPN | M/H | fail-closed design, external leak capture, Android lockdown scenario | Astra / A1,A7,A10 |
| R-06 | Lifecycle: Samsung One UI экономит батарею, останавливает фон | H/M | физические S23 тесты; UX объяснение user-controlled battery settings | Astra / A10 |
| R-07 | Android API/Play requirements изменятся до выпуска | M/M | target SDK/FGS/ACCESS_LOCAL_NETWORK review на A0 и release | Astra / A0,A10 |
| R-08 | Proxy/Tor transport не передаёт UDP/QUIC | H/M | capability matrix; no UDP claim без теста; Orbot SOCKS mode only | Astra / A5 |
| R-09 | Chain failover создаёт stale callback/race или второй TUN owner | M/H | generation fencing, serial coordinator, race tests | Astra / A1,A7 |
| R-10 | Import/subscription malicious payload, SSRF, secret leak | M/H | strict size/depth/redirect/TLS validation, preview, no autorun | Astra / A3 |
| R-11 | License/extra condition prevents planned app distribution | M/H | exact pinned license, counsel review; keep sing-box optional | Owner / A2/A10 |
| R-12 | Cost: CDN traffic/request/origin bill exceeds expectation | M/M | no resource until cost model based on measured workload and owner budget | Owner / A6 |
| R-13 | Operational: server/domain owner unavailable; no test environment | M/H | identify test endpoints and rollback plan before device integration | Owner / A2/A6 |
| R-14 | Security: logs/subscriptions reveal endpoints or tokens | M/H | allowlist structured diagnostics, redaction review, retention control | Astra / A3,A8 |
| R-15 | Local Qwen endpoint unknown/auth/privacy and quality unverified | H/L for VPN, M/M for workflow | no use until endpoint details/retention and sanitized task protocol reviewed | Owner / A9 |
| R-16 | Windows compatibility loses unsupported fields silently | M/M | schema mapping report, exact field roundtrip test; reject unknowns | Astra / A3,A11 |
| R-17 | Native upstream release change breaks reproducibility | M/H | pairwise pins, hashes, SBOM, staged update/rollback | Astra / A2,A10 |
| R-18 | Blocked traffic mistaken for DPI/filtering diagnosis | M/M | expose observed layer and confidence; avoid categorical cause claims | Astra / A8 |
| R-19 | Android per-app allow/exclude rules cause unintended direct bypass | M/H | explicit routing labels, preview app list, leak checks | Astra / A4,A10 |
| R-20 | Schema export file leaks password/private key | M/H | references only in ordinary export; encrypted bundle; backup exclusions | Astra / A3 |

## Главные stop conditions

- A2 stop: cannot prove protected physical core sockets and real TUN payload without recursion.
- A3 stop: secrets appear in backups/logs/plain export or imports auto-run untrusted data.
- A6 stop: no explicit Yandex support answer or any required streaming/header behavior unverified.
- A7 stop: recovery can fall back to unprotected Direct or stale session becomes active.
- A10 stop: IPv6/DNS leak, unexplained VPN lifecycle gap, binary provenance/license unknown.
