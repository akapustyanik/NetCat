# FIX-PLAN — исправления по вердиктам ревью (NetCat)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Исправить все находки с вердиктом ЧИНИТЬ (v1 ×35 + v2 ×8, минус слияния → 23 задачи) плюс 4 дефекта, подтверждённые верификатором живым fake-update-циклом (UPD-1b/1c/1d + CONC-3a), не сломав suite (базовая линия 2075/2075 на хосте после переподписи tor).

**Architecture:** Волны по темам (см. «Топ-5 архитектурных тем» DECISIONS.md:398-403): A — релизный конвейер (P1), B — быстрые победы/скрипты, C — ядро конкурентности и shutdown, D — сеть/Tor, E — UI/персистентность, F — журналы обновления. Каждая задача = один кластер слияния (M-группы) с собственным тест-циклом. Межзадачные связи помечены явно.

**Tech Stack:** .NET 8 WPF (net8.0-windows), xUnit (NetCat.Tests), PowerShell 5.1-скрипты (приёмка/релиз), Ed25519 (ReleaseTool), host SDK 10.0.400 + `DOTNET_ROLL_FORWARD=LatestMajor`.

**Spec:** `.review/DECISIONS.md` (вердикты v1+v2 — источник приоритетов), `.review/findings/*.md` (полные отчёты: цитаты, условия, «как опровергнуть»), `.review/REPORT.md` (итог judge/merge), `.review/stage3/verifier.md` + `.review/verifier-fakeupdate.md` (живые доказательства), `.review/vm-run-plan.md` ( VM-наблюдения).

## Global Constraints

- Коммиты НЕ делать: дерево dirty (166 M + 252 ?? — WIP пользователя вперемешку с целями фиксов; TorService.cs, SubscriptionScheduler.cs, RecoveryChannel.cs, PackageStagingValidator.cs — untracked WIP). Вместо коммитов — baseline-снимок в задаче 1: копия КАЖДОГО файла из списков «Files» плана в `.review/fix-baseline/files/` (релеативные пути) + SHA256-манифест; diff по задаче = `git diff --no-index` (baseline ↔ current) — работает и для tracked, и для untracked (`git diff > head.patch` untracked НЕ берёт, а TorService/SubscriptionScheduler/RecoveryChannel/PackageStagingValidator — критичны). Deny-список (`.env`, `*.ovpn`, `gateway.json`, `artifacts/`…) не копировать. [подтверждено пользователем 2026-12-12]
- Секреты не читать/не цитировать (keys, `.env`, `*.ovpn`, `gateway.json`, `configs.txt`, подписки, пароли).
- Сообщения исключений и логи — по-русски (конвенция проекта).
- Стиль — как в окружающем коде (в Updater/Network плотный one-line стиль; в тестах — существующие паттерны).
- Гейт каждой волны: полный suite на хосте (`dotnet test tests\NetCat.Tests\NetCat.Tests.csproj`, env `DOTNET_ROLL_FORWARD=LatestMajor`, `DOTNET_CLI_TELEMETRY_OPTOUT=1`); ожидание = baseline **2095 (2052 passed / 43 failed, имена в FIX-LOG)** + добавленные тесты; **новых failed-имён = 0** (Ruling R7, 2026-12-12: формула «0 падений» заменена на baseline-relative — 27 из 43 baseline-падений = untracked WIP-тесты вне scope; NovemberFrontProxyTests = flaky, adjudication изолированным пробником).
- ≤3 субагента одновременно; фоновые задания — одно уведомление.
- **Порядок исполнения (2026-12-12):** задачи, трогающие один файл, — строго последовательно, даже внутри волны. Пересечения: `App.xaml.cs` — T8→T19→T22→T23; `MainViewModel.cs` — T8→T9→T13; `ProcessHost.cs` — T10→T11; `TorService`/`TelegramService`/`ZapretService` — T11→T17/T18; `RuntimeCoordinator.cs` — T12→T16. Параллельны только непересекающиеся группы (пример: T5∥T6∥T7; T14∥T16∥T21).
- **Контракт ревьюера:** ревьюер-субагент получает только diff своей задачи (`git diff --no-index` baseline↔current) и текст находок — не весь контекст.
- **Citation-check перед каждой задачей:** фактический HEAD — **a734681** (с b435190f, на котором шло ревью, — 5 коммитов: тронуты RouterService, RuntimeCoordinator, RuntimeInterfaces, RuntimeOrchestration, RuntimePlanner + новые StuckDialDetector/WatchdogTests — якоря T11/T12/T16 могли уехать). Перед правкой сверить цитату находки по коду: нет цитаты — понижение до ОТЛОЖИТЬ, без фикса.
- Весь вывод процесса — в `.review/` (FIX-LOG.md, fix-baseline\).
- Тест-файл для задач 9 и 23: `C:\Users\akap\AppData\Local\Temp\opencode\netcat-verify\tests\NetCat.Tests\ReviewFakeUpdateTests.cs` (528 строк, 13 тестов: 4 RED / 9 GREEN). **Задача 9 берёт ТОЛЬКО пару CONC-3a** (`ReentrantExitDuringUpdateDrainLosesShutdownProof` :479-513 + `UpdateExitFirstKeepsShutdownProofAndAuthorizesRestart` :517-527) — гейты волн C–E требуют 0 падений, а RED-тройка закрывается лишь в T23. **Задача 23 добирает** RED-тройку (:181-192, :265-280, :284-302) + GREEN-характеризации.
- Вердикт «ОТЛОЖИТЬ» (~270) и «ОТКЛОНИТЬ» (×5) — вне объёма этого плана (backlog).

## Review Focus (что может укусить, кроме явных тестов)

1. **Выход Build-Release после фикса** — exe должен быть подписан ДО хэширования/манифеста/zip; пакет должен проходить `PortableUpdate.VerifyAsync` + `RequireSamePublisher`. Пин: задача 2, round-trip-проверка.
2. **Выход приложения во время дренажа обновления** — shutdown-proof пишется всегда; реентрантный `ExitAsync` идемпотентен; нет откат-шторма. Пин: задача 9 (RED+contrast пара верификатора).
3. **Падение/остановка процесса в 6 хостах** — причина (ObserverError) попадает в diagnostic.log, а не тишина. Пин: задача 11.
4. **Ошибка/запрос подтверждения подписки** — `SubscriptionSecurityApprovalRequiredException` доходит до пользователя, не маскируется catch-ом; merge профилей сохраняет результаты тестов/трафик. Пин: задачи 13, 21.
5. **Tor «Ready» при мёртвом HTTPS и исчерпании 6-мин бюджета** — пользователь видит реакцию (перезапуск/пометка цикла), не «подключено» в пустоту. Пин: задача 17.

---

### Task 1: Baseline — suite + снимок дерева

**Files:**
- Create: `.review/FIX-LOG.md` (журнал фиксов: задача | файлы | тесты | вердикт)
- Create: `.review/fix-baseline/files/<relative-путь>/…` — копия каждого файла из списков «Files» всех задач (tracked И untracked) + `.review/fix-baseline/MANIFEST.sha256` + `.review/fix-baseline/status.txt`

**Interfaces:**
- Produces: baseline-число suite для гейтов волн (ФАКТ: 2052/43/2095, имена 43 в FIX-LOG); снимок для финального diff-обзора. [выполнено T1]

- [ ] **Step 1: Запустить полный suite на хосте**

Run: `dotnet test tests\NetCat.Tests\NetCat.Tests.csproj` (env: DOTNET_ROLL_FORWARD=LatestMajor; DOTNET_CLI_TELEMETRY_OPTOUT=1)
Expected: 2075/2075 passed. ФАКТ T1: 2052/43/2095 (+20 тестов в derive, tor-семейство GREEN после переподписи); расхождение зафиксировано в FIX-LOG, 43 имени классифицированы ДО фиксов (R7). [выполнено T1]

