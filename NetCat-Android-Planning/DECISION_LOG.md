# Журнал решений

Состояние решений на 2026-11-04. Новое решение записывать с датой, владельцем, альтернативами, последствиями и статусом пересмотра.

| ID | Решение | Альтернативы и основание | Статус / последствия |
|---|---|---|---|
| ADR-01 | Android implementation — отдельное приложение; Windows NetCat не менять | перенос C# Windows UI не подходит Android lifecycle/rootless VPN | Accepted for planning; текущие исходники только читались |
| ADR-02 | Один Android VpnService владеет TUN и consent | несколько TUN/VpnService невозможно совместить системно | Accepted; остальные proxy/core работают ниже одного owner |
| ADR-03 | Xray/libXray — рекомендуемый MVP engine | sing-box имеет хороший Android reference, но XHTTP отсутствует в текущей official transport matrix | Provisional; A2 needs physical proof and pinned stable pair |
| ADR-04 | Не загружать libXray + libbox в одном процессе | возможны Go runtime/API conflicts; isolation costs IPC/FD lifecycle | Accepted for MVP; отдельный process exploration только при необходимости |
| ADR-05 | User ON intent не переключает пользовательский traffic в Direct при отказе VPN | Direct fallback выглядит доступным, но ломает protection expectation | Accepted security invariant; exceptions only explicit per-app/per-rule policy |
| ADR-06 | CDN/XHTTP is Experimental; no resource/DNS/origin actions now | Yandex method/body rules and unverified long stream; handshakes insufficient | Accepted gate; HOLD/NO-GO until support + owner budget + payload test |
| ADR-07 | VLESS Encryption may protect payload across CDN TLS termination, but only if paired versions/config interoperable | TLS to CDN is edge-terminated | Experimental; exact compatibility not claimed |
| ADR-08 | Profile Schema v1 stores secret references, not raw secrets; engine config is generated | Windows raw JSON/DPAPI not cross-platform | Proposed; finalize in A3 with field mapping tests |
| ADR-09 | Product minSdk candidate 26, target 36, compile 37 | API37 is current Android 17; Play minimum is currently API36; personal sideload target still open | Provisional; owner chooses distribution/min support at OQ-01/02 |
| ADR-10 | Compose UI candidate | native Android lifecycle and accessibility | Provisional; pin BOM/toolchain at A0 |
| ADR-11 | Tor MVP is Orbot SOCKS TCP only; no second VPN and no UDP/QUIC claim | Tor SOCKS spec lacks UDP ASSOCIATE; Android single-VPN slot | Proposed experimental adapter after core MVP |
| ADR-12 | Qwen is optional draft assistant; no runtime dependency/no secrets/no automated writes | local endpoint/model context unknown; generation is untrusted | Accepted planning-only; do not probe until owner supplies known address |
| ADR-13 | Testing means design test plan now; no implementation tests/builds in preparation | strict project boundary | Accepted; test execution is Astra work after authorization |

## Решения, которые нельзя считать закрытыми

Exact engine tags, license compatibility, Android API floor/Play distribution, secret export KDF, Qwen endpoint, CDN technical and cost feasibility, route-domain capability parity, S23 battery thresholds. See [OPEN_QUESTIONS.md](OPEN_QUESTIONS.md) and phase gates.
