# Модель угроз и базовые меры

## Активы

VPN credentials/REALITY/VLESS keys, subscription URLs, traffic metadata, DNS queries, app/package routing choices, endpoint and proxy addresses, local logs, release signing keys, native binaries, Android VPN ownership and user intent.

## Противники и границы доверия

Скомпрометированная Wi-Fi/LTE сеть; DNS resolver; proxy/Tor exit/origin/CDN; вредоносный subscription/QR/JSON; другое локальное приложение; bug/compromised native core; stolen/unlocked device; malicious or accidental logs; supply-chain compromise; Android/OEM lifecycle termination. CDN operator and every TLS terminating relay are inside metadata trust boundary.

## Риски и меры

| Угроза | Сценарий | Контроль и проверка |
|---|---|---|
| DNS leak/spoof | endpoint DNS or app DNS escapes TUN | split physical endpoint resolution from user DNS; strict resolver path; test DNS on Wi-Fi/LTE + leak endpoint |
| IPv6 leak | only IPv4 route tunneled | dual-stack routes/DNS or block unsupported IPv6; packet capture and v6-only network test |
| Restart/switch leak | TUN removed before replacement path | fail-closed routes, Android lockdown recommendation, atomic generation handoff; verify with external egress capture |
| Recursive tunnel | Xray socket enters TUN | protect socket before connect, physical Network binding; assert endpoint visible only on physical interface |
| Proxy compromise | observes destination/metadata or injects content | TLS hostname/cert checks; nested client-to-server encryption where supported; limit trust claims |
| CDN compromise/termination | observes client TLS plaintext, alters HTTP | VLESS Encryption only where compatible and tested; no insecure TLS; assume metadata exposed; no cache |
| Credential theft | database, backup, exported profile, clipboard | Keystore-backed envelope key + AES-GCM ciphertext; secret refs; Android backup exclusions; explicit encrypted export |
| Malicious import | oversized/deep JSON, URL SSRF, parser confusion | size/depth/item caps, strict schema, no auto-connect, no arbitrary URI fetch, TLS validation, private-IP/redirect policy for subscriptions |
| Subscription tampering | remote feed changes profile or deletes | atomic refresh, item identities, diff/review, no destructive incomplete snapshot, origin restrictions |
| TLS downgrade | imported insecure flag disables verification | reject/disable profile; certificate validation cannot be turned off |
| Log leakage | URI/header/key included in error | structured allowlist fields, redact secrets and names, bounded retention, export review |
| Native supply chain | compromised/stale `.so` | pin upstream source/tag + checksum, reproducible build records/SBOM/license scan, verify ABI+16KB, staged updates/rollback |
| Crash | stale TUN/notification or open network | VpnService state observation, onRevoke cleanup, lockdown integration test, idempotent recovery |
| LLM disclosure | secrets sent to local model endpoint | only approved sanitized snippets; no credentials/raw profile/log; explicit user local endpoint verification |

## Криптография и хранение

Android Keystore keys are non-exportable; hardware-backed TEE/StrongBox may be present but must be queried, not assumed. Design: random DEK for profile-secret records, AES-GCM with unique nonce per encryption; DEK wrapped by Keystore key. Bind record identifiers/schema version as associated data. On authentication/keystore failure show recovery instructions; no plaintext downgrade. Official reference: [Android Keystore](https://developer.android.com/privacy-and-security/keystore). AndroidX Security Crypto APIs are deprecated; prefer direct platform APIs after crypto review: [AndroidX Security release notes](https://developer.android.com/jetpack/androidx/releases/security).

Encrypted portable export needs a versioned KDF + AEAD format reviewed by security engineer; do not invent primitive combinations. Decrypted export lifetime should be ephemeral and user visible. No credentials in analytics/crash reporting.

## CDN end-to-end note

HTTPS from client to Yandex CDN secures only that leg. CDN termination exposes HTTP content to the provider and may transform it. VLESS Encryption in Xray is a separate potential client-server protection; exact protocol pairing must be built from official docs and proven by interop tests. It does not conceal endpoint/domain, sizes, timing, or metadata. Never disable outer certificate verification to make CDN work.

## Platform policy

If distribution via Play is chosen, complete VpnService declaration, core-function disclosure and consent, encrypted tunnel, Data safety/privacy policy and foreground-service declarations. Official [Google Play VPN policy](https://support.google.com/googleplay/android-developer/answer/12564964). Personal sideloading avoids store review but not Android platform/security obligations.

## Release gates

No release until: secrets-at-rest and export review; DNS/IPv6 leak suite; crash/onRevoke/reboot tests; native version provenance and license notices; signed artifact verification; logs sanitizer review; 16 KB page and arm64 validation; documented rollback; no hidden telemetry.
