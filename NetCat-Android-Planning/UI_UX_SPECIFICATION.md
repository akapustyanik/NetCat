# UI/UX спецификация

## Информационная архитектура

Нижняя навигация: **Главная**, **Серверы**, **Маршрутизация**, **Диагностика**. В верхнем/overflow меню: **Транспорты**, **Настройки**, **Импорт/экспорт**. Kotlin + Jetpack Compose — кандидат; приложение остаётся Android-first и использует системную VPN consent/notification. Глобальные системные VPN-настройки открываются понятной системной ссылкой, не копируются в app UI.

## Главный экран

Порядок: большая кнопка Connect/Disconnect; текстовый статус; выбранный профиль и endpoint alias; текущий транспорт/chain; `защита: VPN / ожидает / отсутствует`; реальная задержка с отметкой последнего измерения; входящий/исходящий counters; последнее переключение. При idle не показывать фиктивный latency. При handshake без payload писать «соединение проверяется», не «Защищено».

Состояния: Disconnected, permission required, Starting, Connecting (слой/timeout), Connected, Degraded, Testing fallback, Switching, Recovering, Blocked, Failed, Stopping. Основной цвет дополнен текстом/иконкой, не полагаться только на цвет. Для Fail-closed с включённым Android lockdown показывать, что системный lockdown управляет поведением.

## Серверы

Список профилей с понятными протоколом, engine availability, last checked, favorite, subscription source. Добавление: URI/QR, JSON/file, manual profile, subscription (после A3). Перед сохранением — review screen: распознанный endpoint/transport/security, неподдержанные fields, предупреждения TLS, имя из источника нормализовать. До сохранения импорт не должен запускать профиль/URL.

Редактирование секциями Endpoint, Security, Transport, Proxy chain, DNS, Route policy, Advanced capabilities. Secrets вводить в masked fields; copy/reveal требует явного действия и очищать clipboard по возможности. «Проверить» запускает слоистую диагностику, не меняет default profile.

## Маршрутизация

Глобальная политика: весь трафик через VPN / правила / per-app allowlist / per-app exclude. Для каждого app показывать смысл: «включён в VPN» и риск bypass. Rules editor: domain / exact domain / CIDR / app; выбор VPN/Direct/Block; priority/reorder; conflict preview. Явно указывать отсутствие Windows process/EXE semantics, геобазы и engine-specific возможности. При Android per-app list change предупредить о reconnect/перестроении VPN.

## Транспорты

Показывать цепочку карточками с reorder, endpoint/proxy, `TCP/UDP capability`, DNS location и auth state. Недоступный protocol помечен unsupported, экспериментальный — Experimental с короткой причиной и отдельным enable. Yandex CDN section disabled пока нет одобренного feasibility gate. Tor описывает требования к Orbot SOCKS mode и конфликт с Orbot VPN mode.

## Диагностика

Список событий с UTC/local display, слой, наблюдение, время, смена сети. Фильтры connection/proxy/DNS/system. Экспорт: preview; категории редактирования (profile identifiers, IP/domain, headers, device); по умолчанию sanitize secrets, URI, keys; пользователь подтверждает exact file share. Локальные журналы ограничены размером/сроком.

## Настройки

Always-on (инструкция открыть Settings), lockdown, autostart (только если платформа позволяет), background battery guidance for Samsung, routing fail policy, probe frequency presets, export encryption, diagnostics retention, update channel, privacy, language/theme. Никакого API для скрытого отключения battery restrictions.

## Навигационные сценарии

1. **Первое подключение:** Welcome → disclosure → выбрать/импортировать profile → preview → Android VPN permission → Connecting → layered payload → Connected.
2. **Потеря сети:** notification сохраняется → Recovering с сохранённым intent → выбранная цепь переподключается → сообщение с наблюдением.
3. **Импорт не полностью совместим:** preview показывает supported/skipped/error per field → пользователь выбирает Cancel или Save safe subset → профиль не автозапускается.
4. **Нет разрешения:** rationale с причиной VPN/локальной сети (если target API37 и действительно нужен LAN) → системный prompt → denied state, без бесконечного prompt.
5. **Смена транспорта:** показать текущий и кандидат, статус проверки, риск краткого перерыва, событие в истории; нельзя скрыто включать Direct.

## Базовые компоненты

ConnectionStatusCard, Consent/Permission banner, Profile list row, Route rule editor, Chain builder, Layered diagnostics timeline, Secret input, Import preview, Confirmation sheet, State snackbar/notification. Compose BOM на дату исследования stable candidate `2026.09.00`, сверить в A0: [официальная настройка](https://developer.android.com/develop/ui/compose/setup-compose-dependencies-and-compiler).
