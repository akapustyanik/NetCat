<!-- пакет UPD-4 · rev-updates · 2026-12-11 · completed · дословно из отчёта субагента -->

# Пакет UPD-4 — скрипты развёртывания и приёмки (23 файла)

Прочитаны все 23 скрипта из списка coverage:78 (5 верхнего уровня + 18 verification). Перекрёстно проверены: имя journal-файла в `OpenVpnService.cs`, CLI-контракт `NetCat.VmAcceptance/Program.cs` (grep), состав `artifacts/`, наличие bin-каталогов probe-проектов, функции `Measurements.ps1` (grep сигнатур). Формат: `ID | приоритет | файл:строки | цитата | условия | что сломается | как опровергнуть`.

---

**UPD-4a | P1 | Deploy-Candidate26.ps1:29 (+ Test-Candidate26-Startup.ps1:26, Deploy-Candidate28.ps1:15)**
Цитата: `Copy-Item -LiteralPath $c26Exe -Destination 'C:\NetCat-C26-acceptance\work\NetCat.exe' -ToSession $s -Force` — при этом в единственном Deploy из трёх нет шага остановки процессов, который есть в C28/30: `Get-Process -Name "NetCat", "sing-box", "openvpn", "xray", "winws", "TgWsProxy_windows" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue`.
Условия: в госте остался запущенный `NetCat.exe` — его гарантированно оставляет `Test-Candidate26-Startup.ps1:26` (`$proc = Start-Process -FilePath $exe -ArgumentList '--autostart' -WindowStyle Hidden -PassThru`, стопа в скрипте нет).
Что сломается: упало на шаге «копирование NetCat.exe» ⇒ запущенный exe держит image-хэш, `Copy-Item -Force` не перезаписывает работающий файл ⇒ исключение; повторный запуск не помогает (ничего не убивает), пока оператор вручную не войдёт в гостя. Асимметрия C26↔C28/30 показывает, что семья с этим уже сталкивалась и чинила только поздние скрипты.
Опровергнуть: если в госте `C:\NetCat-C26-acceptance\work\NetCat.exe` никогда не запускался между деплоями (запуск только из других каталогов).

