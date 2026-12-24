# REPORT — Blind-code-review NetCat (этап 5)

<!-- stage5 · REPORT.md · 2026-12-11 · оркестратор · по материалам .review/stage3/ и .review/findings/ -->

Ревью проведено по промпту `.review/review-prompt.md` (стадии 0–5). Ревьюер не менял код приложения: все артефакты в `.review/` и `.opencode/`; verifier работал в отдельном worktree (`C:\Users\akap\AppData\Local\Temp\opencode\netcat-verify`, detached HEAD `b435190f`), main-дерево не тронуто, ничего не коммитилось.

## Сводка

| Метрика | Значение |
|---|---|
| Пакетов (слепых прогонов) | **36** (9 профилей агентов) |
| Находок в отчётах этапа 2 | **530** (P1×6, P2×131, P3×393, P0×0 — по авторам) |
| Cite-check + skeptic (4 батча, deep-восстановление 2) | 530/530 вердиктов |
| **FINAL после judge** | **P0×0, P1×1 (UPD-2a)**; UPD-4a→P2, ERR-11a→P2 (слияние M9) |
| FALSE (цитата/премисса не выдержали) | **30** |
| UNCLEAR | 2 — оба закрыты judge'ом в FALSE |
| cite-FIX (суть TRUE, номера исправлены) | 19 |
| NARROWED (сужены, FINAL P3 кроме UPD-2a) | 12 |
| Review-тестов verifier'а | 16 (8 RED + 8 GREEN) + 16 детерминированных GREEN |
| Артефакты транскрипции | иероглифы/вставки в 10+ отчётах — на вердикты не влияли (cite-check сверял по коду) |

Источники чисел: `.review/stage3/merge.md` (машиночитаемый пер-файл), `judge.md`, `verifier.md`, `citecheck-*.md` (4 файла).

---

## ВОСПРОИЗВЕДЕНО (тест и его вывод)

Verifier создал 7 файлов `tests\NetCat.Tests\Review*Tests.cs` (16 тестов) в worktree; обход окружения: global.json→rollForward latestMajor, SDK 10.0.400 при пине 8.0.425. Канонический фильтр прогона — в `verifier.md`.

1. **UPD-2a (P1, единственный)** — 2 RED + 1 GREEN:
   - `ReleasePipelineMustInvokeSignRelease` — RED: «Sign-Release.ps1» не найден ни в одном скрипте репозитория; единственное упоминание — RELEASE_GUIDE.md:55.
   - `ManifestGateMustRequireSignatureInPipeline` — RED: `Write-PackageManifest` в Build-Release.ps1:31 вызван без `-RequireSignature`, хотя гейт существует (Write-PackageManifest.ps1:1,32).
   - `UnsignedBuildBreaksSelfUpdateAtRuntime` — GREEN-демонстрация: unsigned `NetCat.Updater.dll` → `PublisherTrust.RequireSamePublisher` (PublisherTrust.cs:26-27) бросает `InvalidDataException` — цикл самообновления сломан жёстко.
2. **UPD-4a (judge: P2)** — 1 RED + 2 GREEN-контраста:
   - RED: `Copy-Item` в Deploy-Candidate26.ps1:29 без предшествующего `Stop-Process` (grep — 0 совпадений).
   - GREEN-контрасты: C28:15 / C30:15 / PreFlight:17 имеют `Get-Process|Stop-Process -Force`; Test-C26-Startup finally :104-106 оставляет NetCat.exe живым (последний Stop-Process :19 < Start-Process :26) → sharing violation при следующем деплое.
   - НЕ ПРОВЕРЕНО: фактический `Copy-Item` в живой процесс на VM.
3. **ERR-11a (judge: P2, слияние M9)** — 3 RED + PS-симуляция:
   - RED: `AggregatorMustCheckChildExitCode` («LASTEXITCODE» не найден в Run-Candidate30-Acceptance.ps1); `AggregatorMustRunRealUiAcceptance` (Test-RealUiAcceptance.ps1 вне `$testScripts` — 11 имён); `AllAcceptanceScriptsPropagateVerdictToExitCode` (21 скрипт-офферндер).
   - PS-симуляция агрегатора на заглушках: скрипт, печатающий «CONFIRMED FAIL» с exit 0 → `Status=SUCCESS`; скрипт с exit 1 → тоже `SUCCESS` (catch :38 недостижим). Архетип: acceptance_c30\Test-01-CleanStartup.ps1:104-119.

