# Phase 3, Task 2 — RouterService: probe-first фикс-портов + keepCurrent (R1+R2)

Дата: 2026-12-18. HEAD: a734681 (NO-COMMITS).

## Файлы

- Модифицирован `src\NetCat.Network\RouterService.cs`:
  - **R1** (после :387): `public Func<int,bool> BindableProbe {get;init;} = port => PortAllocator.IsBindableTcp(port);`
    — тот же паттерн seam'ов, что `StartProcessOverride/PreflightOverride/AllocatePort` (:383-387).
  - **R2** (блок SocksPort :553-578, по скицу design §5.3): `selfOwned = core.Running && owner == core.Id`;
    `blocked = reserved.Contains(localPort) || owner != 0 && !selfOwned || !selfOwned && !BindableProbe(localPort)`;
    keepCurrent-ветка (CALL C3): `core.Running && ListenPort > 0 && ListenPort != s.SocksPort &&
    !reserved.Contains(ListenPort) && Owner(Loopback:ListenPort) == core.Id` → `localPort = ListenPort` +
    лог «Порт {port} недоступен. Сессия продолжает на 127.0.0.1:{ListenPort}.»; иначе Distinct-ветка с двумя
    log-вариантами (owner≠0 → «занят другим процессом (PID {owner})»; owner==0 → «зарезервирован системой
    или запрещён (Winsock 10013)»).
- Создан `tests\NetCat.Tests\RouterServicePortTests.cs` — 7 decision-matrix тестов (кейсы a–g).

## Семантическая эквивалентность R2 (старое условие сохранено точно)

Старое: `owner != 0 && (!core.Running || owner != core.Id)`.
Новое: `owner != 0 && !selfOwned`, где `selfOwned = core.Running && owner == core.Id`.
По закону Де Моргана: `!selfOwned ≡ !core.Running || owner != core.Id` → условие ≡ старому.
Третий дизъюнкт `|| !selfOwned && !BindableProbe(localPort)`:
- probe НЕ вызывается при selfOwned (проба собственного слушателя дала бы ложный InUse);
- probe НЕ вызывается, если сработали reserved/owner-дизъюнкты (|| short-circuit);
- решение принимается ДО остановки старого ядра (ReconfigureCore: старый core стопается позже, :612) —
  поэтому keepCurrent-проверка `Owner(Loopback:ListenPort) == core.Id` в момент решения истинна для
  живого ядра (подтверждено: sing-box биндит main inbound на 127.0.0.1 — SingBoxConfig.cs:265;
  Owner(IPEndPoint) матчит ANY-строки — LocalListener.cs:122).

## TDD-доказательства

