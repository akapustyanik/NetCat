<!-- stage3 · verifier · 2026-12-11 · completed · дословно из отчёта субагента -->

# VERIFIER — воспроизведения (этап 4, 2026-12-11)

**Worktree:** `C:\Users\akap\AppData\Local\Temp\opencode\netcat-verify` (detached HEAD b435190).
**Важно о состоянии:** main-дерево сильно опережает HEAD (≈150 M + 214 untracked файлов; цитируемые `PackageStagingValidator.cs`, `NovemberLoggingTests`, `RoutingTraceCaptureTests`, `ProcessHostStopAsyncTests`, `GlobalTorUiTests`, `TouchpadScrollTests` в HEAD вообще отсутствуют). Worktree синхронизирован с main-деревом через robocopy (исключены `.git, bin, obj, artifacts, .review, .opencode, NetCat-Android-Planning, NetCat-Key-Backup, .gemini, configs.txt`) — все цитаты ниже сверены по синхронизированному (== current) дереву. Обход окружения: `global.json` → `rollForward: latestMajor` (установлен только SDK 10.0.400, репозиторий пинит 8.0.425) и `$env:DOTNET_ROLL_FORWARD='LatestMajor'` (runtimeconfig требует 8.0.31, установлен 8.0.28).

**Каноническая команда прогона:**
```
cd C:\Users\akap\AppData\Local\Temp\opencode\netcat-verify
$env:DOTNET_ROLL_FORWARD='LatestMajor'
dotnet test tests\NetCat.Tests\NetCat.Tests.csproj -c Debug --filter "FullyQualifiedName~ReviewUpd2aTests|FullyQualifiedName~ReviewUpd4aTests|FullyQualifiedName~ReviewErr11aTests|FullyQualifiedName~ReviewSec2cTests|FullyQualifiedName~ReviewErr3hTests|FullyQualifiedName~ReviewErr11cTests|FullyQualifiedName~ReviewErr11dTests|FullyQualifiedName~NovemberLoggingTests|FullyQualifiedName~SemanticLogCoalescingStressTest|FullyQualifiedName~RoutingTraceCaptureTests|FullyQualifiedName~ProcessHostStopAsyncTests"
```
Итог: **16 Review-тестов → 8 RED (падающие из-за дефекта) + 8 GREEN (характеризация/последствия); 16 детерминированных → все GREEN.**

---

## P1

### UPD-2a — конвейер релиза не зовёт Sign-Release.ps1: ВОСПРОИЗВЕДЕНО
Тест: `tests\NetCat.Tests\ReviewUpd2aTests.cs` (строки 18-49).

- **(а)** grep `Sign-Release` по всему worktree (включая 214 untracked) — **единственное совпадение `RELEASE_GUIDE.md:55`** (ручной порядок). Ни один скрипт его не зовёт.
- **(б)** Цепочка: `Build-Release.ps1:10` → `Build-Test.ps1`, `Build-Release.ps1:12` → `Pack-Portable.ps1`. Подписи EXE нет ни там, ни там; `Build-Test.ps1:31` зовёт `Write-PackageManifest.ps1` **без** `-RequireSignature` (гейт существует: `Write-PackageManifest.ps1:1,32` — `Get-AuthenticodeSignature … -ne 'Valid' → throw`). `Pack-Portable.ps1:127-130` зовёт ReleaseTool — это **Ed25519-подпись манифеста**, не Authenticode. При этом `Build-Release.ps1:13` печатает `"Signed assets prepared in $taskAssets. NOT PUBLISHED."` — небыль.
- **(в)** `src\NetCat.ReleaseTool\Program.cs:65-110` — sign-ветка: `PackageStagingValidator.Validate` + `VerifyAsync` + Ed25519 (`:103-107`). Authenticode-проверки NetCat.exe нет (grep `Authenticode` по src — только `ModuleUpdater.cs:728,1133,1278` (wintun) и комментарий `PortableUpdate.cs:58`).
- **(г)** Runtime-последствие: `PortableUpdate.cs:58-60` — *«Restart/recovery require Authenticode. Reject an unsupported source before download»* → `PublisherTrust.RequireSamePublisher(ProcessPath, ProcessPath)`; `PublisherTrust.cs:26-27` — неподписанный файл → `InvalidDataException("Самообновление NetCat требует подписанную сборку…")`. Те же гейты: `PortableUpdate.cs:83,261,338`, `UpdateChannel.cs:73,79`, `RecoveryChannel.cs:30,61,65`. Т.е. неподписанный артефакт конвейера **не может самообновляться вообще** — падение до скачивания.