---

## ДОКАЗАНО ПО КОДУ (полный путь выполнения)

### P1 — UPD-2a «релизный конвейер не зовёт подпись» (judge FINAL, держится)
Build-Release.ps1:10 → Build-Test.ps1 (publish :15, без подписи) → :12 Pack-Portable.ps1 (:127-130 ReleaseTool — только Ed25519-манифест) → Build-Release.ps1:31 `Write-PackageManifest` без `-RequireSignature` → :13 «Signed assets prepared» — небыль. Sign-Release.ps1 никем не вызывается; сам предписывает (в :8) регенерацию манифеста/ZIP после подписания — ручной фикс из RELEASE_GUIDE.md:55 не понижает находку: пайплайн не исполняет собственный документированный порядок. Runtime-следствие: PortableUpdate.PrepareAsync:58-60 (гейты также UpdateChannel.cs:73,79; RecoveryChannel.cs:30,61,65) → RequireSamePublisher → InvalidDataException.

### Judge-вердикты по P1-кандидатам (этап 2: ×6 → FINAL ×1)
- **UPD-4a → P2**: substance доказан (выше), но отказ ГРОМКИЙ (не ложно-зелёный); скрипт исторический (никем не зван, вытеснен C30); DECISIONS v1 уже понижал; продукт цел.
- **ERR-11a → P2 (M9)**: цепочка подтверждена (Test-15 :63,:75,:79 + агрегатор :30,:34), но вердикт всё же сохраняется в evidence JSON :79 и консоли ребёнка — ложно-зелёна только сводка acceptance-run-summary.json (читателей нет); тот же корень и те же строки у UPD-4b (P2) — P1/P2-разнобой нежизнеспособен.
- **ERR-2a/b/c → FALSE (вне P1)**: пакет ERR-2 — галлюцинация цитат (см. ОТКЛОНЕНО).

### UNCLEAR×2 — закрыты judge'ом без VM (оба FALSE)
- **SEC-3e**: PackageLimits.ExtractAsync:49,55-56 — OrdinalIgnoreCase HashSet-дедуп до создания файлов; NTFS не содержит двух имён, отличающихся регистром → ToDictionary (StagedExecutableTrustPolicy.cs:57-63) дубль-ключа не видит → ArgumentException недостижим; отказ будет внятным InvalidDataException :58.
- **UPD-4j**: targets валидны ДО :24 (Get-PrivateAcceptanceTargets.ps1:10-21); гостевой EAP=Continue не пропагируется; все .NET-пути защищены :53-125; единственный terminating-разрыв — Start-Process :24 (чистить нечего); worst-case самоилесящийся :14 + duplicate→catch :56.

### NARROWED×11 — FINAL (уровни по judge; все P3 кроме UPD-2a)
- **ERR-3h**: премисса опровергнута — ProjectReference с `ReferenceOutputAssembly="false"` НЕ исключает сборку LifetimeProbe; verifier: имя файла `NetCat.LifetimeProbe.exe`, Debug-копия существует; остаётся хрупкость layout `bin/<cfg>/net8.0-windows` (Candidate32FinalAuditTests.cs:23-26; Release-каталог хардкодит Candidate19PreflightTests.cs:17; LifetimeTests.cs:42,153 выводят cfg из bin теста — рассинхрон конфигураций).
- **SEC-2c**: ядро — `""` в AllowedExtensions (PackageStagingValidator.cs:84) обнуляет ветку :74-77 при проверке :155 (короткое замыкание); fail-open :162 латентен. Verifier: дыра наблюдаема на METADATA/RECORD/WHEEL; НЮАНС — «README» dies на check 5 :161-167 (inventory), не на extension-check. DECISIONS v1 «закрывает SEC-6e/7d» — оба FALSE, слияние живёт отдельно.
- **SEC-7a**: реальный путь — OpenVpnDestinationGateway.cs:276 Dispose→GetResult faulted-задачи мимо фильтров :83/:116 внутри lock(stateGate); disposed :267 ДО GetResult; «drain >15 с» недостижим.
- **SEC-4i**: формальный CA5392; фикс слит с SEC-1f (DefaultDllImportSearchPaths).
- **UPD-2f**: хэш-пин Measurements.ps1:2 + репак ломает приёмку (Invoke-GuestStage:15) — латентно.
- **UPD-2g**: Debug-пути Test-Candidate25Evidence.ps1:7 / Test-ZapretLifetime.ps1:15; слито с UPD-4m.
- **UPD-2h**: global.json НА ДИСКЕ (pinned 8.0.425) vs coverage.md:4 «удалён из дерева» — расхождение учёта.
- **UPD-2k**: гонка Test-Path→Get-Content Test-ZapretLifetime.ps1:26-28 (probe пишет одним WriteAllText, LifetimeProbe\Program.cs:87).
- **UPD-2l**: thumbprint-литерал Remove-NetCatModules.ps1:46 — следствие UPD-2a.
- **UPD-2m**: три конвенции имени артефакта (Build-Test.ps1:42 / ModuleUpdater.cs:388 / Build-Release.ps1:12) — латентно.

