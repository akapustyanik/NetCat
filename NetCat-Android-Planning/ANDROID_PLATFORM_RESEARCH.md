# Исследование Android VPN-платформы

**Срез:** 2026-11-04. Перед реализацией перепроверить страницы и версии SDK.

## VpnService и жизненный цикл

**Verified.** `VpnService` создаёт TUN интерфейс через `VpnService.Builder.establish()`. До запуска нужно получить системное согласие через `VpnService.prepare()`, назначить VPN socket protection до подключения к серверу, настроить адреса/маршруты/DNS и вызвать `establish()`. Использовать [`protect()`](https://developer.android.com/reference/android/net/VpnService) для tunnel socket, иначе он попадёт обратно в виртуальный интерфейс и создаст рекурсию. Вызов может быть для fd/socket; успешный protect не доказывает доступность физической сети. Android разрешает одну активную VPN на пользователя/profile; другая VPN может закрыть TUN и вызвать `onRevoke()`. Источники: [Android VPN guide](https://developer.android.com/develop/connectivity/vpn), [VpnService reference](https://developer.android.com/reference/android/net/VpnService), доступ 2026-11-04.

Сервис должен иметь foreground notification во время активной VPN-сессии. Единственный компонент-владелец принимает команды Start/Stop и управляет поколениям сессии; все поздние callbacks после отмены игнорируются. При `onRevoke()`, ошибке `establish()`, process death и смене network закрыть FD/engine, отразить состояние, соблюдать системную политику always-on. Не объявлять внутренний автоматический рестарт гарантией после принудительного force-stop или OEM kill.

### Предлагаемый порядок

1. Проверить `prepare()` и получить пользовательское разрешение.
2. Создать foreground service для подключения согласно целевой версии Android.
3. Создать `Network`-aware core dialer; все соединения к VPN endpoint открывать по выбранной физической сети.
4. Вызвать защиту сокета/FD до handshake; не привязывать весь процесс глобально.
5. Настроить TUN `Builder` адресами, DNS и маршрутами, исключениями приложений.
6. Передать TUN FD engine и подтвердить фактическую готовность core.
7. Начать payload probes, только затем отображать «данные проходят».
8. На остановке прекратить приём новых соединений, закрыть TUN/engine и проверить совпадение session generation.

## Физическая сеть и переходы Wi-Fi/cellular

Использовать `ConnectivityManager.registerDefaultNetworkCallback` и callbacks конкретного `Network`. Изменение default network — сигнал подготовить новое защищённое соединение и согласованно заменить старое. `Network.bindSocket()`/network-specific socket factory нужны для закрепления соединения к определённой физической сети, а не `bindProcessToNetwork()` для глобального процесса. Наличие интерфейса не означает доступность DNS или endpoint. Не разрешать DNS endpoint через туннель, который зависит от того же endpoint.

Пробы сети разделить на: default network available; DNS resolution; физический TCP/TLS; core auth; тестовый payload внутри TUN; независимая проверка DNS/IP leaks. Причины формулировать как наблюдаемые слои, а не как точное определение DPI.

## Always-on, lockdown и маршруты приложений

Always-on доступен начиная с API 24; пользователь/администратор включает его системными настройками. Lockdown может блокировать трафик, когда VPN не поднят. Не обещать, что приложение может само снять эти опции. Per-app allowlist/disallowlist задаётся до `establish()` и требует пересоздания VPN при изменении. Android позволяет одному VPN-сервису приложить такую политику; UID/application package mapping нужно проверять на приложении и профиле Android. Исключение приложения из VPN является прямым выходом, поэтому UI требует явного подтверждения и показывает риск.

## Foreground service и Android 14–17

- **API 34 / Android 14:** FGS type обязателен для target 34+. VPN может применять `systemExempted`, если приложение действительно настроено пользователем как VPN в Settings; неправильное условие может дать исключение. На Google Play отдельно декларировать FGS use case. Проверить свежие правила по [FGS types](https://developer.android.com/about/versions/14/changes/fgs-types-required).
- **API 35 / Android 15:** для некоторых типов действуют ограничения запуска из `BOOT_COMPLETED` и лимиты background service; на запуск из фона полагаться нельзя. Документация: [Android 15 changes](https://developer.android.com/about/versions/15/behavior-changes-15), [FGS restrictions](https://developer.android.com/develop/background-work/services/fgs/restrictions-bg-start).
- **API 36 / Android 16:** дополнительные ограничения фоновых задач/FGS и новые Play target требования. Документация меняется; повторная проверка обязательна при A0.
- **API 37 / Android 17:** новые приложения Play должны учитывать минимум API 36 по текущей [target SDK policy](https://developer.android.com/google/play/requirements/target-sdk). Если приложение target API 37, доступ к локальной сети защищён runtime `ACCESS_LOCAL_NETWORK`; LAN-контакты к локальному SOCKS/LLM/endpoint могут попросить разрешение. Это не blanket-разрешение для интернет-соединений; тестировать loopback и LAN раздельно. Источники: [local network permission](https://developer.android.com/privacy-and-security/local-network-permission), [Android 17 behavior changes](https://developer.android.com/about/versions/17/behavior-changes-17).

**Предварительная настройка SDK:** minSdk 26 как продуктовый компромисс для личной поддержки/покрытия устройств; Xray library потенциально поддерживает ниже, это не диктует продуктовый min. target 36 для текущей Play baseline; compile 37 для проверки Android 17. Если sideload-only, владелец должен подтвердить target policy. Не считать выбранные значения окончательными.

## Android 15+ 16 KB pages и ABI

Android 15+ устройства могут использовать 16 KB pages. Любая транзитивная `.so`, включая gomobile/Go engine и JNI, должна иметь корректные ELF alignment и packaging. Google Play требует поддержку 16 KB для новых/обновлённых приложений, нацеленных на новые API; актуальный срок для некоторых обновлений указывает 1 февраля 2027. Проверить [page-size guide](https://developer.android.com/guide/practices/page-sizes) на A2/A10, тестировать 16 KB emulator/device. NDK r28 нацелен на 16 KB по умолчанию; AGP версии и zip alignment нужно сверять по странице.

Для S23 Ultra основной ABI `arm64-v8a`; `x86_64` полезен для CI/emulator, но все артефакты core должны быть доступны и закреплены по checksum. Android 64-bit policy: [Google Play 64-bit requirement](https://developer.android.com/google/play/requirements/64-bit). `armeabi-v7a` — только если продукт это отдельно требует.

## DNS, IPv4/IPv6 и утечки

Маршруты TUN и DNS resolver должны быть согласованы. MVP либо маршрутизирует IPv4+IPv6 и проверяет оба семейства, либо сознательно блокирует неподдерживаемый IPv6; не оставлять системный IPv6 вне VPN случайно. На переходе сети очищать кэш/связи с network-aware DNS и избегать fallback resolver через прямой сетьевой стек приложения. Тестировать DNS over UDP/TCP и доменное имя самого endpoint на физической сети.

## Samsung One UI

Samsung позволяет переводить приложения в sleeping/deep sleeping; фоновые активности могут быть ограничены. Можно объяснить пользователю действие в настройках батареи и предложить вручную проверить Never sleeping apps. Не пытаться скрыто обходить ограничения/запрашивать постоянное исключение. Источники: [Samsung app management](https://developer.samsung.com/mobile/app-management.html), [Samsung support](https://www.samsung.com/us/support/answer/ANS10003442/). Проверить конкретную прошивку S23 Ultra; список меню зависит от версии One UI/региона.

## Распространение и Compose

Google Play VPN policy требует, чтобы VPN был core functionality, раскрытия и согласия для сбора/передачи чувствительных данных, encryption device-to-tunnel, и декларации в Play Console: [VPN service policy](https://support.google.com/googleplay/android-developer/answer/12564964). Текущий путь UI — Kotlin + Jetpack Compose; версии BOM фиксировать в A0 с [официальной настройкой Compose](https://developer.android.com/develop/ui/compose/setup-compose-dependencies-and-compiler). На дату исследования Compose BOM stable указана 2026.09.00; повторно сверить перед фиксацией.

## Неподтверждённое

Фактическое поведение Xray protect callback + TUN на S23, One UI lifecycle, 16 KB совместимость собранных `.so`, исключения systemExempted при конкретном target/API, проброс IPv6/DNS, локальные loopback/LAN исключения Android 17 — только физический/эмуляторный интеграционный тест Astra подтвердит.
