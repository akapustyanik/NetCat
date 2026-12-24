# NetCat port-hierarchy permanent fix — DESIGN (phase 2)

Дата: 2026-12-18. Автор: DESIGNER-агент (фаза 2 из 3). Статус: **design-only** — ни один файл
кода не изменён; фаза 3 (реализация, TDD, NO-COMMITS) выполняется позже, после closure
parallel final-review fix wave. Основание: `.review/TASK-PORT-HIERARCHY.md` (§5 задачи, §6
ограничения) + `.review/port-audit/findings.md` (аудит фаза 1, все claims с file:line).
Решения дизайнера помечены **[CALL Cn]** — контроллер может оспорить; пользователь видит их
в итоговом отчёте.

---

## 1. Intent & why

Инцидент 2026-12-17: ядро NetCat не стартовало — «Нет доступа · ядро остановлено», в цикле
Degraded чередовались `sing-box FATAL ... 127.0.0.1:10808 ... forbidden` (single-shot бинд
фикс-порта) и `Не удалось закрепить внутренний TCP/UDP-порт после 100 попыток (заняты: 0;
запрещены: 100; Winsock 10013)` (исчерпание retry-аллокатора). Root cause подтверждён в фазе 1:
**ownership-vs-bindability gap** — решение о реаллокации `RouterService.cs:553-554` принимается
по `LocalListener.Owner` (GetExtendedTcpTable — таблица *владельцев процессов*), а порт,
зарезервированный WinNAT/HNS (`excludedportrange`), не имеет владельца → `Owner==0` → «свободен»
→ не реаллоцируется → sing-box биндит один раз → WSAEACCES 10013 → FATAL. В `src\` нет ни одного
обращения к таблице исключений (findings §3.1, «nothing found»).

Host-workaround от 2026-12-17 (вернуть dynamic range в дефолт + рестарт winnat) — временный:
исключения 50000-50059 на хосте **не persistent** (propadut при reboot), и любое новое
резервирование HNS/WinNAT повторит инцидент. Цель — **постоянный фикс в коде**, работающий на
стоковых хостах (default И non-default dynamic range, резервации ЛЮБЫХ портов, порты, занятые
другими процессами в рантайме), без ручного tuning хоста пользователем.

Дополнительный пользовательский запрос (цитата в `progress.md:11`): «разделение портов» вместе
с диапазоном discord [50000,50100] (`SingBoxConfig.cs:223`, `ZapretArguments.cs:61,66`) —
NetCat должен сам не садиться на защищённый диапазон, а не полагаться на ручные host-исключения.

## 2. Goals / non-goals / anti-goals

**Goals**
1. Bindability фикс-портов определяется **пробным биндом** (ground truth), а не таблицей
   владельцев; запрещённый фикс-порт детектируется ДО запуска sing-box и реаллоцируется.
2. Ни один аллокатор не исчерпывается в hard failure без recovery-пути: слоистые стратегии
   кандидатов (random → OS-picker → широкий диапазон) + внятная terminal-ошибка.
3. Симметрия fallback'ов: `BindTcp` получает bounded picker-retry (как уже сделано для UDP в
   T26 C1, `PortStartup.cs:92-99`).
4. «Разделение портов»: random-аллокаторы NetCat обходят диапазон discord [50000,50100].
5. Диагностика: terminal-сообщения аллокатора несут estratégia/счётчики по уровням; лог
   реаллокации различает «занят процессом» и «зарезервирован системой».
6. Port map (findings §2) актуализируется в фазе 3 под новый код (acceptance criterion 3).

**Non-goals**
- Lease-реестр internal-портов (T26 C4, SKIP) — отложен (см. Approach C).
- Парсинг `excludedportrange` в blocked-set (Approach B) — отклонён как primary.
- Изменение `WaitPortAsync`, RetryAsync, watchdog'ов, машины Degraded/Converged, backoff'а
  внешнего retry — фикс уменьшает вход в Degraded, не трогая саму машину состояний.
- Изменение формы generated-конфига (особенно при priority toggle OFF — тесты T1–T10 pinned).
- Изменение service rules (YouTube/Discord/Telegram), deny-list, ip_is_private→direct.
- `TelegramWsPort` — не реаллоцируется (стабильность tg://-ссылки), только preflight-ошибка.
- `RuntimePort=49152` в `RouterService.cs:853` — check-only, низкий риск (findings §3.6), без изменений.
- Host-исключения как механизм защиты discord-диапазона — замена в коде (avoidance), хост не трогаем.

**Anti-goals** (что сделает фикс провальным, даже если формально работает)
- Любое требование к хосту: `netsh`, рестарт служб, UAC — в рантайме (не в VM-тестах).
- Тихий дрейф порта без видимого пользователю сигнала: каждая реаллокация логируется по-русски,
  UI уже показывает фактический endpoint (`MainViewModel.cs:693` `LocalEndpoint` = ListenPort).
- Port-churn: рабочий реаллоцированный порт сессии не должен меняться на каждой переконфигурации.
- Новая subprocess-зависимость или elevation в горячих путях; задержка старта на нормальных хостах.
- «Фикс», замалчивающий ошибку (Degraded вместо ясной ошибки) или переписывающий shared-файлы
  широко поверх параллельной fix-wave.
- Люое изменение semantics конфига при priority OFF.

## 3. Constraints

Из §6 хэндофа + жёсткие ограничения задачи:
- C#/.NET 8, Windows; sing-box и winws — внешние subprocess'ы; sing-box pinned 1.14.3,
  bind'ы inbounds single-shot → гарантировать bindable-порт ДО его старта или обрабатывать отказ.
- WinNAT/HNS-резервации невидимы для process-ownership-таблиц; `excludedportrange` может
  перекрываться с dynamic range хоста (default 49152–65535 и любой другой).
- Host-workaround (dynamic range + winnat restart) — временный; фикс — в коде, на стоковых хостах.
- NO git commits (фаза 3); read-only дизайн-фаза.
- Строки для пользователя — русские. Секреты не читать/не цитировать.
- Не ломать traffic-prioritization (T1–T10): при toggle OFF форма конфига идентична.
- Shared-файлы `RouterService.cs`, `PortStartup.cs`, `SingBoxConfig.cs` параллельно правит
  final-review fix wave → конфликтная поверхность минимальна и явно ограничена (§6 этого документа).
- Фикс переживает: reboot (неpersistent-исключения возвращаются), резервации ЛЮБЫХ портов
  (включая 10808 и диапазон discord), порты, занятые другими процессами в рантайме.
- VM-11 доступна для live-smoke (elevation в VM допустима — только на время теста).

## 4. APPROACHES

Оценены направления findings §8 плюс альтернативы из хэндофа §5d.

### Approach A — Probe-first bindability в точках решения о фикс-портах (+ существующий путь реаллокации) **[РЕКОМЕНДОВАНО]**
- **Механизм.** Везде, где сегодня решение «порт годен?» принимается по `LocalListener.Owner`
  (или по `reserved`-списку), добавляется **пробный exclusive-bind** (`TcpListener(loopback,
  port){ExclusiveAddressUse=true}.Start()`): AccessDenied/InUse → порт не bindable → реаллокация
  через уже существующий `Distinct(AllocatePort, reserved)` (проven bind-probing путь,
  findings §2.2). Ownership-таблица сохраняется в своей сильной роли: детект «занят другим
  процессом» + защита «не отбирать у себя» (`owner==core.Id && core.Running`).
  Проба — единственная проверка, которая видит WinNAT/HNS-резервации, занятые процессы, и
  актуальна «здесь и сейчас» (self-refreshing: reboot, смена range, runtime-резервации — всё
  покрыто без кэша и без знания, КЕМ и ГДЕ зарезервировано).
- **Tradeoffs.** TOCTOU probe→bind остаётся (probe释放, потом чужой процесс занимает) — но
  existing backstop уже есть и теперь делает прогресс: sing-box FATAL → `WaitPortAsync` →
  `IsCollision` → `PortCollisionException` → `RetryAsync` (3×100ms) → повтор ReconfigureCore →
  проба теперь даёт owner≠0 или probe-fail → НОВЫЙ порт. Сегдня этот цикл слеп (тот же порт
  каждый раз → бесконечный Degraded). Цена: +1 bind на reconfigure (~<1 мс).
- **Risk surface.** Ложный «bindable» (TOCTOU) — покрыт retry-петлёй; ложный «unbindable»
  (probe против собственного слушателя) — исключён условием `selfOwned`; unexpected-ошибка
  пробы → fail-open (нижний safety net — FATAL-путь, который уже есть) **[CALL C9]**.
- **Effort.** Malый: ~12 строк в RouterService + новый файл с пробами. Покрывает root cause
  и acceptance criteria 1–2, 4–5. Направление findings §8.1, но проба вместо таблицы исключений.

### Approach B — Registry исключений: читать `excludedportrange` (netsh/реестр) в blocked-set
- **Механизм.** На старте (и по требованию) собрать диапазоны исключений хоста, кэшировать,
  считать порт в диапазоне = bindable-false во всех проверках.
- **Tradeoffs / почему отклонён как primary.** (1) ЛоCALE-зависимый парсинг `netsh ... show`
  (русский хост → русские заголовки таблицы); (2) неclean-документированное хранение:
  administered-исключения и DYNAMIC (HNS/WinNAT) резервации лежат в разных местах, часть
  недоступна без elevation; (3) staleness: исключения меняются в рантайме (рестарт winnat,
  reboot) — кэш врёт, а проба врёт нечем; (4) проба покрывает ровно то, что важно
  («смогу ли я забиндить этот порт ПРЯМО СЕЙЧАС»), без посредников. Diagnostics-польза
  (почему запрещено) перенесена в tier-счётчики сообщений **[CALL C10]** — netsh-сабпроцесс
  в коде не нужен.
- **Effort.** Средний, риск ложных negative (баг остаётся) / positive (лишние реаллокации).

### Approach C — Lease-реестр internal-портов (T26 C4)
- **Механизм.** Центальный реестр (порт, владелец, транспорт): все аллокации через lease,
  `reserved`-массивы заменяются запросами к реестру.
- **Почему отклонён для этой фазы.** (1) Не решает blind spot: реестр знает только свои lease'ы,
  про OS-резервации молчит — проба всё равно нужна; (2) затрагивает ~10 вызовов `Distinct`
  в RouterService/OpenVpnSidecar/TorService — максимальная конфликтная поверхность с
  параллельной fix-wave; (3) TOCTOU против внешних процессов не закрывает (lease — in-process
  запись). Текущий `reserved`/`InternalPorts` per-reconfigure взаимного исключения достаточно
  для acceptance criteria. Отложено как future work.

### Approach D — OS-picker discipline (везде bind(:0) + retry)
- **Механизм.** Все динамические аллокации — `bind(:0)` с bounded retry (ку cursor'а OS
  продвигается сквозь excluded-чанки — свойство T26 C1).
- **Почему отклонён как primary.** Current tree намеренно ушёл на random [49152,65535]
  (5fcabf0): picker даёт X/X+1-пары (путаница аудита, findings §1.3) и живёт ВДИАПАЗОНЕ хоста
  (сжатый range → портов вне range нет). **Принят как tier 2** составного аллокатора (§5):
  picker — самый «citizen»-источник (порты dynamic range хоста), его retry-проходка сквозь
  чанки — доказанное T26 C1 свойство.

### Рекомендация (дизайнерская call)

**A (probe-first) + слоистый составной аллокатор для исчерпания (random→picker→wide, новый
файл) + симметричный picker-fallback для BindTcp + avoidance discord-диапазона + точечная
диагностика.** Почему: A закрывает root cause с минимальной ценой и максимумом переиспользования
существующих recovery-путей; слоистый аллокатор закрывает «extreme case» (§5d bullet 4:
100/100 forbidden) без нового hard-fail; B/C/D — либо хрупкие, либо широкие, либо регресс.
Отклонённые направления findings §8.2 (BindTcp fallback) и §8.5 (диагностика) ВОЗРАЩЕНЫ в
составе рекомендации — они дешёвые и правильные.

---

## 5. The chosen design in detail

### 5.1 Новый файл `src\NetCat.Network\PortAllocator.cs` (ноль конфликтов)

Единая точка всего НОВОГО кода. Публичный/internal API (черновики имён — фаза 3 уточнит):

```csharp
public static class PortAllocator
{
    // Discord voice/media ranges, защищённые routing-правилом (SingBoxConfig.cs:223)
    // и zapret-аргументами (ZapretArguments.cs:61,66). NetCat не садится на них сам —
    // «разделение портов» в коде, а не ручными host-исключениями.
    public static readonly (int Lo, int Hi)[] AvoidedRanges = [(50000, 50100)];
    public static bool IsAvoided(int port);