### Главная продуктовая находка вне P1 — ERR-10f
ProcessHost.ObserverError (ProcessHost.cs:163) — канал донесения исключений хендлеров и фактов остановки есть, но НЕ подключён ни в одном из 6 продакшн-хостов (RouterService.cs:90, OpenVpnService.cs:17, OpenVpnSidecar.cs:11, TelegramService.cs:8, ZapretService.cs:76, TorService.cs:276); подписки найдены только в тестах. следствие: 15-секундные остановки sing-box/tor/zapret в diagnostic.log — без единой строки-причины.

### Variant-analysis (verifier)
- **Weak exit-gate — 32 места**: 21 приёмочный скрипт + Run-Candidate30-Acceptance:30-37,50-56; Test-C26-Startup:88-93; Test-EnableOpenVpn / Test-OpenVpnStandaloneProbe / Test-VmDirect; Deploy-C26:55 / C28:61 / C30:70 (частично); Build-Release:13; Generate-TestInventory:32-33; ZapretParity\Program.cs:69. НЕ слабые: VmAcceptance Program.cs:22,420; RecoveryProbe:17,69; TrustProbe:92; RealAppAcceptance:36; throw-скрипты (Run-BuiltinTor, GlobalTorPackageSmoke, Run-NovemberVmSmoke:36, Run-NovemberVmTargeted:91, Test-ZapretLifetime).
- **Status-as-truth — 5 мест**: MainWindow.xaml.cs:1030-1031 (исходное); MainViewModel.cs:1087-1089 (RunAsync глотает всё, кодирует исход строкой Status); конкурентные писатели Status без гейта (MainViewModel.cs:194,200; MainWindow.xaml.cs:1043,1050,1044); MainViewModel.cs:440,445 (SaveAppearance — тот же корень).

---

## НЕ ПРОВЕРЕНО (чего не хватает)