**UPD-4b | P2 | Run-Candidate30-Acceptance.ps1:30, 34**
Цитата: `& powershell.exe -ExecutionPolicy Bypass -File $scriptPath` … `$summary += [ordered]@{ Script = $script` / `Status = "SUCCESS"`.
Условия: дочерний powershell из `acceptance_c30\` падает с ненулевым кодом (не terminating-ошибка для родителя — native exit code не бросается при `$ErrorActionPreference='Stop'`).
Что сломается: упало на шаге любого sub-скрипта ⇒ в `$summary` и архивируемом `acceptance-run-summary.json` стоит SUCCESS; `$LASTEXITCODE` нигде не проверяется. Единственный агрегатор приёмки C30 врёт в единственном своём артефакте (консольная простыня ребёнка — не архивируется).
Опровергнуть: если все 11 sub-скриптов сами пишут свой summary и этот файл — дубликат, а не источник истины.

**UPD-4c | P2 | Run-Candidate25-Autostart.ps1:43, 46 (+ Measurements.ps1:2)**
Цитата: `if($observed.Boot -ne $before.Boot -and $observed.TunHealthy -and $observed.OpenVpnReady){break}` … `if(-not $observed){throw 'VM unreachable; autostart NOT VERIFIED. Restore registration via --autostart-restore when accessible.'}`.
Условия: VM вернулась, но deadline (180 с) истёк без смены BootId, либо `Restart-Computer` не сработал — `$observed` непустой, break не случился.
Что сломается: дедлайн истёк без ребута ⇒ throw не происходит (проверяется только `-not $observed`), скрипт пишет evidence с `BootChanged=$false` и завершается кодом 0 — «autostart NOT VERIFIED» молча становится «Verified». Дополнительно: идентичность гостя сверяется с зашитым хэшем `$script:ReleaseHash` (Measurements.ps1:2 — константа одного билда Candidate25), при пере-деплое другого exe поле `CandidateIdentityMatches` молча false.
Опровергнуть: если выше по потоку кто-то читает `BootChanged` из evidence и трактует его как fail.

**UPD-4d | P2 | Run-TorRealApp.ps1:54, 99, 126, 136**
Цитата: `$output=Join-Path 'C:\ProgramData\NetCat-Audit-Private' ('launcher-'+$run)` … `PrivateEvidence="C:\ProgramData\NetCat-Audit-Private\real-app-$run"` … `$guestJsonPath = "$($result.PrivateEvidence)\result-private.json"` … `} catch { }`.
Условия: скрипт сам создаёт каталог `launcher-$run` (строка 54), но в evidence-объекте декларирует `real-app-$run` (строки 99/109).
Что сломается: шаг «копирование деталей с гостя» ⇒ `Test-Path` по `real-app-$run\result-private.json` false (если helper не создаёт этот каталог сам), `$rawResult` пуст, `catch { }` глотает — `$Run-details.json` на хосте не появляется никогда, при этом `$Run.json` пишется и выглядит полным.
Опровергнуть: если `NetCat.RealAppAcceptance` сам создаёт `C:\ProgramData\NetCat-Audit-Private\real-app-$run` и кладёт туда `result-private.json` (Program.cs не читался — см. «Не прочитано»).

**UPD-4e | P2 | Run-TorRealApp.ps1:41, 105, 107**
Цитата: `if(@(Get-Process NetCat,testhost,tor,lyrebird,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue).Count){throw 'VM has active runtime/tests.'}` … `$process=Start-Process -FilePath 'C:\NetCat-Audit\20261103\sdk\dotnet.exe' -ArgumentList $args …` … `if(-not $process.WaitForExit(600000)){throw 'Real application test exceeded deadline. Inspect owned process state; no broad process kill performed.'}`.
Условия: real-app тест превысил 600 с; helper запущен как `dotnet.exe`, которого нет в guard-списке строки 41 (в comparators: Run-NovemberVmTargeted.ps1:22 — `dotnet.exe` есть, smoke-скрипты — есть `dotnet`).
Что сломается: таймаут ⇒ process не убивается («no broad process kill performed»), в госте остаёт сирота-`dotnet` с реальным приложением; следующий запуск проходит guard (dotnet не проверяется) и стартует второй тест поверх живого — гонка за сеть/порты в госте.
Опровергнуть: если helper-процесс к моменту таймаута уже мёртв (упал сам), а долгий хвост — только вглубь дерева, убитого taskkill'ом изнутри helper'а.

**UPD-4f | P2 | Run-NovemberVmTargeted.ps1:27-28, 52-53**
Цитата: `$exists=Invoke-Command -Session $session -ScriptBlock {param($folder)Test-Path -LiteralPath $folder} -ArgumentList $guestOutput` / `if(-not $exists)` … `foreach ($name in 'NetCat.Tests.dll','NetCat.Tests.pdb','NetCat.Network.dll','NetCat.Engine.dll','NetCat.Core.dll','NetCat.Updater.dll','NetCat.dll') { Copy-Item … }`.
Условия: повторный запуск после изменения зависимостей/добавления новых dll в `tests\NetCat.Tests\bin\...\` (каталог уже существует на гостях).
Что сломается: повторный запуск ⇒ полный копирование бинарников (строки 31-33, включая `runtimes`) выполняется только на первом запуске; далее обновляются ровно 7 dll. Стараются версии NuGet-зависимостей и новые ассеты на госте остаются старыми ⇒ тесты гостя执行 против смешанного набора; хостовый промах не виден (hash-сверка есть только у 7dll и нет).
Опровергнуть: если переносимые зависимости в этих тестах фиксированы и никогда не меняются между прогонами.

**UPD-4g | P2 | Run-Candidate25-FullSystemAcceptance.ps1:415**
Цитата: `$site=Get-SiteAStatus ((Get-Content -LiteralPath 'C:\NetCat-C25-acceptance\site-a.txt' -Raw).Trim())`.
Условия: запуск с `-MinStage 8` (стадия 1 пропускается, `site-a.txt` не пишется; требование `$SiteADomain` на строках 10-17 привязано к `MinStage -le 1`), либо стирание гостевого каталога. В отличие от строк 223/294 здесь нет `Test-Path`-стража.
Что сломается: фаза reboot-метрик ⇒ `Get-Content` по отсутствующему файлу бросает на первой же reboot-итерации, все 5 сценариев ребута теряются; остальные `$session`-и (sPrep1..s5) утекают (см. UPD-4v).
Опровергнуть: если `--prepare-reboot-N` из раннера всегда создаёт site-a.txt до вызова метрик.

**UPD-4h | P2 | Run-Candidate24-FullAcceptance.ps1:69 (+ Run-Candidate25-FullSystemAcceptance.ps1:202, 227, 241, 276, 302)**
Цитата: `$process.WaitForExit()` (C24:69); `$p.WaitForExit()` (C25FS:202 и далее).
Условия: guest-раннер `NetCat.VmAcceptance.exe` зависает (сеть VM, диалог, мёртвый pipe) — в Contrast: C24:109-111 сам даёт smoke таймаут 45 с, C25FS `Wait-VmReboot` — дедлайн 3 мин, а эти вызовы — без него.
Что сломается: зависание на шаге «native runner»/«prepare»/«enable-openvpn» ⇒ PSSession-вызов висит бесконечно, весь 7/15-стадийный прогон не завершается ни pass, ни fail; хост-скрипт не убивает ничего.
Опровергнуть: если раннер внутри себя гарантированно ограничен (bounded jobs) и зависание невозможно ни на одном шаге.

**UPD-4i | P2 | Test-Candidate26-Startup.ps1:61 (+ src\NetCat.Network\OpenVpnService.cs:356)**
Цитата: `$journalFile = Join-Path $runtime 'openvpn-route-journal.json'` — источник пишет: `routeJournal = Path.Combine(runtime, "openvpn-route.json");`.
Условия: любой запуск.
Что сломается: чтение journal ⇒ имя файла не совпадает с production-именем (`openvpn-route.json`, также OpenVpnService.cs:21/399/434/502) ⇒ `$journal` всегда `$null`, поле `Journal` в `startup-test-a.json` молча пустое; «журнал маршрутов» в evidence отсутствует, хотя на госте он есть.
Опровергнуть: если где-то в C26-эре был второй файл `openvpn-route-journal.json` (grep по src даёт только `openvpn-route.json`).

**UPD-4j | P2 | Test-OpenVpnStandaloneProbe.ps1:24-29, 127-129**
Цитата: `$proc = Start-Process -FilePath $openvpnExe -ArgumentList @(…'--dev-node', 'NetCat-OpenVPN'…) -RedirectStandardOutput $ovpnLog …` … `# Cleanup` / `try { Remove-NetRoute … } catch {}` / `$proc | Stop-Process -Force -ErrorAction SilentlyContinue`.
Условия: исключение между стартом openvpn и cleanup-блоком внутри одного ScriptBlock без `finally` (например, `Test-Connection`/`Find-NetRoute` на неинициализированном адаптере, отсутствующие `$targets.*`).
Что сломается: падение в середине TEST-ов ⇒ standalone `openvpn.exe` и маршрут с метрикой 7777 (ActiveStore) остаются в госте; следующий скрипт-семья убивает только процессы по списку имён (строка 14 — openvpn есть, но маршрут 7777 переживёт); cleanup только на happy-пути.
Опровергнуть: если все поля `$targets` гарантированно валидны до строки 24 и исключение невозможно до cleanup.