    // Ground truth bindability: exclusive bind на loopback — ровно то, что делает
    // single-shot потребитель (sing-box inbound). AccessDenied = зарезервирован/запрещён.
    public static bool IsBindableTcp(int port, Func<int, bool>? probe = null);   // seam для тестов

    // Кандидат: random [49152,65536) минус avoided-диапазоны, bounded draws.
    internal static int NextCandidate(Func<int>? rng = null);                    // seam для тестов

    // Составной аллокатор TCP+UDP-пары (см. 5.2).
    public static (TcpListener Tcp, UdpClient Udp) BindTcpUdpStaged();
    internal static (TcpListener, UdpClient) BindTcpUdpStagedCore(/* seams: candidate-источники
        уровней, bindUdp/startTcp actions, бюджеты уровней */);                  // для тестов

    // Bounded picker-retry для TCP (двойник BindLoopbackUdpFallbackCore, PortStartup.cs:103-128).
    public static TcpListener BindTcpPickerFallback(int attempts = PortStartup.FallbackAttempts);
}
```

Правила `IsBindableTcp` **[CALL C9]**: `AccessDenied`/`AddressAlreadyInUse` → false;
**прочие** `SocketException` и unexpected-исключения → **true (fail-open)** + комментарий:
нижний safety net — существующий FATAL→WaitPortAsync→retry путь; fail-closed здесь гонял бы
реаллокации на ложных срабатываниях. Проба строже потребителя (`ExclusiveAddressUse=true`):
probe-успех ⇒ sing-box-успех (кроме TOCTOU).

### 5.2 Составной аллокатор `BindTcpUdpStaged` (закрытие «100/100 forbidden»)

Уровни (каждый — существующий `BindTcpUdpCore` со своим источником кандидатов; семантика
пары TCP+UDP один номер — как в Core):

| Уровень | Источник кандидатов | Бюджет | Свойство |
|---|---|---|---|
| 1 | `NextCandidate()` — random [49152,65536) \ avoided | 100 | текущее поведение (5fcabf0) |
| 2 | `() => 0` — OS-picker (bind(:0); курсор OS, проходит сквозь excluded-чанки — T26 C1) | 100 | citizen: порты dynamic range хоста |
| 3 | random [1024,49152) \ avoided \ … | 300 | last resort при патологическом хосте |

- Переход между уровнями: catch **только** `PortCollisionException`; `SocketResourceExhaustedException`
  (NoBufferSpace/TooManyOpenSockets) пробрасывается немедленно (доп. бинды только хуже).
- Terminal-отказ после уровня 3: `PortCollisionException` с русским сообщением, несущим
  диагностику (закрывает findings §8.5 — без netsh-сабпроцесса) **[CALL C10]**, например:
  «Не удалось закрепить внутренний TCP/UDP-порт: исчерпаны все стратегии (случайный диапазон
  49152–65535 — 100 попыток; пикер ОС — 100; расширенный диапазон 1024–49151 — 300). Возможно,
  хост резервирует очень много портов — проверьте: netsh int ipv4 show excludedportrange
  protocol=tcp (и protocol=udp).» `Attempts` = суммарно, `LastSocketError`/`NativeErrorCode` —
  из последней ошибки.
- Bound: худший случай под `Distinct(8)` — 8×(100+100+300)=4000 биндов ≈ <2 с, только на
  патологическом хосте; на нормальном — уровень 1, как сегодня.
- Уровень 3 — citizenship-риск (может занять порт, который другое ПО хочет как fixed): probe
  защищает от «занято», остаточный риск — документирован; срабатывает только когда всё
  остальное исчерпано.
- Picker-уровень не фильтрует avoided-диапазон (выбор OS) — принято как residual (редкий уровень).

**Роутинг production-вызовов на staged (raw `BindTcpUdp`/`BindTcpUdpCore` остаются как есть —
тесты pinned其行为):**
- `OpenVpnService.FreeTcpUdpPort` (`OpenVpnService.cs:600-605`) → staged;
- `CorporateDnsGuard.Bind` (`CorporateDnsGuard.cs:122`) → staged (свой цикл ×20 и excluded-фильтр — без изменений);
- `OpenVpnGatewayLease.Bind` (`OpenVpnGatewayLease.cs:37-40`) → staged.
Все три файла — НЕ shared-конфликтные. Raw `PortStartup.BindTcpUdp(null)` остаётся для тестов
и явных кандидатов; в фазе 3 — comment-only заметка «production: Use PortAllocator.BindTcpUdpStaged».

`OpenVpnService.FreePort` (`:578-598`): random-кандидат `:585` → `PortAllocator.NextCandidate()`
(avoidance); fallback `FreeTcpUdpPort()` становится staged автоматически.

### 5.3 Точечный фикс фикс-портов (root cause)

**SocksPort — `RouterService.cs:549-562` (единственный содержательный правка в shared-файле):**

```csharp
var localPort = s.SocksPort;
int?[] reserved = [ ... без изменений ... ];
var owner = LocalListener.Owner(localPort);
var selfOwned = core.Running && owner == core.Id;
// Bindability, not just ownership: WinNAT/HNS-reserved ports have NO owning PID
// (GetExtendedTcpTable → 0), so a free-looking port can still be forbidden (10013).
// A real bind probe is the only ground truth. (port-audit design §5.3)
bool blocked = reserved.Contains(localPort)
    || owner != 0 && !selfOwned                      // ≡ старое условие (owner!=0 && (!core.Running || owner!=core.Id))
    || !selfOwned && !BindableProbe(localPort);      // НОВОЕ: forbidden/reserved → реаллокация
