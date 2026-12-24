# NetCat Android — Preparation Partially Complete

**Итог на 4 ноября 2026, Europe/Moscow:** **Partially Complete**. Основной разрешённый предпроектный пакет подготовлен; честный статус частичный, потому что важные решения о Yandex CDN/XHTTP требуют поддержки и полноценного эксперимента, а локальный endpoint Qwen и device-level Android/core интеграция не подтверждены.

## 1. Что исследовано

- Локальная рабочая копия Windows NetCat и публичная страница проекта; обе ревизии указаны отдельно.
- Модели профилей, правил, importer и health monitor локального Windows-кода.
- Android VpnService, TUN, protected sockets, физические сети, always-on/lockdown, per-app policy, foreground service и изменения Android 14–17.
- ABI, 16 KB pages, Android API candidate, One UI/Samsung background limits и Play policy.
- Xray/libXray, sing-box/libbox/SFA, XHTTP modes, лицензии и ограничения гибридного Go процесса.
- Yandex CDN methods/cache/HTTPS origin/IPv4/timeout/cost documentation и несовпадения с XHTTP.
- SOCKS5/HTTP CONNECT/Tor, profile schema, UX, threat model, Qwen workflow, test matrix, phased implementation plan.

## 2. Архитектурные решения

1. Один Android `VpnService` владеет TUN, без root; Xray/libXray — кандидат для MVP с передачей TUN FD и Android protect/dialer callback.
2. Один активный engine на первую версию. sing-box рассматривается позже/изолированно после license и API review.
3. Fail-closed при пользовательском intent ON; скрытый Direct fallback запрещён.
4. NetCat Profile Schema v1 отделяет endpoint, transport, route policy и health; секреты — через encrypted secret refs, не через обычный JSON.
5. Android SDK кандидаты min 26 / target 36 / compile 37 и Compose — provisional, требуют выбора distribution и проверки актуальных rules.
6. Yandex CDN/XHTTP остаётся HOLD / NO-GO для MVP до документального подтверждения и полного payload test.
7. Local Qwen — необязательный генератор черновиков; endpoint неизвестен, probe не выполнялся, secrets запрещены.

## 3. Что подтверждено источниками

- Android `VpnService` предоставляет unprivileged TUN с системным согласием и `protect()` для предотвращения recursion; один активный VPN на пользователя/profile.
- Xray upstream описывает Android TUN fd integration; libXray управляет Xray через Go/mobile API и требует согласования версии с core.
- В просмотренной sing-box transport matrix XHTTP не перечислен.
- Tor SOCKS extensions не поддерживают UDP ASSOCIATE/BIND.
- Yandex CDN docs указывают, что POST и другие write methods требуют согласования; GET с body отклоняется. Источники не гарантируют полноценный долгий двусторонний XHTTP stream.
- Текущая документация Android 17/API37 вводит runtime local-network permission для приложений, target API37+.
- Локальный Windows importer поддерживает несколько formats, но проецирует только subset полей; модель нельзя считать Android-контрактом.

Полный список первичных ссылок находится в тематических документах. Все официальные web sources просмотрены 4 ноября 2026 либо их последнее обновление указано рядом.

## 4. Что требует эксперимента

- TUN FD handoff в libXray и protected physical sockets на Galaxy S23 Ultra.
- Двусторонний произвольный VPN payload, DNS, IPv4+IPv6, reconnect, network transition, battery/background behavior.
- Все native `.so` alignment/arm64/16 KB compatibility.
- XHTTP modes через Yandex edge, custom headers, методы, timeouts, buffering, cache behavior, TLS termination и VLESS Encryption interop.
- Proxy chains; Tor SOCKS behavior и Android local network restrictions.
- Фактический Qwen endpoint/version/context/speed/auth/retention.
- Security leak test при аварийном закрытии и состоянии без Android lockdown.

## 5. Оставшиеся риски

Самый высокий риск — CDN/XHTTP может не поддержать Xray traffic semantics. Далее: native/core lifecycle, DNS/IPv6 leak при смене сети, Samsung background management, GPL/дополнительные условия sing-box и недоказанное roundtrip профилей. Все риски с gate-владельцами перечислены в [RISK_REGISTER.md](RISK_REGISTER.md).

## 6. Что необходимо от владельца проекта

Вопросы с приоритетом и сроком собраны в [OPEN_QUESTIONS.md](OPEN_QUESTIONS.md). Критичны: personal sideload vs Play, minSdk, обязательные протоколы и test Xray endpoint, письменный Yandex support response и разрешение/бюджет до любого облачного изменения, домен/HSHP ownership, Qwen endpoint details, порядок переноса Windows профилей и лицензионная политика.

## 7. Созданные документы

Созданы ровно 23 Markdown-файла в `NetCat-Android-Planning/`: README, vision/requirements/audit, Android/engine research, system/transport/CDN/state, profile/UI/security/LLM/test/dependencies, risk/questions/decisions, roadmap/Astra plan/start prompt and this report. Содержание и перекрёстные ссылки перечислены в [README.md](README.md).

## 8. Этапы, готовые для Astra

После отдельного явного распоряжения начать реализацию и предоставления нужных owner inputs Astra может начать A0 bootstrap. Затем A1 VPN foundation и A2 Xray core идут через отдельные acceptance gates. Независимо можно уточнять schema/UX. A6 строго условный. A9 optional. Детальные карточки — [ASTRA_EXECUTION_PLAN.md](ASTRA_EXECUTION_PLAN.md).

## 9. Что нельзя начинать без дополнительного решения

- Не начинать разработку/создание Android проекта до отдельного распоряжения владельца.
- Не создавать Yandex resource, менять DNS, домен, CDN billing, HTTPS origin или HSHP.
- Не использовать реальные VPN credentials и не передавать их Qwen/сторонним API.
- Не загружать sing-box/Xray в один процесс и не выбирать prerelease core без version/license gate.
- Не заявлять Yandex/XHTTP или Tor/UDP support до end-to-end testing.
- Не выпускать profile export с незашифрованными secret values.
- Не объявлять работу всегда в фоне гарантированной при Samsung battery restrictions.

## Объём фактически выполненных действий

Выполнено только read-only исследование и создание Markdown-планирования. Локальные Windows исходники не менялись; имеющиеся незакоммиченные изменения не тронуты. Не запускались Android SDK/Gradle, сборка/тесты, native toolchains, VPN/system services; не менялись серверы/DNS/Qwen; не создавались облачные ресурсы и не совершались платные действия.

**Финальное заключение:** подготовлен значимый технический пакет с конкретной рекомендуемой архитектурой и планом. Полная техническая реализуемость CDN/XHTTP и интеграция на реальном устройстве остаются непроверенными, поэтому «Preparation Complete» было бы преждевременно.