Вывод тестов (дословно):
```
ReviewUpd2aTests.ReleasePipelineMustInvokeSignRelease [FAIL]
  Assert.Contains() Failure: Sub-string not found
  Not found: "Sign-Release.ps1"
ReviewUpd2aTests.ManifestGateMustRequireSignatureInPipeline [FAIL]
  Assert.Contains() Failure: Sub-string not found
  String: "    & (Join-Path $PSScriptRoot 'Write-Pac"···
  Not found: "-RequireSignature"
ReviewUpd2aTests.UnsignedBuildBreaksSelfUpdateAtRuntime — PASSED (демонстрация последствия:
  свежесобранный unsigned NetCat.Updater.dll → RequireSamePublisher бросает «подписанную сборку»)
```

### UPD-4a — Deploy-Candidate26.ps1 без Stop-Process: ВОСПРОИЗВЕДЕНО (статически, без VM)
Тест: `tests\NetCat.Tests\ReviewUpd4aTests.cs` (строки 12-45).

- `Deploy-Candidate26.ps1:29` — `Copy-Item -LiteralPath $c26Exe -Destination 'C:\NetCat-C26-acceptance\work\NetCat.exe' -ToSession $s -Force`; grep `Stop-Process` по файлу — **0 совпадений**.
- В гостевой папке остаётся живой процесс: `Test-Candidate26-Startup.ps1:26` — `Start-Process … -PassThru`; единственный `Stop-Process` — **:19 (до запуска)**; `finally` **:104-106** — только `Remove-PSSession`.
- Контраст: `Deploy-Candidate28.ps1:15`, `Deploy-Candidate30.ps1:15`, `Run-PreFlight.ps1:17` — `Get-Process … | Stop-Process -Force` перед копированием (`:35`/`:43`).
- `powershell -NoProfile` парсинг всех трёх Deploy-скриптов (синхронизированные версии): `Deploy-Candidate26.ps1 : parse errors = 0`, `Deploy-Candidate28.ps1 : 0`, `Deploy-Candidate30.ps1 : 0` — скрытых stop нет.

Вывод тестов (дословно):
```
ReviewUpd4aTests.DeployCandidate26MustStopProcessesBeforeCopy [FAIL]
  Assert.Contains() Failure: Sub-string not found
  String: "$ErrorActionPreference = 'Stop'\r\n$repoRoo"···
  Not found: "Stop-Process"
ReviewUpd4aTests.DeployCandidate28And30AlreadyStopProcesses — PASSED
ReviewUpd4aTests.StartupTestLeavesNetCatRunningForNextDeploy — PASSED (last Stop-Process :19 < Start-Process :26)
```
НЕ ПРОВЕРЕНО: фактический `Copy-Item -Force` в живой процесс на VM (не запускалась) — статический вывод «занятый exe → used by another process».