if (blocked)
{
    if (core.Running && ListenPort > 0 && ListenPort != s.SocksPort && !reserved.Contains(ListenPort)
        && LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, ListenPort)) == core.Id)
    {
        localPort = ListenPort;                      // session stability — без churn **[CALL C3]**
        Log?.Invoke($"Порт {s.SocksPort} недоступен. Сессия продолжает на 127.0.0.1:{localPort}.");
    }
    else
    {
        localPort = PortStartup.Distinct(AllocatePort, reserved);
        Log?.Invoke(owner != 0
            ? $"Порт {s.SocksPort} занят другим процессом (PID {owner}). Для этой сессии выбран 127.0.0.1:{localPort}."
            : $"Порт {s.SocksPort} зарезервирован системой или запрещён (Winsock 10013). Для этой сессии выбран 127.0.0.1:{localPort}.");
    }
}
```

Свойства: configured-first сохраняется (когда 10808 снова bindable — возврат на него при
следующей переконфигурации); `selfOwned` не трогается пробой (proba против собственного
слушателя дала бы ложный InUse); probe не вызывается, когда сработало owner-условие
(short-circuit); keepCurrent не даёт менять рабочий порт на каждой ApplyAsync.
Seam для тестов: `public Func<int,bool> BindableProbe {get;init;} = PortAllocator.IsBindableTcp;`
рядом с `AllocatePort/AllocateTcpUdpPort/AllocateInternalPort` (`RouterService.cs:385-387`) —
одна строка, тот же паттерн, что `StartProcessOverride/PreflightOverride`.

**TelegramWsPort — `TelegramService.cs:51`** (fixed listen 1443, тот же blind spot):
после существующей owner-проверки — preflight-проба с ясной action-ошибкой (БЕЗ реаллокации —
стабильность tg://-ссылки, **[CALL C7]**):

```csharp
if (!PortAllocator.IsBindableTcp(Port)) throw new IOException(
    $"Порт Telegram {Port} зарезервирован системой или запрещён (Winsock 10013). Укажите другой порт WS proxy в настройках.");
