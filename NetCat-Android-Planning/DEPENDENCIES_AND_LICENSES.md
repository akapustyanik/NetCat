# Зависимости, версии и лицензии

Версии ниже — исследовательские кандидаты на 2026-11-04, не lockfile. На A0/A2 нужно зафиксировать точные release tags, source commit, artifact hashes, build tools, transitive notices and SBOM. При публикации провести полноценную юридическую проверку license texts и дополнительных условий.

| Компонент | Кандидат / наблюдение | Лицензия / действие |
|---|---|---|
| Android Gradle/Kotlin/Compose | Compose BOM `2026.09.00` stable candidate; compile API37; AGP/Kotlin exact versions не фиксировались | AndroidX + Kotlin Apache-2.0 в целом; сверить весь dependency graph в A0 |
| Xray-core | активно выпускается; `26.10.x` в исследованиях включали prerelease; выбрать latest stable compatible tag at A2 | MPL-2.0; include notices/source offer obligations where applicable; [repo](https://github.com/XTLS/Xray-core) |
| libXray | upstream gomobile wrapper; API/version matching unstable, compatible with pinned core | MIT per upstream; verify exact LICENSE/NOTICE: [repo](https://github.com/XTLS/libXray) |
| sing-box core | v1.14.4 stable dated 2026-10-23; v1.15 alpha prerelease | GPL-3.0-or-later plus extra no-derivative-name/association condition in upstream; review before distribution: [repo](https://github.com/SagerNet/sing-box) |
| sing-box-for-android / libbox | version-coupled Android reference app | GPL-3.0-or-later + additional terms; do not copy UI/app code without legal review: [repo](https://github.com/SagerNet/sing-box-for-android) |
| Native toolchain / gomobile / Go | exact SDK/NDK/Go version unselected | Record license/notices, reproducibility, 16 KB ABI tests |
| Geodata (future) | geosite/geoip data not in MVP | Windows notices list Loyalsoldier geodata CC-BY-SA; Android source/version/attribution must be separately checked |
| AndroidX Security Crypto | avoid assuming legacy helper | APIs deprecated in favor of platform APIs; see [release notes](https://developer.android.com/jetpack/androidx/releases/security) |
| Tor/Orbot | MVP may interoperate with external Orbot SOCKS only | Tor software licenses and Orbot distribution terms differ; no bundled code planned |

## Existing Windows notices

Local `THIRD_PARTY_NOTICES.md` includes Windows-only components (sing-box, Xray, Zapret, WinDivert, OpenVPN, Wintun, geodata, Telegram websocket proxy, BouncyCastle). It cannot be copied as Android BOM: actual Android dependency versions and artifacts differ. Confirm whether the Windows sing-box exception text applies only to the distributed Windows artifact; do not infer Android licensing.

## Release supply-chain checklist

Pin source commit and release signature where available; verify hashes from independent source; record build flags and Go module graph; license scan every transitive dependency/native `.so`; archive notices/SBOM; ensure ABI/16 KB page compliance; malware scanning and provenance; signed release and rollback; define update signing key ownership. Avoid downloading/building binaries in this preparation stage.

## License decision gate

Before distribution decide whether app remains private/personal, source available, and whether integrating GPL/extra-condition sing-box is acceptable. Xray/libXray combination still has separate source and notice obligations. No legal conclusion is represented here; ask counsel for product distribution and trademark/name questions.
