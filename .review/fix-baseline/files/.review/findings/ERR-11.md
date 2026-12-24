<!-- пакет ERR-11 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# ERR-11 — scripts\verification\: диагностика и приёмка (отчёт)

**Прочитано целиком (47 файлов):** 25 корневых diagnostic-скриптов `scripts\verification\*.ps1`, 9×`acceptance\Test-*.ps1`, 12×`acceptance_c30\*.ps1`, `tests\Verification\PrivateAcceptanceTargets.Tests.ps1`, плюс `tests\NetCat.Tests\VerificationCollectors.Tests.ps1` (упомянут в задании; лежит не в tests\Verification). Контекст-чтение (не мой срез, для сверки вызовов): `Run-Candidate30-Acceptance.ps1` (целиком), `Run-Candidate25-FullSystemAcceptance.ps1:525-568`, `Test-Candidate25Evidence.ps1`, `tests\NetCat.VmAcceptance\Program.cs` (весь), `VerificationModel.cs` (фрагменты), `OpenVpnService.cs` (grep), `RoutingTests.cs:1-30`.

**Расхождение с назначением:** coverage.md:103 даёт `acceptance\ (11 ps1)`, на диске — 9; всего в пакете 46 ps1 + 1 Pester-обвязка, а не 48. Итог — все файлы на диске прочитаны.

