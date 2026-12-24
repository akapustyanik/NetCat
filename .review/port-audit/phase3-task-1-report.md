# Phase 3, Task 1 — PortAllocator (probe, candidates, staged, picker fallback)

Дата: 2026-12-18. HEAD: a734681 (NO-COMMITS; дерево dirty by design).

## Файлы

- Создан `src\NetCat.Network\PortAllocator.cs` (~150 строк, public static class) — единственный дом НОВОГО
  production-кода фазы 3; raw-аллокаторы PortStartup не тронуты (pinned: Candidate21AllocatorTests/NovemberSocketTests).
- Создан `tests\NetCat.Tests\PortAllocatorTests.cs` — 19 тестов (9 probe/candidates + 7 staged + 3 picker).

## API (сигнатуры — точно как plan «Produces», consume задачами 2–4)

| Член | Семантика |
|---|---|
| `AvoidedRanges = [(50000, 50100)]` | Discord voice/media (SingBoxConfig.cs:223, ZapretArguments.cs:61,66); inclusive [Lo,Hi]; разделение в КОДЕ, не в ручных host-exclusions |
| `IsAvoided(int)` | покрывает все диапазоны из AvoidedRanges, inclusive границ |
| `IsBindableTcp(int, Func<int,bool>? probe = null)` | ground truth = exclusive-bind probe (`ExclusiveAddressUse=true`) на loopback — ровно то, что делает single-shot потребитель (sing-box inbound); строгже потребителя → probe-success ⇒ consumer-success (кроме TOCTOU — покрыт retry-путём). Классификация probe: `AccessDenied`/`AddressAlreadyInUse`→false; прочие/unexpected→true (C9 fail-open: нижний net — существующий FATAL→WaitPortAsync→retry; fail-closed гнал бы реаллокации на false-positive). Bindability НЕ кэшируется — probe на каждое решение (configured-first auto-return). |
| `NextCandidate(Func<int>? rng = null)` / `NextCandidateInRange(lo, hi, rng)` (internal) | random [49152,65536) \ avoided; bounded reject-resample (`MaxAvoidedRedraws=10`; вероятность 10 подряд ≈ 6e-22); после исчерпания лимита — последний draw as-is (задокументировано, практически недостижимо). rng-seam для детерминизма. |
| `BindTcpUdpStaged()` / `BindTcpUdpStagedCore(tier1Candidate, tier2Candidate, tier3Candidate, bindUdp, startTcp)` (internal) | tiers: 1) random high [49152,65536)\avoided — бюджет 100; 2) OS-picker bind(:0) — 100; 3) wide [1024,49152)\avoided — 300. Переходы tier'ов ТОЛЬКО по `PortCollisionException`; `SocketResourceExhaustedException` (NoBufferSpace/TooManyOpenSockets) пробрасывается НЕМЕДЛЕННО с любого tier (Review Focus #3 — лишние бинды только ухудшают исчерпание). Тerminal-исключение: `PortCollisionException` c русским сообщением, интерполирующим tier-КОНСТАНТЫ (диагностическая согласованность — смена константы меняет сообщение), netsh-хинт текстом без сабпроцесса (C10), `Attempts=500` (100+100+300), `LastSocketError`/`NativeErrorCode` из последней коллизии. |
| `BindTcpPickerFallback(int attempts = PortStartup.FallbackAttempts)` / `BindTcpPickerFallbackCore(create, bind, attempts)` (internal) | twin `BindLoopbackUdpFallbackCore` (PortStartup.cs:103-128): та же классификация catch (AccessDenied/AddressAlreadyInUse→retry+lastDenied; прочие→cleanup+rethrow), тот же `throw lastDenied ?? new SocketException(AccessDenied)`, бюджет по умолчанию = `PortStartup.FallbackAttempts` (=10, internal const :102). |

## TDD-доказательства (RED→GREEN по группам)

**Группа 1 (probe + candidates, 9 тестов):**
- RED (`--filter FullyQualifiedName~PortAllocatorTests`): 9/9 FAILED — `NotImplementedException` из стабов
  (стеки: PortAllocator.cs:22/:29/:36 и т.д.).