### ERR-11a — 21 приёмочный скрипт без exit/LASTEXITCODE: ВОСПРОИЗВЕДЕНО
Тест: `tests\NetCat.Tests\ReviewErr11aTests.cs` (строки 13-51) + симуляция `review-smoke\`.

- **(а)** grep `\bexit\b|LASTEXITCODE` по `acceptance\` (9 файлов) и `acceptance_c30\` (12 файлов) — **ноль совпадений** в обоих каталогах. Архетип: `acceptance_c30\Test-01-CleanStartup.ps1:104` — `Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }`, evidence :108, печать :112-113, fall-through без exit/throw.
- **(б)** Симуляция агрегатора (`Run-Candidate30-Acceptance.ps1:29-47` дословно) на заглушке `review-smoke\test-fail.ps1` (печатает CONFIRMED FAIL, exit 0):
```
RUNNING: test-fail.ps1
CONFIRMED FAIL: journal has stale generation
Name        Value
Script      test-fail.ps1
Status      SUCCESS          ← Despite FAIL
DurationSec 0,5
Child powershell exit code observed by aggregator: 0
```
Усиление (`test-fail2.ps1`, `exit 1`): `CONFIRMED FAIL (exit 1) … Status = SUCCESS … Child powershell exit code observed by aggregator: 1` — нативный exit code потомка не бросает исключение, `catch` :38 недостижим, `Status="SUCCESS"` :34 безусловен.
- **(в)** `$testScripts` `:6-18` — 11 имён; `Test-RealUiAcceptance.ps1` существует в `acceptance_c30\`, но в списке отсутствует.

Вывод тестов (дословно):
```
ReviewErr11aTests.AggregatorMustCheckChildExitCode [FAIL]        Not found: "LASTEXITCODE"
ReviewErr11aTests.AggregatorMustRunRealUiAcceptance [FAIL]       Not found: "Test-RealUiAcceptance.ps1"
ReviewErr11aTests.AllAcceptanceScriptsPropagateVerdictToExitCode [FAIL]
  Assert.Empty() Failure: Collection was not empty
  Collection: ["Test-01-CleanStartup.ps1", "Test-02-04-OpenVpnCrashRecovery.ps1", "Test-05-SameDestination.ps1", …] (21)
```

---

## Спорные

### SEC-2c — `""` обнуляет проверку файлов без расширения: ВОСПРОИЗВЕДЕНО (латентный баг подтверждён)
Тест: `tests\NetCat.Tests\ReviewSec2cTests.cs` (строки 15-67).

`PackageStagingValidator.cs:84` — `""` в `AllowedExtensions`; проверка `:155`: `!AllowedExtensions.Contains(ext) && !(string.IsNullOrEmpty(ext) && AllowedExtensionlessFiles.Contains(fileName))` — при `ext=""` первый операнд ложен ⇒ ветка `AllowedExtensionlessFiles` (:74-77: LICENSE/geoip/geoip6/torrc-defaults) **недостижима**. Наглядные кандидаты: `METADATA/RECORD/WHEEL` в `PackageComponentAllowlist.json` (542 записи) — без расширения, не в наборе. Мутационный тест (очистка набора → Validate обязан отвергнуть METADATA) падает:
```
ReviewSec2cTests.EmptyExtensionNullifiesTheExtensionlessCheck [FAIL]
  Assert.Throws() Failure: No exception was thrown
  Expected: typeof(System.IO.InvalidDataException)