**Сквозной факт:** grep `\bexit\b|LASTEXITCODE` по `acceptance\` и `acceptance_c30\` — **ноль совпадений**; ни один из 21 приёмочных скриптов не проверяет коды возврата ни runner'а, ни curl'а, ни своего вердикта. Из 25 диагностических скриптов коды возврата есть только у `Collect-GlobalTorFinalEvidence.ps1` (throw на :14,:19,:21-22,:24,:26,:59) и `Export-RuntimeStructure.ps1`/`Get-PrivateAcceptanceTargets.ps1` (throw на входе) — остальные печатают и выходят 0.

---

## Находки

**ERR-11a | P1 | scripts\verification\acceptance\Test-15-XraySidecarRecovery.ps1:63,75; acceptance_c30\Test-15-XraySidecarRecovery.ps1:63,75 (+ ещё 19 скриптов)**
> `$pass = $xrayRecovered -and $trafficRestored`
> `Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }`

Условия: любой вердикт-фолл без throw (трафик не восстановился, route не удалён, PID сменился). Что сломается: скрипт печатает "CONFIRMED FAIL", пишет evidence JSON, выходит с кодом 0; агрегатор `Run-Candidate30-Acceptance.ps1:30,34` (`& powershell.exe -ExecutionPolicy Bypass -File $scriptPath` → `Status = "SUCCESS"`) не смотрит `$LASTEXITCODE` и помечает SUCCESS безусловно — «скрипт зелёный, а приёмка не прошла» для всех 11 тестов C30 сразу. Семейство UPD-4, но корень — в самих скриптах: у них нет ни `exit`, ни проверки вердикта. Опровергнуть: уронить один критерий (например, curl всегда 000) — PASS=false, exit 0, в summary SUCCESS.

**ERR-11b | P2 | scripts\verification\Measurements.ps1:172-175**
> `& $Runner --evaluate $requestPath $fresh | Out-Null`
> `if ($LASTEXITCODE -ne 0) { throw 'Evidence failed independent recalculation.' }`

Условия: любая stage-оценка с ConfirmedFail. Runner возвращает `1` на Fail (`tests\NetCat.VmAcceptance\Program.cs:22`: `return result["Status"]!.GetValue<string>() == "ConfirmedPass" ? 0 : 1;`), но код возврата `--evaluate` не проверяется; проверяется только `--validate-evidence`, а `Validate` — это DeepEquals пересчёта с собой же (`VerificationModel.cs:284-285`), т.е. связный ConfirmedFail проходит; `Test-Candidate25Evidence.ps1:13-14` считает только invalid. Итог: вердикт stage нигде в цепочке не enforcing'ится — ни один consumer не падает на ConfirmedFail. Опровергнуть: вызвать `--evaluate` на заведомо провальном request — exit 1, а `Write-AcceptanceEvidence` его выбрасывает.

**ERR-11c | P2 | scripts\verification\Measurements.ps1:2 vs tests\NetCat.Tests\VerificationModel.cs:13; Invoke-GuestStage.ps1:61; VerificationModel.cs:244-245**
> `$script:ReleaseHash = 'C14B5FAC884BB570489E06E2BA694AD9BEEFFA1ECFF281BB9A5D8F7DCBF68BAE'`
> `public const string ReleaseHash = "2671DB7C363C9ACBD3FCC9F6E1C992C2F92E8509063133DBFBC9EB8682A8D5B3";`

Условия: stage Manual. `Invoke-GuestStage.ps1:61` ставит `CandidateIdentity='Candidate25'` только при `GuestHash -eq $script:ReleaseHash` (C14B5FAC…), а эвалюатор требует одновременно `Check("HashMatch", ReleaseHash, …)` против 2671DB7C… (VerificationModel.cs:244) и `CandidateIdentity == "Candidate25"` (:245). Константы различаются → хотя бы одна проверка падает всегда → Manual-стадия гарантированно ConfirmedFail (и остаётся незамеченной из-за ERR-11b). Два источника истины об одном и том же «immutable release» не сведены. Опровергнуть: сравнить SHA256 `C:\NetCat-C25-manual\NetCat.exe` в гостевой VM с обеими константы; посмотреть git-историю, какому кандидату каждая принадлежит.

**ERR-11d | P2 | scripts\verification\Invoke-GuestStage.ps1:6-7**
> `[string]$WorkDir = 'C:\NetCat-C26-acceptance\work',`
> `[string]$EvidenceDir = 'C:\NetCat-C26-acceptance\evidence'`

Условия: единственный вызов — `Run-Candidate25-FullSystemAcceptance.ps1:554` (`& 'C:\NetCat-C25-acceptance\verification\Invoke-GuestStage.ps1' -Stage $stage -SoakMinutes $minutes -RunId $id -PhysicalInterfaceIndex $nic`) — не передаёт каталоги. Что сломается: evidence стадий 9-14 (`<stage>-25.1.json`, Invoke-GuestStage:170) пишется в `C:\NetCat-C26-acceptance\evidence`, а коллектор ищет в `C:\NetCat-C25-acceptance\evidence` (Run-Candidate25-FullSystemAcceptance:559) — стадии молча выпадают из экспорта; проверка хэша (:15) выполняется против C26-exe, т.е. стадийный прогон может вообще тестировать другой кандидата, чем стадии 1-8 того же сценария. Рядом: `Measurements.ps1:8` (`Stop-AcceptanceInstance`) захардкожен на C25 — общая библиотека и stage-скрипт указывают в разные acceptance-каталоги. Опровергнуть: прогнать стадию 9 и сравнить содержимое обоих evidence-каталогов на VM.

**ERR-11e | P2 | scripts\verification\Measurements.ps1:64,88**
> `if (-not $Domain -or $Domain -eq 'Site-A' -or $Domain -eq 'conflict.corp.test') { throw 'Secret Site-A fixture required.' }`
> `} catch { } finally { if ($tls) {$tls.Dispose()}; if ($tcp) {$tcp.Dispose()} }`

Условия: site-a.txt отсутствует (Invoke-GuestStage:17 сам подставляет `''`: `$siteA=if(Test-Path -LiteralPath $siteFile){...}else{''}`), либо DNS/TCP/TLS упал. Что сломается: собственный намеренный throw 'Secret Site-A fixture required' ловится этим же `catch { }` — функция всегда возвращает объект с дефолтами; вызывающие (:104 soak-сэмпл, :159-164 Network-стадия) пишут в evidence `HttpStatus=0`, но причина (фикстура vs мёртвый DNS vs упал сайт) неразличима, тип ошибки потерян целиком. Контраст внутри пакета: `Invoke-RouteExperiment.ps1:191` сохраняет `$r.Error = $_.Exception.Message`. Магическая строка 'Site-A' связана с fallback раннера (`VmAcceptance\Program.cs:82`). Опровергнуть: `Get-SiteAStatus ''` — throw проглочен, возврат все-false.

**ERR-11f | P2 | acceptance_c30\Test-16-18-SecurityRouting.ps1:35-36,50,59; acceptance\Test-15:61,63,73; acceptance_c30\Test-19-ShortSoak.ps1:69-71,80; acceptance_c30\Test-14-HardCrashJournalCleanup.ps1:76,86-87; acceptance\Test-01-CleanStartup.ps1:44,77,88; acceptance_c30\Test-RealUiAcceptance.ps1:116,128**
> `CredentialsDistinct = $true`
> `$sidecarHealthy = ($slice -match 'OPENVPN_SIDECAR') -or ($slice -match 'phase=Converged')`
> `$pass = $xrayRecovered -and $trafficRestored`
> `$generationIsNew = ($ownerAfter -ne $ownerBefore -and $ownerAfter -ne "")`
> `$tunOk = ($text -match 'TUN_CONFIRMATION|TUN_OBSERVATION.*(Ready|Healthy|confirmed)') -or ($text -match 'TUN_DEVICE.*Ready')`

Условия: чтение evidence/имена тестов. Что сломается (проверок меньше, чем обещают имена и поля): (1) `CredentialsDistinct = $true` — хардкод-константа в evidence (реальное значение вычисляет `Export-RuntimeStructure.ps1:29`); (2) Test-15: SidecarHealthy вычислен и напечатан, но в `$pass` (:63) не входит — тест "XraySidecarRecovery" проходит при мёртвом sidecar; (3) Test-16-18: `ExactDnsHostRouteInstalled` (:36) не в `$pass` (:50), к тому же `$routes`赋值 только внутри `if ($ovpnIf)` (:27-32); (4) Test-19: `CorporateRoutePresent` (:80) не в `$pass` (:71); (5) Test-14: `GenerationIsNew` сравнивает RouteOwnerId, а не Generation (:76), gen-поля напечатаны, но не ассертились; (6) Test-01: `$tunOk` (:44) не используется нигде, DadObserved (:77) в `$pass` (:88) не входит; (7) Test-RealUiAcceptance: `OffDuringRecoveryRemovesJournal` (:116) не в `Pass` (:128). Опровергнуть: сделать sidecar unhealthy — Test-15 останется CONFIRMED PASS.

**ERR-11g | P2 | acceptance_c30\Test-RealUiAcceptance.ps1:16 vs src\NetCat.Network\OpenVpnService.cs:21; Run-Candidate30-Acceptance.ps1:6-18**
> `$journal = Join-Path $runtime 'openvpn\openvpn-route.json'`
> `destinationLeases ??= new(Path.Combine(runtime,"openvpn-route.json"),`

Условия: текущая раскладка src — журнал в корне runtime, без подкаталога `openvpn\`. Что сломается: в Test-RealUiAcceptance условие выхода из цикла ожидания (:64 `(Test-Path $journal)`) никогда не истинно → 45 с впустую, затем `Get-Content $journal` (:72) → null → каскад → внешний catch (:131) пишет ErrorType вместо результата; другие скрипты уже осведомлены о дрейфе: Test-02-04:41 использует корневой путь, Test-14:15-18 пробует оба с fallback. Плюс сам скрипт не входит в список `$testScripts` агрегатора (Run-Candidate30-Acceptance:6-18, 11 имён без RealUi) — единственный скрипт с проверкой хэша артефакта (:18-20) и настоящей UI-автоматизацией в tổngльном прогоне не участвует. Опровергнуть: посмотреть фактическое расположение openvpn-route.json в развёрнутом C30-ворке; прогнать Test-RealUiAcceptance и прочитать ui-result.json.

**ERR-11h | P2 | tests\Verification\PrivateAcceptanceTargets.Tests.ps1:1,9-17,30,49**
> `[pscustomobject]@{Passed=$results.Count;Failed=0;Skipped=0;Results=$results} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ReportPath`
> `function Check([string]$CaseName, [scriptblock]$Test) {` … `& $Test`

Условия: прогон «Pester-обвязки». Что сломается: (1) это не Pester (нет Describe/It — `Invoke-Pester` не найдёт тестов), mandatory `-ReportPath` и **ни одного вызова во всём репозитории** (grep) — файл мёртв, кроме ручного запуска; (2) `Failed=0` хардкод: отчёт пишется только если прошли ВСЕ проверки — первый же throw из Check (EAP Stop, :2) убивает скрипт до :49, частичного отчёта не бывает; (3) проверка 'InRepositoryPrivateInputIsRejected' (:30) проходит и без repo-гарда в `Get-PrivateAcceptanceTargets.ps1:5-7`, т.к. `repo\targets.json` не существует и отклонение даст само отсутствие файла — ассерт шире имени; (4) `$targets` (:19) мутируется на :32 (`CorporatePrefix='0.0.0.0/0'`) и разделён с последующими проверками — сейчас безвредно, но это shared mutable fixture. Контраст качества: `VerificationCollectors.Tests.ps1` — детерминированный, с изолированными temp-каталогами и вызывается из `VerificationHarnessTests.cs:91`. Опровергнуть: `Invoke-Pester` по файлу → 0 тестов; добавить падающий кейс → отчёт не появляется.

**ERR-11i | P3 | scripts\verification\Check-Profiles.ps1:6,34**
> `Add-Type -Path 'C:\NetCat-C26-acceptance\work\modules\NetCat.Core.dll' -ErrorAction SilentlyContinue`
> `Set-Content -LiteralPath 'C:\NetCat-C26-acceptance\setup-state.cs' -Value $script -Encoding UTF8`

Условия: запуск диагностики. Что сломается: here-doc (:9-33) — C# с top-level statements, который ни разу не компилируется и не выполняется (нет `dotnet run`/`Add-Type` по нему); единственный эффект скрипта — записать файл в гость. `"Desired state saved!"` (:32) — текст внутри .cs, никогда не печатается. Add-Type молча глотает отсутствие DLL. additionally: `Inspect-Settings.ps1:8` читает тот же NetCat.Core.dll из `runner\`, а Check-Profiles из `modules\` — два якоря одной сборки. Опровергнуть: запустить — kein вывод профилей, только созданный setup-state.cs.

**ERR-11j | P3 | scripts\verification\Capture-OvpnConf.ps1:24-28,36-41**
> `try {`
> `Copy-Item $conf $saved -Force`
> `$captured = $true`
> `break`
> `} catch {}`

Условия: openvpn.conf не появился за 15 с или Copy-Item упал (заблокирован). Что сломается: пустой `catch {}` в цикле; `ConfCaptured=False` уходит в вывод, но ничем не fails — exit 0 (семейство «напечатал и забыл»); `$p` от `Start-Process -PassThru` (:17) не проверяется и не используется; :12 убивает NetCat через `Stop-Process -Force` без graceful `--exit`, меняя состояние гостя для последующих диагностик. Опровергнуть: удалить conf/добить таймаут — ConfCaptured: False при exit 0.

**ERR-11k | P3 | scripts\verification\Inspect-FailedTrx.ps1:2,5-7**
> `[xml]$trx = Get-Content $TrxPath`
> `$failed = @($trx.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Failed' })`
> `Write-Host "Failed count: $($failed.Count)"`

Условия: TRX-файл отсутствует (дефолтный путь :2 — `D:\MyNetCat_v1.0\artifacts\NETCAT_FINAL_INDEPENDENT_AUDIT\full-suite-independent-release.trx`). Что сломается: EAP нет, Get-Content даёт error record → `$trx` null → «Failed count: 0» — отсутствующий файл неотличим от чистого прогона; exit 0. Опровергнуть: переименовать trx — вывод тот же.

**ERR-11l | P3 | Check-GuestTestDir.ps1:7-9; Check-OvpnConfig.ps1:7-9; Check-StandaloneLog.ps1:7-13; Query-GuestState.ps1:7-13; Inspect-GuestNetCat.ps1:13-17; Measurements.ps1:150**
> `if (Test-Path $p) {`
> `Get-ChildItem $p | Format-Table Name, Length, LastWriteTime`
> `}`
> `foreach ($file in @(Get-ChildItem -LiteralPath $Runtime -Filter 'openvpn-route.json' -Recurse -ErrorAction SilentlyContinue)) {`

Условия: артефакт/каталог в госте отсутствует. Что сломается: silent skip — «каталога нет» и «каталог пуст» дают одинаковый пустой вывод при exit 0; в `Get-OwnedRouteKeys` SilentlyContinue на отсутствующем runtime → ноль ключей → `OwnedRoutesRemoved` (=0 routes, Measurements-зависимая логика в Exit-AcceptanceApp:51) становится вакуально истинным. Хороший контраст в пакете: `Inspect-Vm11Evidence.ps1:22-24` — else-ветка «Directory does not exist!». Опровергнуть: удалить каталог в госте — скрипты молчат одинаково.

**ERR-11m | P3 | scripts\verification\Invoke-GuestStage.ps1:64,78,99**
> `& $runner $out --check-updater (Join-Path $work 'modules') | Out-Null`
> `if ($LASTEXITCODE -ne 0) { throw 'Desired-state preparation failed.' }`
> `catch { $r.Alive=$false }`

Условия: стадия Updater и замеры soak. Что сломается: асимметрия — для prepare-режимов exit code проверяется (:78), для `--check-updater` (:64) только freshness-гард (:66), хотя runner возвращает 1 на ConfirmedFail (`VmAcceptance\Program.cs:420`); вердикт апдейтера теряется (частично компенсируется пересчётом, но см. ERR-11b). В soak-замерах `catch { $r.Alive=$false }` (:99) схлопывает все типы (PID-гонка vs access denied vsexit) в один флаг — намеренно, но неразличимо. Опровергнуть: сделать updater-проверку падающей — стадия выдаст evidence и exit 0.

**ERR-11n | P3 | scripts\verification\Invoke-RouteExperiment.ps1:2,149,226,303,309-314**
> `[int]$PhysicalInterfaceIndex = 14`
> `Add-Type -TypeDefinition $csharp -ErrorAction SilentlyContinue`

Условия: запуск на госте с другим ifIndex или сбой компиляции Add-Type. Что сломается: (1) дефолт 14 — единственный в пакете скрипт, который не требует явный ifIndex (контраст: Invoke-GuestStage:145 `throw 'Explicit disposable guest direct NIC ifIndex required; no first-adapter heuristic.'`); при чужом ifIndex `$origPhys` null → восстановление метрики в finally (:279,:309-310) сыпется молча; (2) два `Add-Type -ErrorAction SilentlyContinue` — ошибка компиляции схлопнута, позже `[RouteLab]::QueryRoute` даст «Unable to find type» без причины; (3) восстановление routes в finally с SilentlyContinue (:303,314) — грязный гость остаётся без сигнала. Опровергнуть: сменить ifIndex на гостевом NIC — сценарий прогонится с мусором в evidence.

**ERR-11o | P3 | acceptance\Test-13-DefaultRouteRegressions.ps1:25,33-40,84-87 (и c30-копия те же строки)**
> `Set-NetIPInterface -InterfaceAlias "Ethernet" -InterfaceMetric 20000`
> `$scenarioBPass = $true`

Условия: адаптер Ethernet/NetCat-OpenVPN отсутствует или AutomaticMetric=Enabled. Что сломается: (1) `-InterfaceMetric 20000` без `-AutomaticMetric Disabled` — в contrast с `Invoke-RouteExperiment.ps1:264` (`-AutomaticMetric Disabled -InterfaceMetric $RaisedMetric`), сценарий A может мерить ничего; (2) вакуальные pass'ы: при отсутствии ovpn-адаптера `$ovpnHasDefaultA` остаётся false → `$scenarioAPass = (-not $ovpnHasDefaultA)` (:40) = true; при отсутствии ethernet-default сценарий B проходит нераскрытым (:84-87 `$scenarioBPass = $true`, поле помечается "NO_ETH_DEFAULT_AT_START", но в `$pass` (:92) это не отфильтровано). Опровергнуть: переименовать адаптеры — тест останется PASS.

**ERR-11p | P3 | все 21 acceptance-скрипт :2; Sync-VerificationScripts.ps1:2,11; Measurements.ps1:4; Invoke-RouteExperiment.ps1:7; Collect-GlobalTorFinalEvidence.ps1:2-3,7-8; Test-10:22; Test-14:73; Test-16-18:35; Test-19:69**
> `$repoRoot = 'd:\MyNetCat_v1.0'`
> `if ($env:COMPUTERNAME -ne 'WIN-FMC6ISGUK3D') { throw 'Disposable VM required; host execution forbidden.' }`

Условия: второй checkout/worktree, пересборка VM, смена фикстур. Что сломается (пучок машинных якорей, дубли): (1) `$repoRoot='d:\MyNetCat_v1.0'` (строчная `d:`) в каждом acceptance-скрипте — evidence из worktree уедет в artifacts основного дерева, а не текущего; (2) два имени VM (`VM_win11` ~25 файлов vs `VM11` — Collect-GlobalTorFinalEvidence:2, Inspect-Vm11Evidence:6) и два COMPUTERNAME-якоря (`WIN-FMC6ISGUK3D` — Measurements:4, Invoke-RouteExperiment:7, VmAcceptance\Program.cs:37; `WIN-7I3AC7OTADD` — Run-TorRealApp:32,40) и два credential-файла (`vm_win11_credential.xml` vs `vm11-audit-credential.xml`); (3) корпоративный префикс `10.0.117.0/24`/`10.0.117.7/32` захардкожен в 4 скриптах, хотя `Get-PrivateAcceptanceTargets.ps1:16-21` валидирует CorporatePrefix из приватного файла — расхождение не всплывёт; (4) цепочка site-a.txt C25→C26→C27→C28→C30: Set-SiteA:10 пишет только в C26, Invoke-RouteExperiment:156 читает C25, acceptance-скрипты читают свои каталоги, Deploy-Candidate28:25-27 — каскад fallback'ов; устаревшая копия фикстуры не отличима от свежей; (5) три захардкоженных SHA256 (Measurements:2, Test-RealUiAcceptance:18, Collect-GlobalTorFinalEvidence:56) + хэши в Deploy-*; (6) Sync-VerificationScripts:11 копирует только верхний уровень `*.ps1` (без рекурсии) в C26\verification, а C25-flow держит свою копию (Run-Candidate25-FullSystemAcceptance:78) — две точки синхронизации одних файлов. Опровергнуть: прогнать из worktree — artifacts всё равно в `d:\MyNetCat_v1.0`.

**ERR-11q | P3 | scripts\verification\Get-PrivateAcceptanceTargets.ps1:13,15,21,23**
> `} catch { throw 'Private acceptance targets are missing or invalid; values were not logged.' }`

Условия: любая поломка targets.json. Что сломается: три причины (нет файла / битый JSON / невалидный адрес-префикс-домен) схлопнуты в одно сообщение — внутренние 'Invalid target'/'Invalid prefix'/'Invalid domain' не всплывают никогда; намеренно (приватность значений) и закреплено тестом (`PrivateAcceptanceTargets.Tests.ps1:38`), но человек, отлаживающий targets.json, теряет причину. Опровергнуть: сломать JSON тремя способами — сообщение идентично.

---

## Позитивный контекст (для сводки, не находки)

- `Collect-GlobalTorFinalEvidence.ps1` — эталон exit-политики пакета: throw на каждомgate (:14,19,21-22,24,26,59), `$curlExit=$LASTEXITCODE` captured (:31), evidence пишется до final-проверки (:58-59).
- `Test-RealUiAcceptance.ps1:131-133` — catch сохраняет `ErrorType`+`ErrorMessage` (тип не теряется), в отличие от `Get-SiteAStatus`.
- Приватность: секреты не логируются — `Set-SiteA.ps1:11` ("value not logged"), `Get-PrivateAcceptanceTargets.ps1:23`, Test-16-18:46-48 проверяет diagnostic.log на `password=`/PRIVATE KEY; `Export-RuntimeStructure.ps1` экспортирует только булевы/счётчики. Ссылки подписок в этот слой не попадают (site-a.txt — домен, не URL с ключом).
- `VerificationCollectors.Tests.ps1` — детерминированный: mock через shadowing `function Get-CimInstance` (:20), изолированные temp-каталоги с guid, фиксированные даты; единственный нюанс — mock игнорирует `$ClassName` (вернёт таблицу процессов на любой класс) и `$script:table` мутируется на :26 (последовательно, осознанно).

## Назначено, но не прочитано

- **Файлы UPD-4** (Deploy-Candidate26/28/30, Deploy-HelperToVm11, Deploy-Runner, Run-BuiltinTor/GlobalTorPackageSmoke, Run-NovemberVmSmoke/Targeted, Run-PreFlight, Run-TorRealApp, Test-Candidate26-DefaultRoute/Startup, Test-EnableOpenVpn, Test-OpenVpnStandaloneProbe, Test-Vm11Connection, Test-VmDirect, верхние Run-Candidate24/25-*, Test-ZapretLifetime) — не читались как таковые; использованы только grep-строки и два фрагмента (Run-Candidate25-FullSystemAcceptance:525-568, Run-Candidate30-Acceptance целиком как контекст вызова).
- **VerificationModel.cs** — фрагменты (13, 30-35, 171-245 по grep, 236-289); середина (Evaluate для Crash/Network/Soak) не читалась.
- **VerificationHarnessTests.cs** — только строка 91 (grep); **RoutingTests.cs** — 1-30; **OpenVpnService.cs** — 6 grep-строк; **Test-Candidate25Evidence.ps1** — прочитан целиком (17 строк), но это UPD-2/4.
- **Чужие findings-отчёты** (ERR-7.md, ERR-8.md, UPD-4.md, CLAUDE-BRIEF.md, queue.md, _findings-index.txt) — не читались по правилу слепоты; вgrep-результатах просочились единичные строки (UPD-4m, ERR-8b про VerificationCollectors) — учтены только как указание на существование, не как вывод.
- **Живая система**: VM не запускались, скрипты не исполнялись (shell запрещён) — все выводы статические; «как опровергнуть» сформулированы для verifier'а.
- `tests\NetCat.VmAcceptance\Program.cs:1-120` прочитан, `:121-647` прочитан — но это зона ERR-8; в отчёте использован только как контекст контракта runner'а.
- Ошибок «прочитано, но не нашёл ничего» по пакету нет: 46/46 ps1 на диске + 2 Pester-обвязки прочитаны полностью.