- GREEN (после реализации IsAvoided/IsBindableTcp/NextCandidate/NextCandidateInRange): **9/9 passed (10 ms)**.

**Группа 2 (staged, 7 тестов: tier1-success; tier1→tier2; tier2→tier3; all-exhausted; SRE×3 InlineData):**
- RED: 7 FAILED (`NotImplementedException`), группа 1 осталась green.
- GREEN: **16/16 passed (66 ms)** — после исправления одного assert'а (см. «Finding 2» ниже; этоquirk BCL, не ошибка реализации).

**Группа 3 (picker fallback, 3 теста):**
- RED: 3 FAILED (итого 19: 16 passed / 3 failed).
- GREEN: **19/19 passed (74 ms)**.

Каждый прогон: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~PortAllocatorTests"`.

## Findings / Deviations / Rulings

1. **BindTcpUdpCore не параметризован** (hardcoded 100 в PortStartup.cs:143/:166/:167) → бюджет tier 3 (300)
   достигнут внешним циклом ×3 (`Tier3Rounds = Tier3Budget / CoreBudget`), согласно plan Step 7
   («минимальный diff; Core НЕ менять»). Бюджетные константы `CoreBudget/Tier1Budget/Tier2Budget/Tier3Budget`
   — internal const в PortAllocator; raw Core не тронут.
2. **Quirk .NET 8 BCL (репродуцирован scratch-консолью `tcpl-probe`):** getter `TcpListener.Server`
   на ЗАПУЩЕННОМ слушателе бросает `InvalidOperationException` («The socket must not be bound or
   connected») — `CreateNewSocketIfNeeded` выставляет опцию на уже привязанный сокет. Не баг реализации:
   assert в `StagedCore_Tier1Exhausted_FallsToTier2` заменён с `tcp.Server.IsBound` на сравнение
   `tcp.LocalEndpoint` с UDP-портом (заодно проверяет same-pair-семантику, как в тесте 1).
3. **Method-group conversion:** `PortAllocator.NextCandidate` нельзя присвоить в `Func<int>` напрямую там,
   где ожидается ленивый вызов (`choosePort ?? (() => NextCandidate())`) — явная лямбда. Запомнить для Task 4
   (PortStartup :30/:55/:81/:135/:149).
4. **Tier 2 (OS-picker) не избегает Discord-диапазон** — порт выбирает ОС (курсор обходит excluded-чанки,
   T26 C1); задокументировано в коде как accepted residual (редкий tier).
5. **C5-асимметрия:** для TCP-only picker fallback НЕ добавляется wide-tier (у BindTcp сверху уже есть
   Distinct(8)/cohort-rollback/RetryAsync) — асимметрия документирована комментарием в коде (plan Task 4 Step 1).
6. Хвостовой worst-case под Distinct(8): 8×(100+100+300)=4000 биндов ≈ <2 s, и только на патологическом
   хосте; на нормальном хосте tier 1 отвечает, как и сегодня.

## Gate (Step 11) — полный NetCat.Tests

Команда: `dotnet test tests/NetCat.Tests 2>&1 | Tee-Object $env:TEMP\opencode\phase3-task1-regression.log`
Лог: `%TEMP%\opencode\phase3-task1-regression.log`.

**Результат: 2286 passed / 0 failed / 0 skipped (16m15s) — АБСОЛЮТНЫЙ GREEN.**

Арифметика: baseline-референс 2267 + 19 новых PortAllocatorTests = **2286** — точное совпадение.
Прогон запущен ДО создания RouterServicePortTests.cs (build-шаг завершился до записи файла —
подтверждается арифметикой 2286, а не 2293) → гейт отражает дерево Task 1 без следов Task 2.
Hang-флейк baseline-прогона (T10 ConcurrentStartStopWaitsForOwnGenerationReaders) НЕ повторился
(2286/2286 за 16m15s без blame-hang-прерывания) — flake-характеризация task 0 подтверждена.
Pre-existing warnings (ReviewFixesTask15/19Tests) — те же 2, не из файлов фазы 3.

**Task 1 — DONE.** Следующий шаг: Task 2 (RouterService R1+R2, decision-matrix).