**UPD-4k | P2 | Test-EnableOpenVpn.ps1:7-8**
Цитата: `$p = Start-Process -FilePath $runner -ArgumentList 'C:\NetCat-C26-acceptance\evidence', '--enable-openvpn' -NoNewWindow -Wait -PassThru …` / `Write-Host "ExitCode: $($p.ExitCode)"`.
Условия: раннер завершился с ненулевым кодом или не создал ничего.
Что сломается: сбой `--enable-openvpn` ⇒ ExitCode напечатан в консоль и забыт; скрипт завершается кодом 0; jedinstvenny артефакт — только текст в консоли, evidence-файл не пишется вообще (в отличие от всех соседей, пишущих json).
Опровергнуть: если скрипт сознательно «интерактивная диагностика» без pass/fail-контракта.

**UPD-4l | P2 | Test-Vm11Connection.ps1:19-21**
Цитата: `if (Wait-Job $job -Timeout 15) {` / `$info = Receive-Job $job` / `Remove-Job $job -Force` / `$info | Format-List`.
Условия: `Invoke-Command -VMName VM11` внутри job завершается с ошибкой (VM выключена, не отвечает PowerShell Direct) — job при этом Completed, `Wait-Job` возвращает true.
Что сломается: мёртвый VM ⇒ `$info` — ErrorRecord, Format-List печатает ошибку, exit-код скрипта 0; «connection test» не отличает успех от ошибки соединения (единственные ненулевые коды — отсутствующий credential и таймаут 15 с).
Опровергнуть: если `Receive-Job` с `-ErrorAction Stop` где-то выше превращает error record в terminating error (не видно в файле).

