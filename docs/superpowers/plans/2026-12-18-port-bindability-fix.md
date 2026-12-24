# Port Bindability Fix (Phase 3) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** NetCat никогда не зависит от настроек dynamic-диапазона хоста и от слепоты ownership-таблиц: фикс-порты валидируются реальным bind-пробом и реаллоцируются ступенчатым recovery-аллокатором, а диапазон Discord [50000,50100] закреплён в коде (acceptance criteria a–e хэндофа `.review/TASK-PORT-HIERARCHY.md` §5).

**Architecture:** Probe-first bindability — exclusive-bind probe есть единственная ground truth доступности порта (WinNAT/HNS-резервации не имеют процесса-владельца, table-based `LocalListener.Owner` слеп к ним). Весь НОВЫЙ код — в новом файле `PortAllocator.cs` (probe, candidate-генерация с discord-avoidance, staged TCP+UDP-аллокатор random→OS-picker→wide, picker-fallback для TCP); существующие файлы получают минимальные точечные правки; raw-аллокаторы остаются для тестов, production-вызовы роутятся на staged.

**Tech Stack:** C# .NET 8 (WindowsDesktop), xUnit 2.8.2, System.Net.Sockets, sing-box 1.14.3 (pinned; config-правки = НОЛЬ).

**Spec:** `.review/port-audit/design.md` (§5 детали дизайна; §9 controller decisions Q1–Q3; §10 builder resolutions Q1–Q4; §7 test strategy). Plan argues from the spec — spec travels with it. Дополнительно: `.review/TASK-PORT-HIERARCHY.md` §5 (acceptance a–e), `.review/port-audit/findings.md` §2 (инвентарь портов).

## Global Constraints