```

**Tor preferredPort — `TorService.cs:293-294`**: в существующее условие реаллокации добавить
пробу (тот же класс триггера, одна строка):

```csharp
if(port<=0||LocalListener.Owner(new IPEndPoint(IPAddress.Loopback,port))!=0||!PortAllocator.IsBindableTcp(port))
    port=PortStartup.Distinct(OpenVpnService.FreePort,carrier.Port);
```

**Не меняются** (проверено, покрываются существующими путями): `WaitPortAsync` (:984-1008 —
FATAL→PortCollision→retry уже есть); `OpenVpnService.cs:285` managementPort (аллоцируется
probe-аллокатором, owner-check — вторичный guard); `OpenVpnSidecar` backend-порты (:229-256 —
реаллокация по коллизиям); `InternalPorts`/`reserved`-массивы; `RuntimePort=49152` (:853).

### 5.4 BindTcp fallback — симметрия с T26 C1

`PortStartup.cs:40-42` (single-shot `bind(:0)` после 50 random-попыток) → одна строка:

```csharp
return PortAllocator.BindTcpPickerFallback();   // bounded ×10, как BindLoopbackUdpFallbackCore
```

Двойник `BindLoopbackUdpFallbackCore` (create/bind/actions, throws lastDenied) — в PortAllocator.
Wide-tier для TCP-only не добавляю **[CALL C5]**: у BindTcp сверху уже есть Distinct(8)/cohort
rollback/RetryAsync; picker×10 — установленный T26 C1 прецедент; asymmetry задокументирована.

### 5.5 Avoidance discord-диапазона (запрос пользователя «разделение портов»)

`NextCandidate()` (avoided [50000,50100]) подключается во ВСЕ random-генераторы кандидатов:
- новый staged-аллокатор (уровни 1 и 3);
- `OpenVpnService.FreePort:585`;
- PortStartup.cs: `:30` (BindTcp), `:55` (ConnectLoopbackAsync), `:81` (BindLoopbackUdp),
  `:135` (BindTcpUdp default), `:149` (BindTcpUdpCore default) — пять построчных замен на
  `PortAllocator.NextCandidate()`;
- `SocketStartup.cs:32` (CreateLoopbackUdp) — не conflict-файл.

Обоснование: host-исключения 50000-50059 (ручные, неpersistent) — временная мера; avoidance в
коде делает разделение постоянным. Цена — 0.6% пространства кандидатов. Routing-правило
`SingBoxConfig.cs:223` и zapret-аргументы НЕ трогаются (hard constraint). Picker-уровень
avoidance не фильтрует (выбор OS) — residual задокументирован. **[CALL C6 — дизайнера;
 controller may narrow to non-conflict files only — см. open question 2.]**

### 5.6 Failure modes & degradation

| Сценарий | Поведение после фикса |
|---|---|
| Фикс-порт в excluded-блоке (10808) | probe-fail → реаллокация через Distinct(AllocatePort) → лог «зарезервирован системой…» → UI показывает новый endpoint. Без FATAL-цикла. |
| TOCTOU: probe-успех → порт занят до бинда sing-box | FATAL → WaitPortAsync → IsCollision → PortCollision → RetryAsync(3) → повторная проба/owner → новый порт. Прогресс гарантирован, пока конфликт держится. |
| Probe сам упал unexpectedly | fail-open (C9) → нижний net = существующий FATAL→retry путь. |
| keepCurrent: ListenPort устарел/таблица врёт | двойная защита (core.Running + Owner==core.Id) + WaitPort-ловушка на старте. |
| Все уровни staged-аллокатора исчерпаны | PortCollisionException с tier-счётчиками и netsh-hинтом → RecoveryStatus → Degraded с backoff, НО с ясной action-ошибкой (acceptance «clear actionable error», не тихий цикл). |
| SocketResourceExhausted на любом уровне | проброс немедленно (без доп. биндов) — существующее поведение сохранено. |
| Reboot, исключения вернулись/пропали | проба per-decision, без кэша — актуальна всегда. Configured-first: когда блок снят — возврат на 10808. |
| Discord-диапазон снова «не защищён» хостом | NetCat сам не заходит в [50000,50100] (avoidance) — ручные exclusions больше не нужны. |

### 5.7 Interaction with existing recovery/watchdog paths

- `ReconfigureInternal` RetryAsync/invalidateInternalPorts — без изменений; проба делает повтор
  попытки осмысленным (раньше — тот же порт).
- `WaitPortAsync`, `IsCollision`, StuckDialWatchdog, MediaStall, NetworkRecovery, Degraded/
  Converged машина, backoff — без изменений.
- Priority-кохорта (T7): `StartPriorityRuntime` получает порты через `AllocateInternalPort`
  (=staged FreeTcpUdpPort) — значения могут отличаться, форма конфига — нет.
- Rollback last-good конфига (:667-706) — без изменений.

### 5.8 Что происходит по каждому acceptance criterion (§5 хэндофа)

1. **«Ядро стартует независимо от dynamic range хоста»** — проба range-agnostic (проверяет
   бинд, а не диапазон); staged-аллокатор имеет источники кандидатов вне dynamic range
   (уровни 1, 3) и внутри (уровень 2). Верификация: unit-матрица + VM-smoke (compressed range).
2. **«Фикс-порт в reserved-блоке → детект+рекавери; без тихого Degraded / hard stop»** —
   §5.3 (SocksPort probe+realloc+keepCurrent), §5.3 Telegram (ясная ошибка), §5.3 Tor,
   §5.2 terminal-сообщение с хинтом. Верификация: decision-matrix тесты + VM-smoke с
   `netsh add excludedportrange` над 10808.
3. **«Port map существует и соответствует коду»** — карта = findings §2; фаза 3 ОБЯЗАНА
   обновить колонки «allocated-by» (FreeTcpUdpPort→staged, новые строки PortAllocator,
   avoidance) — doc-task в плане фазы 3.
4. **«Без ручного host-tuning»** — в новом коде ноль netsh/служб/elevation; проба
   self-refreshing. Верификация: code review + VM-smoke на нетронутом хосте (исключения —
   только тестовая инъекция с cleanup).
5. **«Проверено на хосте с воспроизведённым конфликтом»** — VM-11: excludedportrange над 10808
   → реаллокация+Converged; compressed dynamic range → старт; discord-range exclusion →
   отсутствие сокетов NetCat в диапазоне. (§7.)
6. **(e) Discord-UDP наблюдение (PARTIALLY verified)** — что меняет дизайн: (i) сокеты NetCat
   больше не заходят в [50000,50100] (avoidance) — «разделение портов» закреплено в коде;
   (ii) routing-правило/zapret-аргументы не меняются (constraint); (iii) исходное наблюдение
   остаётся partially verified (findings §1.4: код-диапазон с 21.09.2026, host-исключения не
   ранее 17.12.2026, автор не установлен) — дизайн НЕ зависит от ответа; VM-smoke проверит,
   что NetCat не занимает порт в диапазоне.

---

## 6. Conflict surface vs parallel fix wave

Точные regiones (всё — по текущей нумерации строк; при drift искать по символам):

**`RouterService.cs` (shared):**
- R1: `:385-387` — +1 строка свойства `BindableProbe` (рядом с AllocatePort-кластером).
- R2: `:549-562` — блок условия/лога реаллокации SocksPort (§5.3, ~12 строк, непрерывно).
  Больше в файле ничего: WaitPortAsync, ReconfigureInternal, InternalPorts, StartPriorityRuntime — нетронуты.

**`PortStartup.cs` (shared):**
- R3: `:40-42` — tail BindTcp → `return PortAllocator.BindTcpPickerFallback();` (1 строка).
- R4 (опционально, см. open question 2): построчные замены random-кандидата в `:30`, `:55`,
  `:81`, `:135`, `:149` на `PortAllocator.NextCandidate()`; опционально comment-only заметка
  у `:134` («production: PortAllocator.BindTcpUdpStaged»). BindTcpUdpCore/Distinct/RetryAsync/
  IsCollision/BindLoopbackUdp/FallbackCore — нетронуты.

**`SingBoxConfig.cs` (shared):** НОЛЬ правок.端口 значения и так входят через параметр `port:`
(:265 `port ?? s.SocksPort` — семантика не меняется).

**Новый файл `PortAllocator.cs` + тесты:** ноль конфликтов.
**Правки вне conflict-файлов:** `OpenVpnService.cs` (:585 avoidance, :600-605 staged),
`CorporateDnsGuard.cs` (:122 staged), `OpenVpnGatewayLease.cs` (:39 staged),
`TelegramService.cs` (:51 preflight), `TorService.cs` (:294 probe-триггер),
`SocketStartup.cs` (:32 avoidance).

Правило фазы 3: правки в shared-файлах — только R1–R4, минимальный diff, без рефакторингов
соседних regions; при пересечении с fix-wave — синхронизация с контроллером до правки.

## 7. Test strategy outline (phase 3 TDD)

Принцип: всё детерминированно на стоковом хосте через seams (Injectable probe/candidate-
источники/bind-actions — паттерн уже есть: `choosePort`, `BindTcpUdpCore(bindUdp,startTcp)`,
`AllocatePort`, `InternalsVisibleTo("NetCat.Tests")`); реализм — VM-11.

**Unit (NetCat.Tests, red→green по каждому элементу):**
1. `IsBindableTcp`: free→true; self-held→false; injected forbidden→false; injected unexpected
   exception→true (fail-open, C9).
2. `NextCandidate`: никогда ∈ [50000,50100] (детерминированный rng-seam); ∈ [49152,65536).
3. `BindTcpUdpStagedCore`: tier1-успех → tier2 не вызывался; tier1 исчерпан → tier2; tier2
   исчерпан → tier3; все исчерпаны → `PortCollisionException` с русским tier-сообщением;
   `SocketResourceExhaustedException` с любого tier → проброс без следующих tier'ов.
4. `BindTcpPickerFallback`: 2 неудачи bind(:0) → успех; все неудачи → throw (последний
   AccessDenied сохранён).
5. Decision-matrix SocksPort (BindableProbe/AllocatePort injected): free→configured;
   forbidden→reallocated (probe вызван); held-by-other→reallocated (как сегодня);
   self-owned→keep (probe НЕ вызывался); forbidden+keepCurrent-eligible→ListenPort kept,
   без Distinct; forbidden+no-eligible→новый порт; текст лога — две ветки (PID vs «зарезервирован системой»).
6. Telegram preflight: forbidden → IOException с новым текстом до старта процесса.
7. Tor :294: probe-fail при owner==0 → реаллокация (новый триггер).
8. Regression gate: полный `NetCat.Tests` зелёный; priority-тесты формы конфига не тронуты
   (toggle OFF → идентичный конфиг); Candidate21AllocatorTests (raw BindTcpUdp семантика) — без изменений.

**VM-11 live smoke (acceptance 5; elevation в VM — только тестовая инъекция, cleanup после):**
- a) `netsh int ipv4 add excludedportrange protocol=tcp startport=10808 numberofports=8` →
  старт NetCat → лог «Порт 10808 зарезервирован системой…», core Converged, ListenPort≠10808,
  SOCKS работает на новом порту, нет FATAL-цикла; затем снять исключение → рестарт → возврат
  на 10808 (configured-first).
- b) воспроизведение инцидента: `set dynamicport tcp/udp start=10000 num=39152` → ядро
  стартует (проба range-agnostic) → revert.
- c) discord-разделение: `add excludedportrange protocol=udp startport=50000 numberofports=101`
  → нагрузка на internal-порты → `Get-UDPEndpoint`/`Get-NetUDPEndpoint`: нет сокетов NetCat/
  sing-box ∈ [50000,50100] → cleanup.
- d) стоковый хост без инъекций (dev-машина, без elevation): 10808 используется как
  configured, новых логов нет, время старта не выросло.

**Doc-task фазы 3:** обновить findings §2 (port map) под новый код (acceptance 3).

## 8. Open questions for controller (только меняющие что строится)

1. **keepCurrent (C3)** — включаем session-stability правило (R2, +~6 строк в RouterService),
   или откладываем ради минимального diff? Мой дефолт: **включаем** (иначе port-churn на каждой
   ApplyAsync при запрещённом 10808 — UX-регресссия vs сегодняшнего «тихого» FATAL-цикла).
2. **Ширина avoidance (C6)** — все random-sites, включая R4 (5 построчных правок в
   PortStartup.cs), или только staged + FreePort/FreeTcpUdpPort (ноль правок PortStartup кроме
   R3)? Мой дефолт: **все sites** (полное разделение, запрос пользователя); R4 — bundled-droppable.
3. **TelegramWsPort (C7)** — preflight-ошибка «укажите другой порт» (мой дефолт, сохраняет
   стабильность tg://-ссылки) или реаллокация как у SocksPort (меняет semantics ссылки)?

## 9. Controller decisions (2026-12-18 — sanity-check завершён, APPEND контроллера; дизайн-текст выше не изменён)

Контроллер прочитал design.md полностью (451 строка). Sanity-check: подход sound (A закрывает root cause напрямую — проба единственная ground truth для WinNAT/HNS-резерваций; отказы B/C/D обоснованы; D поглощён как tier 2); change points точны (R1 :385-387 и R2 :549-562 проверены в дереве; R2 НЕ пересекается с fix-wave item 1 на :596); failure modes покрыты (§5.6 — 8 сценариев, включая TOCTOU, fail-open, keepCurrent-staleness, tier-исчерпание, reboot); acceptance criteria §5a–e замаплены все (§5.8 — каждый с методом верификации). Решения по open questions:

1. **Q1 keepCurrent (C3) — ВКЛЮЧИТЬ.** Churn avoidance — часть качества recovery: без правила каждый ApplyAsync при запрещённом 10808 менял бы порт сессии (UX-регрессия против сегодняшнего «тихого» FATAL-цикла). R2 уже в diff (~12 строк) — отдельных издержек нет. Configured-first probe восстанавливает 10808, когда он снова bindable (host-исключения non-persistent — это ровно steady-state контракт). Anti-goal «Port-churn» (§2) реализован этим решением.
2. **Q2 ширина avoidance (C6) — ВСЕ sites, включая R4 (5 one-liners в PortStartup.cs).** Верификация контроллера: все 5 sites (:30/:55/:81/:135/:149) аллоцируют internal loopback-порты, которые могут temporal сосуществовать с discord-сокетами sing-box (аудит: UDP 50081 ∈ [50000,50100] занят sing-box) → avoidance оправдан на каждом; цена = 0.6% пространства кандидатов. Reliance на host-исключения неприемлема (non-persistent — пропадут при reboot; запрос пользователя «разделение портов» = постоянное). R4 — bundled-droppable только при реальном конфликте в фазе 3 (фаза 3 идёт ПОСЛЕ closure fix wave → temporal conflict снят; правило «синхронизация с контроллером до правки» §6 в силе).
3. **Q3 TelegramWsPort (C7) — CLEAR ERROR, без реаллокации.** Порт — часть user-facing tg://-ссылки (реаллокация = тихая смена semantics ссылки); TelegramWsPort настраивается в settings → сообщение «Укажите другой порт WS proxy в настройках» actionable. Preflight до старта процесса = ранний отказ с ясной причиной вместо misterious crash.

**Статус фазы 3:** реализация по design.md (TDD, NO-COMMITS) — план через writing-plans skill, диспатч ПОСЛЕ closure fix-wave final review (shared-файлы RouterService.cs/PortStartup.cs). Все решения designers/controller помечены в документе — пользователь увидит их в финальном отчёте.

---

## 10. Builder check — resolutions (2026-12-18, APPEND контроллера; дизайн-текст выше не изменён)

Builder check (fresh subagent qwen4-dealignai, read-only) завершён. Верификация билдера: все design-якоря совпадают с текущим деревом verbatim (R1–R4; TorService :294; TelegramService :49-51; OpenVpnService :585/:600-605; CorporateDnsGuard :122; GatewayLease :37-40; SocketStartup :32; SingBoxConfig :223/:265); InternalsVisibleTo + single-threaded xunit подтверждены; TCP-only probe согласован с mixed inbound (аудит: UDP 10808 свободен при работающем core; FATAL был `listen tcp`); retry-путь действительно реаллоцирует secondary-порты (`invalidateInternalPorts` → `candidate.Vpn`) — progress-claim дизайна holds.

4 ранжированных вопроса → решения контроллера (автономный режим юзера; все = controller-proxy calls; пользователь увидит их в финальном отчёте):

1. **Gate-семантика: АБСОЛЮТНЫЙ green + flake-подтверждение, не diff-vs-baseline.** Step 0 плана: baseline full-suite прогон на дереве ДО phase-3 правок, запись результата (ожидание после fix wave: ~2267+, ноль failures). Exit-гейт: ноль failures; любой red получает РОВНО ОДИН re-run: прошёл → записан как pre-existing flake (не блокирует closure, перечисляется в отчёте); упал повторно → реальная регрессия (блокирует closure). Обоснование: тихий baseline-diff прячет реальные регрессии среди «известных» reds; абсолютный green — контракт, действовавший с T10; re-run-подтверждение обрабатывает документированные pre-existing flakes (T12(a) SOCKS-зонд) без блокировки.

2. **VM-11 smoke (критерий 5): ownership — контроллер, ОБЯЗАТЕЛЬНО, после unit-green.** Standing-авторизация юзера («тесты нового приложения можешь прогнать в VM») отвечает на ownership: исполняет контроллерский пайплайн. Имплементационный агент доставляет: unit-green + подготовленный smoke-скрипт/инструкции (deliverable плана). Контроллер затем исполняет: sync репо в guest → elevated netsh exclusion-инъекция на 10808 (live-репродукция WinNAT-резерсации — триггер инцидента) → запуск NetCat → верификация recovery (нет FATAL Degraded; port reallocation или keepCurrent сработал) → dynamic-range change + revert → cleanup → evidence capture (.review/port-audit/evidence/). VM-11 эксклюзивно доступна (конкурирующих workload'ов нет; phase 3 исполняется после fix wave). Smoke-провал → fix round (resume имплементатора с evidence). Критерий 5 — не опция для постоянного фикса: unit-тесты инъецируют фейковые зарезервированные порты; только живой Windows-хост доказывает реальную WinNAT/HNS-реацию. (Опциональный VM-смоук приоритизации может быть объединён в ту же VM-сессию — решение контроллера на месте исполнения.)

3. **Константы: RE-DERIVE при исполнении (step 0 semantic re-anchor), не frozen.** Fix-wave пункты известны контроллеру (item 1 = RouterService :596 one-liner; items 2–4 = test-only) — ни один не трогает PortStartup.cs/аллокаторные константы → drift-риск ≈ 0. Но step 0 плана всё равно grep-верифицирует КАЖДЫЙ change point по семантике в живом дереве + записывает фактические значения констант ( BindTcpUdpCore loop count, Distinct exclusions, FallbackAttempts, RetryAsync, текст сообщения). Диагностика-consistency rule: текст terminal-сообщения всегда отражает живую константу (single source of truth — ссылка на константу в сообщении или её вывод), никогда не хардкодится отдельно.

4. **Green build на диспатче phase 3: гарантируется протоколом.** Phase 3 стартует ТОЛЬКО после closure fix wave (гейт = ноль failures либо fix-раунды сняли reds). Step 0 плана включает build check (dotnet build; STALE-BUILD → --no-incremental). Red build на старте → controller triage: stale build (rebuild) или fix-wave регрессия (возврат в fix-round протокол). Отдельная «make it build» contingency-задача не нужна.

**Статус:** дизайн ОДОБРЕН для планирования фазы 3 (writing-plans skill) — после closure fix wave. Блокирующих вопросов не осталось.