**UPD-4m | P2 | Test-Candidate25Evidence.ps1:7 / Test-ZapretLifetime.ps1:15 / Deploy-HelperToVm11.ps1:3 / Run-TorRealApp.ps1:12 / Run-NovemberVmTargeted.ps1:7**
Цитата: `$Runner = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\tests\NetCat.VmAcceptance\bin\Debug\net8.0-windows\NetCat.VmAcceptance.exe'))` (Debug) против `$helper = Join-Path $projectRoot 'tests\NetCat.RealAppAcceptance\bin\Release\net8.0-windows'` и `[ValidateSet('Debug','Release')][string]$Configuration='Release',` (Release).
Условия: единой конвенции конфигурации в семье нет; состояние дерева сейчас: `tests\NetCat.VmAcceptance\bin` — отсутствует вовсе, `tests\NetCat.RealAppAcceptance\bin` — только `Release\`, `tests\NetCat.LifetimeProbe\bin` — есть Debug и Release.
Что сломается: «свежий клон + `dotnet build` (Debug по умолчанию)» ⇒ Test-Candidate25Evidence и Test-ZapretLifetime работают, а Deploy-HelperToVm11/Run-TorRealApp/Run-NovemberVm* умирают на `Get-ChildItem` по отсутствующему Release-пути; наоборот Debug-only-сборка убивает первую половину. Плюс у Test-Candidate25Evidence нет `Test-Path`-стража с внятным сообщением — падение через CommandNotFoundException.
Опровергнуть: если в CI/руководстве явно зафиксировано «всегда build -c Release» (RELEASE_GUIDE не читался — не приказы).

**UPD-4n | P2 | Deploy-Candidate30.ps1:60, 67 / Deploy-Candidate26.ps1:44 / Deploy-Runner.ps1:10-12**
Цитата: `RunnerExists = Test-Path -LiteralPath 'C:\NetCat-C30-acceptance\work\runner\NetCat.VmAcceptance.exe'` … `if ($guestResult.GuestHash -ne $expectedHash) { throw …` … `ModulesCount = (Get-ChildItem -Path 'C:\NetCat-C26-acceptance\work\modules' -Recurse -File).Count` … `Copy-Item -LiteralPath $inputZipLocal -Destination 'C:\NetCat-C26-acceptance\input.zip' …` / `Expand-Archive … -DestinationPath 'C:\NetCat-C26-acceptance\work' -Force`.
Условия: (1) runner на гостя C30 отсутствует; (2) состав `modules\` в artifacts изменился между прогонами; (3) цепочка версий runner'а.
Что сломается: (1) RunnerExists — информационное поле, единственное `throw` — по хэшу exe ⇒ «SUCCESS: Candidate30 deployed» печатается и без раннера; (2) `Copy-Item -Recurse -Force` слияет каталог поверх, лишние файлы прежнего билда остаются, а ModulesCount (счётчик!) это не ловит — расхождение версий файлов хост↔гость не детектируется (хэш проверяется только у NetCat.exe); (3) единственный скрипт, кладущий runner, пишет в `C26-acceptance`, а Deploy-Candidate30:35 берёт его из `C28-acceptance\work\runner` — звено C26→C28 ничем из прочитанного не заполняется.
Опровергнуть: для (3) — если Test-*/acceptance_c30-скрипты (не мой пакет) деплоят runner в C28.

**UPD-4o | P2 | Run-Candidate24-FullAcceptance.ps1:21, 77, 346, 379**
Цитата: `Remove-Item -Path C:\NetCat-C24-acceptance -Recurse -Force -ErrorAction SilentlyContinue` … `ExitCode = $process.ExitCode` (пишется, не бросается) … `Status = if ($hashMatches -and $procs.Count -eq 0) { "DEPLOYED_AND_STOPPED" } else { "VERIFICATION_FAILED" }` … `Write-Host "Candidate24 VM acceptance execution completed successfully!"`.
Условия: (1) натив-раннер завершился ненулевым кодом; (2) ручная деплой-верификация дала VERIFICATION_FAILED; (3) повторный запуск при вычищенных artifacts (в текущем `artifacts\` каталогов `NetCat-1.0.0-beta.1-Candidate24` и `Candidate24-vm-input.zip` нет).
Что сломается: (1,2) упало на шаге [4/7] или [7/7] ⇒ коды зафиксированы в json, но скрипт завершается 0 и печатает «completed successfully» — сравните с C25, где тот же шаг бросает (`throw "Native runner stage FAILED…"`); (3) wipe-first: гостевой каталог стирается ДО проверки наличия исходников ⇒ при мёртвых artifacts повторный запуск уничтожает прошлое рабочее развёртывание гостя и падает на копировании, оставляя пустые work/evidence.
Опровергнуть: для (3) — если artifacts\Candidate24* присутствует в полном дереве (листинг artifacts\ — 58 записей, нет).

**UPD-4p | P2 | Test-Candidate26-Startup.ps1:83-85**
Цитата: `$evidenceDir = Join-Path $repoRoot 'artifacts\Candidate26-acceptance-evidence'` / `$resPath = Join-Path $evidenceDir 'startup-test-a.json'` / `$res | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resPath -Encoding UTF8`.
Условия: каталог не создаётся скриптом (создаёт только Run-PreFlight.ps1:69-70); в текущем `artifacts\` каталога `Candidate26-acceptance-evidence` нет.
Что сломается: одиночный запуск Startup ⇒ вся работа гостя выполнена, а `Set-Content` бросает «path not found» на последнем шаге — весь гостевой прогон (45 с ожидания + снапшоты) теряет evidence.
Опровергнуть: если запуск всегда предшествует Run-PreFlight (создающий каталог) в одном pipeline.

**UPD-4q | P2 | Test-Candidate26-Startup.ps1:39, 66, 68**
Цитата: `$ovpnReady = (Test-OpenVpnReady $text $inv) -and ($ovpn.Count -eq 1)` … `Ready = $ready` … `OpenVpnReady = $ready`.
Условия: TUN здоров, OpenVPN не готов (или наоборот) — `$ready` в цикле (строка 42) это конъюнкция `$tunHealthy -and $ovpnReady`.
Что сломается: разбор evidence ⇒ поле `OpenVpnReady` дублирует общее `Ready`, специфичное значение `$ovpnReady` (видимое после цикла) не используется — «OpenVpnReady=True» при нездоровом TUN невозможно, скрытая подмена смысла поля в единственном артефакте скрипта.
Опровергнуть: если контракт evidence-файла объявляет OpenVpnReady ≡ Ready.

**UPD-4r | P2 | Run-PreFlight.ps1:17 (+ Test-Candidate26-Startup.ps1:19, Test-OpenVpnStandaloneProbe.ps1:14)**
Цитата: `Get-Process -Name NetCat, sing-box, openvpn, xray, zapret -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue`.
Условия: процесс zapret-ядра называется `winws.exe` (MAP:56 — «zapret/winws: ZapretService.StartInternal»; список C28/30 содержит `winws`). Имени процесса `zapret` в семье нет ни у одного другого скрипта.
Что сломается: «очистка перед прогоном» ⇒ `winws.exe` (и `tor.exe`, `TgWsProxy_windows` — отсутствуют во всех трёх списках) переживает preflight/startup; `Remaining processes: 0` печатается при живом winws; последующий запуск NetCat поверх живого zapret-ядра.
Опровергнуть: если у winws.exe в этих билдах ProcessName действительно `zapret` (Get-Process -Name матчит имя образа, не product).

**UPD-4s | P3 | Run-NovemberVmSmoke.ps1:36 (сравнение: Run-BuiltinTorPackageSmoke.ps1:71)**
Цитата: `if($result.ExitCode -ne 0 -or $result.RemainingOwnedRuntimeCount -ne 0){throw 'Guest EXE smoke did not pass.'}` против `if($result.ExitCode -ne 0 -or $result.StderrBytes -ne 0 -or $result.RemainingRuntimeCount -ne 0){throw 'Standalone package smoke failed.'}`.
Условия: `--smoke` приложения пишет непустой stderr при exit 0.
Что сломается: smoke-шаг ⇒ пакетный smoke считает stderr-байты провалом, EXE-smoke — нет; непустой stderr проходит как успех (поле в json пишется, но не проверяется). additionally: в `Run-NovemberVmSmoke` guest-каталог `$application` не чистится перед копированием (строки 15-19 — merge), стареющие dll остаются.
Опровергнуть: если для EXE-smoke осознанно разрешён stderr (логирование в stderr при успехе).

**UPD-4t | P3 | Deploy-HelperToVm11.ps1:9-18, 20-24**
Цитата: `Write-Host "Cleaning remote helper directory..."` … `Get-ChildItem -LiteralPath $path -File | Remove-Item -Force` … `Write-Host "Copying fresh helper files..."` … `Get-ChildItem -LiteralPath $helper -File | ForEach-Object { Copy-Item … }`.
Условия: локальный Release-каталог пуст/отсутствует или сессия рвётся при копировании.
Что сломается: копирование ⇒ guest-helper уже очищен, новая копия не завершена — единственная копия helper'а на VM11 потеряна до следующего успешного запуска; верификация — только `Name, Length, LastWriteTime` (строка 21), хэша нет, в отличие от всех Deploy-Candidate*.
Опровергнуть: если helper на VM11 всегда воспроизводим из хоста одной командой и разрыв сессии здесь приемлем.

**UPD-4u | P3 | Run-BuiltinTorPackageSmoke.ps1:14, 62-69 (+ Run-GlobalTorPackageSmoke.ps1:67)**
Цитата: `$guestReviewName='builtin-review-'+(Get-Date -Format 'yyyyMMdd-HHmmss')` … `Copy-Item -LiteralPath "$guestRoot\baseline\artifacts\update-progress-ui.png" -Destination "$evidence\update-progress-ui.png" -FromSession $session -Force` … `Get-ChildItem -LiteralPath "$root\baseline\artifacts" -Filter 'builtin-tor-vpn-switch-*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1 | Copy-Item …`.
Условия: (1) каждый запуск; (2) отсутствие `C:\NetCat-Audit\20261103\baseline\artifacts` на госте.
Что сломается: (1) никем не убираемые review-каталоги копятся в госте вечно, отчистка никем не предусмотрена; (2) шаг после smoke-json ⇒ при отсутствии baseline бросание происходит уже после записи `*-smoke.json` — на хосте остаётся json без png/switches; (3) в GlobalTor-скрипте свежий `tor-four-switches-result.json` берётся из FILTER `builtin-tor-vpn-switch-*.json` — evidence одного аудита склеивается с артефактами другого (последний по LastWriteTime, не по свежести прогона).
Опровергнуть: если `baseline\` на VM11 — примонтированный неизменяемый снимок и accumulation осознанна.

**UPD-4v | P3 | Run-Candidate25-FullSystemAcceptance.ps1:390, 448-460, 566-568**
Цитата: `Remove-PSSession $session -ErrorAction SilentlyContinue` … `$s1 = Connect-VmSession` / `$rebootEvidence += Get-VmRebootMetrics $s1 "All_Components_OFF" $r1` / `Remove-PSSession $s1 …` … `} finally {` / `    Remove-PSSession $session -ErrorAction SilentlyContinue`.
Условия: исключение внутри reboot-стадии (например UPD-4g) между `Connect-VmSession $sN` и его `Remove-PSSession`.
Что сломается: сбой на reboot-N ⇒ сессии sPrep/sN утекают (finally чистит только `$session`, удалённый на строке 390), гостевые runspace'ы висят до разрыва VM; на повторный запуск — второй набор.
Опровергнуть: если PSSession в PS5.1 GC-ится достаточно быстро, чтобы утечка была незначима.

**UPD-4w | P3 | Test-ZapretLifetime.ps1:6-8, 39**
Цитата: `$taskRun=Join-Path $taskLogs ('zapret-live-'+[guid]::NewGuid().ToString('N'))` … `$taskReport=Join-Path $taskLogs 'zapret-live-report.json'` … `$taskChild.CommandLine -notmatch '(?i)NetCat[\\/]runtime[\\/]zapret[\\/]zapret-hosts') {continue}`.
Условия: (1) каждый запуск; (2) провал mode-итерации, при котором owner мёртв, а winws-ребёнок жив (сирота с командной строкой из `filter.json`, не из `runtime\zapret\zapret-hosts`).
Что сломается: (1) per-run каталоги копятся в `artifacts\test-logs` навечно, единственный отчёт перезаписывается — история прогонов не переживает следующий запуск; (2) sweep сирот тестовый winws не ловит (фильтр по hostlist) — расчёт только на job-object `ProcessHost` внутри LifetimeProbe; если owner exited раньше ребёнка, сирота остаётся.
Опровергнуть: если ProcessHost-джоб гарантированно убивает winws при любом исходе owner'а (Program.cs:83-93 прочитан, job-семантика — ProcessHost.cs, не мой пакет).

**UPD-4x | P3 | Run-Candidate25-Autostart.ps1:46, 51-53**
Цитата: `if(-not $observed){throw 'VM unreachable; autostart NOT VERIFIED. …'}` … `if($prepared){` / `if(-not $session){$session=New-PSSession -VMName $VmName -Credential $credential}`.
Условия: VM не вернулась за 180 с (throw строки 46) и `$prepared=$true` — finally делает `New-PSSession` по мёртвой VM.
Что сломается: недостижимость VM ⇒ исключение внутри finally замещает внятное сообщение «autostart NOT VERIFIED» на сырую ошибку PSSession; диагностика теряется в ровно том сценарии, ради которого сообщение написано.
Опровергнуть: если `New-PSSession -VMName` на выключенной VM не бросает (а возвращает мёртвую сессию) — тогда finally доходит до строки 55 и падает иначе; нужно проверить поведение.

**UPD-4y | P3 | Test-Candidate26-DefaultRoute.ps1:85-87, 100**
Цитата: `} } catch { $restoreFailure=$true } finally {` / `Set-NetIPInterface -AddressFamily IPv4 -InterfaceIndex $PhysicalInterfaceIndex -InterfaceMetric $original.InterfaceMetric -AutomaticMetric $original.AutomaticMetric -ErrorAction Stop` / `}` … `$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $folder 'result.json')`.
Условия: восстановление метрики (внутренний finally, строка 86) само бросает — редко, но это единственный шаг без страховки внутри finally-цепочки.
Что сломается: сбой восстановления ⇒ исключение уходит из внешнего finally, `result.json` не пишется вообще — гостевая evidence-папка (`candidate26-routing-<guid>`) остаётся с before/raised-снимками и без Status; «Incomplete» не фиксируется нигде.
Опровергнуть: если Set-NetIPInterface с валидными `$original.*` не бросает никогда.

**UPD-4z | P3 | Run-NovemberVmTargeted.ps1:75-76, 84-85**
Цитата: `& taskkill.exe /PID $process.Id /T /F | Out-Null` / `throw 'The bounded VM test run exceeded its deadline.'` … `foreach ($name in "$Run.trx","$Run.stdout.txt") { Copy-Item -FromSession … }`.
Условия: тестовый прогон превысил `$TimeoutMinutes`.
Что сломается: таймаут ⇒ throw происходит ДО цикла копирования — `$Run.out.txt`/`$Run.err.txt`/частичный trx остаются на госте в `incident-targeted\`, хост не получает ни одного файла провалённого прогона; повторный запуск с тем же `$Run` перезапишет guest-выходные (trx/err), разрушив улики первого.
Опровергнуть: если инс inspect-скрипты (ERR-11) забирают эти файлы с гостя отдельно.

---

## Кросс-наблюдения (не находки, контекст для оркестратора)

- **Жизненный цикл в целом**: семья деплоя гостя — «merge поверх живого каталога» (`Copy-Item -Recurse -Force`), без staging-каталога и атомарной подмены; единственная реальная верификация — хэш `NetCat.exe` (Deploy-C26/28/30), модули — только счётчик. Idempotent-повтор работает лишь когда процессы в госте убиты (C28/30) и исходники на месте; C26-ветка — нет (UPD-4a).
- **Логи/стейджи между запусками переживают**: `C:\NetCat-C2x-acceptance\{work,evidence,verification}`, `C:\NetCat-Audit\*`, `%LOCALAPPDATA%\NetCat-Test\*.xml` (credentials — отдельная зависимость, 4 разных пути). Lock-файлов у скриптов нет; единственная защита от коллизий — timestamp-имена и «refusing replacement» (Run-BuiltinTor:21).
- **Согласованность хост↔гость**: hash-pin `ReleaseHash` (Measurements.ps1:2) — единственный жёсткий якорь идентичности кандидата; остальные скрипты верят пути.
- Probe-вызовы: `--validate-evidence <file>` соответствует CLI `NetCat.VmAcceptance/Program.cs:25` (`args.Length == 2 && args[0] == "--validate-evidence"`) — расхождений формата аргументов не найдено.

## Не прочитано

- `scripts\verification\Measurements.ps1` — только grep функций/строки 2-19 (пакет ERR-11): тела `Get-OwnedProcesses`, `Write-AcceptanceEvidence`, `Stop-AcceptanceInstance` не читались — выводы о них косвенные.
- `scripts\verification\Invoke-GuestStage.ps1`, `Sync-VerificationScripts.ps1`, `Get-PrivateAcceptanceTargets.ps1`, 11×`acceptance_c30\Test-*.ps1`, 11×`acceptance\*.ps1` — не читались (ERR-11); Run-Candidate30-Acceptance и stages 9-14 анализировались как «чёрный ящик».
- `tests\NetCat.RealAppAcceptance\Program.cs` — не читался (ERR-8): не подтверждена гипотеза UPD-4d про каталог `real-app-$run`.
- `tests\NetCat.VmAcceptance\Program.cs` — только grep (строки 15, 25, 39, 54).
- `tests\NetCat.LifetimeProbe\Program.cs` — строки 75-119 (mode `winws-owner`), остальное — CONC-2b.
- `src\NetCat.Network\OpenVpnService.cs` — только grep по `openvpn-route` (NET-4).
- `RELEASE_GUIDE.md`, `docs\`, содержимое `artifacts\` (только листинги каталогов), contents `bin\` probe-проектов (только наличие каталогов).
- UPD-2 (ReleaseTool+скрипты сборки) и UPD-3 (UI обновление) — слепы по условию пакета; скрипты сборки/пакетов (Build-Release, Pack-*) не рассматривались, хотя мои находки пересекаются с их темой (artifacts-жизненный цикл, UPD-4o).