- [ ] **Step 2: Снимок дерева (file-copy, не git diff)**

Собрать все пути из «Files» всех задач плана → скопировать в `.review/fix-baseline/files/` (сохранить относительную структуру); SHA256 каждого файла → `MANIFEST.sha256`; `git status --porcelain > .review/fix-baseline/status.txt`; инициализировать FIX-LOG.md (таблица: Task | Files | Test | Result). Per-task diff вперёд: `git diff --no-index .review/fix-baseline/files/<rel> <rel>`.

- [ ] **Step 3: Запись в FIX-LOG**

Строка baseline: дата, число passed, **фактический HEAD (`git rev-parse HEAD` — a734681 на 2026-12-12; ревью шло по b435190f — 5 коммитов сдвинули RouterService/RuntimeCoordinator/RuntimeInterfaces/RuntimeOrchestration/RuntimePlanner + добавили StuckDial* → citation-check особенно для T11/T12/T16)**, COMMIT-политика (без коммитов, file-copy baseline), правило citation-check на все задачи.

---

### Task 2: Релизный конвейер — UPD-2a (P1) + UPD-2b/2c/2d/2e

**Findings:** UPD-2a P1 (главный пункт; `.review/findings/UPD-2.md`), UPD-2b P2, UPD-2c P2, UPD-2d P2, UPD-2e P2. Слияния: UPD-2b ← SEC-6b/6c; UPD-4m ← UPD-2g (вне объёма).

**Files:**
- Modify: `scripts\Build-Release.ps1` (вызов Build-Test :→ Pack-Portable; БЕЗ Sign-Release; финальный Write-Output уже врёт «Signed assets prepared»)
- Modify: `scripts\Build-Test.ps1:15` (порядок; :6-8 предпроверка без tor → UPD-2c)
- Read: `scripts\Sign-Release.ps1` (param Executable/Thumbprint/SignTool; signtool + Get-AuthenticodeSignature Valid), `RELEASE_GUIDE.md:55` (корень репо; ручной обход), `src\NetCat.Updater\PublisherTrust.cs:26-29`, `src\NetCat.Updater\PortableUpdate.cs:60` (RequireSamePublisher)
- Modify: `src\NetCat.ReleaseTool\Program.cs:12,26` (корень через пять `..` → явный `-Root` параметр; UPD-2b)
- Modify: `scripts\Fetch-TelegramHeadless.ps1:38` (certifi без версии → пин + `--require-hashes`; UPD-2d; сверка с `src\NetCat.Engine\PackageComponentAllowlist.json:102-115,140-145,408-420`)
- Modify: `scripts\Pack-Portable.ps1:82-86,129` + `scripts\Write-PackageManifest.ps1:38` (порядок «подписать → хэш → манифест → zip»)

**Approach:** В Build-Release.ps1 между Build-Test и Pack-Portable вставить вызов Sign-Release.ps1 для `artifacts\NetCat-$Version\NetCat.exe`; параметры Thumbprint/SignTool — проброс через param Build-Release (или автопоиск в сертифицированном хранилище с внятной ошибкой; решить по RELEASE_GUIDE.md:55). UPD-2e: switch `-Clean` вместо голого throw при существующих каталогах. UPD-2c: tor в предпроверку Build-Test.

**Test:** **Хост — статически** (round-trip с реальной подписью на хосте невозможен: сертификат — секрет, не читаем; self-signed не пройдёт WinVerifyTrust без добавления в доверенные корни = правка хранилища = изменение живой системы): порядок шагов «подпись → хэш → манифест → zip» в скриптах; Build-Release падает, если exe не подписан. **VM — полный цикл** (T24 Step 4, обязательно для P1): `Build-Release -Version <Version из Directory.Build.props> -CandidateConfirmed [-Clean]` → Get-AuthenticodeSignature Valid; манифест/zip хэши после подписи; ReleaseTool release-режим на получившемся пакете проходит верификацию подписи (паттерн ReviewFakeUpdateTests.cs:126-133) + `RequireSamePublisher` живьём.

- [ ] **Step 1: Прочитать findings/UPD-2.md (UPD-2a..2e) + RELEASE_GUIDE.md:40-70 + Build-Test.ps1/Pack-Portable.ps1 целиком**
- [ ] **Step 2: Зафиксировать текущее поведение** — прогон Build-Release до правки (ожидаемый throw/неподписанный exe) записать в FIX-LOG
- [ ] **Step 3: Правка Build-Release.ps1** (Sign-Release между Build-Test и Pack-Portable; -Clean; проброс/поиск сертификата)
- [ ] **Step 4: Правки UPD-2b..2e** (ReleaseTool -Root; Build-Test tor-предпроверка; certifi пин + --require-hashes)
- [ ] **Step 5: Статическая проверка хоста** (порядок шагов; падение на неподписанном exe) + `dotnet test --filter "FullyQualifiedName~ReleaseTool|PortableUpdate"`; полный round-trip — в T24 Step 4 (VM, обязательно для P1)
- [ ] **Step 6: Suite-гейт волны A** + запись в FIX-LOG

---

### Task 3: Скрипты приёмки — UPD-4a/4b/4i/4q/4r (+ слияния M9: ERR-11a/11b/11m, ERR-8a..8x)

**Findings:** UPD-4a P2 (LIVE подтверждён на VM: Copy-Item поверх живого 169-МБ exe → IOException), UPD-4b P2 (M9-тема «код выхода напе-ред», 32 weak exit-gate места по variant-analysis — в этот план входит базовый кластер), UPD-4i P2, UPD-4q P2, UPD-4r P2.

**Files:**
- Modify: `scripts\verification\Run-Candidate30-Acceptance.ps1:30,34` (Status="SUCCESS" без `$LASTEXITCODE`)
- Modify: `scripts\verification\Test-Candidate26-Startup.ps1:39,61,66,68` ($ovpnReady вместо $ready; `openvpn-route-journal.json` → `openvpn-route.json` — код пишет именно его, `src\NetCat.Network\OpenVpnService.cs:356`), `:19` (Stop-Process защита)
- Modify: `scripts\verification\Run-PreFlight.ps1:17`, `scripts\verification\Test-OpenVpnStandaloneProbe.ps1:14` (Stop-Process -Force по именам: защита «не на хосте», полный список winws/tor/lyrebird)
- Modify: `scripts\verification\Deploy-Candidate26.ps1:29` (скопировать шаг остановки процессов из `scripts\verification\Deploy-Candidate28.ps1:15`)

**Approach:** Точечные правки токенов/имён + общий паттерн: каждая приёмочная скрип-проверка проверяет `$LASTEXITCODE` дочернего и пробрасывает nonzero; Stop-Process — только на госте (флаг/environment) и полным списком имён. **Объём:** variant-analysis насчитал 32 weak exit-gate места (21 скрипт) — в план входит базовый кластер C26/C30/PreFlight/Probe/Deploy-C26; остальные места = backlog (волна ОТЛОЖИТЬ), не блокируют задачу.

**Test:** Парс-чек каждого скрипта на хосте (`[System.Management.Automation.Language.Parser]::ParseFile`) + статический grep «Status = "SUCCESS"» только после exit-check. **Прогон Run-PreFlight на хосте невозможен и не нужен**: :7 требует `artifacts\NetCat-1.0.0-beta.1-Candidate26\NetCat.exe` (на хосте нет), :12 — `VM_win11` (нет; гость — VM11), :17 Stop-Process выполняется внутри guest-сессии (не на хосте — но правило «живую систему с хоста не трогаем» держится). Полный прогон — только в VM-контексте (после сборки C26-артефакта).

