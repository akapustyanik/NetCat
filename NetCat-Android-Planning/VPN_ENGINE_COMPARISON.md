# Сравнение VPN-движков

## Краткий выбор

**MVP: Xray-core через libXray как управляемое ядро; Android VpnService остаётся владельцем системного TUN.** Это наилучшее соответствие приоритету XHTTP и прямой передаче TUN FD. Успешный интеграционный запуск и долгий поток ещё не подтверждены приложением NetCat; техническое решение статуса **Likely / экспериментально валидировать**.

**sing-box — кандидат на второй этап.** Не загружать одновременно обе Go codebase в один процесс без явной upstream-поддержки. Если понадобится — отдельный процесс с единым Android VPN owner и документированным IPC/FD lifecycle; это отдельный R&D.

## Xray / libXray

- [Xray-core](https://github.com/XTLS/Xray-core) — MPL-2.0; широкая экосистема VLESS/VMess/Trojan/Shadowsocks и transports, включая XHTTP. На 2026-11-04 stable/pre-release состояние активно меняется: не записывать `main`/pre-release как production dependency. В ходе исследования свежие ветки `26.10.x` были prerelease; фиксировать стабильный согласованный tag только на A2.
- [libXray](https://github.com/XTLS/libXray) — MIT wrapper/API для gomobile интеграции с Xray. README прямо предупреждает о нестабильном API/совместимости с конкретной версией core; отдельные версии core/library обязательно парно фиксировать. Низший Android API в upstream заявлен API 21, но продуктовый min выше.
- Android сам создаёт VpnService/TUN. Xray TUN поддерживает передачу fd через `XRAY_TUN_FD`/`xray.tun.fd`; Xray не заменяет Android consent/service. См. [Xray TUN README](https://github.com/XTLS/Xray-core/blob/main/proxy/tun/README.md), [Xray TUN docs](https://github.com/XTLS/Xray-docs-next/blob/main/docs/en/config/inbounds/tun.md), [libXray README](https://github.com/XTLS/libXray/blob/main/README.md).
- libXray exposes invoke/start/stop and callbacks (dialer protection, DNS lifecycle). Process-wide Go state/DNS and synchronous lifecycle imply serialized startup/stop. `testXray` validates config construction, it is not a live VPN test. Need verify fd ownership/close order, protect callback, cancellation, 16 KB ELF, battery/stream behavior.
- XHTTP modes include `packet-up`, `stream-up`, `stream-one`; fields and behavior depend on pinned Xray version. For Yandex, none can be claimed compatible absent CDN integration proof.

## sing-box / libbox / official Android app

- Current stable candidate in research: sing-box v1.14.4 (23 Oct 2026); v1.15 alpha is prerelease. Official [releases](https://github.com/SagerNet/sing-box/releases).
- sing-box core supports VLESS, VMess, Trojan, Shadowsocks, Hysteria2, TUIC, Naive and rich DNS/routing. Official Android implementation is [sing-box for Android (SFA)](https://github.com/SagerNet/sing-box-for-android) and uses Android VpnService/rootless TUN; reference feature list documents IPv4/IPv6, UID rules and limitations: [Android features](https://github.com/SagerNet/sing-box/blob/testing/docs/clients/android/features.md).
- Upstream V2Ray transport docs list HTTP, WebSocket, QUIC, gRPC, HTTPUpgrade, not XHTTP: [transport docs](https://sing-box.sagernet.org/configuration/shared/v2ray-transport/). Do not assume XHTTP support.
- API `libbox` matches core/app release. App repository is GPL-3.0-or-later with additional name/association condition in its notice; core carries a similar additional clause. Review exact pinned notices and exception before distributing or adapting code. Treat the app as a behavioral reference, not a drop-in permissive SDK.

## Сравнительная матрица

| Критерий | Xray/libXray | sing-box/libbox |
|---|---|---|
| Поддержка XHTTP | Есть в Xray upstream | В текущей официальной transport matrix не найден |
| TUN owner | Android VpnService + FD в core | Android app VpnService + libbox integration |
| Встраивание Android | libXray/gomobile; API нестабилен, версия-пара | Официальная SFA показывает рабочую схему; libbox привязан к версии |
| Routing/DNS | Сильное ядро; Android integration требует собственной реализации | Широкие маршруты/DNS, готовый Android reference |
| Лицензия | core MPL-2.0; libXray MIT | core/app GPL-3.0+ с дополнительными условиями; юридический аудит |
| MVP fit | Выше из-за XHTTP и fd API | Силен как потенциальный второй engine |
| Главный риск | Lifecycle, API/version matching, production TUN proof | Нет XHTTP, copyleft/extra clause, integration coupling |

## Гибрид

`VpnService` создаётся один раз; только активное ядро получает FD. Гибрид не означает, что два ядра одновременно разбирают один TUN. Обе библиотеки написаны на Go; libXray прямо отмечает ограничения комбинирования Go библиотек в одном процессе. Поэтому: один engine в одном app process для MVP; при необходимости второй engine — отдельный process через Android Binder/FD passing, один владелец TUN, строго сериализованный handoff и kill/recovery. **Experimental** и увеличивает риски ABI, памяти, IPC, crash isolation и лицензий. Не делать multi-engine failover в MVP.

## Критерии A2 go/no-go

Зафиксировать парные версии из релизов, лицензии, источник/хеш артефактов и сборочную инструкцию; продемонстрировать protect callback, передачу FD, остановку и повторный запуск, VLESS handshake и payload в обе стороны, DNS/IPv6, 16 KB packaging и отсутствие рекурсии на физическом S23. Если libXray не позволяет надёжно принимать Android socket/network binding — оценить собственный контролируемый bridge, но сначала проверить upstream API и поддержку. Не собирать движок в рамках этой подготовки.
