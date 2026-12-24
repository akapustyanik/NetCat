# Стратегия тестирования

Ни один тест проекта NetCat Android не запускался; это план, не отчёт о прохождении.

## Пирамида

1. **Unit:** schema validation/migration; chain capability; routing precedence; state machine; generation fencing; secret redaction; backoff; profile importer parsers.
2. **Component:** Android service adapter, TUN builder policy, libXray adapter with controlled fake dialer, encrypted repository, `ConnectivityManager` callbacks.
3. **Integration:** real core + TUN FD + VLESS server; proxy hops; DNS; IPv4/IPv6; socket protection; actual payload; app allow/disallow.
4. **Device/system:** Samsung S23 Ultra on selected One UI build, Android 14–17 test matrix where available, always-on/lockdown, screen lock, Doze, process kill, reboot, permission revoke, competing VPN.
5. **Security/performance:** leak capture, malformed imports, native provenance, long run, battery/memory/thermal, 16 KB page, ABI, upgrade/rollback.

## Матрица обязательных сценариев

| Ось | Сценарии |
|---|---|
| Profile/core | valid VLESS TLS; valid REALITY if chosen; invalid UUID; expired/wrong cert; unsupported XHTTP; malformed/oversized/deep JSON; wrong engine/version |
| Network | Wi-Fi, LTE/5G, Wi-Fi→cellular, cellular→Wi-Fi, captive portal, no internet, DNS fail, IPv4-only, IPv6-only, dual stack, rapid flaps |
| VPN lifecycle | consent deny/revoke, `establish()` fails, `onRevoke`, process death, start/stop race, reboot, competing VPN, always-on, lockdown |
| Data plane | HTTPS upload/download, long TCP, DNS over VPN, UDP if advertised, large files, multiple apps, app exclusion, MTU boundary, TUN reconnect |
| Transports | Direct, SOCKS CONNECT, SOCKS UDP (if claimed), HTTP CONNECT, Tor SOCKS TCP, relay, CDN; each tested independently and in chain |
| Failure | DNS/TCP/TLS/proxy/auth/payload failure, proxy unavailable, endpoint unavailable, engine crash, old callback, storage full, keystore reset |
| Privacy | v4/v6 leak, DNS leak, reboot window, failed switch, logs/export secrets, clipboard, subscription redirect/SSRF, app backup |
| Samsung | sleeping/deep sleep, battery saver, background restriction, screen off, app update, OS update |

## Измерение здоровья

Оператор state machine requires evidence at layers: default network; DNS; protected TCP; TLS; proxy handshake; VPN protocol auth; bidirectional payload via TUN; DNS/IP leak probe. Record timestamps, network type, active profile pseudonymous ID, error class. No fake successful status from HTTP response alone. Baseline thresholds for latency/goodput/reconnect/battery are measured on target S23 and documented before tuning.

## CDN gate

Follow sequential plan in [YANDEX_CDN_FEASIBILITY.md](YANDEX_CDN_FEASIBILITY.md). Must test actual XHTTP request method/headers, headers preserved, no cache, long-stream timeout, full VPN traffic and VLESS Encryption. Include deliberate mismatch/alteration negative controls. If only GET status succeeds but packet traffic fails, fail gate.

## Test data and release evidence

Use synthetic keys/profiles and test-only servers; redact real IPs/credentials. Store test version/commit, device build/One UI, network, expected/observed outcomes, packet captures sanitized, test operator, defect links. Release evidence includes untested matrix gaps; no claim of VPN security from unit tests.

## Acceptance gates

- A1: consent/FGS/TUN lifecycle no duplicate owner.
- A2: protected Xray endpoint, valid payload and DNS; no recursive sockets.
- A3: parser resilience/secret-at-rest/export.
- A4: route rule/per-app semantics including unsupported features.
- A5: proxy chain functionality + TCP/UDP claims evidenced.
- A6: separate CDN GO gate.
- A7: race/failure/leak tests pass, no Direct fallback.
- A10: physical device, battery, Android behavior, 16 KB, release-ready evidence.