- [ ] **Step 1: Прочитать findings/UPD-4.md (4a,4b,4i,4q,4r) + stage3/verifier.md (UPD-4a раздел)**
- [ ] **Step 2: Правки по файлам (above anchors)**
- [ ] **Step 3: Парс-чек всех изменённых скриптов** (`[System.Management.Automation.Language.Parser]::ParseFile`)
- [ ] **Step 4: Статический grep**: «Status = "SUCCESS"» только после проверки `$LASTEXITCODE`; Stop-Process-списки полные (winws/tor/lyrebird) + FIX-LOG (full-run Run-PreFlight отложен в VM: нужен C26-артефакт + имя VM)

---

### Task 4: Малое закаливание — SEC-1c, SEC-1d, SEC-4g, SEC-2c, SEC-3c

**Findings:** SEC-1c P3 (2 строки), **SEC-1d P3 + слияние SEC-7c** (ПОДТВЕРЖДЕН ЖИВЬЁМ на VM: schtasks-фолбэк даёт execTimeLimit=PT72H/startWhenAvailable=False против COM-пути PT0S/True), SEC-4g P3 (1 строка), SEC-2c P3 (fail-open → throw; закрывает SEC-6e/SEC-7d), SEC-3c P3.

**Files:**
- Modify: `src\NetCat.Core\SettingsStore.cs:61` — клэмп `TestTimeoutSeconds ≤ 0` при Load (путь ReadProtectedSettings → Load; RepairSelections рядом)
- Modify: `src\NetCat.Core\AutostartService.cs:250-291` (TrySchtasksCreate) — **SEC-1d**: ExecutionTimeLimit (schtasks-фолбэк: `/DU` или эквивалент; COM-путь :187 уже PT0S), асинхронное чтение stdout/stderr (:283-284 последовательные ReadToEnd — SEC-7c латентный deadlock), таймаут процесса + вынос сборки аргументов в чистую функцию (тестируемость без Task Scheduler)
- Modify: `src\NetCat.UI\JournalActionFeedback.cs:78` — добавить `Win32Exception` в фильтр `Open` по аналогии с `OpenTelegramProxy`
- Modify: `src\NetCat.Engine\PackageStagingValidator.cs:162` (доп. 59, 226, 84, 155) — пустой allowlist → `throw` вместо fail-open
- Modify: `src\NetCat.Updater\RecoveryChannel.cs:57` — catch расширить: `InvalidOperationException`/`Win32Exception` («оригинал уже вышел» — нормальный сценарий канала восстановления)

**Test:** новые юнит-тесты: (a) SettingsStore.Load с TestTimeoutSeconds=0/-1 → клэмп; (b) PackageStagingValidator с пустым allowlist → throws; (c) RecoveryChannel: «оригинал вышел» → не fatal. (d) SEC-4g — существующие тесты JournalActionFeedback. (e) SEC-1d: построение аргументов фолбэка вынесено в чистую функцию (например `internal static IList<string> BuildSchtasksCreateArgs(...)`) — тест проверяет строку аргументов (наличие `/DU`-эквивалента ExecutionTimeLimit и StartWhenAvailable); **реальный schtasks на хосте не запускается** (Task Scheduler — живая система), сравнение с PT72H остаётся за VM-приёмкой.

- [ ] **Step 1: Написать падающие тесты (a,b,c,e) в tests\NetCat.Tests\ (новый файл ReviewFixesTask4Tests.cs)**
- [ ] **Step 2: Прогон — убедиться что падают**
- [ ] **Step 3: Правки 5 файлов (SEC-1d — по образцу COM-пути :185-191)**
- [ ] **Step 4: Прогон тестов + suite-гейт волны B (после задач 3-7)**

---

### Task 5: SEC-1f — DefaultDllImportSearchPaths ×3 сборки

**Findings:** SEC-1f P3 (закрывает SEC-4i, SEC-5j). Якорь: `src\NetCat.Core\WindowsExecutableTrust.cs:82` (DllImport wintrust.dll).

**Files:**
- Modify: AssemblyInfo (или csproj `<AssemblyAttribute>`) NetCat.Core, NetCat.UI, NetCat.Network — `[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(DllImportSearchPath.System32)]`

**Approach:** Один атрибут на сборку. **Grep выполнен (2026-12-12): все DllImport во всём репо = 10 System32-DLL** (advapi32, crypt32, dwmapi, iphlpapi, kernel32, ntdll, shell32, user32, wintrust, wtsapi32) — атрибут безопасен, DLL рядом с exe ни одна не вызывается. WinDivert/Wintun — через LoadLibrary/NativeLibrary (`WinDivertDriverCleanup.cs:88-168`, `WintunAdapter.cs:19-37`), атрибут на них не влияет. Объём — 3 сборки по находке (Core/UI/Network); DllImport есть также в Engine/Updater — вне объёма SEC-1f, отметить в FIX-LOG (решение о расширении — отдельно).

**Test:** suite (DllImport-резолв не ломается) + существующие trust-тесты (WindowsExecutableTrust).

- [ ] **Step 1: grep всех DllImport в трёх сборках**
- [ ] **Step 2: Атрибуты**
- [ ] **Step 3: `dotnet build` + trust-тесты**

---

### Task 6: ERR-7q + ERR-11c — единый источник ReleaseHash

**Findings:** ERR-7q P3, ERR-11c P2 (merge W2: одна пара констант). Verifier: обе развилки → ConfirmedFail (Manual-стадия).

**Files:**
- Modify: `tests\NetCat.Tests\VerificationModel.cs:13` («2671DB7C…») и `:245`
- Modify: `scripts\verification\Measurements.ps1:2` («C14B5FAC…»)
- Read: `scripts\verification\Invoke-GuestStage.ps1:61`, `.review/findings/ERR-7.md` (7q), `.review/findings/ERR-11.md` (11c), `.review/stage3/verifier.md` (ERR-11c)

**Approach:** Установить КАКОЕ значение верно (какой артефакт хэшируется — прочитать verifier.md) и сделать один источник истины: константа VerificationModel читается из Measurements.ps1 (или наоборот — общий файл-константа, например `scripts\verification\release-hash.txt`). Развилки :13 и :245 — синхронизировать.

**Test:** тест VerificationModel, сравнивающий константу с эталоном; прогон Measurements.ps1-проверки (если исполним на хосте).

- [ ] **Step 1: Прочитать 7q/11c + verifier-раздел; определить верное значение**
- [ ] **Step 2: Падающий тест (константа ≠ эталон)**
- [ ] **Step 3: Единый источник + правки**
- [ ] **Step 4: Зелёный тест**

---

### Task 7: ERR-3h — layout-путь LifetimeProbe (+ отсев всей семьи ERR-2a..2p)

**Findings:** ERR-3h P2 (verifier подтвердил: NetCat.LifetimeProbe.exe требует собранного соседнего проекта; Debug-копия есть). ERR-2a/2c — FALSE в cite-check: файл `NovemberSocketTests.cs` существует, но 117 строк, якоря :231-321 вне файла → **галлюцинация подтверждена, фикса нет** (запись в FIX-LOG). **ERR-2d..2p проверены по запросу (2026-12-12): вся семья ERR-2a..2p — мёртвые якоря**: 12 файлов NOT FOUND по всему репо (ProxyEndpointTests, RouterServiceTests, SettingsStoreTests, SubscriptionSchedulerTests, SmokeHarness, ProxyDiagnostics, ResourceProbe, RuntimeCoordinatorTests, SignedComponentUpdatesTests, TelegramTests, StateObservationLogTests, ProcessHostTests), 3 OVER (a/c — NovemberSocketTests 117 < 243/268; o — TcpListenerRecoveryTests 94 < 125), единственный живой — ERR-2l (RuntimeInterfaces.cs:30-45 ≤ 118) → **вся семья в BACKLOG** одной записью в FIX-LOG (ERR-2l — перепроверить цитату, если всплывёт).

**Files:**
- Modify: `tests\NetCat.Tests\Candidate32FinalAuditTests.cs:23-26`