1. **Живая система / VM** (правило ревью: не запускали): UPD-4a фактический Copy-Item в живой процесс; SEC-1d (XML задачи schtasks-фолбэка); NET-5a/5b (Tor при мёртвом HTTPS-пути и 6-мин бюджет); SEC-4a (инerval мьютекс→пайп на холодном старте); CONC-3a + UPD-1a..1e (цикл самообновления и восстановление — fake-update, сначала UPD-2a); NET-2b (тип адаптеров в whitelist); NET-3g/SEC-5a (реальные занятые порты); SEC-3i (404 для манифеста).
2. **ModuleBundleAcceptanceTests** — требуют корневой `bin\`, исключены из worktree-синхронизации.
3. **Гапы deep-cite-check**: тело NET-1b — по таблице сдвига (дословная сверка тела не выполнялась); CONC-4f TorService :581-594 — окно не перечитывалось; CONC-6a/c/d (RealAppAcceptance) — якоря по W1; XAML-цитаты вне темы батча.
4. **Тела ~20 Network-файлов и Updater-файлов** не читались ни одним агентом (catch-строки только grep) — FALSE «цитата не найдена» там могли бы быть дрейфом номера; verifier-правило: grep по тексту цитаты.
5. **Smoke-классы и STA-раннер** в живом прогоне не исполнялись (статические выводы); Candidate32UiAuditTests.Sta-раннер не эмулировался.

### Статус после VM11-прогона (2026-12-12) — полный чеклист и хроника: `.review/vm-run-plan.md`

1. **Живая система** — ✅ закрыто (15/15): UPD-4a ✅ LIVE (Copy-Item в живой 169-МБ exe → IOException «используется другим процессом»; после Stop-Process — OK); SEC-1d ✅ (schtasks-фолбэк AutostartService.cs:250-291: execTimeLimit=PT72H vs COM PT0S, startWhenAvailable=False vs COM True; SEC-7c-дедлок латентен); NET-5a/5b ✅ (**10 tor-RED — не код, а данные**: sig-пара от 04.11 подписана review-ключом, приложение ждёт main-ключ; переподпись ReleaseTool main-ключом → 10/10 GREEN на госте; слой-2 — отсутствующий каталог artifacts); SEC-4a/NET-2b/NET-3g/SEC-5a ✅ (suite 2065/2075 GREEN); SEC-3i ✅ fail-closed (404 манифеста → unauthorized upstream; блок в двух слоях, эскалация не нужна); CONC-3a+UPD-1a..1e ✅ все 6 ВОСПРОИЗВЕДЕНО (`.review/verifier-fakeupdate.md`: 13 тестов, 4 RED = заявленные дефекты, 9 GREEN-характеризаций; бонус — release-режим ReleaseTool сверен с ReleaseTrust.PublicKey).
2. **ModuleBundleAcceptanceTests** ✅ 9/9 GREEN на госте (root-cause testhost-8.0.31 решён `DOTNET_ROLL_FORWARD=LatestMajor`).
5. **Smoke/STA** ✅ suite GREEN, хрупкие прошли.
3–4. Гапы deep-cite-check и ~20 Network/Updater файлов — статические, VM-прогон не закрывает (остаются).

**Полная приёмка**: VmAcceptance ✅ full-runner VMEXIT 0 (native-results: total 87, passed-false 0, confirmed-false 2 = netsh.exe ∉ WindowsExecutableTrust-allowlist; нюанс — exit 0 скрывает confirmed-false, Program.cs:647). RealAppAcceptance ✅ **ConnectedPass** (корни прежних RED: фикстура Host="" → FormatException «Некорректный адрес сервера»; session-0 PS Direct → WPF-окно IsWindowVisible=False; финальный прогон — Interactive scheduled-task + автологон). ZapretParity ✅ детерминированно МЁРТВ (cmd.exe ∉ trust-allowlist — проблема харнесса; production winws не затронут).

---

## СПОРНО

- **NET-5f (СУЖЕНА)**: остаётся «при country==\"\" GETINFO каждую секунду (:450/:455/:458), деля 8-с бюджет (:400)»; ветка «OCE → перезапуск поколения» опровергнута (guard :455-456 «Cosmetic lookup… must not tear down a Ready generation»).
- **SEC-2c** — дыра реальна, но латентна и наблюдаема не на «README» (dies на inventory), а на METADATA/RECORD/WHEEL; уровень P3.
- **UPD-2a** — judge счёл, что документированный ручной фикс (RELEASE_GUIDE.md:55) НЕ понижает P1 (пайплайн не исполняет свой порядок); DECISIONS v1 и skeptic сужали находку (цепочка :10→:15→:127-130→:31). Финал: P1.
- **ERR-11a** — judge понизил до P2, ссылаясь на сохранение вердикта в evidence JSON и общую с UPD-4b строку-корень; verifier независимо подтвердил цепочку (3 RED + симуляция). Расхождение автор-оценка (P1) vs judge (P2) задокументировано.
- **Cite-FIX UPD-4b** (ModuleUpdater :950-974→:958-982) — это запись линейного сдвига +8, НЕ цитата UPD-4b (ERR-10.md:211); в REPORT не путать.

---

## ОТКЛОНЕНО (FALSE=30 + UNCLEAR→FALSE×2; кратко почему)

- **ERR-2a..2p (16)** — пакет-галлюцинация: ~28 из 30 цитируемых файлов не существуют; NovemberSocketTests.cs физически 117 строк (цитируемые :231-321 отсутствуют); ProcessHostTests.cs / TelegramTests.cs / ProxyEndpointTests.cs / RouterServiceTests.cs / SettingsStoreTests.cs / SubscriptionSchedulerTests.cs / SmokeHarness.cs / ProxyDiagnostics.cs / ResourceProbe.cs / RuntimeCoordinatorTests.cs / SignedComponentUpdatesTests.cs / StateObservationLogTests.cs — не существуют. Замечание Claude «уровни завышены» подтверждено.
- **ERR-3v, ERR-3x (2)** — сняты самими авторами: условия «тогда находка снимается» выполнены (StaleAdapterRouteSwitchTests.cs:274-276; SubscriptionAcceptanceTests.cs:97-104).
- **SEC-2h** — established_notify выдаёт снимок только открытых хендлов (windivert.c :6176-6316); FIFO — CLOSE мёртвого winws предшествует OPEN cleanup-хендла.
- **SEC-3a** — self-signed, Issuer==Subject, CRL-точки нет.
- **SEC-5h** — count из того же вызова GetIpForwardTable2.
- **SEC-5j** — iphlpapi/ntdll/kernel32 не в корне приложения (модули в bin/<module>/).
- **SEC-6c** — ровно пять `..` = корень репозитория.
- **SEC-6e** — PackageComponentAllowlist.json встроен, ~500 записей, непуст.
- **SEC-6g** — единый продюсер ZIP (CreateEntryFromFile).
- **SEC-7c** — schtasks /Create /F печатает <4 КБ — дедлок недостижим.
- **SEC-7d** — инвентарь непуст.
- **UPD-2b** — «четыре ..» арифметическая ошибка: пять `..`, DirectoryNotFoundException не возникает.
- **UPD-4d** — helper сам создаёт real-app-$run (:59-60) и пишет result-private.json (:773).
- **UPD-4v** — top-level catch нет → PSSession умирает со скриптом.
- **SEC-3e, UPD-4j** (UNCLEAR×2) — закрыты judge'ом: FALSE (см. ДОКАЗАНО ПО КОДУ).
- **Перевороты deep-проходов** (не FALSE в финале): CONC+NET deep — все 11 W1-FALSE перевёрнуты в TRUE (CONC-2d/2e/3e/4e/5f/6k, PROBE-d, NET-1l/3e/4d/6q/6r — NET-5f ушёл в NARROWED): W1 искал цитату не в том файле (микроатрибуции). W2 deep — 146/146 TRUE (ERR-11f и ERR-7ad восстановлены). **PROBE = a..e — ВСЕ 5 TRUE** (устаревшая judge-заметка «4 P3» перекрыта deep-отчётом); **CONC-6k TRUE — кандидат присоединения к M9**.

---

## Merge и переименования

### M1–M9 (исправленный M1 по judge)
- **M1 = CONC-2a + CONC-3c + CONC-4l** — App.xaml.cs:205 `() => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None)` (unobserved fire-and-forget). CONC-3c (устаревший снимок Telegram.Running → неверный resume-тикет) — подпункт; CONC-1a (ProcessHost.cs:190-193 гонка readers) и CONC-3a (реентрантный ExitAsync) — отдельные находки; CONC-4b — sibling темы «telegram не выживает рестарт/гонку» (+NET-6a).
- **M9 = UPD-4b** (Run-Candidate30-Acceptance.ps1:30,34) + UPD-4c + UPD-4k + UPD-4l + UPD-4o + **ERR-11a (+11b/11m) + ERR-8 exit-gate семья (8a/8c/8d/8x) + REALAPP-b + CONC-6k** — «exit code напечатан/записан, но не enforced».
- M2 CONC-5a+3d; M3 CONC-4d+5b; M4 NET-3c/5c/5d; M5 NET-3g/5e; M6 NET-1i/4j; M7 NET-5i/5c/4k; M8 SEC-1j/1k — подтверждены кодом (citecheck-concnet.md, citecheck-secupd.md).

### 10 семей сворачивания (каркас REPORT, judge)
1. Exit code не enforced (~15 находок, один корень — самая большая кросс-пакетная тема); 2. Текст/source-grep вместо поведения (~25, + крыло SEC-7b/1g/4g); 3. Дубли тест-хелперов (FindRoot ×6, STA ×2, bind ×3, Echo-серверы ×4, PS-парсеры ×3, zapret-фикстура ×4); 4. Гигиена фикстур (temp-каталоги без очистки, Dispose не в finally); 5. Слепые тайминги; 6. Silent skip (ERR-3h — НЕ сюда, тема 8); 7. Локальные копии production-логики (+ERR-9o — расхождение «localdomain» уже видно); 8. Bin-layout / LifetimeProbe-пути; 9. Синхронизация якорей версий/списков (ERR-3i/7q/8v/10ac/11c — **две константы ReleaseHash C14B5FAC… (Measurements.ps1:2) vs 2671DB7C… (VerificationModel.cs:13) держать видимой**); 10. Политика исключений (catch-глотание + async-void без DispatcherUnhandledException во всём src — 9a/9b/9r/9s/9u).

### Раздельные темы (не сворачивать)
Релизный конвейер/подпись; exit-gate завершения (CONC-3a/3b, UPD-3c); ProcessHost lifecycle (CONC-1a..1g, CONC-4a, SEC-2a); супервизия циклов (NET-2a, NET-3c); telegram (M1+CONC-4b+NET-6a); статический трекер (CONC-5a, NET-2c/3d); состояние/персистенция (SEC-1a, SEC-1j/1k); ERR-10f (ObserverError); спорные verifier'а (SEC-2c/ERR-3h/ERR-11c/ERR-11d). Мёртвый код TRUE (безвредный, не смешивать с поведенческим): CONC-2h, CONC-6k, NET-5c, NET-6g.

### Переименования и ID
- **CONC-2b → PROBE-a..e** (LifetimeProbe; все 5 TRUE, P3, hygiene-тема).
- **Находка «ERR-8b» (в ERR-8.md) → REALAPP-b** (RealAppAcceptance\Program.cs:271-272/308-309 ранний return 0) — коллизия с пакетом ERR-8b (находки ERR-8b-a..o) разрешена.
- **ID-пропуск ERR-9x** — подтверждён (нумерация субагента 9w→9y); в ERR-9 25 находок.

---

## Топ-быстрых побед (DECISIONS v1, актуализировано cite-check)

1. **SEC-2c** — `""` в AllowedExtensions: одна строка (сужена до P3, латентна; SEC-6e/7d FALSE — слияние отдельно).
2. **SEC-1f** — атрибут `DefaultDllImportSearchPaths(System32)` на три сборки (закрывает SEC-4i формально).
3. ~~ERR-2a + ERR-2c~~ — **отсеяны** (пакет-галлюцинация); замена candidates: UPD-4b+4q+4i+4r (проверка $LASTEXITCODE — M9-ядро).
4. **UPD-4b + UPD-4q + UPD-4i + UPD-4r** — проверка `$LASTEXITCODE`, имена переменных/файлов, защита Stop-Process.
5. **SEC-3c + SEC-4g + CONC-4l** — расширение фильтров исключений и обёртка fire-and-forget (по несколько строк).
6. **UPD-2a** — единственный P1: вызвать Sign-Release в конвейере в правильном порядке (подписать → хэш → манифест → zip) или явный `-RequireSignature`.

## Топ-архитектурных тем (DECISIONS v1)

1. Релизный конвейер и подпись (UPD-2a..2e, UPD-2l, SEC-6*, ReleaseTool) — первая волна, от неё зависит всё обновление.
2. Согласованность обновления и завершения (CONC-3a/3b/3e, UPD-1a..1e, UPD-3a..3d) — единый exit-gate, журналы восстановления, доставка результата пользователю.
3. Супервизия фоновых циклов и политика исключений (NET-3c/5d/CONC-5c, NET-2a, CONC-4l, SEC-3c/4g) — один хелпер цикла и единые правила фильтров вместо разрозненных catch.
4. Жизненный цикл процессов и shutdown (CONC-1a..1g, CONC-4a/4d/4f, SEC-7a, SEC-2a) — ProcessHost, Dispose без блокировок, утечки на выходе.
5. Состояние рантайма и персистентность (статический трекер CONC-5a/NET-2c/3d, SEC-1a, SEC-1j) + целостность доказательств приёмки (классификаторы SEC-7b, коды выхода UPD-4b).

---

## Покрытие, что не запускалось, артефакты процесса

- **Build**: 0 errors / 4503 warnings (этап 1); application и бинарники модулей НЕ запускались; служба/драйверы/registry/network не трогались; elevation не требовалась.
- **Секреты**: не читались и не цитировались (keys, .env, *.ovpn, gateway.json, подписки, пароли) — deny для всех агентов.
- **36 отчётов** = дословные тексты субагентов; ревьюеры перечислили непрочитанное в каждом пакете (см. «не прочитано» в queue.md и в отчётах).
- **Процессные сбои (напрямую)**: (1) отчёт CONC-2 утрачен → перезапуск слепым прогоном (новые ID 2a..2k); (2) W2-citecheck: оркестратор записал файл-реконструкцию до arrival настоящего отчёта — перезаписан дословно, два вердикта исправлены (ERR-11f, ERR-7ad); (3) ERR-2 — единственный пакет-галлюцинация (16/16 FALSE); (4) CONC+NET W1- скептик искал цитаты не в тех файлах — deep-проход перевёрнул все 11 FALSE; (5) ERR-7.md:269 — ошибка автора сводки («P3: 24», фактически 25) — отчёт сохранён дословно, пометка в queue.md.
- **Расхождения coverage.md** (диск — истина): VerificationHarness.cs отсутствует (взят VerificationHarnessTests.cs); acceptance\ — 9 ps1, не 11 (coverage.md:103); global.json НА ДИСКЕ, а coverage.md:4 говорит «удалён из дерева».
- **Сдвиги строк субагентов** (правило verifier'а — grep по тексту цитаты): MainViewModel.cs +9 для цитат ≥~1450 (НЕ uniform: :1818/:1846 точны); TorService.cs +8 после ~:449; Beta1RuntimeTests.cs +2; ModuleUpdater.cs +8; SubscriptionClient ±3; PhysicalNetworkMonitor.cs — БЕЗ сдвига (W1-версия «+7» снята); MainWindow.xaml.cs — без сдвига.
- **Коммит и модель**: HEAD `b435190f`; working tree dirty (ревью по состоянию working tree); модель Qwen4 (Strata · Default); 9 агентов `.opencode/agents/`, 5 скиллов `.opencode/skills/`; все 6 субагентов этапа 3 отработали ( skeptic×4, judge×1, verifier×1 — см. сессиID в queue.md).

## Provenance (источники)

| Файл | Что |
|---|---|
| `.review/findings/*.md` (36) | дословные отчёты слепых прогонов, 530 находок |
| `.review/stage3/citecheck-err1-6.md` | skeptic ERR-1..6 (144 вердикта) |
| `.review/stage3/citecheck-secupd.md` | skeptic SEC+UPD (117) |
| `.review/stage3/citecheck-concnet.md` | skeptic CONC+NET — DEEP (123; замещает W1) |
| `.review/stage3/citecheck-err7-11.md` | skeptic ERR-7..11 — DEEP (146; замещает реконструкцию) |
| `.review/stage3/judge.md` | judge FINAL (P1×1; UNCLEAR/NARROWED/MERGE) |
| `.review/stage3/verifier.md` | 16 Review-тестов + variant-analysis (worktree netcat-verify) |
| `.review/stage3/merge.md` + `_merge.ps1` | машиночитаемый merge 530 находок (FINAL: FALSE=30, UNCLEAR=2, FIX=19, NARROWED=12) |
| `.review/DECISIONS.md` | вердикты Claude v1 (227) + пометки оркестратора; топ-победы/темы |
| `.review/queue.md` | трекер всех стадий, семейства перекрёстков, «не прочитано» |
| `.review/coverage.md`, `.review/audit-context/MAP.md` | состав 36 пакетов; карта проекта |
| `.review/review-prompt.md` | авторский промпт стадий 0–5 |
| `.review/vm-run-plan.md` | чеклист VM11-прогона (15 пунктов) + хроника |
| `.review/verifier-fakeupdate.md` | п.6 (CONC-3a + UPD-1a..1e) — ✅ все 6 ВОСПРОИЗВЕДЕНО (13 тестов, 4 RED/9 GREEN) |

*Исправления кода не делались — по правилу промпта, пока не попросят.*

---

## Статус фазы исправлений (T1-T26 + T24 финал) — append 2026-12-13

<!-- stage5 · REPORT.md · секция статуса · T24 · журнал = .review/FIX-LOG.md (секции по задачам, не хронологические; baseline-43 = :82-127) -->

После stage-5 (строка выше — история на момент этапа 5) выполнена фаза исправлений: 2026-12-12/13, HEAD `a734681`, **NO-COMMITS** (дерево dirty по замыслу). Отчёты задач — `.superpowers\sdd\FIX-PLAN\task-{1..26}-report.md` (26 файлов); журнал — `.review\FIX-LOG.md`.

### Волны и гейты (task-24-brief.md)

| Волна | Задачи | Гейт | Итог |
|---|---|---|---|
| 0 | T1 baseline | suite = 2075/2075 (ожидание брифа) | **2052 passed / 43 failed / 2095 total** (41m41s) — 43 известных падения приняты как baseline-43 (R7-цель фазы: 0 НОВЫХ) |
| A | T2 (P1 UPD-2a) | round-trip конвейера + suite | ✅ Sign-Release в Build-Release между publish и манифестом; `-Clean`; манифест `-RequireSignature`; zip |
| B | T3-T7 | suite | ✅ UPD-4a/4b/4q/4i/4r; SEC-1c/1d; SEC-2c; ERR-3h; ReleaseHash single-source |
| C | T8-T12 | ReviewFakeUpdateTests (пара 3a GREEN) + suite | ✅ пара CONC-3a импортирована (T9) |
| D | T13-T18 | suite + Tor-фильтр | ✅ NET-1o/2a/2c/3c/3d/5d/6a/6b; SEC-1j |
| E | T19-T22 | suite | ✅ SEC-4a; tray-токен CreateMenu; last-update.txt |
| F | T23 | RED-тройка GREEN + suite | ✅ ReviewFakeUpdateTests доведён до 13 тестов (+74 строки vs refs) |
| доп. | T25, T26 (+T26-fix) | suite | ✅ RuntimeInterfaces/SingBoxConfig/StuckDialDetector/PortStartup/SocketStartup/DiscordVoiceNudger |
| финал | T24 | полный suite + diff-обзор + VM11 spot-приёмка | ✅ suite 2208/2208 (R7 чист) + diff-обзор (42 CHANGED/15 IDENTICAL/1 D + ref) + VM11 P1 = **PASS** (ConnectedPass, exit 0; GUEST_SIG Valid); Release-гейт partial (1545/1545 + 4th FailFast record) → кандидат manual 4b; **DONE_WITH_CONCERNS** |

### Ключевое

- **P1 UPD-2a закрыт:** конвейер Build-Release = suite-гейт → publish → **Sign-Release (Authenticode)** → Write-PackageManifest **-RequireSignature** → Pack-Portable; якорь доверия `PublisherTrust.RequireSamePublisher` — 0 правок vs baseline (IDENTICAL, diff-survey A.2).
- **Suite:** baseline-43 (2052/43/2095) → финал T24 (attempt 3, exclusion run TrayInteractionTests): **2208 passed / 0 failed / 2208 total, 19m51s** (полный total с исключённым = 2213) — R7: 0 новых failed-имён, фактически 0 failed (все 43 baseline + WATCH-5 прошли).
- **VM11 spot-приёмка (P1-путь живьём):** run t24-vm11-final-20261213b (off-baseline, -Deploy -Interactive): **ExitCode 0, Outcome=ConnectedPass, PostconditionsPassed=true** (Direct 204; TorCount=0/SingBoxCount=0/TunUp=false/SatisfactionEmpty=true; SettingsRestored=true); прогон #1 exit 999 = runtimeconfig хелпера 8.0.31 без rollForward (гостевая 8-я ветка 8.0.28) → фикс DOTNET_ROLL_FORWARD=LatestMajor User-level на госте (без правок файлов); GUEST_SIG=**Valid** (CN=NetCat Publisher; Root-импорт .NET ReadWrite — certutil-quirk); п.12 «no window» GuestAppRunning=False → adjudication (a) ordering/teardown — **P1=PASS**; VM memory 6 GB temp → **Startup=8388608000 восстановлен** (dynamic сохранён; guest-сессия ЦЕЛА).
- **Record-flaky (не чинились — src/scripts заморожены):** TraySingleLeftClickShowsWindow — hang 2/2 полных прогонов, probe 5/5 PASS (order-зависимый: OnUi :155 переиспользует мёртвый `Application.Current`-диспетчер; прецедент hangdump 11.12); AppearanceControlsRenderAndSave… — flaky под конкуренцией, probe 1/1 PASS; WATCH-5 из baseline-43.
- **Diff-обзор:** 42 CHANGED / 15 IDENTICAL / 1 удалён (TrayIntegration.cs, T20) + ref (+74 строк); 24 новых + 6 изменённых вне baseline; git status 433 = 178 M / 254 ?? / 1 D (остаток — user WIP). Таблицы A/B/C — `.review\task-24\diff-survey.txt`.