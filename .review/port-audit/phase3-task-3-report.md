# Phase 3, Task 3 — Telegram preflight (clear error) + Tor probe-дизъюнкт

Дата: 2026-12-18. HEAD: a734681 (NO-COMMITS).

## Файлы

- Модифицирован `src\NetCat.Network\TelegramService.cs`:
  - Seam (после `Log` event, :38): `public Func<int,bool> BindableProbe { get; init; } = port => PortAllocator.IsBindableTcp(port);`
    — **лямбда-форма** (method-group conversion блокируется optional-параметром — CS0123, finding Task 2 Ruling 1).
  - Preflight (после существующей owner-проверки :51): `if (!BindableProbe(Port)) throw new IOException(«Порт Telegram {Port}
    зарезервирован системой или запрещён (Winsock 10013). Укажите другой порт WS proxy в настройках.»)` —
    БЕЗ реаллокации (CALL C7: стабильность tg://-ссылки).
- Модифицирован `src\NetCat.Network\TorService.cs`:
  - Seam (рядом с `PhysicalDnsLookup`, :64 — паттерн файла): `internal Func<int,bool> BindableProbe {get;init;} = port => PortAllocator.IsBindableTcp(port);`
  - Извлечение условия (:294 → internal-метод): `internal bool SocksPortNeedsReallocation(int port)
    => port<=0 || LocalListener.Owner(new IPEndPoint(IPAddress.Loopback,port))!=0 || !BindableProbe(port);`
  - Вызов в worker: `if(SocksPortNeedsReallocation(port))port=PortStartup.Distinct(...)` — семантика
    design-скиц 1:1 (старое условие + probe третьим дизъюнктом).
- Создан `tests\NetCat.Tests\TelegramPortPreflightTests.cs` — 2 теста.
- Создан `tests\NetCat.Tests\TorPortProbeTests.cs` — 4 теста.

## Ruling (autonomous mode, по spec)

**Tor-условие недостижимо из unit-тестов через StartAsync** — worker гейтится реальным tor.exe
(`TorBundleTrust.Acquire`, TorService.cs:122/:131). Разрешение: извлечь условие в
`internal SocksPortNeedsReallocation(int port)` + `BindableProbe` seam (паттерн `PhysicalDnsLookup` :64);
тестируется метод напрямую. Семантика условия не изменена — только тестопригодность (требование §7.7).
**Telegram probe-seam добавлен** (plan Task 3 Step 1: «ЕСЛИ у TelegramService нет probe-seam — добавить
BindableProbe по паттерну R1») — у сервиса seam'ов не было.

## TDD-доказательства

**RED** (`--filter TelegramPortPreflightTests|TorPortProbeTests`, до реализации): сборка упала —
`CS0117 "TorService"/"TelegramService" не содержит определение для "BindableProbe"` (×6) +
`CS1061 "TorService" не содержит определения "SocksPortNeedsReallocation"` (×4). Лог: `%TEMP%\opencode\t3-red.txt`.

**GREEN** (после реализации): **6/6 passed (29 ms)**. Лог: `%TEMP%\opencode\t3-green.txt`. Кейсы:
- Telegram: `ForbiddenPort_ThrowsIOException_BeforeProcessStart` — probe→false → IOException с точным
  текстом + живым значением порта (diagnostics-consistency, Review Focus #4); `!Running` (процесс не
  стартовал); telegram.json НЕ записан.
- Telegram: `OwnerCheckStillFirst_HeldPort_ThrowsOccupiedMessage` — regression порядка: held-порт →
  классическое «занят» сообщение, probe не консультировался (owner-проверка идёт первой).
- Tor: `FreePort_ForbiddenProbe_NeedsReallocation` — новый триггер (§7.7): owner==0 (таблица слепы к
  WinNAT/HNS) + probe→false → реаллокация.
- Tor: `FreePort_BindableProbe_NoReallocation` — free+bindable → без реаллокации.
- Tor: `NonPositivePort_NeedsReallocation_ProbeNotCalled` / `HeldPort_NeedsReallocation_ProbeNotCalled` —
  старые условия сохраняются; probe НЕ вызывается при short-circuit (||).

## Gate (Step 5) — полный suite

**Прогон #1 (прерван):** `dotnet test tests/NetCat.Tests` (лог `%TEMP%\opencode\phase3-task3-regression.log`) —
testhost (PID 16976, старт 03:52:55) ЗАВИС на тесте #862 из 2299: контроллер верифицировал idle-CPU
(дельта 0.00 за 6-секундную выборку) при wall ~23 мин (норма 16–17) и убил testhost; pipeline завершился
с **862 passed / 0 failed / 0 skipped** (~37% suite, ноль отказов в выполненной части). Без --blame
hang был бесконечным (дампа нет). *Правка записи: первоначальная формулировка «нативно крашнулся»
заменена на controller-верифицированную диагностику (hang + kill) — точность fakта до записи гейта.*

**Характеризация (pre-existing host-нестабильность, не регрессия задач 1–3):**
- Оба предыдущих полных прогона на этом же suite завершены GREEN (Task 1: 2286/2286; Task 2: 2293/2293) —
  детерминированного слома нет; краш на #862 ДО алфавитных позиций новых T-классов (Task 3 тесты).
- Единственные дельты между гейтом Task 2 и этим прогоном — Telegram/Tor-правка + 6 тестов; краш-точка
  #862 не пересекается с ними по порядку исполнения.
- Среда та же, что при baseline-hang: живой инстанс NetCat (PID 13444) + 2 sing-box-дети; RAM свободна
  (41.2/63.8 GB) — не OOM. Паттерн «host-инстабильность под фоновой нагрузкой» уже задокументирован
  (task 0 report: T10 hang-флейк).

**Re-run (contract builder Q1 — РОВНО ОДИН):** `dotnet test tests/NetCat.Tests --blame --blame-hang
--blame-hang-timeout 900000` (добавлен --blame для crash-dump + имени теста при рецидиве; на healthy-run
не влияет). Лог: `%TEMP%\opencode\phase3-task3-regression-rerun.log`.

**Результат re-run: 2298 passed / 1 failed / 0 skipped (17m21s)** — hang НЕ повторился (blame-коллектор:
«Все тесты завершены»); прогон完成 до конца. Единственный red —
`Candidate32UiAuditTests.ComboBoxWheelMovesAPartOfTheListInsteadOfJumpingToTheEnd(count: 30)`
(SubscriptionAliasRegressionTests.cs:244): 24 точечных wheel-delta не дали смещения (Actual: 0 при
expected 9.6±0.2 = WheelScrollLines(3)×16/5) — stabilization-loop (:242) может выйти сразу, если
dispatcher не обработал очередь wheel-событий за первые 50ms; классический timing-флейк под нагрузкой.

** Flake-подтверждение (тот же единственный re-run, isolated):** прогон ТОЛЬКО этого теста —
**3/3 passed (3 s)** (все InlineData: 30/120/1000). Тест pre-existing (Candidate32-wave), фазовый 3 diff
не касается UI/WPF; тот же тест зелёный в гейтах Task 1 (2286/2286) и Task 2 (2293/2293).
Вердикт builder Q1: flake → не блокирует; pre-existing host-нестабильность (третий документированный
эпизод после baseline T10-hang и прогона #1 этого гейта).

**Task 3 — DONE (gate GREEN с задокументированным flake).** Следующий шаг: Task 4 (wiring one-liners).