**Approach:** Робастное разрешение пути к соседнему проекту (AppContext.BaseDirectory → ../../NetCat.LifetimeProbe/bin/... с fallback) ИЛИ SkippableFact/Skip.IfNot при отсутствии сборки (паттерн из репо — поискать существующие пропуски).

**Test:** Candidate32FinalAuditTests проходят и на хосте, и при отсутствии Debug-копииLifetimeProbe (skip).

- [ ] **Step 1: Прочитать находку + verifier.md (ERR-3h)**
- [ ] **Step 2: Правка пути/skip**
- [ ] **Step 3: Прогон класса тестов**

---

### Task 8: M1 — fire-and-forget Telegram (CONC-2a + CONC-3c + CONC-4l)

**Findings:** CONC-2a P2 (v2 ЧИНИТЬ СЕЙЧАС; M1 = 2a+3c+4l по judge), CONC-4l P3 («обёртка с try/catch и логом, 5 строк»), CONC-3c (слит). Связь: NET-6a (задача 18), TelegramService-семейство.

**Files:**
- Modify: `src\NetCat.UI\App.xaml.cs:205` — `() => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None)` → обёртка try/catch + лог (Stage/Logger), без unobserved exception
- Read: `src\NetCat.UI\MainViewModel.cs:1176-1187`, `src\NetCat.Network\TelegramService.cs:31,43,51,75`, `src\NetCat.UI\MainWindow.xaml.cs:833-837`

**Test:** suite + (если дёшево) тест: SetTelegramEnabledAsync бросает → исключение не утекает из fire-and-forget (паттерн TaskTracker/observation — решить по коду).

- [ ] **Step 1: Прочитать CONC-2.md (2a), CONC-4.md (4l), merge M1 в REPORT.md:122-130**
- [ ] **Step 2: Обёртка в App.xaml.cs:205 + лог**
- [ ] **Step 3: Suite-гейт волны C (после задач 8-12)**

---

### Task 9: Единый exit-gate — CONC-3a + ERR-9b (+ слияния CONC-2b/2c/2k, CONC-3b, UPD-3c)

**Findings:** CONC-3a P2 (v1 ЧИНИТЬ; ВОСПРОИЗВЕДЕН верификатором: реентрантный ExitAsync №2 обнуляет gate до Interlocked.Exchange → proof теряется → IOException), ERR-9b P2 (синхронный `VM.FlushDesiredState()` MainWindow.xaml.cs:1168 — сверить с цепочкой 2c/3a). Верификатор: non-race порядок — proof пишется (GREEN-контраст).

**Files:**
- Modify: `src\NetCat.UI\MainViewModel.cs:1202,1204` (два писателя gate-поля) + `:1844` (Interlocked.Exchange)
- Modify: `src\NetCat.UI\MainWindow.xaml.cs:1161-1176` (:1168 FlushDesiredState синхронно — упорядочить с дренажом)
- Create (выжимка из worktree): `tests\NetCat.Tests\ReviewFakeUpdateTests.cs` — **только пара CONC-3a**: `ReentrantExitDuringUpdateDrainLosesShutdownProof` (:479-513) + `UpdateExitFirstKeepsShutdownProofAndAuthorizesRestart` (:517-527) + необходимые usings/helpers; источник `C:\Users\akap\AppData\Local\Temp\opencode\netcat-verify\tests\NetCat.Tests\ReviewFakeUpdateTests.cs`; RED-тройка и GREEN-характеризации импортируются в T23 (гейты волн C–E: 0 падений)

**Approach:** Единый exit-gate: одно владеющее устройство (Interlocked-флаг/semaphore) вместо поля с двумя писателями; второй ExitAsync ждёт/идемпотентен вместо обнуления; FlushDesiredState — в Drain-последовательности, не после. Точную форму выбрать по коду (:1844 контекст) — вердикт уже сузил: гонка «обнуление до Exchange».

**Test:** RED-пара верификатора: `ReentrantExitDuringUpdateDrainLosesShutdownProof` (RED → GREEN) + `UpdateExitFirstKeepsShutdownProofAndAuthorizesRestart` (остаться GREEN). Остальных тестов файла в main-tree на момент T9 нет (добавятся в T23).

- [ ] **Step 1: Импортировать в main tree только пару CONC-3a; прогнать — 1 RED / 1 GREEN (базовая линия верификатора)**
- [ ] **Step 2: Прочитать CONC-3.md (3a/3b) + ERR-9.md (9b) + verifier-fakeupdate.md (CONC-3a)**
- [ ] **Step 3: Правка exit-gate (MainViewModel/MainWindow)**
- [ ] **Step 4: Прогон ReviewFakeUpdateTests — пара CONC-3a GREEN**
- [ ] **Step 5: Suite-гейт (входит в волну C)**

---

### Task 10: ProcessHost — гонки ридеров + вариант таймаута (CONC-1a + CONC-4a; variant RecoveryChannel.cs:55)

**Findings:** CONC-1a P2 (корень ISE/гонок старта-остановки ридеров; «один фикс закрывает семейство; перед правкой сверить с SEC-2a»), слияние CONC-4a. Варианты от верификатора: `RecoveryChannel.cs:55` (90с WaitAsync, TimeoutException убегает; catch :57 — только ArgumentException) и `PortableUpdate.cs:360-361` (40с smoke-ожидание) — опорная правильная форма `ProcessHost.cs:181-193` (TimeoutException ловится: kill + повторное ожидание).

**Files:**
- Modify: `src\NetCat.Engine\ProcessHost.cs:190-193` (связь: :158, :85, :175, :196, :89)
- Modify: `src\NetCat.Updater\RecoveryChannel.cs:55-67` (ловить TimeoutException → death-обработка задания: update.lock/Recover/перезапуск по образцу :181-193)
- Read: `src\NetCat.Updater\PortableUpdate.cs:360-368` (smoke-ожидание; контекст)

**Test:** юнит-тест на гонку ридеров (старт+стоп concurrently — без ISE); RecoveryChannel: таймаут родителя → recovery-задание умирает АККУРАТНО (lock/Recover), не «голым» исключением.

- [ ] **Step 1: Прочитать CONC-1.md (1a) + CONC-4.md (4a) + DECISIONS:29 (сверка с SEC-2a)**
- [ ] **Step 2: Падающие тесты**
- [ ] **Step 3: Правки ProcessHost + RecoveryChannel**
- [ ] **Step 4: Зелёные тесты**

---

### Task 11: ERR-10f — ObserverError у 6 продакшн-хостов

**Findings:** ERR-10f P2 (v2 ЧИНИТЬ СЕЙЧАС; «главная продуктовая находка вне P1», REPORT.md:70-71): канал `ObserverError` (ProcessHost.cs:163) есть, но НЕ подключён ни в одном из 6 хостов; подписки только в тестах → 15-секундные остановки в diagnostic.log без причины.

**Files:**
- Modify: `src\NetCat.Engine\ProcessHost.cs:163` (константа/вызов —read-only, канал уже есть)
- Modify (подписки): `src\NetCat.Network\RouterService.cs:90`, `src\NetCat.Network\OpenVpnService.cs:17`, `src\NetCat.Network\OpenVpnSidecar.cs:11`, `src\NetCat.Network\TelegramService.cs:8`, `src\NetCat.Network\ZapretService.cs:76`, `src\NetCat.Network\TorService.cs:276` — подписать ObserverError → лог в diagnostic (существующий логгер хоста)

**Approach:** Единый паттерн подписки (helper/extension, чтобы 6 хостов не разошлись); лог с именем процесса + причиной; без глотания (внутренний try/catch канала уже есть :163).

**Test:** тест: хост с фейковым ProcessHost, порождающим ObserverError → лог содержит причину (или прямой unit на хост-конструктор с подпиской). Suite-тесты, уже подписанные в тестах, не ломать.

