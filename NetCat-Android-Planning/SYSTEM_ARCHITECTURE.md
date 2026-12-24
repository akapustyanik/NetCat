# Системная архитектура

## Контекст и владельцы

```mermaid
flowchart LR
  UI[Compose UI] --> VM[Connection Coordinator]
  VM --> SM[Session State Machine]
  VM --> PS[Profile Repository]
  PS --> SS[Encrypted Secret Store]
  SM --> TP[Transport Planner]
  SM --> VPN[Android VpnService: единственный TUN owner]
  VPN --> IPFD[TUN FD]
  TP --> DIAL[Physical Network Dialer]
  DIAL -->|protected sockets| CORE[Xray/libXray process]
  IPFD --> CORE
  CORE --> HOP[Optional SOCKS / HTTP CONNECT / relay]
  HOP --> ENDPOINT[VPN endpoint]
  SM --> HEALTH[Layered Health Probes]
  HEALTH --> LOG[Redacted Event Journal]
  PS --> IMPORT[Import / Export Validator]
  IMPORT --> PS
```

**Правило владения:** Android VpnService устанавливает и снимает системный TUN; Connection Coordinator сериализует команды; ровно один VPN engine получает fd; Transport Planner выбирает путь до endpoint; core обрабатывает пакеты. UI и probes не управляют service напрямую.

## Границы модулей

1. **Presentation (Compose):** отображение состояния, сбор решения пользователя; не хранит секреты в UI state/логах.
2. **Profile domain/repository:** версия схемы, валидация, миграция, импорт preview, secret refs.
3. **Connection coordinator:** single-owner command queue, session generation/cancellation, идемпотентный Start/Stop.
4. **Android VPN adapter:** prepare consent, foreground notification, Builder routes/DNS, per-app policy, `protect()`, `onRevoke()`.
5. **Engine adapter:** согласованная версия libXray, конфигурация из валидированной модели, FD handoff, protect/dialer callback, lifecycle.
6. **Transport planner:** chain graph и capability checks. Транспорт только соединяет endpoint; не становится VPN policy.
7. **Network observer:** default `Network`, callbacks, DNS/path probes; отдельные сокеты для выбранной физической сети.
8. **Recovery and diagnostics:** временные решения, причины как evidence, redacted bounded journal.

## Поток установления сессии

`User ON → consent → FGS → observe physical Network → protect/connect endpoint → configure core → establish Android TUN → pass fd → core ready → payload test → Connected`. У конкретной реализации порядок engine initialization vs `establish()` должен предотвращать окна незашищённого трафика: установить полный fail-closed route до открытия пользовательского доступа и убрать TUN только после остановки выдачи пакетов. Зафиксировать и проверить на A1/A2.

## Поток смены сети

```mermaid
sequenceDiagram
  participant CM as ConnectivityManager
  participant C as Coordinator
  participant E as Engine
  participant V as VpnService
  CM->>C: default Network changed
  C->>C: increment session generation; retain ON intent
  C->>E: stop probes / prepare protected dial on new Network
  E-->>C: new path ready or error
  C->>V: update/re-establish TUN if required
  C->>E: serialized FD/path handoff
  E-->>C: core ready
  C->>C: verify payload; commit only if generation current
```

Переход без второго одновременного TUN; старая сессия может оставаться до безопасной точки handoff. Если новая сеть отказала, оставить fail-closed и перейти в Recovering. Не переключать endpoint dial к DNS через действующий VPN.

## Fail-closed

Политика задаётся пользователем: VPN-required/lockdown либо приложение должно никогда не посылать трафик через альтернативный прямой путь. Android lockdown может системно блокировать, а не приложение; внутренний app VPN не должен выдавать fallback Direct за recovery. Только явно определённые исключения (например, package routing direct) создаются до поднятия TUN и видимы пользователю.

## Журналы и наблюдаемость

События: `intent`, `vpn_permission`, `physical_network`, `engine_start`, `fd_established`, `probe_layer`, `path_switch`, `onRevoke`, `stop`. Каждое несёт UTC timestamp, session generation, layer, outcome, duration bucket, certainty, очищенный error class. Запрещено журналировать полный profile URI, UUID/пароль/private key, HTTP headers/payload. Ограничить размер и срок хранения; экспорт только после preview.

## Точки отказа

Consent revoked; foreground service refused; no physical network; DNS endpoint fail; protected socket fails; libXray API/version mismatch; TUN FD invalid/stale; `establish()` null/revoked; IPv6 omitted; proxy auth failure; engine process crash; duplicate callback races; OEM kills service; bad profile import. Для каждого событие сохраняет user ON intent и переходит к state machine, не к Direct.

## Ключевые решения и ограничения

- Kotlin + Compose (candidate), native Xray engine wrapped by libXray.
- Один VpnService owner + один активный core; не делать framework-agnostic engine abstraction шире реально нужного MVP.
- Хранение: Room/serialized repository не фиксировать до A0; секретный vault использовать Android Keystore envelope encryption.
- Резервные соединения запускаются последовательно с generation fencing; simultaneous multi-hop fallback не MVP.
- Android SDK параметры provisional см. [ANDROID_PLATFORM_RESEARCH.md](ANDROID_PLATFORM_RESEARCH.md).