**RED** (`--filter FullyQualifiedName~RouterServicePortTests`, до R1/R2): сборка упала —
7× `error CS0117: "RouterService" не содержит определение для "BindableProbe"` (по одной на каждый
matrix-тест; объектный инициализатор新 seam'а). Лог: `%TEMP%\opencode\t2-red.txt`.

**Промежуточный RED #2 (важная находка):** первая попытка R1 с method-group
`BindableProbe {get;init;} = PortAllocator.IsBindableTcp` → `error CS0123: Нет перегруженного метода
для "IsBindableTcp", который соответствует делегату "Func<int, bool>"` — optional-параметр probe
блокирует method-group conversion (эмпирическое подтверждение Finding 3 отчёта Task 1). Исправлено
явной лямбдой `port => PortAllocator.IsBindableTcp(port)`; комментарий в коде фиксирует причину.
**Task 3 должен использовать лямбда-форму для того же seam'а (Telegram/Tor).**

**GREEN** (после R1+R2): **7/7 passed (10 s)** — все кейсы:
- (a) `FreePort_ConfiguredKept` — free → configured сохранён, probe вызван ровно 1 раз;
- (b) `ForbiddenProbe_Reallocates_SystemReservedLog` — probe→false → Distinct + точный текст
  «Порт {port} зарезервирован системой или запрещён (Winsock 10013). Для этой сессии выбран 127.0.0.1:{new}.»;
- (c) `HeldByOtherProcess_Reallocates_PidLog_ProbeNotCalled` — held-слушатель в тест-хосте →
  «занят другим процессом (PID {Environment.ProcessId})» + probeCalls==0 (short-circuit);
- (d) `SelfOwnedPort_Kept_ProbeNotCalled` — два apply одного порта: второй раз selfOwned → порт сохранён,
  probeCalls не вырос;
- (e) `ForbiddenKeepCurrentEligible_KeepsListenPort` — apply#2 другой порт + probe→false → keepCurrent:
  ListenPort сохранён, лог «Сессия продолжает на 127.0.0.1:{p1}»;
- (f) `ForbiddenDeadCore_KeepCurrentIneligible_NewPort` (Review Focus #2) — ядро убито между apply →
  keepCurrent не eligible (core.Running=false) → Distinct → новый порт ≠ мёртвый ListenPort +
  reserved-variant лог;
- (g) `ReProbe_AfterCoreDeath_PortChanged_NotReused` (Review Focus #1) — ядро убито, probe инвертирован,
  ТЕ же settings: probeCalls≥2 (проба повторена, не кэшируется), порт изменён (retry не переиспользует).

Harness: паттерн RouterServicePriorityTests (реальный sing-box через RoutingTests.ModuleRoot +
StartProcessOverride). Убийство ядра в (f)/(g): PID через `LocalListener.Owner(ListenPort)` →
`Process.Kill(entireProcessTree)` → poll `!router.Running` (bounded 30 s). Безопасно: у RouterService
нет авто-рестарта ядра (core.Exited :33-48 только логирует/объявляет; MainCoreExited-подписчики —
уровня координатора).

## Rulings / Notes

1. **CS0123 method-group** (выше) — запись для Task 3: `BindableProbe` у Telegram/Tor — лямбда-форма.
2. Лог-варианты Distinct-ветки: старый код всегда писал «занят другим процессом (PID {owner})» даже при
   owner==0 (reserved-триггер → «PID 0» — misleading). Новый код: owner==0 → «зарезервирован системой».
   Существующие тесты старый текст не пинят (grep: единственные вхождения — новые matrix-тесты) →
   семантическое уточнение безопасно.
3. keepCurrent не использует probe (только Owner==core.Id + core.Running + reserved-фильтр) — по скицу
   design §5.3; probe уже отработал в `blocked`-условии.
4. `Assert.Equal(1, probeCalls)` в кейсе (a) детерминирован: decision-блок вызывает probe максимум один
   раз (|| short-circuit); RetryAsync переиспользует то же решение без повторного probe при успехе.

## Gate (Step 5) — RouterServicePriorityTests + полный suite

- RouterServicePriorityTests: **3/3 passed (4 s)** — pinned-семантика priority-хостинга не задета.
- Полный suite (`dotnet test tests/NetCat.Tests`, лог `%TEMP%\opencode\phase3-task2-regression.log`):
  **2293 passed / 0 failed / 0 skipped (16m38s) — АБСОЛЮТНЫЙ GREEN.**

Арифметика: гейт Task 1 (2286) + 7 RouterServicePortTests = **2293** — точное совпадение.
Прогон стартовал в 03:29:29, build завершился до создания файлов Task 3 (03:30) → гейт чист
(2293, а не 2299 — TelegramPortPreflightTests/TorPortProbeTests в сборку не попали).
Замечание сессии: фоновый shell пережил перезапуск сессии (pipeline PID 30780 жив, testhost
прогрессировал) — результат доставлен и через blocking-wait, и через notification; re-run не потребовался.

**Task 2 — DONE.** Следующий шаг: Task 3 (Telegram preflight + Tor probe-дизъюнкт).