- [ ] **Step 1: Прочитать ERR-10.md (10f) + ProcessHost.cs:150-200**
- [ ] **Step 2: Подписки в 6 хостах (единый паттерн)**
- [ ] **Step 3: Тест + suite**

---

### Task 12: CONC-5a — TunHealthTracker per-observer (DI)

**Findings:** CONC-5a P2 (статический трекер разделяют наблюдатели → счётчики/решения восстановления неточны; «экземпляр на наблюдателя через DI»). Слияния: NET-2c, NET-3d.

**Files:**
- Modify: `src\NetCat.Network\NetworkRecovery.cs:278,290,307`; `src\NetCat.Network\PhysicalNetworkMonitor.cs:83`; `src\NetCat.Network\RuntimeCoordinator.cs:330-361,584-585,1076-1082`

**Approach:** Статический класс → экземпляр, создаваемый наблюдателем (конструктор/DI-контейнер, который уже использует RuntimeCoordinator); точки роста счётчиков — на наблюдателя. Обратная совместимость публичного API — проверить по callers.

**Test:** юнит: два наблюдателя → независимые счётчики (восстановление одного не портит решение другого).

- [ ] **Step 1: Прочитать CONC-5.md (5a) + точки из индекса**
- [ ] **Step 2: Падающий тест независимости**
- [ ] **Step 3: Рефакторинг в экземпляр**
- [ ] **Step 4: Зелёный тест + suite (гейт волны C)**

---

### Task 13: SubscriptionScheduler — политика исключений + ревизия + dictionary (NET-1a + ERR-10a + NET-1b + NET-1i)

**Findings:** NET-1a P2 (catch(Exception) в планировщике проглатывает всё; проверить, что `SubscriptionSecurityApprovalRequiredException` (NET-1o, наследник IOException) не теряется), ERR-10a P2 (v2; ТОТ ЖЕ якорь SubscriptionScheduler.cs:67-72), NET-1b P2 (approvedRevision ?? Snapshot.Revision — ревизия в момент применения, оптимистичная конкуренция теряет смысл), NET-1i P3 (Dictionary из тика и UI). Слияние: NET-1i ← CONC-4j.

**Files:**
- Modify: `src\NetCat.Network\SubscriptionScheduler.cs:67-72` (фильтр/политика: ApprovalRequired — наружу/пользователю, остальные — лог+failed), `:12-13,17,34` (ConcurrentDictionary или lock)
- Modify: `src\NetCat.UI\MainViewModel.cs:1526` (NET-1b: ревизия фиксируется при проверке, применяется с ней)

**Test:** юнит-тесты: (a) ApprovalRequired из тика → пользовательский путь (не «failed(... прежнее сохранено)»); (b) ревизия: проверка при R1, применение при R2 → конфликт обрабатывается; (c) concurrent tick+UI — без повреждения.

- [ ] **Step 1: Прочитать NET-1.md (1a,1b,1i,1o) + ERR-10.md (10a)**
- [ ] **Step 2: Падающие тесты (a,b)**
- [ ] **Step 3: Правки**
- [ ] **Step 4: Зелёные тесты**

---

### Task 14: NET-2a — супервизор CorporateDnsGuard

**Findings:** NET-2a P2: четыре fire-and-forget цикла не перезапускаются — упавший молча отключает защиту DNS.

**Files:**
- Modify: `src\NetCat.Network\CorporateDnsGuard.cs:79,180-196,206-210`
- Read (паттерн): `src\NetCat.Network\TcpListenerRecovery.cs:18-28`

**Approach:** Супервизор с логом и перезапуском цикла (паттерн TcpListenerRecovery или существующий ProcessHost-подход); падение → лог + restart с backoff.

**Test:** юнит: цикл бросает → перезапускается (счётчик рестартов), лог содержит причину.

- [ ] **Step 1: Прочитать NET-2.md (2a) + TcpListenerRecovery**
- [ ] **Step 2: Падающий тест (fault-injection)**
- [ ] **Step 3: Супервизор**
- [ ] **Step 4: Зелёный тест**

---

### Task 15: NET-3c — единый хелпер accept/serve цикла

**Findings:** NET-3c P3 (цикл умирает на Win32Exception и других вне фильтра — «порт занят, соединения не принимаются»). Слияния: CONC-5c, NET-5d.

**Files:**
- Modify: `src\NetCat.Network\GuardedDirectGateway.cs:94,122,159,220`; `src\NetCat.Network\LocalListener.cs:71,92`

**Approach:** Один хелпер цикла: логировать исключение, продолжать/перезапускать accept (не умирать на Win32Exception); применить в 6 точках.

**Test:** юнит: listener с занятым портом/броском → цикл жив, лог есть.

- [ ] **Step 1: Прочитать NET-3.md (3c) + CONC-5.md (5c) + NET-5.md (5d)**
- [ ] **Step 2: Хелпер + применения**
- [ ] **Step 3: Тест + suite (гейт волны D — после задач 13-18)**

---

### Task 16: NET-4a + NET-4b — OpenVpnRetryController (один PR по вердикту)

**Findings:** NET-4a P2 (контроллер), NET-4b P2 (RecordSuccess не сбрасывает manualAttempt — дешёвый баг конечного автомата, влияет на ретраи).

**Files:**
- Modify: `src\NetCat.Network\OpenVpnRetryController.cs:40-45,47,149-153` (4a), `:87-92,107-112,191` (4b)
- Read: `src\NetCat.Network\RuntimeCoordinator.cs:106,739-756,1211-1212` (потребители)

**Test:** тест-набор конечного автомата: success после manual attempt → manualAttempt сброшен (следующий retry — обычный backoff); существующие retry-тесты не регрессировать.

- [ ] **Step 1: Прочитать NET-4.md (4a,4b); условие: цитаты подтверждены в коде (OpenVpnRetryController.cs:40-45,47,149-153; :87-92,107-112,191) — иначе ОТЛОЖИТЬ, без фикса**
- [ ] **Step 2: Падающий тест (4b-автомат)**
- [ ] **Step 3: Правки контроллера**
- [ ] **Step 4: Зелёный тест**

---

### Task 17: NET-5a + NET-5b — Tor: реакция на мёртвый HTTPS + бюджет каскада

**Findings:** NET-5a P2 («детектор есть, реакции нет: пользователь видит «подключено», а трафика нет» — нужна реакция: перезапуск или пометка следующего цикла), NET-5b P2 (общий лимит 6 минут может истечь раньше каскада до Meek → терминальная ошибка без попытки; нужен резерв времени или лимит на стадию).

**Files:**
- Modify: `src\NetCat.Network\TorService.cs:21,464-466,898-902` (5a), `:56,419-424,524,660-666` (5b)
- ВАЖНО: TorService.cs — untracked WIP-файл (тор-слой 11.12) — править на месте, не пугаться.

**Test:** юнит: детектор мёртвого HTTPS-пути → реакция (перезапуск/пометка) вызывается; бюджет: каскад с Meek на исходе общего лимита → резерв/стадиальный лимит даёт попытку. Интеграционные Tor-тесты (10 GREEN после переподписи) не регрессировать.

- [ ] **Step 1: Прочитать NET-5.md (5a,5b) + vm-run-plan.md (tor root-cause — контекст)**
- [ ] **Step 2: Падающие тесты реакции/бюджета**
- [ ] **Step 3: Правки TorService**
- [ ] **Step 4: Зелёные тесты + Tor-классы (`--filter "FullyQualifiedName~Tor"`)**

---

### Task 18: NET-6a + NET-6b — Telegram secret + zapret-отмена

**Findings:** NET-6a P2 (v2 ЧИНИТЬ СЕЙЧАС: автогенерация TelegramWsSecret при старте TelegramService.cs:33 нарушает предсказуемость/перезапуск в связке с CONC-4b и CONC-2a/задача 8), NET-6b P2 (v2: условие отмены ZapretService.cs:617-620 при проверке/очистке состояния).