- NO-COMMITS (юзер: «веди без коммитов»): никаких `git add`/`git commit`; HEAD остаётся a734681; дерево грязное fix-phase-файлами — менять только task-scoped файлы. Record-keeping: per-task отчёты APPEND-only в `.review/port-audit/phase3-task-N-report.md`; мастер-леджер `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md` — controller-managed (имплементатор НЕ пишет; fresh read хвоста + уникальность якоря — дело контроллера).
- sing-box pinned 1.14.3; `src\NetCat.Engine\SingBoxConfig.cs` — НОЛЬ правок (OFF ⇒ byte-identical конфиг — контракт в безопасности).
- Не трогать: deny-list логику, service rules (YouTube/Discord/Telegram routing), `ip_is_private→direct`, zapret-аргументы (`ZapretArguments.cs:61,66`), discord routing rule (`SingBoxConfig.cs:223`).
- No Windows tweaks на других машинах: фикс В КОДЕ для stock hosts; ноль netsh/служб/elevation в production-путях (netsh — только тестовые инъекции с cleanup).
- Russian user-facing strings; диагностики интерполируют ЖИВЫЕ константы/настройки (diagnostics-consistency — builder Q3), никогда не хардкодятся отдельно.
- Секреты (VLESS и пр.) не читать/не цитировать.
- Tier-переходы staged-аллокатора — только по `PortCollisionException`; `SocketResourceExhausted` (NoBufferSpace/TooManyOpenSockets) пробрасывается немедленно (доп. бинды только хуже).
- Probe fail-open на unexpected exceptions (C9): `AccessDenied`/`AddressAlreadyInUse` → false; прочие `SocketException`/unexpected → true (нижний safety net = существующий FATAL→WaitPortAsync→retry путь; fail-closed гонял бы реаллокации на ложных срабатываниях).
- Bindability НЕ кэшируется — probe per-decision (актуальность при смене exclusions/reboot гарантирована; configured-first автовозврат).
- Probe строже потребителя (`ExclusiveAddressUse=true`): probe-успех ⇒ sing-box-успех (кроме TOCTOU — его покрывает существующий retry-путь, Review Focus #1).
- Shared-файлы (RouterService.cs, PortStartup.cs) — минимальный diff; fix wave закрыт 2026-12-18 (конфликт shared-файлов снят).
- Гейт-контракт: абсолютный green (0 failures) + один re-run для flake-подтверждения (builder Q1); baseline-референс = 2267/2267 (2026-12-18); STALE-BUILD → `--no-incremental` (builder Q4).
- xunit.runner.visualstudio 2.8.2: SkipException = FAILED — dynamic skip невозможен; skip = early-return PASS (прецедент PinnedPackageCompatibilityTests.cs:15).
- Suite single-threaded (`parallelizeTestCollections:false`, `maxParallelThreads:1`); `InternalsVisibleTo("NetCat.Tests")` существует.

## Review Focus

1. TOCTOU: probe-успех → порт занят до бинда sing-box → FATAL→WaitPortAsync→RetryAsync повтор должен заново пробить порт (выбрать другой, не тот же). Pin: task 2 — decision-matrix тест инвертирует probe между двумя проходами.
2. keepCurrent не должен держать мёртвый ListenPort (Owner≠core.Id либо сам ListenPort forbidden) → fallthrough на Distinct. Pin: task 2 matrix.
3. `SocketResourceExhausted` на любом tier → проброс немедленно, бинды следующих tier'ов не происходят. Pin: task 1 staged-тест.
4. Diagnostics-consistency: terminal staged-сообщение и Telegram-сообщение интерполируют живые бюджеты/порт (нет хардкод-литералов в построении текста). Pin: task 1 + task 3 assertions на содержимое сообщения.
5. Wiring production-вызовов на staged/NextCandidate (OpenVpnService, CorporateDnsGuard, GatewayLease, дефолты PortStartup, SocketStartup) — неверный wiring = тихое старое поведение. Pin: task 4 — suite green + code reading на reviewer gate + VM-smoke (acceptance 5c); behavior-тесты там, где seam существует.

## File Structure

- Create `src\NetCat.Network\PortAllocator.cs` — ВЕСЬ новый production-код (probe/candidates/staged/picker fallback). Одна ответственность: bindability и аллокация портов.
- Create `tests\NetCat.Tests\PortAllocatorTests.cs` — unit-тесты task 1 (seams: rng/probe/bind-actions).
- Modify `src\NetCat.Network\RouterService.cs` — R1 (+1 property ~:385-387) + R2 (:549-562 блок, ~12 строк). НЕ пересекается с fix-wave правкой :596.
- Modify `src\NetCat.Network\PortStartup.cs` — R3 (:40-42 → `BindTcpPickerFallback()`) + R4 (:30/:55/:81/:135/:149 → `PortAllocator.NextCandidate()`).
- Modify `src\NetCat.Network\OpenVpnService.cs` (:585 → NextCandidate; :600-605 → staged), `CorporateDnsGuard.cs` (:122 → staged), `OpenVpnGatewayLease.cs` (:37-40 → staged), `SocketStartup.cs` (:32 → NextCandidate), `TelegramService.cs` (:51 preflight), `TorService.cs` (:293-294 probe-дизъюнкт).
- Create test files при необходимости (имена свободны — проверит step-0): decision-matrix SocksPort; Telegram preflight; Tor probe.
- Modify `.review/port-audit/findings.md` §2 — port map, колонки «allocated-by» (acceptance 3; doc-task в task 5).
- Create `.review/port-audit/vm-smoke.ps1` — VM-11 smoke-скрипт (controller-owned, builder Q2; task 5 deliverable).

---

### Task 0: Step-0 re-anchor + baseline gate (verification-only)

**Files:**
- Read-only verification; outputs = baseline-лог `%TEMP%\opencode\phase3-baseline.log` + re-anchor заметка в отчёте task 1 (репо не меняет).

**Interfaces:**
- Consumes: —
- Produces: re-anchor таблица (каждый change point → фактическое текущее местоположение/константы); baseline suite result (референс для финального гейта task 5).

- [ ] **Step 1: Semantic re-anchor всех change points (builder Q3 — grep, НЕ номера строк)**

Проверить наличие и записать фактическую форму: RouterService.cs (блок AllocatePort-свойств, SocksPort-блок, StartPriorityRuntime-вызов), PortStartup.cs (:30/:40-42/:55/:81/:135/:149 + attempts-константа BindLoopbackUdpFallbackCore + сигнатура BindTcpUdpCore — параметризованы ли попытки), OpenVpnService.cs (:578-598 FreePort, :600-605 FreeTcpUdpPort), CorporateDnsGuard.cs (:122), OpenVpnGatewayLease.cs (:37-40), TelegramService.cs (:49-51), TorService.cs (:293-294), SocketStartup.cs (:32), SingBoxConfig.cs (:223 — не изменена). DRIFT (сдвиг строк) — ок; ОТСУТСТВИЕ семантики — STOP и репорт контроллеру.

- [ ] **Step 2: Green build check (builder Q4)**

Run: `dotnet build` (решение/проекты — как в предыдущих гейтах). Expected: 0 ошибок; stale («правка не taking effect») → `--no-incremental`.

- [ ] **Step 3: Baseline full suite (builder Q1)**

Run: `dotnet test tests/NetCat.Tests --blame-hang --blame-hang-timeout 900000 2>&1 | Tee-Object $env:TEMP\opencode\phase3-baseline.log`
Expected: 0 failures (референс 2267/2267 от 2026-12-18). Pre-existing reds/flakes записать — не блокируют фазу 3, логируются в notes.

- [ ] **Step 4: Record re-anchor + baseline в отчёт (APPEND в phase3-task-0-report.md)**

---

### Task 1: PortAllocator — probe, candidates, staged, picker fallback (НОВЫЙ файл)

**Files:**
- Create: `src\NetCat.Network\PortAllocator.cs`
- Create: `tests\NetCat.Tests\PortAllocatorTests.cs`

**Interfaces:**
- Consumes: `PortCollisionException` (PortStartup.cs:5) / `SocketResourceExhaustedException` (PortStartup.cs:11) — имена verified контроллером 2026-12-18; `BindTcpUdpCore` (PortStartup.cs:138 — raw пара TCP+UDP один номер; семантика pinned Candidate21AllocatorTests — НЕ менять); паттерн `BindLoopbackUdpFallbackCore` (PortStartup.cs:103-128); RandomNumberGenerator-прецедент (PortStartup.cs:135).
- Produces (точные сигнатуры, которые consume задачи 2–4):
  ```csharp
  public static readonly (int Lo, int Hi)[] AvoidedRanges = [(50000, 50100)];
  public static bool IsAvoided(int port);
  public static bool IsBindableTcp(int port, Func<int, bool>? probe = null);
  internal static int NextCandidate(Func<int>? rng = null);
  public static (TcpListener Tcp, UdpClient Udp) BindTcpUdpStaged();
  internal static (TcpListener, UdpClient) BindTcpUdpStagedCore(/* seams: источники кандидатов tier'ов, bindUdp/startTcp actions, бюджеты tier'ов */);
  public static TcpListener BindTcpPickerFallback(int attempts = 10); // 10 = прецедент BindLoopbackUdpFallbackCore (step-0 уточняет, где константа)
  ```

- [ ] **Step 1 (RED): failing tests — probe + candidates (§7.1, §7.2, Review Focus #4)**

`IsBindableTcp`: free→true; self-held (слушатель на порту)→false; injected forbidden (probe→false)→false; injected unexpected throw→true (fail-open, C9). `IsAvoided`: 50000/50100→true; 49999/50101→false. `NextCandidate` (детерминированный rng-seam): никогда ∈ [50000,50100]; всегда ∈ [49152,65536); 200 draws — все вне avoided (pool работоспособен).

- [ ] **Step 2: Run — verify FAIL** (`dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PortAllocatorTests"`)

- [ ] **Step 3 (GREEN): implement IsAvoided/IsBindableTcp/NextCandidate**

Probe = exclusive-bind (`ExclusiveAddressUse=true`) на loopback; AccessDenied/AddressAlreadyInUse→false; прочие/unexpected→true + комментарий (C9, нижний net). NextCandidate = bounded reject-resample draws вне AvoidedRanges; rng-seam для детерминизма.

- [ ] **Step 4: Run — verify PASS (группа 1)**

- [ ] **Step 5 (RED): failing tests — BindTcpUdpStagedCore (§7.3, Review Focus #3)**

tier1-успех → tier2 НЕ вызывался; tier1 исчерпан → tier2 сработал; tier2 исчерпан → tier3; все исчерпаны → `PortCollisionException` с русским сообщением, интерполирующим бюджеты из констант (assert содержит «100» и «300» из tier-констант — не хардкод-литералы; сообщение по шаблону design §5.2 с netsh-хинтом, без сабпроцесса); `SocketResourceExhausted` с каждого tier → проброс немедленно, бинды следующих tier'ов не происходили (seam-счётчики). Бюджеты: 100 (random [49152,65536)\avoided) / 100 (OS-picker :0) / 300 (random [1024,49152)\avoided).

- [ ] **Step 6: Run — verify FAIL**

- [ ] **Step 7 (GREEN): implement BindTcpUdpStaged(+Core)**

Tier'ы переиспользуют `BindTcpUdpCore` со своим источником кандидатов; если число попыток Core не параметризовано — tier3 оборачивается внешним циклом ×3 (минимальный diff; отчёт); Core НЕ менять. Переходы только по PortCollisionException.

- [ ] **Step 8: Run — verify PASS (группа 2)**

- [ ] **Step 9 (RED): failing tests — BindTcpPickerFallback (§7.4)**

2 неудачи bind(:0) → успех на 3-й; все неудачи → throw с последним AccessDenied (семантика двойника BindLoopbackUdpFallbackCore).

- [ ] **Step 10: Run — verify FAIL → implement (двойник: create/bind/actions, throws lastDenied) → Run — verify PASS (группа 3)**

- [ ] **Step 11: Regression — полный `NetCat.Tests` green (0 failures; baseline 2267 + новые)**

- [ ] **Step 12: Отчёт APPEND — `.review/port-audit/phase3-task-1-report.md`** (файлы, TDD-доказательства RED→GREEN, гейт-результат, deviations)

---

### Task 2: RouterService — probe-first фикс-портов + keepCurrent (R1+R2)

**Files:**
- Modify: `src\NetCat.Network\RouterService.cs` — R1: +1 property ~:385-387; R2: SocksPort-блок :549-562 (~12 строк, скиц design §5.3)
- Create: `tests\NetCat.Tests\RouterServicePortTests.cs` (имя свободно — проверит step-0)

**Interfaces:**
- Consumes: `PortAllocator.IsBindableTcp(int, Func<int,bool>?)` (Task 1); `RouterService.AllocatePort`/`AllocateTcpUdpPort`/`AllocateInternalPort` (существующие seams :385-387); `LocalListener.Owner(int)` / `Owner(IPEndPoint)` (LocalListener.cs:94-96).
- Produces: `public Func<int,bool> BindableProbe { get; init; } = PortAllocator.IsBindableTcp;` — consume decision-matrix тесты и reviewer.

- [ ] **Step 1 (RED): decision-matrix тесты SocksPort (§7.5 — 6 кейсов + лог-тексты + Review Focus #1/#2)**

Seams: injected BindableProbe + AllocatePort. Кейсы: (a) free → configured сохраняется; (b) forbidden (probe→false) → реаллокация через Distinct(AllocatePort, reserved) + лог «Порт {port} зарезервирован системой или запрещён (Winsock 10013). Для этой сессии выбран 127.0.0.1:{new}.»; (c) held-by-other (owner≠0, ≠core.Id) → реаллокация + лог «Порт {port} занят другим процессом (PID {owner}). Для этой сессии выбран 127.0.0.1:{new}.»; (d) self-owned (core.Running, owner==core.Id) → keep, probe НЕ вызывался (short-circuit); (e) forbidden + keepCurrent-eligible (core.Running + ListenPort>0 + ListenPort≠s.SocksPort + !reserved.Contains(ListenPort) + Owner(Loopback:ListenPort)==core.Id) → ListenPort kept, без Distinct + лог «Порт {port} недоступен. Сессия продолжает на 127.0.0.1:{ListenPort}.»; (f) forbidden + no-eligible (Owner≠core.Id или сам ListenPort forbidden) → новый порт (Review Focus #2); (g) TOCTOU/re-probe (Review Focus #1): второй проход ApplyAsync с инвертированным probe → проба повторяется, порт меняется (retry не переиспользует тот же порт).

- [ ] **Step 2: Run — verify FAIL**

- [ ] **Step 3 (GREEN): R1 + R2 реализация**

R1: одна строка ~:385-387 — `public Func<int,bool> BindableProbe { get; init; } = PortAllocator.IsBindableTcp;` (тот же паттерн, что StartProcessOverride/PreflightOverride). R2: SocksPort-блок по скицу design §5.3 — `selfOwned = core.Running && owner == core.Id`; новый дизъюнкт `|| !selfOwned && !BindableProbe(localPort)` (≡ старому условию + probe третий дизъюнкт); keepCurrent-ветка (кейс e); Distinct-ветка с двумя log-вариантами (b/c). Старое условие сохранено семантически точно.

- [ ] **Step 4: Run — verify PASS (matrix)**

- [ ] **Step 5: Regression — RouterServicePriorityTests 3/3 + полный suite green (0 failures)**

- [ ] **Step 6: Отчёт APPEND — phase3-task-2-report.md**

---

### Task 3: Telegram preflight (clear error) + Tor probe-дизъюнкт

**Files:**
- Modify: `src\NetCat.Network\TelegramService.cs` (:51 — preflight после существующей owner-проверки)
- Modify: `src\NetCat.Network\TorService.cs` (:293-294 — probe-дизъюнкт в существующее условие реаллокации)
- Test: существующие TelegramService/TorService тест-файлы если есть (step-0); иначе создать минимальные

**Interfaces:**
- Consumes: `PortAllocator.IsBindableTcp` (Task 1).
- Produces: Telegram preflight = IOException с закреплённым текстом (user-facing contract); Tor — новый триггер реаллокации.

- [ ] **Step 1 (RED): Telegram preflight тест (§7.6) + Tor probe тест (§7.7)**

Telegram: probe→false (seam-инъекция; ЕСЛИ у TelegramService нет probe-seam — добавить `BindableProbe` по паттерну R1: plan-decision, требование testability §7.6) → IOException ДО старта процесса; текст: «Порт Telegram {Port} зарезервирован системой или запрещён (Winsock 10013). Укажите другой порт WS proxy в настройках.» — asserts: exception thrown; процесс НЕ стартовал; сообщение содержит живое значение порта (diagnostics-consistency, Review Focus #4). Tor: owner==0 + probe→false → реаллокация (новый триггер; старое условие: port<=0 || Owner!=0).

- [ ] **Step 2: Run — verify FAIL**

- [ ] **Step 3 (GREEN): реализация обоих**

Telegram (design §5.3): `if (!BindableProbe(Port)) throw new IOException(...)` после существующей owner-проверки — БЕЗ реаллокации (Q3: стабильность tg://-ссылки). Tor (design §5.3): добавить `|| !BindableProbe(port)` в существующее условие (одна строка).

- [ ] **Step 4: Run — verify PASS**

- [ ] **Step 5: Regression — полный suite green (0 failures)**

- [ ] **Step 6: Отчёт APPEND — phase3-task-3-report.md**

---

### Task 4: PortStartup R3+R4 + роутинг production-вызовов на staged/NextCandidate

**Files:**
- Modify: `src\NetCat.Network\PortStartup.cs` — R3: :40-42 fallback → `return PortAllocator.BindTcpPickerFallback();` (one-liner); R4: :30/:55/:81/:135/:149 — пять построчных замен на `PortAllocator.NextCandidate()`
- Modify: `src\NetCat.Network\OpenVpnService.cs` — :585 random-кандидат → `PortAllocator.NextCandidate()`; :600-605 `FreeTcpUdpPort` → staged `PortAllocator.BindTcpUdpStaged()`
- Modify: `src\NetCat.Network\CorporateDnsGuard.cs` — :122 → staged (свой цикл ×20 и excluded-фильтр БЕЗ изменений)
- Modify: `src\NetCat.Network\OpenVpnGatewayLease.cs` — :37-40 → staged
- Modify: `src\NetCat.Network\SocketStartup.cs` — :32 → `PortAllocator.NextCandidate()`
- Comment-only: raw `PortStartup.BindTcpUdp(null)` остаётся для тестов/явных кандидатов + заметка «production: Use PortAllocator.BindTcpUdpStaged» (design §5.2)

**Interfaces:**
- Consumes: `PortAllocator.NextCandidate()`, `BindTcpUdpStaged()`, `BindTcpPickerFallback()` (Task 1).
- Produces: — (финальный wiring; Review Focus #5).

- [ ] **Step 1: Реализация one-liner'ов и роутинга (design §5.2/§5.4/§5.5)**

R3-симметрия: picker×10 вместо single-shot bind(:0) (прецедент T26 C1); wide-tier для TCP-only НЕ добавляется (C5) — асимметрия документирована комментарием. R4: все 5 sites + SocketStartup :32 + OpenVpnService :585. Routing: OpenVpnService.FreeTcpUdpPort/CorporateDnsGuard.Bind/GatewayLease.Bind → staged. Raw-семантика BindTcpUdpCore НЕ меняется (pinned Candidate21AllocatorTests).

- [ ] **Step 2: Точечные тесты затронутых компонентов (существующие — step-0 inventory) → verify green**

PortStartupTests / тесты OpenVpnService, CorporateDnsGuard, GatewayLease, SocketStartup (если существуют) + Candidate21AllocatorTests (raw-семантика — без изменений, green).

- [ ] **Step 3: Полный suite green (0 failures)**

- [ ] **Step 4: Wiring verification — code reading на reviewer gate (Review Focus #5)** + VM-smoke acceptance 5c (после unit-green, task 5)

- [ ] **Step 5: Отчёт APPEND — phase3-task-4-report.md**

---

### Task 5: Финальный гейт + acceptance verification + port map + VM-smoke скрипт

**Files:**
- Modify: `.review/port-audit/findings.md` §2 — port map: колонки «allocated-by» (FreeTcpUdpPort→staged; новые строки PortAllocator; avoidance-заметки) — acceptance 3
- Create: `.review/port-audit/vm-smoke.ps1` — VM-11 smoke-скрипт (design §7 пункты a–d; controller-owned по builder Q2)
- Outputs: `%TEMP%\opencode\phase3-final-gate.log` (+ re-run при необходимости)

- [ ] **Step 1: Финальный full-suite гейт (builder Q1)**

Run: `dotnet test tests/NetCat.Tests --blame-hang --blame-hang-timeout 900000 2>&1 | Tee-Object $env:TEMP\opencode\phase3-final-gate.log`
Expected: АБСОЛЮТНЫЙ green (0 failures). Red → один re-run для flake-подтверждения (pre-existing reds из baseline task 0 не блокируют); repeat fail = регрессия → fix round.

- [ ] **Step 2: Acceptance verification (§5.8 design)** — для каждого критерия: evidence = unit-тесты (номера задач) + VM-smoke пункты + code review; таблица маппинга в phase3-task-5-report.md.

- [ ] **Step 3: Port map update (findings.md §2)** — acceptance 3 «Port map существует и соответствует коду».

- [ ] **Step 4: vm-smoke.ps1** — скрипт design §7 a–d: (a) netsh exclusion 10808 → старт → лог «зарезервирован системой…» + Converged + ListenPort≠10808 + нет FATAL-цикла → снять исключение → рестарт → возврат на 10808 (configured-first); (b) сжатый dynamic range 10000/39152 → ядро стартует → revert; (c) discord UDP exclusion → нагрузка на internal-порты → Get-NetUDPEndpoint: нет сокетов NetCat/sing-box ∈ [50000,50100] → cleanup; (d) стоковый хост без инъекций. Controller исполняет ПОСЛЕ unit-green (VM: astra/<VM11_PASSWORD>, DOTNET_ROLL_FORWARD=LatestMajor; evidence → .review/port-audit/evidence/).

- [ ] **Step 5: Отчёт APPEND — phase3-task-5-report.md** (гейт-результат + re-run, acceptance-таблица, port-map evidence, smoke-скрипт)

---

## Acceptance Criteria Mapping (хэндоф `.review/TASK-PORT-HIERARCHY.md` §5)

| Критерий | Где исполняется | Верификация |
|---|---|---|
| (a) Аудит иерархии портов | ЗАВЕРШЁН (audit-фаза): findings.md | findings.md на диске |
| (b) Документ «что на каком порту» | findings.md §2 + task 5 Step 3 (обновление под новый код) | Карта = код |
| (c) Все конфликт-риски | findings.md + design §5.6 failure modes | Тесты задач 1–4 + Review Focus |
| (d) Постоянное исправление В КОДЕ | Задачи 1–4 (probe-first + staged + avoidance в коде) | Unit-тесты + гейт 0 failures |
| (e) Discord-udp наблюдение | Аудит (PARTIALLY verified) + avoidance в коде (design §5.8.6) | VM-smoke пункт c |
| Ядро стартует независимо от dynamic range хоста | Probe range-agnostic + tier 1/3 вне dynamic range | Decision-matrix + VM-smoke b |
| Фикс-порт в reserved-блоке → детект+рекавери (без тихого Degraded) | Task 2 (probe+realloc+keepCurrent), Task 3 (clear error), Task 1 (terminal-сообщение) | Matrix-тесты + VM-smoke a |
| Без ручного host-tuning | Ноль netsh/служб/elevation в production-коде | Code review + VM-smoke d |
| Проверено на хосте с воспроизведённым конфликтом | VM-11 smoke (task 5 Step 4; controller по builder Q2) | Evidence .review/port-audit/evidence/ |

## Execution Notes (controller's calls — autonomous mode юзера)

- Execution method: **subagent-driven** (controller's call; устоявшийся паттерн проекта; все агенты = agent general + model llama-swap/qwen4-dealignai per user rule «используй в качестве агентов только свою qwen4-dealignai»).
- Fix-раунды: 1–3 = resume оригинального имплементатора с findings VERBATIM; 4–5 = свежая dealignai-сессия; re-review по шаблону re-review-prompt.md (перечитывать ЗАНОВО перед каждым re-review: `C:\Users\akap\.cache\opencode\npm\git-superpowers-0958a5557860\1796818044562\node_modules\superpowers\skills\subagent-driven-development\re-review-prompt.md`).
- VM-11 smoke — controller-owned (builder Q2): исполняется ПОСЛЕ unit-green всех задач; smoke-провал → fix round с evidence.
- Head: a734681 (NO-COMMITS); гейт-контракт = 0 failures + re-run для flake (baseline 2267/2267 от 2026-12-18).