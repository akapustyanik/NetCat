# Phase 3, Task 4 — PortStartup R3+R4 + роутинг production-вызовов на staged/NextCandidate

Дата: 2026-12-18. HEAD: a734681 (NO-COMMITS).

## Файлы и правки (все — one-liner'ы + комментарии; raw-семантика BindTcpUdpCore НЕ тронута)

**`src\NetCat.Network\PortStartup.cs`:**
- R4 ×5: `:30` (BindTcp), `:57` (ConnectLoopbackAsync attempt>0), `:83` (BindLoopbackUdp),
  `:140` (BindTcpUdp — `choosePort ?? (() => PortAllocator.NextCandidate())`, **лямбда-форма**:
  method-group блокируется optional-параметром, CS0123 — Finding 3 Task 1), `:154` (BindTcpUdpCore
  null-ветка) — все random-кандидаты `[49152,65536)` → `PortAllocator.NextCandidate()`
  (то же поле + avoidance [50000,50100]).
- R3 `:40-44`: single-shot `bind(:0)` fallback → `return PortAllocator.BindTcpPickerFallback();`
  (bounded picker-retry ×FallbackAttempts=10 — twin `BindLoopbackUdpFallback`, прецедент T26 C1).
  C5-асимметрия задокументирована комментарием: wide-tier для TCP-only НЕ добавляется (у BindTcp
  сверху уже Distinct(8)/cohort-rollback/RetryAsync).
- Comment-only `:136-138`: «raw allocator — pinned semantics (Candidate21AllocatorTests), kept for
  tests/explicit candidates. Production: use PortAllocator.BindTcpUdpStaged» (design §5.2).

**`src\NetCat.Network\OpenVpnService.cs`:**
- `:585` FreePort: random-кандидат → `PortAllocator.NextCandidate()`.
- `:602` FreeTcpUdpPort: `PortStartup.BindTcpUdp()` → `PortAllocator.BindTcpUdpStaged()`
  (probe→RELEASE оставлен как есть — «probe not a lease» заметка findings §2.2 актуальна).

**`src\NetCat.Network\CorporateDnsGuard.cs` `:122`:** Bind → `PortAllocator.BindTcpUdpStaged()`
  (свой цикл ×20 и excluded-фильтр БЕЗ изменений — по плану).

**`src\NetCat.Network\OpenVpnGatewayLease.cs` `:39`:** Bind() → `PortAllocator.BindTcpUdpStaged()`.

**`src\NetCat.Network\SocketStartup.cs` `:32`:** random-кандидат → `PortAllocator.NextCandidate()`
  (attempt-0 picker `bind(:0)` сохранён — по плану).

## Verification (Review Focus #5 — code reading)

- Grep-подтверждение: `PortAllocator.(NextCandidate|BindTcpUdpStaged|BindTcpPickerFallback)` — 11
  production-вхождений + 1 comment; остаточных `PortStartup.BindTcpUdp()` в production-вызовах — 0.
- Остаточные raw `GetInt32(49152, 65536)` — ВНЕ скоупа R4 (плановый список исчерпывающ):
  `GuardedDirectGateway.cs:156` (BindUnexcludedEphemeralPort — ephemeral SOURCE-порт исходящего
  сокета, не listener; 30-попыточный цикл + fallback bind(:0); Discord-избегание таргетит
  listener/internal-порты), `NetworkResourcePressure.cs:118/:146` (диагностика давления),
  `OpenVpnDestinationDns.cs:20` (DNS-проба). Записано как ruling.
- NovemberSocketTests:109 (`BindTcpUdpCore(null, ...)`) — единственная прямая проверка null-ветки :154;
  её bindUdp-seam (`TestSockets.BindSafe`) игнорирует значение кандидата → замена random→NextCandidate
  behavior-neutral для pinned-теста. Candidate21AllocatorTests — все вызовы с явными кандидатами.

## TDD/тесты

Task 4 — wiring-задача (без нового production-API; поведение проверяется существующими тестами).

**Step 2 — точечные тесты затронутых компонентов:** filter
`PortStartupTests|Candidate21AllocatorTests|NovemberSocketTests|Candidate20LifecycleTests|Candidate19GatewayTests`
→ **43/43 passed (25 s)**, 0 build errors/warnings из файлов фазы 3. Включая:
- Candidate21AllocatorTests — raw BindTcpUdp-семантика (pinned) — green без изменений;
- NovemberSocketTests — SRE-типизация, bounded budget, owned-pair — green;
- Candidate20LifecycleTests — CorporateDnsGuard ports/collisions/retries (теперь через staged) — green;
- Candidate19GatewayTests — OpenVpnGatewayLease (reflection-construct, теперь через staged) — green.

## Gate (Step 3) — полный suite

Команда: `dotnet test tests/NetCat.Tests --blame --blame-hang --blame-hang-timeout 900000`
(learnings Task 3: hang-детекция + crash-dump обязательны). Лог: `%TEMP%\opencode\phase3-task4-regression.log`.

**Результат: 2299 passed / 0 failed / 0 skipped (16m48s) — АБСОЛЮТНЫЙ GREEN.**

Арифметика: гейт Task 2 (2293) + 6 тестов Task 3 (2 Telegram + 4 Tor) = **2299** — точное совпадение
(wiring-задача новых тестов не добавляла — верификация существующими тестами, Step 2: 43/43).
Blame-коллектор: «Все тесты завершены» — hang/crash не было. Pre-existing warnings (Task15/19) — те же 2.

**Task 4 — DONE.** Следующий шаг: Task 5 (финальный гейт + acceptance + port-map + smoke-скрипт).