**Files:**
- Modify: `src\NetCat.Network\TelegramService.cs:33` (secret: генерировать один раз/персистить/или явная политика перезапуска — решить по findings; **если персистить — с защитой (DPAPI/ACL), без записи в логи и diff; сам файл секрета не читать**); условие Step 1: находка не подтверждается кодом → ОТЛОЖИТЬ, без фикса
- Modify: `src\NetCat.Network\ZapretService.cs:617-620` (условие отмены)

**Test:** юнит: перезапуск Telegram-сервиса → secret стабилен (или предсказуемая политика); zapret: отмена при проверке/очистке → корректный выход без dangling.

- [ ] **Step 1: Прочитать NET-6.md (6a,6b)**
- [ ] **Step 2: Тесты**
- [ ] **Step 3: Правки**
- [ ] **Step 4: Зелёные тесты + suite (гейт волны D)**

---

### Task 19: SEC-4a — ретрай пайпа при второй инстанции

**Findings:** SEC-4a P2: вторая инстанция получает ложное «другая сессия/пользователь» — при hidden-autostart окно не появится.

**Files:**
- Modify: `src\NetCat.UI\App.xaml.cs:56-60` (ShowExistingAsync → MessageBox): ретрай подключения к пайпу ~10 с перед выводом сообщения.

**Test:** юнит/интеграционный тест пайпа (если Infrastructure пайп-тестируем — иначе characterization по коду + VM-наблюдение; vm-run-plan: «интервал от захвата мьютекса до старта пайпа на холодном старте» — было в списке VM-проверок).

- [ ] **Step 1: Прочитать SEC-4.md (4a) + App.xaml.cs:40-90**
- [ ] **Step 2: Ретрай-цикл (10 с, интервал — по коду пайпа)**
- [ ] **Step 3: Тест/верификация + FIX-LOG**

---

### Task 20: SEC-4f — удалить мёртвый дубль трея

**Findings:** SEC-4f P3: `TrayIntegration` не инстанцируется нигде (grep: единственный пользователь — статический вызов CreateMenu?); «перенести CreateMenu и удалить класс (убедиться, что нет рефлексии)».

**Files:**
- Modify/Delete: `src\NetCat.UI\TrayIntegration.cs:7` (перенести CreateMenu в реального пользователя; удалить класс)

**Test:** `dotnet build` + suite (grep-контроль рефлексии: `Type.GetType|Activator` по TrayIntegration).

- [ ] **Step 1: grep всех упоминаний TrayIntegration (src+tests+reflexия)**
- [ ] **Step 2: Перенос + удаление**
- [ ] **Step 3: Build + suite**

---

### Task 21: SEC-1j — merge профилей сохраняет [JsonIgnore]-поля

**Findings:** SEC-1j P3: трёхсторонний merge через JSON теряет [JsonIgnore]-поля (результаты тестов и трафика всех затронутых профилей) при каждом обновлении подписки и failover. Слияние: NET-1k.

**Files:**
- Modify: `src\NetCat.Core\ProfileSettingsMerge.cs:28` (Deserialize<Profile> без учёта ignored-полей живого профиля)

**Approach:** Merge должен сохранять live-поля, которые JSON-сериализация не покрывает ([JsonIgnore]: результаты тестов, трафик) — точечное перенесение полей из live-экземпляра в результат.

**Test:** round-trip тест: live-профиль с заполненными TestResults/Traffic + merge → поля сохранены.

- [ ] **Step 1: Прочитать SEC-1.md (1j) + NET-1.md (1k) + ProfileSettingsMerge.cs целиком**
- [ ] **Step 2: Падающий round-trip тест**
- [ ] **Step 3: Правка merge**
- [ ] **Step 4: Зелёный тест**

---

### Task 22: UPD-3b — читатель last-update.txt

**Findings:** UPD-3b P2: `last-update.txt` пишется (PortableUpdate.cs:317-321), но не читается — исход обновления пользователю не доставляется. Нужен читатель при старте (показать и удалить).

**Files:**
- Modify: `src\NetCat.Updater\PortableUpdate.cs:317-321` (писатель — контекст)
- Modify: точка старта приложения (`src\NetCat.UI\App.xaml.cs` — после восстановления журнала :74-83) — прочитать, показать (существующий механизм уведомлений/диалога), удалить.

**Test:** юнит: файл есть → прочитан+показан+удалён; файла нет → тишина. (Паттерн показа — найти существующий в UI.)

- [ ] **Step 1: Прочитать UPD-3.md (3b) + App.xaml.cs startup-путь**
- [ ] **Step 2: Читатель + показ + удаление**
- [ ] **Step 3: Тест + FIX-LOG**

---

### Task 23: Журналы обновления — UPD-1b + UPD-1c + UPD-1d (+ варианты)

**Findings:** ВСЕ ВОСПРОИЗВЕДЕНЫ верификатором (`.review/verifier-fakeupdate.md`; RED-тройка импортируется в этой задаче — в T9 импортирована только пара CONC-3a):
- **UPD-1b** P2: после полного Apply корневой `metadata/release-manifest.json` остаётся старой версии — писателя в автопотоке нет (читатели: UpdateJournal.cs:63-64 мёртвая ветка `previous`, PortableUpdate.cs:37; пишет только ReleaseTool Program.cs:106).
- **UPD-1c** P2: перенос папки с незавершённым журналом → `InvalidDataException «Некорректный журнал обновления»` на КАЖДОМ входе (UpdateJournal.cs:99: Root≠Canonical(moved); Recover :105-107; входы App.xaml.cs:74/82 смертельны → Shutdown(1)); чинится только ручным удалением журнала.
- **UPD-1d** P2: пользовательский `Rollback` (ModuleUpdater.cs:1295-1309, журнал не трогает) → `RecoverAll` вечно бросает «Backup компонента изменён» (ComponentInstallJournal.cs:63); журнал не удаляется (удалители: Commit :50, успешный Recover :72); EnsureNoPending блокирует установки (ModuleUpdater.cs:1136).
- **Варианты** (чинить в этой же задаче, где дёшево): UpdateJournal.cs:159 (mёртвый displaced-писатель/удалялитель — UPD-1l P3); ComponentInstallJournal.cs:64,67 (две другие вечные ветки — согласовать с :63).

**Files:**
- Modify: `src\NetCat.Updater\PortableUpdate.cs` (писатель корневого манифеста после Apply ИЛИ осознанное удаление мёртвых веток-читателей — выбрать по findings «как опровергнуть»)
- Modify: `src\NetCat.Updater\UpdateJournal.cs:99,105-107,159`
- Modify: `src\NetCat.Updater\ComponentInstallJournal.cs:63-67`
- Modify: `src\NetCat.Updater\ModuleUpdater.cs:1295-1309` (Rollback согласует журнал) или ComponentInstallJournal (RecoverAll Quarantine вместо вечного throw)
- Modify: `src\NetCat.UI\App.xaml.cs:74,82` (вход: карантин журнала вместо Shutdown(1)? — по findings)

**Test:** RED-тройка ReviewFakeUpdateTests → GREEN: `AutoApplyNeverRefreshesTheRootReleaseManifest` (:181-192), `RenamedFolderWithUnfinishedJournalMustNotKillStartup` (:265-280), `UserRollbackBeforeRecoveryStrandsTheComponentJournal` (:284-302). Полностью импортированный файл (13 тестов) — все GREEN к концу T23.

