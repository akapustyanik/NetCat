# Аудит портовой подсистемы NetCat — findings

Дата: 2026-12-18. Режим: read-only (кроме этого файла). Метод: статический анализ current
working tree + IL-инспекция инцидентного бинаря (carve из single-file exe) + host-пробы
(`netsh ... show`, `Get-NetTCPConnection/UDPEndpoint`, `Get-CimInstance`). Сборку репо не
запускал. Номера строк — current working tree (uncommitted, ~457 строк `git status`); при
drift сверять по цитируемым символам.

## 0. Вердикт в одну строку

Оба проявления инцидента 2026-12-17 — одно состояние хоста (резервации/исключения внутри
динамического диапазона) плюс слепота NetCat к ней: ownership-проверки читают только таблицы
сокетов и не видят `excludedportrange`/HNS-резервации, поэтому «свободный, но запрещённый» порт
не реаллоцируется. Дополнительная находка: в инцидентном бинаре (05.11.2026) аллокатор
внутренних портов не случайный, а `bind(:0)` — то есть подпись «пары X/X+1» в логе это не
детерминизм кода, а курсор OS-picker'а.

---

## 1. Верификация claims хэндофф-отчёта

### 1.1 §2.1 ownership-vs-bindability gap — CONFIRMED

- `RouterService.cs:553-554` — решение о реаллокации принимается по владельцу сокета, а не по
  возможности бинда:
  `var owner = LocalListener.Owner(localPort);` →
  `if (reserved.Contains(localPort) || owner != 0 && (!core.Running || owner != core.Id))`.
  Порт без владельца (`owner == 0`) не реаллоцируется, даже если бинд в него запрещён.
- `LocalListener.cs:94-95` — `Owner(int port)` = `GetExtendedTcpTable(..., tableClass: 3, ...)`;
  `:132-155` — при отсутствии строки `return 0` (`:155`). `UdpOwner` `:12-25` /
  `EndpointOwner` `:99-130` / `ConnectedOwner` `:10` — все table-based. DllImport
  `iphlpapi.dll` — `:161-162`.