```
Нюанс сценария оркестратора («README проходит»): check 4 README пропускает, но **check 5 (:161-167) отвергает** — «README» нет ни в `AllowedRootFiles` (там README.md), ни в inventory: `ExtensionlessReadmePassesExtensionCheckButDiesOnInventory — PASSED` («not in approved package inventory»). Дыра чистo наблюдаема на METADATA/RECORD/WHEEL.

### ERR-3h — layout-путь LifetimeProbe: ВОСПРОИЗВЕДЕНО (с уточнением имени)
Тест: `tests\NetCat.Tests\ReviewErr3hTests.cs:12-23` — PASSED после сборки обеих конфигураций.

- Файл называется **`NetCat.LifetimeProbe.exe`** (не `LifetimeProbe.exe`). После `dotnet build tests\NetCat.Tests` (Debug): `tests\NetCat.LifetimeProbe\bin\Debug\net8.0-windows\NetCat.LifetimeProbe.exe` — существует; копия также в bin самого теста (`ReferenceOutputAssembly="false"` в `NetCat.Tests.csproj`, но apphost всё равно копируется).
- `bin\Release\net8.0-windows\NetCat.LifetimeProbe.exe` — **отсутствовал**, пока не собрал Release отдельно: `Candidate19PreflightTests.cs:17` хардкодит `"Release"`. В main-дереве Release-сборка есть (проверено: True) — в чистом checkout хрупкость реальна.
- `LifetimeTests.cs:42,153` выводят `<cfg>` из собственного bin теста (`new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name`) — рассинхрон конфигураций теста и probe ломает путь.

### ERR-11c — две константы ReleaseHash: ПОДТВЕРЖДЕНО (статически + эвалюация)
Тест: `tests\NetCat.Tests\ReviewErr11cTests.cs` — 2/2 PASSED (характеризация).

- `Measurements.ps1:2` — `$script:ReleaseHash = 'C14B5FAC884BB570489E06E2BA694AD9BEEFFA1ECFF281BB9A5D8F7DCBF68BAE'`; `VerificationModel.cs:13` — `"2671DB7C363C9ACBD3FCC9F6E1C992C2F92E8509063133DBFBC9EB8682A8D5B3"`. Дословно сверены тестом (`BothReleaseHashConstantsExistVerbatim — PASSED`).
- Эвалюатор Manual-стадии: `VerificationModel.cs:244` — `Check("HashMatch", ReleaseHash, hash, …)` (ждёт 2671DB7C); гостевой коллектор: `Invoke-GuestStage.ps1:60-61` — `CandidateIdentity='Candidate25'` только если хэш == C14B5FAC. `:274-275` — любой провалившийся Check ⇒ `ConfirmedFail`. Тест прогнал обе возможные гостевые развилки: `(C14B5FAC, Candidate25)` → ConfirmedFail (HashMatch), `(2671DB7C, Unknown)` → ConfirmedFail (CandidateIdentity). **Manual-стадия гарантированно ConfirmedFail**, пока константы различны.

### ERR-11d — дефолты Invoke-GuestStage (C26) vs коллектор (C25): ПОДТВЕРЖДЕНО
Тест: `tests\NetCat.Tests\ReviewErr11dTests.cs` (строки 12-38).

- `Invoke-GuestStage.ps1:6-7` — `[string]$WorkDir = 'C:\NetCat-C26-acceptance\work'`, `[string]$EvidenceDir = 'C:\NetCat-C26-acceptance\evidence'` (тест-характеризация PASSED).
- `Run-Candidate25-FullSystemAcceptance.ps1:554` — `& 'C:\NetCat-C25-acceptance\verification\Invoke-GuestStage.ps1' -Stage $stage -SoakMinutes $minutes -RunId $id -PhysicalInterfaceIndex $nic` — **ни -WorkDir, ни -EvidenceDir** (RED-тест это фиксирует).
- Стадия пишет evidence в `$out` = C26 (`Invoke-GuestStage.ps1:170` — `Write-AcceptanceEvidence … ($Stage.ToLowerInvariant()+'-25.1.json')`), а коллектор `:559` ищет `C:\NetCat-C25-acceptance\evidence\*-25.1.json` — свежая evidence не находится. Дополнительно `Invoke-GuestStage.ps1:15` хэширует `C26\work\NetCat.exe` против `$script:ReleaseHash` (C25) — возможен `throw 'Immutable release binary identity mismatch.'` ещё до стадий.

---

## Variant-analysis

### weak exit-gate (вердикт печатается, exit code не проигрывается) — 32 места
**Приёмочные скрипты (21, ядро ERR-11a):** все 9 в `acceptance\` + все 12 в `acceptance_c30\` — паттерн-архетип `Test-01-CleanStartup.ps1:104-119` (CONFIRMED FAIL → evidence → печать → exit 0). Тест `AllAcceptanceScriptsPropagateVerdictToExitCode` перечисляет их все (21 offender).

**Прочие скрипты (10):**
- `Run-Candidate30-Acceptance.ps1:30-37,50-56` — агрегатор: Status=SUCCESS без `$LASTEXITCODE`, summary без exit.
- `Test-Candidate26-Startup.ps1:88-93` — «Test A PASS (…): True/False» без exit/throw.
- `Test-EnableOpenVpn.ps1`, `Test-OpenVpnStandaloneProbe.ps1`, `Test-VmDirect.ps1` — гостевые вердикт-скрипты без exit.
- `Deploy-Candidate26.ps1:55`, `Deploy-Candidate28.ps1:61`, `Deploy-Candidate30.ps1:70` — «SUCCESS: … deployed» (частично: throw при hash-mismatch :52-54/:58-60/:67-69 — проигрывается только одна ветка).
- `Build-Release.ps1:13` — «Signed assets prepared» без какой-либо проверки подписи.
- `Generate-TestInventory.ps1:32-33` — подсчёт Passed/Failed без exit.

**Probe-проекты (1):** `NetCat.ZapretParity\Program.cs:69` — `if(manualAccepted&&!managedAccepted) Environment.ExitCode=1;` — провал «не принят ни manual, ни managed» (другие комбинации вердикта) даёт exit 0. НЕ слабые (проигрывают): `NetCat.VmAcceptance\Program.cs:22,420` (`ConfirmedPass?0:1`), `NetCat.RecoveryProbe\Program.cs:17,69`, `NetCat.TrustProbe\Program.cs:92`, `NetCat.RealAppAcceptance\Program.cs:36`.LifetimeProbe/ComponentAcceptance — фикстуры (throw-based, вердикта не несут). Скрипты, проигрывающие через throw (не слабые): `Run-BuiltinTorPackageSmoke.ps1`/`Run-GlobalTorPackageSmoke.ps1` (tail-throw), `Run-NovemberVmSmoke.ps1:36`, `Run-NovemberVmTargeted.ps1:91`, `Test-ZapretLifetime.ps1` (catch → `exit 1`).

### Status-as-truth (ERR-10c: ложный result=ok из устаревшего Status) — 5 мест
- `MainWindow.xaml.cs:1030-1031` — исходное: `VM.JournalActionStatus = VM.Status; result={(VM.Status == "Готово" ? "ok" : "failed")}` — результат журнала выводится из изменяемого общего поля.
- `MainViewModel.cs:1087-1089` — механизм: `RunAsync` глотает все исключения (включая `OperationCanceledException`) и кодирует исход строкой Status ⇒ `:1031` зависит от состояния после гонки.
- Конкурентные писатели Status без гейта `journalActionRunning` (гейт есть только в `RunJournalActionAsync` :1025): `MainViewModel.cs:194,200` (профиль), `MainWindow.xaml.cs:1043,1050` (StopAll) — возможен ложный ok/failed из чужого Status.
- `MainWindow.xaml.cs:1044` — `VM.JournalActionStatus = VM.Status` (stop-all display).
- `MainViewModel.cs:440,445` — `SaveAppearancePreferenceAsync`/`FlushAppearancePreference`: exception → только WriteLog, исход не проигрывается (тот же корень «результат не передаётся»), цитата оркестратора подтверждена.

---

## Хрупкие тесты
- **Обойдены (не в фильтре):** `Candidate32UiAuditTests.cs:118-139` (live Dispatcher 80×), `GlobalTorUiTests.cs:19`, `TouchpadScrollTests.cs:241`.
- **Детерминированные, прогнаны точечно — все GREEN:** `NovemberLoggingTests` (6/6), `Beta1Tests.SemanticLogCoalescingStressTest` (:172-214), `RoutingTraceCaptureTests` (8/8), `ProcessHostStopAsyncTests` (1/1).
- НЕ ПРОВЕРЕНО: `ModuleBundleAcceptanceTests` — требуют корневой `bin\` (модули), исключённый из синхронизации; в worktree падают средовой причиной, не по коду.

## Вердикт
- **Подтверждено P1×3:** UPD-2a (2 RED + 1 GREEN-демонстрация), UPD-4a (1 RED + 2 GREEN-контраста), ERR-11a (3 RED + PS-симуляция агрегатора).
- **Спорные подтверждены:** SEC-2c (латентный, мутационный RED), ERR-3h (layout подтверждён; уточнение — имя файла `NetCat.LifetimeProbe.exe`, Release-каталог хрупкость), ERR-11c (Manual ⇒ гарантированный ConfirmedFail), ERR-11d (дефолты C26 vs коллектор C25).
- **Опровергнуто:** нет. **Понижено:** нет.
- **Worktree:** `C:\Users\akap\AppData\Local\Temp\opencode\netcat-verify`. Изменено мною: `global.json` (rollForward latestMajor), 7 новых файлов `tests\NetCat.Tests\Review*Tests.cs`, `review-smoke\` (test-fail.ps1, test-fail2.ps1, run-aggregator-sim.ps1, run-aggregator-sim2.ps1, review-run.trx). Остальные 521 diff-vs-HEAD — синхронизация с dirty main-деревом. Ничего не коммитилось, main-дерево не тронуто.