- [ ] **Step 1: Прочитать UPD-1.md (1b,1c,1d,1l) + verifier-fakeupdate.md (вердикты)**
- [ ] **Step 2: Дополнить ReviewFakeUpdateTests.cs из worktree (RED-тройка :181-192/:265-280/:284-302 + GREEN-характеризации); прогнать — 3 RED подтверждены в main tree (пара CONC-3a уже GREEN с T9)**
- [ ] **Step 3: Правки журналов (1b → 1c → 1d, по одной log-записи на находку в FIX-LOG)**
- [ ] **Step 4: RED-тройка GREEN + полный класс GREEN**
- [ ] **Step 5: Suite-гейт волны F**

---

### Task 24: Финал — полный прогон + отчёты

- [ ] **Step 1: Полный suite на хосте** — ожидание baseline(2095: 2052/43) + все добавленные тесты; новых failed-имён против FIX-LOG = 0 (R7)
- [ ] **Step 2: Diff-обзор** — `git diff --no-index .review/fix-baseline/files/<rel> <rel>` по файлам каждой задачи (берёт и untracked) + `git status` — каждая изменённая файл-задача сопоставлена в FIX-LOG
- [ ] **Step 3: Обновить `.review/REPORT.md`** (секция статуса: фаза фиксов — что закрыто) + `.review/queue.md` (итоговые строки)
- [ ] **Step 4 (ОБЯЗАТЕЛЬНО для P1): VM11 spot-приёмка** — RealAppAcceptance quick-proгон на госте (гейт WIN-7I3AC7OTADD) для P1-пути (UPD-2a подпись → RequireSamePublisher → полный round-trip конвейера из T2 живьём: реальный сертификат в VM-хранилище, WinVerifyTrust)

---

### Task 25: TUN-bind 10013 — быстрый ретрай + gvisor-fallback по счётчику

**Findings:** Живая диагностика 2026-12-12 (вне ревью; отдельная строка FIX-LOG «Диагностика TUN-bind / порты»). Sing-box при рестарте биндит TUN-стек `tcp4 172.29.255.1:0` → изредка **WSAEACCES 10013** (`bind: … forbidden by its access permissions`) → FATAL → процесс выходит за ~8 с → NetCat ждёт **tun-ready-timeout (~14.5 с) после уже мёртвого процесса** → ~21 с на цикл, до ~70 с деградации (3 цикла). Порт-карта (хост): **61.5% TCP-диапазона 62473-65535 = скрытый мёртвый блок 62473-64356** (нет в `netsh excludedportrange`); usable 64357-65535 (~79%). `bind(:0)` осциллирует (drift-probe: all-fail → all-OK за 90 с) — picker иногда садится в мёртвый блок. Dial-волны = тот же **10013** (A/B едины) → gvisor лечит TUN-listener (A), но НЕ dial-source-порты (B).

**Files:** `src\NetCat.Network\RuntimeCoordinator.cs` (ретрай-логика), `src\NetCat.Network\NetworkRecovery.cs` + `PhysicalNetworkMonitor.cs` (счётчик TUN-failed — ТЕ ЖЕ файлы, что T12), `src\NetCat.Network\SingBoxConfig.cs:255` (`stack:"mixed"` → опциональный `gvisor`), config-тесты.

**Approach (две НЕЗАВИСИМЫЕ части):**
1. **Быстрый ретрай** — триггерить на **process exit** (`MAIN_CORE_EXIT unexpected=true`), НЕ на тексте `tun-ready-timeout`, НЕ на Go-строке `forbidden` (locale/версия-зависимы — та же хрупкость, что SEC-7b). **Классификатор = exit code + lifetime процесса (<N с), НЕ парсинг текста.** **Bounded = 3 попытки + jitter, затем существующий backoff** (иначе restart-storm поверх OpenVpnRetryController + watchdog). Процесс падает за ~8 с после Starting → ретрай по exit сжимает цикл ~21 с → ~8 с. **Параметры зависят от длительности bad-фаз** (fine drift-probe, 5s-разрешение): если bad-фазы ≥30 с → после 2 быстрых неудач → gvisor-fallback или ждать выхода фазы. **Дешёвая альтернатива**: pre-flight `bind(:0)` проверка перед запуском sing-box (good-фаза→start, bad→wait 1s; оговорка: probe-success ≠ sing-box-bind-success).
2. **gvisor-fallback по СЧЁТЧИКУ** — «TUN не поднялся N раз подряд → следующая попытка `stack: gvisor`». Счётчик, НЕ текстовый классификатор. gvisor = userspace netstack, НЕТ host ephemeral-listener → 10013 невозможен; цена = CPU/throughput. **FALLBACK, не дефолт.**

**Порядок:** СТРОГО после **T12** (пересечение файлов NetworkRecovery / RuntimeCoordinator / PhysicalNetworkMonitor).

**A/B (VM11, синтетическая резервация):** **Step 0 (ДО A/B):** воспроизвести мёртвый блок в VM11 **реальными занятыми портами** — helper-процесс держит ExclusiveAddressUse-listeners на ~60% dynamic range, затем мерить `bind(:0)`×100. Если baseline-fail < ~30% → модель не воспроизводит хост (synthetic `excludedportrange` НЕ годится: bind(:0) пропускает исключённые диапазоны, а хост-мёртвый блок НЕ в excludedportrange → picker садится в него → 10013). Если модель не воспроизводит → A/B в VM невалиден: либо сузить цель до «gvisor не ломает функциональность + стоит X% CPU» (проверяемо в VM), либо подтверждать failure-effect только коротким host-run с консенс юзера. **A/B (если Step 0 прошёл):** чередование arms (A=mixed, B=gvisor), **≥30 рестартов на arm**, критерии + stop-condition в FIX-LOG ДО запуска. **Stop-condition: arm A первые 10 рестартов < 2 failures → модель не воспроизводит → стоп** (для сильного эффекта ≥9/30 vs 0/30 достаточно). Мерить: FATAL-на-рестарт + CPU/throughput под фиксированной нагрузкой (≥3 прогона/arm, медиана). Функциональные проверки gvisor: UDP, MTU, zapret/winws-сосед, config-tests (SingBoxConfig.cs:255). На хосте — только короткое подтверждающее окно (явный консенс юзера; живую систему не трогаем).

**Test:** (1) unit — ретрай-триггер на process-exit (фейковый exit хоста → немедленный повторный reconcile, не ожидание timeout); (2) unit — счётчик TUN-failed → при N подряд следующая конфигурация содержит `stack: gvisor`; (3) config-string test на `SingBoxConfig.cs:255` (mixed vs gvisor) — прогнать существующие config-тесты (могут сверять строку literal).

**Steps:**
- [ ] **Step 1: Citation-check @HEAD** — якоря RuntimeCoordinator / NetworkRecovery / PhysicalNetworkMonitor (T12-зона) сверены по коду (5 коммитов b435190f→a734681 тронули RuntimeCoordinator).
- [ ] **Step 2: Быстрый ретрай** — триггер на MAIN_CORE_EXIT (unexpected), секунды + jitter + bounded; unit-тест GREEN.
- [ ] **Step 3: Счётчик TUN-failed + gvisor-fallback** — N подряд → `stack: gvisor`; unit-тест GREEN.
- [ ] **Step 4: SingBoxConfig.cs:255** — gvisor как опция (fallback); config-тесты GREEN.
- [ ] **Step 5: A/B в VM11** — синтетическая резервация, ≥30/arm, критерии заранее; вердикт в FIX-LOG.
- [ ] **Step 6: Suite-гейт** + строка FIX-LOG (вердикт A/B, решение fallback-vs-default).

**Открытые вопросы (ждут юзера):** доступ к VM11 для Step 0 (воспроизвести мёртвый блок реальными ExclusiveAddressUse-listeners, measure bind(:0)×100); разрешение на короткий host-run (подтверждающее окно). A/B-протокол подтверждён (≥30/arm, stop-condition, критерии, CPU/throughput ≥3 прогона медиана).