- Слепота к исключениям: в `src\` нет ни одного обращения к таблице исключений портов
  (`excludedportrange`, `MIB_TCP_TABLE_OWNER_MODULE`-аналоги исключений, реестр
  `ReservedPorts`). **nothing found** — механизм, знающий про `excludedportrange`, в коде
  отсутствует.
- `SingBoxConfig.cs:265` — mixed-inbound main-ядра одношотный:
  `["listen_port"] = port ?? s.SocksPort`, без собственного ретрая. Ретрай живёт выше, в
  `RouterService` (`RetryAsync`, `PortStartup.cs:179-189`, 3 попытки × 100 мс).
- Дефолты портов: `Models.cs:172-173` `SocksPort = 10808`; `:160-161` `TelegramSocksPort = 1080`;
  `:162-163` `TelegramWsPort = 1443`; `:220` `DnsPort = 53`.

Следствие (подтверждено кодом, не только логом): если 10808 попадает в резервацию/исключение
хоста, `Owner(10808) == 0` → ветка реаллокации не берётся → sing-box биндит один раз →
FATAL → цикл Degraded без прогресса. Это ровно то, что видно в `diagnostic.log`.

### 1.2 §2.2 «100 попыток (заняты: 0; запрещены: 100)» — CONFIRMED, но это другой путь

- Единственный продюсер сообщения — `PortStartup.cs:166` (`BindTcpUdpCore`), счётчики
  `occupied`/`denied` — `:142`, `:163`. В current tree сообщение достижим только из
  `BindTcpUdpCore` (`BindTcpUdp` `:134-136` — обёртка).
- Этот путь — не путь 10808. 10808 идёт через `SingBoxConfig.cs:265` (single-shot бинд ядром),
  его отказ формулируется иначе (`WaitPortAsync`, `RouterService.cs:984-1008`, FATAL-строка
  sing-box с «forbidden» → `IsCollision` `PortStartup.cs:174-178` → `PortCollisionException`).
- В инцидентном логе два разных сообщения чередуются в одном Degraded-цикле — это ожидаемо:
  два независимых аллокатора падают по-разному на одном и том же состоянии хоста.

### 1.3 §2.3 пары X/X+1 (INTERNAL_PORT_REALLOCATE) — CONFIRMED, механизм установлен

Наблюдение (прошлая сессия): все ~60 строк `INTERNAL_PORT_REALLOCATE` — consecutive-пары,
значения в [11943, 48909] ⊂ [10000, 49151] (диапазон хоста на момент инцидента). После
восстановления: `direct=64452 vpn=64453` ⊂ [49152, 65535] (дефолтный диапазон).

Current tree не объясняет эту подпись: `FreeTcpUdpPort` (`OpenVpnService.cs:600-605`) зовёт
`PortStartup.BindTcpUdp()` без аргумента, а тот подставляет случайный порт
`GetInt32(49152, 65536)` (`PortStartup.cs:135`, `:149`). Случайные порты не обязаны быть
соседними.

Инцидентный бинарь (`artifacts\NetCat-GlobalTor-20261105-final\NetCat.exe`, mtime
05.11.2026 21:35:12, `version=1.0.6-tor.6` из `metadata\installed.json`, процесс PID 13444)
объясняет. Carve встроенных managed-DLL + IL-инспекция:

- `OpenVpnService.FreeTcpUdpPort` (Nov5): `ldnull` → `call BindTcpUdp` — то есть
  **`BindTcpUdp(null)`**; ноль появляется ниже, в Core.
- `PortStartup.BindTcpUdpCore` (Nov5): на пути `choosePort == null` стоит `ldc.i4.0`
  (`brtrue.s` перепрыгивает его) — кандидат = 0, то есть `bind(:0)`. `CONST 49152` /
  `CONST 65536` — **не найдены**, вызовов `GetInt32` в теле нет; есть `CONST 100`
  (число попыток).
- `OpenVpnService.FreePort` (Nov5): `IPAddress.Loopback` + `ldc.i4.0` + `TcpListener::.ctor` +
  `Start` + `get_LocalEndpoint` + `get_Port` + `Stop` — одиночный `bind(:0)`, без цикла и без
  `GetInt32`. `CONST 50` не найден.

Итог: в Nov5 «выбрать свободный порт» = «попросить OS выбрать» (`bind(:0)`). OS-picker
идёт курсором по диапазону хоста и на каждом успешном бинде сдвигается на +1 → отсюда
consecutive-пары `X/X+1`, следующие за динамическим диапазоном хоста (до: [10000,49151];
после: [49152,65535]). В current tree этот путь переведён на явный random-выбор
`GetInt32(49152, 65536)` (`PortStartup.cs:135`, `:149`; `OpenVpnService.cs:585`), то есть
подпись X/X+1 должна исчезнуть — но цитирую обе версии, не сглаживая: **в инцидентном
бинаре работал picker, в current tree — random**.

**Поведенческое подтверждение (сильнее IL):** carved Nov5-DLL загружена и выполнена в
инспекторе на текущем хосте (default range 49152/16384, чистые exclusions):

- `OpenVpnService.FreeTcpUdpPort()` ×6 → **65051, 65052, 65053, 65054, 65055, 65056** —
  ровно consecutive +1 на вызов: подпись OS-picker'а (UDP-курсор).
- `OpenVpnService.FreePort()` ×6 → **50742..50747** — тоже consecutive +1 (отдельный
  TCP-курсор; «TCP and UDP have independent allocation/exclusion tables» — комментарий
  current `PortStartup.cs:130-131` подтверждается поведением Nov5).
- Это тот же механизм, что дал в логе инцидента 11943/11944…48909 (тогда курсор жил в
  диапазоне хоста [10000,49151]) и 64452/64453 при восстановлении 23:44.

Проверка присутствия типов в Nov5-DLL (carve): `BindTcpUdpCore`, `PlanReturnPorts`,
`CommitReturnPorts`, `ReallocateReturnPorts`, `SocketResourceExhaustedException`,
`PortCollisionException`, `OpenVpnGatewayLease`, `GuardedVpnGateway`, `GuardedDirectGateway`,
`FrontProxyRuntime`, `TorService`, `ManagedTorGateway`, `TcpListenerRecovery` — присутствуют.
`BulkRelay`, `DiscordVoiceNudger`, `SocketOwnerInventory` — отсутствуют (согласуется с
untracked-статусом в current tree). `PortStartup.BindTcp`, `BindLoopbackUdp`,
`ConnectLoopbackAsync` в Nov5 — **NOT PRESENT** (добавлены позже).

### 1.4 §5e «в этом диапозоне портов недавно был передён discord udp» — PARTIALLY CONFIRMED

- `SingBoxConfig.cs:223` — правило `process_name = Discord*` + `network = udp` +
  `port_range = ["19294:19344", "50000:50100"]` → `discordTarget`. Введено коммитом `c6673dc`
  (2026-09-21, Release 1.0.0-beta); `git blame -L 223,223` подтверждает; в HEAD и working tree
  идентично, uncommitted-discord-изменений нет.
- `ZapretArguments.cs:61`, `:66` — тот же диапазон продублирован в NFQUEUE-аргументы:
  `--wf-udp-out=443,19294-19344,50000-50100` / `--wf-udp=...` (также `c6673dc`).
- «Недавно» — верно только в host-смысле: administered-исключения `50000-50059` (TCP и UDP)
  появились в active store после рестарта 2026-12-17 (persistent store пуст). В коде диапазон
  живёт с сентября. Расхождение цитирую как есть: **код — с 21.09.2026, host-исключения —
  не ранее 17.12.2026**.

### 1.5 Коррекции предыдущих версий отчёта (по утверждённым решениям сессии)

- (а) Счётчики в сообщении `BindTcpUdpCore` и `PlanReturnPorts`/`CommitReturnPorts` существовали
  уже 05.11 (строки есть в carved exe/DLL), а не «только в uncommitted-дереве 12-13».
- (б) T26 C1 (12-13) — это fallback `bind(:0)` single-shot → bounded ×10
  (`PortStartup.cs:92-102`, `SocketStartup.cs:47-57`), а не «picker→random» основной пробы;
  random-сэмплинг `BindTcpUdp` живёт с `5fcabf0` (09-28).
- (в) `DiscordVoiceNudger` не двигает udp-сокеты, а kill-ит процесс Discord с макс. числом
  UDP-сокетов (тай-брейк — самый молодой). H2 «переназначает сокеты» — исправлено: косвенно.
- (г) `OpenVpnService.FreePort`/`FreeTcpUdpPort` лежат в `src\NetCat.Network\`, а не
  `src\NetCat.OpenVpn\` (опечатка хэндофф-отчёта).

---

## 2. Инвентаризация портов

> **Обновлено после phase 3 (2026-12-18):** карта соответствует текущему коду (acceptance 3);
> изменения phase 3 помечены «phase 3». Новый дом аллокаторов — `PortAllocator.cs`
> (exclusive-bind probe + candidates + staged + picker fallback); Discord-диапазон [50000,50100]
> избегается В КОДЕ (`PortAllocator.AvoidedRanges`), ручные host-исключения не нужны.

### 2.1 Фиксированные (из настроек/кода)

| Порт | Что | Источник | Примечание |
|---|---|---|---|
| 10808 | SOCKS/mixed inbound main-ядра | `Models.cs:172-173`, `SingBoxConfig.cs:265` | single-shot бинд ядром; probe-first решение `RouterService.cs:563-582` (seam `BindableProbe` :392 + keepCurrent CALL C3) — phase 3 |
| 1080 | Telegram SOCKS (внешний) | `Models.cs:160-161`, `SingBoxConfig.cs:75` | outbound, не listen |
| 1443 | Telegram WS proxy listen | `Models.cs:162-163`, `TelegramService.cs:57-59` | `LocalListener.Owner` + probe-preflight (:59 — ясная ошибка, БЕЗ реаллокации, CALL C7) + `WaitPortAsync`; seam `BindableProbe` :42 — phase 3 |
| 53 | DNS OpenVPN link | `Models.cs:220`, `OpenVpnSidecar.cs:134` | |
| 9050 | FrontProxy (Tor) порт по умолчанию | `FrontProxySettings.cs:16` | `DialPort = IsBuiltInTor ? RuntimePort : Port` (`:27`) |
| 49152 | RuntimePort для syntax-check встроенного Tor | `RouterService.cs:853` | только валидация, не рантайм-бинд |
| 443 | `Profile.Port` (удалённый сервер) | `Models.cs:49` | не локальный listen |

Валидация: `SettingsValidation.cs:23` (1..65535 для `SocksPort`/`TelegramSocksPort`/`TelegramWsPort`),
`:25` (Telegram SOCKS ≠ вход NetCat), `:36` → `FrontProxySettings.Validate` (`FrontProxySettings.cs:44`,
`:56` — loopback-front ≠ локальный SOCKS).

### 2.2 Динамические аллокаторы (current tree)

| Аллокатор | Стратегия | Попытки | Fallback | Вызовы |
|---|---|---|---|---|
| `PortAllocator` (НОВЫЙ, phase 3) | `IsBindableTcp` — exclusive-bind probe (ground truth, fail-open C9, без кэша); `NextCandidate` — bounded reject-resample вне [50000,50100]; `BindTcpUdpStaged` — tiers random-high(100)→OS-picker(100)→wide(300); `BindTcpPickerFallback` ×10 | — | terminal `PortCollisionException` с tier-диагностикой | `RouterService.cs:392`, `TelegramService.cs:42/:59`, `TorService.cs:66/:71/:302`, `PortStartup.cs:30/:44/:57/:83/:140/:154`, `OpenVpnService.cs:585/:602`, `CorporateDnsGuard.cs:122`, `OpenVpnGatewayLease.cs:39`, `SocketStartup.cs:32` |
| `PortStartup.BindTcp` (`:23-45`) | `NextCandidate` — random 49152-65535 минус [50000,50100] (`:30`) | 50 | `BindTcpPickerFallback` ×10 picker-retry (`:44`) — phase 3 (R3; C5-асимметрия: wide-tier для TCP-only нет) | `GuardedDirectGateway.cs:23`, `GuardedVpnGateway.cs:15`, `BulkRelay.cs:35`, `ManagedTorGateway.cs:30`, `OpenVpnDestinationGateway.cs:19` |
| `PortStartup.BindTcpUdpCore` (`:143-173`) | `choosePort` или `NextCandidate` null-ветка (`:154`) — phase 3; raw-семантика pinned (Candidate21AllocatorTests) | 100 | нет; `PortCollisionException` со счётчиками | через `BindTcpUdp` (`:139-141`); `PortAllocator.BindTcpUdpStagedCore` (tier-обёртка) |
| `BindTcpUdp` | `NextCandidate` default (`:140`) | 100 | нет | raw — тесты/явные кандидаты; production-вызовы → `BindTcpUdpStaged` (phase 3): `CorporateDnsGuard.cs:122`, `OpenVpnGatewayLease.cs:39`, `OpenVpnService.cs:602` |
| `BindLoopbackUdp` (`:76-102`) | `NextCandidate` (`:83`) — phase 3 | 50 | `FallbackCore` ×10 `bind(:0)` (`:105-130`) | `GuardedDirectGateway.cs:281`, `BulkRelay.cs:230`, `GuardedVpnGateway.cs:104`, `OpenVpnDestinationGateway.cs:177` |
| `ConnectLoopbackAsync` (`:47-74`) | `bind(:0)` на attempt 0, `NextCandidate` с attempt>0 (`:57`) — phase 3 | 30 | бросает `AccessDenied` | `OpenVpnGatewayLease.cs:88`, `BulkRelay.cs:137`, `GuardedVpnGateway.cs:52`, `ManagedTorGateway.cs:76`, `TorControlClient.cs:31`, `RouterService.cs:816` |
| `SocketStartup.CreateLoopbackUdp` (`:25-55`) | `bind(:0)` на attempt 0, `NextCandidate` на попытках 1-49 (`:32`) — phase 3 | 50 | `FallbackCore` ×10 (`:57-82`) | `OpenVpnGatewayLease.cs:122` |
| `Distinct` (`:174-178`) | `allocate()` + фильтр исключений | 8 | `PortCollisionException` | `CorporateDnsGuard.cs:45-46`, `RouterService.cs:229`, `:495`, `:576`, `:582`, `:584-585`, `:747-748`, `OpenVpnSidecar.cs:63`, `:231`, `:239`, `TorService.cs:302` (через `SocksPortNeedsReallocation` :71) |
| `RetryAsync` (`:179-189`) | retry вокруг блока | 3 (100 мс) | — | `RouterService.cs:479`, `TelegramService.cs:67`, `OpenVpnSidecar.cs:237` |
| `OpenVpnService.FreePort` (`:578-598`) | `NextCandidate` (`:585`) — phase 3 | 50 | `FreeTcpUdpPort()` | `RouterService.cs:385` (`AllocatePort`), `OpenVpnService.cs:90` (`AllocateManagementPort`), `TorService.cs:302`, `ZapretService.cs:458` |
| `OpenVpnService.FreeTcpUdpPort` (`:600-605`) | `BindTcpUdpStaged()` probe → **RELEASE** (`:602`) — phase 3 | tiers внутри (100/100/300) | terminal `PortCollisionException` с tier-диагностикой | `RouterService.cs:386-387` (`AllocateTcpUdpPort`, `AllocateInternalPort`), `OpenVpnSidecar.cs:18`, `CorporateDnsGuard.cs:128` |
| `NetworkResourcePressure` (`:97`, `:118`, `:146`) | `bind(:0)` + random | — | — | диагностика давления |
| `OpenVpnDestinationDns` (`:20-26`) | random, fallback `bind(:0)` | — | есть | DNS-пробы |
| `FrontProxyProbe` (`:57`, `:63`) | `bind(:0)` на physical address | — | — | проба front-proxy |
| `SystemTrafficProbe` (`:35`), `SystemTunnelHealth` (`:34`) | `bind(:0)` | — | — | health-пробы |

Ключевая структурная заметка: `FreeTcpUdpPort` — это **probe, а не lease** (прямой текст в
`RouterService.cs:483-484`: «A free-port probe is not a lease»). Между пробой и фактическим
биндом ядром окно гонки; текущий код это признаёт и реаллоцирует через
`PlanReturnPorts`/`CommitReturnPorts` (`CorporateDnsGuard.cs:40-57`) только при инвалидации.

### 2.3 Инцидентный бинарь (05.11.2026) — отличия

- `FreePort` — одиночный `bind(:0)`, без 50 попыток, без random (IL-доказательство, §1.3).
- `FreeTcpUdpPort` — `BindTcpUdp(null)`; в `BindTcpUdpCore` null-кандидат = 0, констант
  49152/65536 в теле нет.
- Нет `BindTcp`, `BindLoopbackUdp`, `ConnectLoopbackAsync` (появились позже).
- Есть `BindTcpUdpCore` со счётчиками и `PlanReturnPorts`/`CommitReturnPorts`/`ReallocateReturnPorts`.

---

## 3. Collision-риски и «nothing found»

1. **Blind spot исключений (root cause класса инцидента).** Нет кода, читающего
   `excludedportrange`. **nothing found** в `src\`. Следствие: порт, зарезервированный HNS/WinNAT
   или добавленный в exclusions, выглядит для NetCat свободным (`Owner == 0`) и не реаллоцируется.
2. **TOCTOU probe→bind.** `FreeTcpUdpPort` отпускает порт сразу после пробы
   (`OpenVpnService.cs:600-605`); между пробой и биндом ядром порт может занять кто угодно.
3. **Пересечение random-аллокатора с discord-диапазоном.** Все random-аллокаторы работают в
   [49152, 65535]; discord-правило покрывает [50000, 50100] (`SingBoxConfig.cs:223`).
   Аллокации NetCat могут пересесть на 50000-50100, если host-исключения утеряны.
   Текущая host-таблица исключает только 50000-**50059**, т.е. 50060-50100 **не защищены** —
   и probe это подтверждает: `UDP 50081` держит sing-box (PID 21568), что внутри discord-диапазона.
4. **Одиночный `bind(:0)` fallback в `BindTcp` (`:40-42`).** В отличие от `BindLoopbackUdp`
   (bounded ×10, T26 C1), TCP-fallback остался single-shot — курсор picker'а может сидеть в
   HNS-чанке (WSAEACCES bursts). Асимметрия обработана только для UDP.
5. **`Distinct` с 8 попытками** (`:169-173`) при плотном диапазоне может исчерпаться; бросает
   `PortCollisionException` без счётчиков — в логе не видно, сколько исключений конкурировало.
6. **Диапазон валидации `RuntimePort=49152`** (`RouterService.cs:853`) — ровно начало дефолтного
   динамического диапазона хоста; при syntax-check встроенного Tor это потенциальный конфликт с
   OS-picker'ом (низкий риск: check-only, без рантайм-бинда).
7. **Нет реестра lease'ов internal-портов** (T26 C4 — SKIP в FIX-LOG). Реаллокация есть,
   резолрации «кто держит X» — нет.

---

## 4. Таймлайн проявлений инцидента 2026-12-17 (по `diagnostic.log`)

Лог живой; date-tracking восстанавливался по sing-box-строкам (у NetCat-строк только time).

- **23:16:05** — PC REBOOTED.
- **23:16:39** — старт NetCat PID 13444 (exe = `artifacts\NetCat-GlobalTor-20261105-final\NetCat.exe`,
  05.11.2026; `APP_START 23:16:48 version=1.0.6-tor.6`). Процесс жив до сих пор (probe 12-18).
- **23:16:47** — `trigger=Startup` → далее цикл Degraded. В цикле чередуются два отказа:
  «Внутренний порт занят: FATAL … 10808 …» (путь sing-box single-shot) и
  «100 попыток (заняты: 0; запрещены: 100; Winsock 10013)» (путь `BindTcpUdpCore`).
  RETRY backoff 4s → 299s.
- Состояние хоста на момент инцидента (из `fix-range-revert.log`, секция BEFORE):
  dynamicport tcp/udp = **10000 / 39152**; `10808 tcp bindable = False`, `10808 udp bindable = True`.
  Т.е. фикс-порт 10808 лежал внутри сжатого динамического диапазона хоста и TCP-бинд в него
  запрещался (bindable=False).
- **~60 строк `INTERNAL_PORT_REALLOCATE`** — consecutive-пары в [11943, 48909] ⊂ [10000, 49151]:
  подпись OS-picker'а в диапазоне хоста (механизм — §1.3).
- **23:42:46** — `fix-range-revert.ps1` (elevated): dynamicport → default **49152/16384**,
  рестарт winnat → `10808 tcp bindable = True`. В скрипте **нет** `add excludedportrange`.
- **23:44:44** — `RECONCILE gen=37 trigger=ExternalConditionResolved` (тот же PID 13444) →
  `INTERNAL_PORT_REALLOCATE attempt=1 direct=64452 vpn=64453` (снова consecutive, теперь в
  [49152, 65535]) → **23:44:46** `StartMainRouter result=ok`, `MAIN_ROUTER lifecycle Running
  reason=tun-ready`, `phase=Converged`.
- **23:46** — module-update restarts (geoip/geosite `result=ready`), всё Healthy до 00:21+.
- **00:21:40** — новый sing-box PID 21568 (текущий main).

Согласование двух проявлений: одно и то же состояние хоста (10808 внутри динамического диапазона
+ резервации) роняло два независимых аллокатора двумя разными сообщениями. Восстановление
сменило диапазон хоста, а не код — процесс был тот же (PID 13444), бинарь тот же (05.11.2026).

---

## 5. Discord-расследование (H1/H2/H3 из `progress.md:21`)

- **H1 — кто добавил exclusions 50000-50059?** Источник **не найден** (open question / lead).
  `netsh add excludedportrange` встречается в репо только в `tests\NetCat.VmAcceptance\Program.cs:521`;
  в `src\` и корневых `*.ps1` (`diag7`/`diag8`/`fix-range-revert`/`netsh-dynamic`) — только `show`.
  PSReadline history (5589 строк) — только show-команды. `fix-range-revert.log` не содержит `add`.
  Вывод: exclusions добавлены вручную или внешним скриптом вне репо; намерение «защитить discord-порты»
  правдоподобно (диапазон 50000-50100 зашит в код с 09-21), но прямого подтверждения нет.
  Расхождение цитирую: активный store содержит 50000-**50059**, код защищает 50000-**50100**.
- **H2 — двигает ли `DiscordVoiceNudger` udp-сокеты discord в рантайме?** Нет. Файл (untracked,
  91 строка, mtime 12-13 04:43) kill-ит процесс Discord с макс. числом UDP-сокетов (тай-брейк —
  самый молодой). Воздействие косвенное: процесс перезапускается и переразбирает порты сам.
  Root cause из FIX-LOG `:272-286`: медиа-ассоциация умирает тихо → 10013-берсы пикера в
  dead-block 62473-64356 → ICE stuck; HNS после winnat/hns-рестартов перестроил резервации как
  excluded-чанки 62381-64006 TCP / 62368-64131 UDP.
- **H3 — что сломается при утере exclusions?** Random-аллокаторы NetCat ([49152,65535]) и
  OS-picker снова смогут занять 50000-50100. Правило `SingBoxConfig.cs:223` маршрутизирует
  `process_name=Discord*` + `udp` + `port_range ["19294:19344","50000:50100"]` → `discordTarget`;
  если локальный сокет NetCat/sing-box сядет на порт из этого диапазона, discord-медиа пойдёт
  через туннель вместо прямого пути (или наоборот — зависит от того, какой сокет чей).
  Probe 12-18 уже показывает пересечение: `UDP 50081` (sing-box PID 21568) ∈ [50000,50100],
  при том что exclusions прикрывают только до 50059.
- T25-вердикт (FIX-LOG `:218`): виновник — сжатие dynamicport 16384→3063, реверт.
  T26-секция (`:615-629`): C1 fallback ×10, C3 MediaStall+DiscordVoiceNudger, C5+C6 PortMapProbe,
  C4 lease-реестр SKIP.

---

## 6. Host-пробы (read-only, 2026-12-18)

- dynamicport tcp/udp ipv4 = **49152 / 16384** (дефолт; workaround в силе).
- exclusions TCP: 1462, 5357, 13508, **50000-50059** (administered). UDP: **50000-50059** (administered).
  Persistent stores — пустые.
- winnat / hns — Running / Manual.
- TCP listeners: `1443` → PID 2004 (NetCat.Telegram), `10808` → PID 21568 (sing-box),
  `1462`/`5357`/`13508` → PID 4 (System), `64452`/`64453`/`64454` → PID 21568 (sing-box —
  internal-порты из восстановления 23:44, по-прежнему заняты ядром), `55699` → MSI_LAN_Manager_Tool,
  `63284` → AdskLicensingService.
- UDP: `53` → svchost, `64452`/`64453` → sing-box, `50081`/`51016`/`51918`/`54997`/`59852` →
  sing-box, остальное — svchost. `UDP 10808`/`1080`/`1443` — свободны.
- Процессы: NetCat PID 13444 (PPID 3504, started 12-17 23:16:39) — **жив, не рестартовать**;
  его дети: sing-box 2532 (23:16:49), sing-box 21568 (00:21:40), NetCat.Telegram 2004 (23:22:05).
  CommandLine у всех пуст (не читается без elevation) — роль 2532 против 21568 по cmdline
  не подтверждается; по владельцам портов 21568 = main (10808, 64452-64454, tun 172.29.255.1),
  2532 держит только `127.0.0.1:14507` TCP+UDP (похоже на sidecar/вторичное ядро).
  Discord: 6 процессов + 6 DiscordCanary + 2 DiscordSystemHelper, все started 12-17 23:16-23:18.

---

## 7. Open questions

1. Кто и когда добавил administered exclusions 50000-50059 (TCP+UDP)? В репо — только `show`;
   `add` есть лишь в VM-тесте. Версия «вручную для защиты discord» правдоподобна, но не доказана.
2. Почему persistent store пуст, хотя exclusions administered и переживают сессию? (Значит
   они не persistent — при следующей загрузке OS могут пропасть; поведение HNS после ребута
   не проверено, rebuild-резервации описаны в FIX-LOG `:272-286`.)
3. Роль sing-box PID 2532 vs 21568 — CommandLine не читается; вывод по владельцам портов
   (2532 = `127.0.0.1:14507`) остаётся гипотезой.
4. Точный состав HNS/WinNAT-резерваций на момент инцидента (dead-block 62473-64356, чанки
   62381-64006/62368-64131) взят из FIX-LOG, а не из независимой пробы того момента —
   ретроспективно не воспроизвести без рестарта служб (запрещено).
5. `BulkRelay`/`SocketOwnerInventory`/`TcpListenerRecovery` — untracked; их портовая логика
   (`BulkRelay.cs:35` `BindTcp`, `:137` `ConnectLoopbackAsync`, `:230` `BindLoopbackUdp`;
   `RouterService.cs:724-725` `bulkReturnPort`/`clashApiPort` через `Distinct(AllocateInternalPort, …)`)
   в инцидентном бинаре отсутствовала — т.е. current tree уже расширил поверхность аллокаций.

---

## 8. Направления фикса (реализуемость, без дизайна)

1. **Сделать ownership-проверку aware-of-bindability.** Заменить/дополнить `LocalListener.Owner`
   на источник, знающий про `excludedportrange` (реестр `ReservedPorts`/`HostNets` или
   `GetExtendedTcpTable` + учёт administered-исключений). Реализуемо: host-пробы уже показывают,
   что данные доступны через `netsh show`/реестр без elevation. Закрывает root cause §1.1 и
   acceptance-критерий «фикс-порт в reserved-блоке → детект+рекавери».
2. **Убрать слепой single-shot fallback `bind(:0)` в `BindTcp` (`PortStartup.cs:40-42`)** —
   привести к bounded-повтору по образцу T26 C1 (`BindLoopbackUdpFallbackCore`, `:102-128`).
   Низкая цена, симметрично уже сделанному для UDP.
3. **Заменить probe-аллокатор на lease-реестр** (T26 C4, SKIP в FIX-LOG). Реализуемо, но затрагивает
   `RouterService.cs`/`PortStartup.cs`/`SingBoxConfig.cs` — общие файлы uncommitted-дерева,
   поэтому по `progress.md:8` — только после closure T10.
4. **Согласовать discord-защиту с кодом.** Либо расширить host-исключения до полного
   [50000,50100] (как в `SingBoxConfig.cs:223`), либо сузить правило до [50000,50059], либо
   исключить discord-диапазон из random-аллокатора NetCat через `Distinct(..., excluded)`.
   Выбор — за фазей 2 (дизайн); реализация тривиальна в любом варианте.
5. **Диагностика: логировать, какой аллокатор и в каком диапазоне хоста работал.** Сейчас
   «заняты: 0; запрещены: 100; Winsock 10013» не говорит, был это picker или random — что
   именно загнало этот аудит в IL-инспекцию бинаря. Дешёвое направление, закрывает будущие
   open questions того же класса.

---

## Приложение: артефакты аудита (temp, вне репо)

- `C:\Users\akap\AppData\Local\Temp\opencode\carved\` — carve Nov5-DLL из single-file exe
  (NetCat.Network/Core/Engine/Updater + third-party), скрипты `carve.ps1`/`carve2.ps1`/`carve3.ps1`/`rename.ps1`.
- `inspector.exe` (+ `inspector.cs`, `inspector.rsp`) — рефлексия/IL-инспектор, собран через
  `csc.dll` SDK 10.0.400 с `/nostdlib+` и ref-pack net10.0; режимы `list`/`strings`/`il`/`ctor`/`findstr`/`alloc`.
  `findstr` — точный поиск по `ldstr`-токенам (в отличие от `strings`, который даёт
  ложные срабатывания из-за byte-выравнивания; пример: `INTERNAL_PORT_REALLOCATE` как U16 нашёлся в
  NetCat.Engine.dll, но точный `ldstr`-поиск атрибутировал его только
  `NetCat.Network.RouterService+<>c__DisplayClass189_0+<<ReconfigureInternal>b__0>d::MoveNext`).
- `il_dump.txt` — IL-дампы ключевых методов Nov5 (`BindTcpUdp`, `BindTcpUdpCore`, `Distinct`,
  `FreePort`, `FreeTcpUdpPort`, `CorporateDnsGuard.Bind/PlanReturnPorts/ReallocateReturnPorts`).
- `probe1..probe7.ps1` — host-пробы и byte-сканы (все read-only).