**Уточнения Клода 2026-12-12 (после Step 0 — VM-модель НЕ воспроизводит хост):**
- **Классификатор отказа:** НЕ текст sing-box-лога. Продукт сам делает **bind-зонд через .NET** и смотрит `SocketException.SocketErrorCode == AccessDenied` (код 10013, не локаль/версия Go).
- **Порядок попыток (71% bad):** 1-2 быстрых ретрая → затем **переход на gvisor** (не ожидание ~70с). **Гистерезис:** остаться на gvisor до перезапуска или N минут (не прыгать туда-обратно). Переключение стека — **явно в лог**. Дефолт НЕ меняем.
- **(b) host-run мерить СКВОЗНУЮ:** TUN ready **И реальное соединение через него**, пока зонд подтверждает bad (bind(0.0.0.0:0) падает так же → gvisor убирает только TUN-listener; если исходящие диалы тоже 10013 → gvisor лишь переносит отказ). Дизайн условный по состоянию: ждём BAD → старт mixed → стоп → не выходя из BAD старт gvisor; плечи чередуем; пара валидна только если зонд BAD до и после обоих стартов; ~10 валидных пар; критерии+стоп до запуска; бэкап SHA256 + авто-откат; выяснить, идёт ли сессия агента через тот же стек.
- **(a) VM — относительно:** A vs B на одной VM и одной нагрузке (абсолютный CPU VM на хост не переносится). Функциональность: UDP, MTU + крупные загрузки, zapret (WinDivert) соседство, конфиг-тесты со строковыми сверками SingBoxConfig.
- **Это в основном проблема хоста** (скрытая динамическая резервация WinNAT/HNS; read-only диагностика у пользователя: что установлено + `show dynamicport tcp`). Лечение (winnat restart / HNS reset / откат диапазона) меняет живую систему → решает пользователь.

---

### Task 26: 5000-фикс — продуктовый уровень (watchdog media-stall + авто-nudge + UDP-relay retry + port-зонд)

**Spec:** `.review\HANDOFF-5000.md` (9 разделов — полный root-cause, 6 кандидатов, acceptance) + `.review\FIX-LOG.md` :243-291 (эпизоды #1-#5, лестница nudge, ROOT-FIX хоста).

**Findings:** симптом — панель Discord RTC висит на «5000 ms» (потолок «нет ответа») до ручного rejoin, каждые 10-30 мин. Цепочка: HNS runtime-резервации портов (★moving target, невидимые dead-блоки) → пикер Windows бьётся в WSAEACCES(10013) бёрстами → Go-side sing-box (ретраев нет, не конфигурится) И NetCat-side `RunUdpRelayAsync` (single-shot bind) → тихая смерть медиа-ассоциации → Discord RTC не делает re-ICE сам → 5000. Доказанный nudge-ladder: ✓ kill voice-процесса Discord (5000→124→59-60 БЕЗ rejoina), ✓ rejoin (ручной), ✗ рестарт sing-box, ✗ рестарт winws. Хост-воркэраунд (netsh dynamicport 10000/39152) НЕПЕРЕНОСИМ — юзер запрещает твики Windows на других ПК → фикс на уровне NetCat.

**Scope (6 кандидатов → решения):** C1 **ретрай UDP-relay bind** — паттерн уже в файле (`TryAcquireTcpPort` :703-748: MaxPortAttempts + VPN_PROBE_PORT_ATTEMPT RETRY-лог + ReserveProfilePort); C3 **watchdog media-stall + авто-nudge — ГЛАВНЫЙ** (покрывает тихие смерти; прецедент машины StuckDialDetector/WATCHDOG_STUCK_DIAL; детекция + nudge-surface ИССЛЕДОВАНИЕ: TUN-path rebuild / ping-зонд медиа-пути / notification с одной кнопкой / kill voice-процесса где детектируется); C6 **port-map зонд** на reconcile (N bind(:0) → лог + адаптация; дешёвая телеметрия для других ПК); C4 реестр lease-портов — ВКЛЮЧИТЬ если дёшево (паттерн GuardedVpnPortLease); C2 Go-side — не выражается в конфиге → компенсируется C3/C6; C5 — референс T25 (классификация `SocketException.SocketErrorCode == AccessDenied` — код, не локаль-текст; переиспользовать зонд T25, если готов).

**Files:** Modify: `src\NetCat.Network\GuardedVpnGateway.cs` (:663-674 RunUdpRelayAsync; :703-748 retry-паттерн; :755 GuardedVpnPortLease); watchdog-зона (`StuckDialDetector`/`RouterService`/`RuntimeCoordinator` — citation-check ПОСЛЕ T16, якоря сдвинуты); Test: `tests\NetCat.Tests\ReviewFixesTask26Tests.cs` (новый, TDD: классификация AccessDenied; retry-цикл; детекция/media-stall; nudge-вызов).

**Acceptance (HANDOFF §7):** ПК с дефолтным Windows → stuck-5000 без ручного вмешательства юзера (авто-recovery ИЛИ ноль смертей за сессию); без регрессов (youtube VPN <1с/200, голос <150 мс, port-picker BAD <5%, TUN Healthy); evidence-дисциплина FIX-LOG (Files | Test | Result). A/B на VM11 — по возможности гейта волны D (host-фикс диапазона на VM отсутствует → VM ≈ «другой ПК»).

**Steps:** 1 — прочитать HANDOFF-5000.md + FIX-LOG :243-291 + отчёт T25 (переиспользование зонда/классификатора); 2 — падающие тесты (классификация AccessDenied, retry, nudge); 3 — C1 retry; 4 — C6 зонд (+C4 если дёшево); 5 — C3 watchdog+nudge (сначала исследование nudge-surface, решение в FIX-LOG); 6 — focused (ReviewFixesTask26Tests + классы gateway/watchdog); полный suite — гейт волны D (контролёр).

---

## Волны и гейты

| Волна | Задачи | Гейт |
|---|---|---|
| 0 | T1 baseline | suite зафиксирован: 2052/43/2095 (R7) |
| A | T2 (P1) | round-trip конвейера + suite |
| B | T3–T7 | suite |
| C | T8–T12 | ReviewFakeUpdateTests (пара 3a GREEN) + suite |
| D | T13–T18 | suite + Tor-фильтр |
| E | T19–T22 | suite |
| F | T23 | RED-тройка GREEN + suite |
| финал | T24 | полный suite + diff-обзор |
| post-T12 | **T25** | быстрый ретрай + gvisor-fallback; A/B VM11 (≥30/arm) + suite |
| post-T16 | **T26** | 5000 продуктовый фикс (HANDOFF-5000): watchdog media-stall + авто-nudge + UDP-relay retry + port-зонд; acceptance §7 |

Зависимости: T9 (импорт пары CONC-3a) → T23 (до-импорт RED-тройки); T8 → T18 (связь Telegram); T10/T11 — последовательно (ProcessHost); **one-file — строго последовательно (карта пересечений в Global Constraints)**: T8→T19→T22→T23 (App.xaml.cs), T8→T9→T13 (MainViewModel), T12→T16 (RuntimeCoordinator), T11→T17/T18 (Tor/Telegram/Zapret). Параллельны непересекающиеся: волна B — {T3,T4,T5,T6,T7} без файловых пересечений (≤3 за раз, пример T5∥T6∥T7); волна D — {T14,T16,T21}; волна E — {T20,T21} параллельно T19→T22; **T25 — строго после T12** (пересечение NetworkRecovery/RuntimeCoordinator/PhysicalNetworkMonitor): быстрый ретрай на process-exit + gvisor-fallback по счётчику (TUN не поднялся N раз подряд → stack:gvisor). **T25/T26 — диспатч ПОСЛЕ отчёта T16** (RuntimeCoordinator-цепочка T12→T16; T25↔T26 — RuntimeCoordinator + зонд-инфраструктура → строго T25→T26 последовательно); GuardedVpnGateway (C1) не пересекается с T15 (GuardedDirectGateway/LocalListener).