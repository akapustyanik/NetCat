<!-- stage3 · skeptic ERR-7..11 (deep, замещает реконструкцию) · 2026-12-11 · completed · дословно из отчёта субагента -->

# Cite-check ERR-7..11 — skeptic (этап 3, fp-check)

**Батч:** `.review\findings\ERR-7.md` (30), `ERR-8.md` (25), `ERR-8b.md` (15), `ERR-9.md` (25), `ERR-10.md` (34), `ERR-11.md` (17). **Всего: 146 находок → 146 вердиктов.**
**Метод:** fp-check (Step 0 переформулировка, цитаты дословно, строки ±3, опровержение тоже с file:line, 13 FP-паттернов, 6 gates, devil's advocate). Статический анализ: VM/приложение/тесты не запускались, секреты не читались.

## Итоги

| Пакет | Находок | TRUE (ПОДТВЕРЖДЕНА) | FALSE | СУЖЕНА | cite-FIX |
|---|---|---|---|---|---|
| ERR-7 | 30 | 30 | 0 | 0 | 0 |
| ERR-8 | 25 | 25 | 0 | 0 | 0 |
| ERR-8b | 15 | 15 | 0 | 0 | 0 |
| ERR-9 | 25 | 25 | 0 | 0 | 0 |
| ERR-10 | 34 | 34 | 0 | 0 | 0 |
| ERR-11 | 17 | 17 | 0 | 0 | 0 |
| **Итого** | **146** | **146** | **0** | **0** | **0** |

Пометок TRUE+note: 16 (7b, 7d, 7f, 7m, 7v, 8b-d, 8b-e, 8b-f, 9d, 9f, 10n, 10z, 10ac, 11f, 11n, 11o) — количественные/цитатные неточности внутри находок, не влияющие на вердикт.

## Вердикты по находкам

### ERR-7 (30/30 TRUE; P2:5 — 7a…7e, P3:25)

| ID | P | Вердикт | Доказательства | Аргумент / пометка |
|---|---|---|---|---|
| 7a | P2 | TRUE | TorBridgeDiscoveryTests.cs:18-21 | Цитата дословна, строки верны; substance подтверждён. |
| 7b | P2 | TRUE | TorAcceptanceDiagnosticsTests.cs:46-52 | Дословно; note: цитата пропускает строки 48/52 (субстанция не меняется). |
| 7c | P2 | TRUE | TorAutoBootstrapTests.cs:279-282 | Дословно. |
| 7d | P2 | TRUE | TrayRecoveryTests.cs:305-315 | Дословно; note: цитата фактически с :307 при заявленных :305 (±3 — допуск). |
| 7e | P2 | TRUE | TcpListenerRecoveryTests.cs:90-92 | Дословно. |
| 7f | P3 | TRUE | ZapretStrategyTests.cs:27 | Дословно; note: в находке «21 general*.bat» — на диске 22 (пересчёт). |
| 7g | P3 | TRUE | TorOnlyUdpNativeTests.cs:63-66 | Дословно. |
| 7h | P3 | TRUE | TrayRecoveryTests.cs:231-235 | Дословно. |
| 7i | P3 | TRUE | TorPayloadVerificationTests.cs:57-59 | Дословно. |
| 7j | P3 | TRUE | UpdateProgressUiTests.cs:48-52 | Дословно. |
| 7k | P3 | TRUE | VerificationHarnessTests.cs:90-96 | Дословно (сверено также при 11h: :91 — вызов powershell). |
| 7l | P3 | TRUE | Zapret2AndTorLatencyTests.cs:312-314 | Дословно. |
| 7m | P3 | TRUE | дубли между файлами пакета | Подтверждено; note: формулировка «дословно одинаковые» — неточность обёртки, дубли реальны. |
| 7n | P3 | TRUE | несогласованный паттерн удаления temp-каталогов | Подтверждено. |
| 7o | P3 | TRUE | TestSockets.cs:25-33 | Дословно. |
| 7p | P3 | TRUE | TouchpadScrollTests.cs:48, 248 | Дословно. |
| 7q | P3 | TRUE | VerificationModel.cs:13, 245 | Дословно; та же пара констант, что в 11c (сходимость подтверждена). |
| 7r | P3 | TRUE | TorAutoBootstrapTests.cs:191-193 | Дословно. |
| 7s | P3 | TRUE | TelegramUpdateRuntimeTests.cs:19-20, 110-113 | Дословно. |
| 7t | P3 | TRUE | TrayRecoveryTests.cs:185-186 | Дословно. |
| 7u | P3 | TRUE | UpdateRecoveryTests.cs:85-86 | Дословно. |
| 7v | P3 | TRUE | VpnMonitoringIntervalTests.cs:78, 192-193 | Дословно; note: InlineData — деталь обёртки. |
| 7w | P3 | TRUE | WinDivertCleanupTests.cs:18-19 | Дословно. |
| 7x | P3 | TRUE | TorAutoBootstrapTests.cs:149 | Дословно. |
| 7y | P3 | TRUE | TrayInteractionTests.cs:42 | Дословно. |
| 7z | P3 | TRUE | VerificationModel.cs:35, 40 | Дословно. |
| 7aa | P3 | TRUE | связь с русским текстом/индексами вкладок | Подтверждено. |
| 7bb | P3 | TRUE | рефлексия в приватные поля | Подтверждено. |
| 7cc | P3 | TRUE | VpnMonitoringIntervalUiTests.cs:52-55 | Дословно. |
| 7ad | P3 | TRUE | UpdateProgressUiTests.cs:60 | Цитата `finally {window.CloseTestWindow();Theme.Apply(new());}` дословно на :60. **Прежний citecheck-файл дал здесь FIX («TorService.cs:1080→1082») — ошибочный файл-привязка; 7ad цитирует UpdateProgressUiTests.cs, не TorService.cs** (TorService.cs живёт в src\NetCat.Network — glob подтвердил). |

### ERR-8 (25/25 TRUE; P2:2 — 8a, 8b; P3:23)

| ID | P | Вердикт | Доказательства | Аргумент / пометка |
|---|---|---|---|---|
| 8a | P2 | TRUE | VmAcceptance\Program.cs:647 (поля 539-548) | Дословно; exit-семейство. |
| 8b | P2 | TRUE | RealAppAcceptance\Program.cs:271-272, 308-309 | Дословно. Коллизия ID: находка 8b в ERR-8.md ≠ пакет ERR-8b-a..o. |
| 8c | P3 | TRUE | ComponentAcceptance\Program.cs:25-26, 73 | Дословно. |
| 8d | P3 | TRUE | ZapretParity\Program.cs:69 | Дословно. |
| 8e | P3 | TRUE | RecoveryProbe\Program.cs:41-42 | Дословно. |
| 8f | P3 | TRUE | RecoveryProbe\Program.cs:20 | Дословно. |
| 8g | P3 | TRUE | RecoveryProbe\Program.cs:13 (TrustProbe:88) | Дословно. |
| 8h | P3 | TRUE | TrustProbe\Program.cs:37 (53-54, 60-61, 70-71; 91) | Дословно. |
| 8i | P3 | TRUE | RealAppAcceptance\Program.cs:658-669 | Дословно. |
| 8j | P3 | TRUE | VmAcceptance\Program.cs:478 (ср. 505) | Дословно. |
| 8k | P3 | TRUE | VmAcceptance\Program.cs:599 (634-646) | Дословно. |
| 8l | P3 | TRUE | RealAppAcceptance\Program.cs:808-813 | Дословно. |
| 8m | P3 | TRUE | RealAppAcceptance\Program.cs:1019-1039 | Дословно. |
| 8n | P3 | TRUE | RealAppAcceptance\Program.cs:216 | Дословно. |
| 8o | P3 | TRUE | RealAppAcceptance\Program.cs:229-231 | Дословно. |
| 8p | P3 | TRUE | RealAppAcceptance\Program.cs:833-834 | Дословно. |
| 8q | P3 | TRUE | RealAppAcceptance\Program.cs:713 | Дословно. |
| 8r | P3 | TRUE | RealAppAcceptance\Program.cs:686 | Дословно. |
| 8s | P3 | TRUE | VmAcceptance\Program.cs:23 (29) | Дословно. |
| 8t | P3 | TRUE | VmAcceptance\Program.cs:573 | Дословно. |
| 8u | P3 | TRUE | VmAcceptance\Program.cs:578 | Дословно. |
| 8v | P3 | TRUE | VmAcceptance\Program.cs:143 | Дословно. |
| 8w | P3 | TRUE | ZapretParity\Program.cs:45-46 | Дословно. |
| 8x | P3 | TRUE | VmAcceptance\Program.cs:336 (ср. 333) | Дословно. |
| 8y | P3 | TRUE | VmAcceptance\Program.cs:435-436 | Дословно. |

### ERR-8b (15/15 TRUE; P2:3 — a,b,c; P3:12)

| ID | P | Вердикт | Доказательства | Аргумент / пометка |
|---|---|---|---|---|
| 8b-a | P2 | TRUE | TestSockets.cs:71-91, 113-118, 174-187 | «last resort»-блоки недостижимы на главном пути отказа — подтверждено. |
| 8b-b | P2 | TRUE | Candidate10Tests.cs:1148-1150 | Пять `..` + вакуумный assert — подтверждено. |
| 8b-c | P2 | TRUE | Candidate32UiAuditTests.cs:34-62 | STA-раннер: глотание после SetResult — подтверждено. |
| 8b-d | P3 | TRUE | RoutingTests.cs:337, 13-14; Candidate32ReleaseUiTests.cs:25-26; Candidate25Tests.cs:15; VerificationHarnessTests.cs:88 | Дубли root-вывода; note: в находке «~120» обращений — фактически ~193, «три» копии — фактически четыре (пересчёт, вердикт не меняется). |
| 8b-e | P3 | TRUE | LifetimeTests.cs:42; Candidate32FinalAuditTests.cs:23-24; FinalCodeAuditTests.cs:27-28 vs Candidate19PreflightTests.cs:17 | Две семантики пути; note: «три» → фактически 4 derivation. |
| 8b-f | P3 | TRUE | TestSockets.cs:37-57, 10-35 | SafePort/drain; note: DrainEphemeralExclusion имеет и внешние вызовы (пометка к аргументации). |
| 8b-g | P3 | TRUE | RoutingTests.cs:338-345 | TestArtifacts — подтверждено. |
| 8b-h | P3 | TRUE | TestIsolation.cs:7,17; xunit.runner.json:3-4; Candidate18NativeCollection.cs:7; TrayInteractionTests.cs:14 | Параллелизация выключена в 4 местах — подтверждено. |
| 8b-i | P3 | TRUE | TestIsolation.cs:16-17; MainViewModel.cs:528, 890-895; MainWindow.xaml.cs:49 | IsSmoke=true глобален — подтверждено. |
| 8b-j | P3 | TRUE | Candidate32UiAuditTests.cs:9-18 | Dispose глотает — подтверждено. |
| 8b-k | P3 | TRUE | Candidate32UiAuditTests.cs:131-142, 200; GlobalTorUiTests.cs:21-23, 38-50 | Реальный тайминг как условие прохода — подтверждено. |
| 8b-l | P3 | TRUE | VerificationModel.cs:279-288; VmAcceptance\Program.cs:23, 29 | Validate: `catch { return false; }` на :287 — сверено дословно (пересеклось с 11b). |
| 8b-m | P3 | TRUE | VerificationModel.cs:37-42 vs 34-35 | Мёртвый `Tun()` — подтверждено. |
| 8b-n | P3 | TRUE | RoutingTests.cs:169-177 | Утверждение о живой сети в unit-классе — подтверждено. |
| 8b-o | P3 | TRUE | VerificationHarnessTests.cs:86-97 | Реальный powershell.exe + 15с (:94 — CancellationTokenSource 15s) — сверено дословно (пересеклось с 11h). |

### ERR-9 (25/25 TRUE; P2:4 — 9a…9d; P3:21; 9x в файле нет — 9w→9y)

| ID | P | Вердикт | Доказательства | Аргумент / пометка |
|---|---|---|---|---|
| 9a | P2 | TRUE | UiResponsivenessMonitor.cs:23,33; MainWindow.xaml.cs:63; MainViewModel.cs:251; SettingsStore.cs:375 | Все строки сверены дословно. |
| 9b | P2 | TRUE | MainWindow.xaml.cs:1168 (+1163-1176, 1161) | FlushDesiredState до try — сверено. |
| 9c | P2 | TRUE | MainWindow.xaml.cs:1098; xaml:39, 1190-1192 | Collapsed/недостижимая ветка — сверено. |
| 9d | P2 | TRUE | MainWindow.xaml.cs:1025 (+1031, 1055/1070/1074; ср. MainViewModel.cs:1096) | Сверено; note: у «Очистить ресурсы» есть гейт CanCleanupResources (xaml:297, MainViewModel.cs:346) — потеря журнала верна для Retry/Stop/Dns, не для cleanup. |
| 9e | P3 | TRUE | MainWindow.xaml.cs:225 (+231, 243, 254; MainViewModel.cs:608; xaml:28) | Busy вручную — сверено. |
| 9f | P3 | TRUE | MainViewModel.cs:1086 (+xaml.cs:66-67, 968; xaml:74, 78, 237, 54) | Сверено; note: у кнопки xaml:138 есть CanCheckUpdates-гейт; без гейта — Save_Click-чекбокс на той же строке (пример сужен, суть не меняется). |
| 9g | P3 | TRUE | EditorDialog.cs:14,18; xaml.cs:112-120, 115 | OnAccept без lifetime — сверено. |
| 9h | P3 | TRUE | StateSmoke.cs:59,64 | Односторонняя проверка — сверено. |
| 9i | P3 | TRUE | StateSmoke.cs:44; xaml:12 | State.Tun vs TunDesired; grep: TunDesired в tests — ноль — сверено. |
| 9j | P3 | TRUE | LiveRulesSmoke.cs:24,39,21 | Подстрочное вхождение — сверено. |
| 9k | P3 | TRUE | TransactionSmoke.cs:62,35,37 | KeepAlive мёртв — сверено. |
| 9l | P3 | TRUE | Candidate32UiAuditTests.cs:190 (+203-205, 214-217, 47-50, 17) | Имя шире ассертов — сверено. |
| 9m | P3 | TRUE | ScrollSmoke.cs:25-26; SmoothScroll.cs:32 | Мёртвая логика — сверено. |
| 9n | P3 | TRUE | xaml.cs:1214 (+1218, 1234, 1247-1253, 860-862) | Условные скриншоты — сверено. |
| 9o | P3 | TRUE | xaml.cs:357,363; SingBoxConfig.cs:192 | Дубль маршрутизации — сверено. |
| 9p | P3 | TRUE | xaml.cs:40 | Культура — сверено. |
| 9q | P3 | TRUE | xaml.cs:861-862 | Мёртвые хендлеры — сверено. |
| 9r | P3 | TRUE | xaml.cs:1075-1079 | TimerTick без try — сверено. |
| 9s | P3 | TRUE | xaml.cs:49,59 | !IsSmoke ветки — сверено. |
| 9t | P3 | TRUE | xaml:175; xaml.cs:711 | Idle vs TestsBusy — сверено. |
| 9u | P3 | TRUE | xaml.cs:326 | ReadAllText без try — сверено. |
| 9v | P3 | TRUE | ColorPickerWindow.cs:47 (+63, 21) | NRE — сверено. |
| 9w | P3 | TRUE | FrontProxyEditor.cs:49,54,67 | Гонка Check — сверено. |
| 9y | P3 | TRUE | xaml:54 (+220) | LostFocus — сверено. (9x в файле нет — ID-пропуск подтверждён.) |
| 9z | P3 | TRUE | RuleEditor.cs:35-36; tests-grep RuleEditor/ColorPickerWindow/CaptureScreensAsync — 0 | Нулевое покрытие — сверено. |

### ERR-10 (34/34 TRUE; P2:7 — 10a…10g; P3:27)

| ID | P | Вердикт | Доказательства | Аргумент / пометка |
|---|---|---|---|---|
| 10a | P2 | TRUE | SubscriptionScheduler.cs:60-72 (67-72) | catch(Exception) — сверено дословно. |
| 10b | P2 | TRUE | ModuleUpdater.cs:255-285 (270) | `catch { return "Не установлен"; }` — сверено. |
| 10c | P2 | TRUE | xaml.cs:1029-1031 (1023-1034) | result=ok из устаревшего Status — сверено. |
| 10d | P2 | TRUE | MainViewModel.cs:234 (+155-235) | OPENVPN_SELECTION только в лог — сверено. |
| 10e | P2 | TRUE | MainViewModel.cs:162,174,900; ProcessHost.cs:247 | GUID-редкция `[идентификатор скрыт]` — сверено (ProcessHost.cs — src\NetCat.Engine; RuntimeIdentityDiagnostic.cs — Network, в находке не указан проект — не расхождение). |
| 10f | P2 | TRUE | ProcessHost.cs:163 (+24 ObserverError) | grep: ObserverError — только ProcessHost.cs, ноль подписчиков в src — сверено. |
| 10g | P2 | TRUE | MainViewModel.cs:312 (264-337) | catch IOException/UnauthorizedAccess пуст — сверено. |
| 10h | P3 | TRUE | RuntimeCoordinator.cs:284 (284, 321-326) | Projection-failure — сверено. |
| 10i | P3 | TRUE | MainViewModel.cs:322 (322,329 LogMetrics) | Дельта×5 — сверено. |
| 10j | P3 | TRUE | MainViewModel.cs:1067-1070 | Подстроки — сверено. |
| 10k | P3 | TRUE | BufferedLog.cs:62-64 | «127.0.0.1:», «10065» — сверено. |
| 10l | P3 | TRUE | BufferedLog.cs:13-14 | Мёртвые enum; grep DnsBadQuestionSize — только :13,114 — сверено. |
| 10m | P3 | TRUE | RoutingTraceCapture.cs:49; RouterService.cs:459 | INFO после переполнения — сверено. |
| 10n | P3 | TRUE | OpenVpnGenerationMonitor.cs:101 (+81-107) | Английская фраза; note: маркер PUSH_REPLY на :81, не :85-87; сообщение IOException — OpenVpnService.cs:302 (`OpenVPN завершился до готовности соединения.`), retry-детект OpenVpnRetryController.cs:279 — сверено. |
| 10o | P3 | TRUE | OpenVpnService.cs:109-112 | error:0308010C — сверено. |
| 10p | P3 | TRUE | TelegramService.cs:55 (8,35,62) | «10013» — сверено. |
| 10q | P3 | TRUE | PortStartup.cs:71 (61-71) | Синтетический AccessDenied — сверено. |
| 10r | P3 | TRUE | OpenVpnRouteJournal.cs:229-231 (222-232) | fault→Timeout — сверено. |
| 10s | P3 | TRUE | ZapretService.cs:159 (148-161, 145) | catch{} owner.json — сверено. |
| 10t | P3 | TRUE | TorService.cs:727 (690-728) | grep TOR_TRANSPORT_CACHE — только :725 SAVED — сверено. |
| 10u | P3 | TRUE | TorService.cs:260 (255-286) | resource-путь без лога — сверено. |
| 10v | P3 | TRUE | FrontProxyRuntime.cs:45-46 (38-53) | fail-closed без причины — сверено. |
| 10w | P3 | TRUE | RouterService.cs:475 (475-476) | Только имя класса — сверено. |
| 10x | P3 | TRUE | SettingsStore.cs:282 (270-303) | Тип вместо сообщения — сверено. |
| 10y | P3 | TRUE | MainViewModel.cs:445 (433-458) | 4 места — сверено. |
| 10z | P3 | TRUE | xaml.cs:1052 (RunJournalActionAsync 1023-1034) | stop-all без error=; note: суб-цитата «ошибки в :368-370» — это CleanupTemporaryResourcesAsync; StopComponentsAsync = MainViewModel.cs:1847-1868, ошибок не собирает, Telegram глотает на :1855. |
| 10aa | P3 | TRUE | TorControlSession.cs:105 (55-105) | Мёртвая ветка — сверено. |
| 10ab | P3 | TRUE | SubscriptionClient.cs:254 (26-77, 215-257) | lastError мёртв; grep — только :224,243,249 — сверено. |
| 10ac | P3 | TRUE | ProcessHost.cs:245 (242-249) | note: в Supported (:90) записан "hysteria2", hy2 — алиас ProfileImporter.cs:128; в Redact 13 альтернатив, не 12 (пересчёт). |
| 10ad | P3 | TRUE | TorService.cs:167-171 (160-171) | Глотание подписчиков — сверено. |
| 10ae | P3 | TRUE | MainViewModel.cs:264-337 (PumpLogsAsync; LOG_OVERFLOW :299) | Не покрыт тестами; grep LogMetrics|PumpLogs в tests — пусто — сверено. |
| 10af | P3 | TRUE | BufferedLog.cs:80-88 (+84-90) | Не покрыты ветки — сверено. |
| 10ag | P3 | TRUE | xaml.cs:1023-1034 | Busy-путь не покрыт — сверено. |
| 10ah | P3 | TRUE | MainViewModel.cs:900 (893-906) | Guid×Redact не покрыт — сверено. |

### ERR-11 (17/17 TRUE; P1:1 — 11a; P2:7 — 11b…11h; P3:9) — свежая верификация

| ID | P | Вердикт | Доказательства | Аргумент |
|---|---|---|---|---|
| 11a | P1 | TRUE | Test-15 (acceptance):63,75 и (acceptance_c30):63,75 — `$pass = $xrayRecovered -and $trafficRestored` / `Status = if ($pass) {...}` дословно в обеих копиях; Run-Candidate30-Acceptance.ps1:30 `& powershell.exe -File $scriptPath`, :34 `Status = "SUCCESS"` — $LASTEXITCODE не читается; grep `\bexit\b\|LASTEXITCODE` по acceptance\ и acceptance_c30\ — ноль совпадений (все 21 скрипт) | CONFIRMED FAIL → exit 0 → SUCCESS в summary. Усиление: catch/FAILED-ветка агрегатора (:38-46) почти мертва — нативный exit-код ребёнка не проверяется, даже throw дочернего скрипта даст SUCCESS. П1 подтверждён. |
| 11b | P2 | TRUE | Measurements.ps1:172-175 дословно (`--evaluate` без проверки кода, `--validate-evidence` проверяется); VmAcceptance\Program.cs:22 (return 0/1); VerificationModel.cs:284-285 (Validate = DeepEquals пересчёта с собой же); Test-Candidate25Evidence.ps1:13-14 (считает только invalid) | Связный ConfirmedFail проходит validate и нигде не enforcing'ится — цепочка (Measurements:172-175 → Program.cs:18-23 → Test-Candidate25Evidence:13-14) подтверждена. |
| 11c | P2 | TRUE | Measurements.ps1:2 `C14B5FAC…` vs VerificationModel.cs:13 `2671DB7C…`; Invoke-GuestStage.ps1:61 (CandidateIdentity='Candidate25' только при hash==C14B5FAC); VerificationModel.cs:244-245 (HashMatch против 2671DB7C + CandidateIdentity) | Константы несовместимы: при любом GuestHash падает ровно одна из двух проверок → Manual-стадия гарантированно ConfirmedFail (и незамеченна из-за 11b). Пересеклось с 7q (те же :13,245). |
| 11d | P2 | TRUE | Invoke-GuestStage.ps1:6-7 (дефолты C26) дословно; Run-Candidate25-FullSystemAcceptance.ps1:554 (вызов без -WorkDir/-EvidenceDir), :559 (коллектор ищет в C25\evidence); Invoke-GuestStage:170 (`<stage>-25.1.json` в $out=C26); Measurements.ps1:8 (Stop-AcceptanceInstance жёстко на C25) | Evidence стадий 9-14 пишется в C26, коллектор читает C25 → стадии молча выпадают; hash-проверка :15 — против C26-exe. Две точки синхронизации разных кандидатов подтверждены. |
| 11e | P2 | TRUE | Measurements.ps1:64 (throw 'Secret Site-A fixture required.') и :88 (`} catch { } finally {...}`) дословно; Invoke-GuestStage:17 (else `''`), :103-104 (soak), :159-164 (Network); контраст Invoke-RouteExperiment.ps1:191 (`$r.Error = $_.Exception.Message`); Program.cs:82 (fallback "Site-A") | Собственный throw ловится своим же catch{} → все-дефолтный объект, причина (фикстура vs DNS vs сайт) неразличима. Подтверждено. |
| 11f | P2 | TRUE | Все 5 цитат дословно: Test-16-18(c30):35-36,50,59 (`CredentialsDistinct = $true` на :59); Test-15:61 (`$sidecarHealthy = ($slice -match 'OPENVPN_SIDECAR') -or ($slice -match 'phase=Converged')` — обе копии), :63, :73; Test-19(c30):69-71,80; Test-14(c30):76,86-87; Test-01:44 (`$tunOk = …`), :77, :88; Test-RealUiAcceptance(c30):116,128; Export-RuntimeStructure.ps1:29 (реальное вычисление) | Все 7 подпунктов подтверждены построчно. **Прежний citecheck-файл дал FALSE («цитата не найдена») — опровергнуто: обе «ненайденные» цитаты дословно на Test-15:61 и Test-01:44.** |
| 11g | P2 | TRUE | Test-RealUiAcceptance(c30):16 (`openvpn\openvpn-route.json`) vs OpenVpnService.cs:21 (`Path.Combine(runtime,"openvpn-route.json")` — корень runtime); :57 (45с), :64, :72, :131-133 (catch → ErrorType); Test-02-04:41 (корневой путь), Test-14:15-18 (fallback); Run-Candidate30-Acceptance:6-18 (11 имён, RealUi нет), :18-20 (hash) | Дрейф пути журнала подтверждён: условие :64 никогда не истинно → 45с впустую → каскад null → catch. Единственный скрипт с hash-проверкой и настоящей UI-автоматизацией вне агрегатора. |
| 11h | P2 | TRUE | PrivateAcceptanceTargets.Tests.ps1:1 (mandatory ReportPath), :2 (EAP Stop), :9-17 (Check/Reject — не Pester, ни Describe/It), :30, :49 (`Failed=0` хардкод); grep по репозиторию: ни одного вызова, `Invoke-Pester` — 0 совпадений; targets.json в корне репозитория ОТСУТСТВУЕТ (листинг корня); :19→:32 мутация shared fixture; контраст VerificationCollectors.Tests.ps1 + VerificationHarnessTests.cs:91 | Все 4 подпункта подтверждены: не Pester, мёртв кроме ручного запуска, частичного отчёта не бывает (throw до :49), InRepository-тест проходит и без repo-гарда (файла нет — отклонит само отсутствие). |
| 11i | P3 | TRUE | Check-Profiles.ps1:6 (Add-Type … SilentlyContinue), :9-33 (here-doc C# top-level), :32 («Desired state saved!» внутри .cs), :34 (Set-Content setup-state.cs); Inspect-Settings.ps1:8 (runner\ против modules\ — два якоря одной сборки) | Here-doc никогда не компилируется; единственный эффект — записать файл. Подтверждено. |
| 11j | P3 | TRUE | Capture-OvpnConf.ps1:24-28 (`try { Copy-Item … break } catch {}`), :36-41 (ConfCaptured), :17 ($p не используется), :12 (Stop-Process -Force без --exit) | Пустой catch{} в цикле, exit 0 при ConfCaptured=False — подтверждено. |
| 11k | P3 | TRUE | Inspect-FailedTrx.ps1:2 (дефолтный путь), :5-7 ([xml]$trx, filter, «Failed count»); EAP в файле нет | Отсутствующий TRX → error record → $trx null → «Failed count: 0», неотличимо от чистого прогона. Подтверждено. |
| 11l | P3 | TRUE | Check-GuestTestDir:7-9; Check-OvpnConfig:7-9; Check-StandaloneLog:7-13; Query-GuestState:7-13; Inspect-GuestNetCat:13-17 — все `if (Test-Path …)` без else; Measurements.ps1:150 (SilentlyContinue); Invoke-GuestStage.ps1:51 (Exit-AcceptanceApp → OwnedRoutesRemoved); контраст Inspect-Vm11Evidence:22-24 («Directory does not exist!») | Silent skip подтверждён; вакуальная истинность OwnedRoutesRemoved при пустом runtime трассируема (Get-OwnedRouteKeys → @() → Count-OwnedRoutes → 0). |
| 11m | P3 | TRUE | Invoke-GuestStage.ps1:64 (`--check-updater` без проверки кода), :66 (freshness-гард), :78 (`if ($LASTEXITCODE -ne 0) throw` для prepare), :99 (`catch { $r.Alive=$false }`); Program.cs:420 (return 0/1) | Асимметрия exit-политики подтверждена дословно; схлопывание типов в soak — намеренное, но неразличимое. |
| 11n | P3 | TRUE | Invoke-RouteExperiment.ps1:2 (`= 14`), :149 и :226 (два Add-Type SilentlyContinue), :303, :309-314 (восстановление с SilentlyContinue); контраст Invoke-GuestStage:145 (throw без ifIndex); :191 (сохранение ошибки) | Дефолт 14 + схлопнутая компиляция + безмолвное восстановление подтверждены. Note: :279 — восстановление метрики БЕЗ SilentlyContinue (EAP Stop), а при полностью отсутствующем ifIndex скрипт умирает на :163 (Get-NetIPInterface, EAP Stop) до finally — «молча» верно для :303,309-314; сценарий «чужой, но существующий ifIndex → мусор в evidence» держится. |
| 11o | P3 | TRUE | acceptance\Test-13:25 (`-InterfaceMetric 20000` без -AutomaticMetric Disabled), :33-40 (`$scenarioAPass = (-not $ovpnHasDefaultA)`), :84-87 (`$scenarioBPass = $true`), :92 (`$pass`); c30-копия — те же строки (сверено); контраст Invoke-RouteExperiment:264 (`-AutomaticMetric Disabled`) | Вакуальные pass'ы подтверждены. Note: в чистом случае «нет ethernet-default» $pass всё же ловится гейтом `($null -ne $restoredDefault)` (:90-92) — вакуумный B-pass сам по себе PASS не даёт; но маркер «NO_ETH_DEFAULT_AT_START» в $pass не используется, поле печатается нераскрытым, а вакуумный A-pass (нет ovpn-адаптера) в $pass входит. |
| 11p | P3 | TRUE | `$repoRoot = 'd:\MyNetCat_v1.0'` — grep: 9/9 acceptance + 12/12 acceptance_c30 на :2; VM_win11 vs VM11 (Collect-GlobalTorFinalEvidence:2, Inspect-Vm11Evidence:6); COMPUTERNAME ×2 (Measurements:4, Invoke-RouteExperiment:7, Program.cs:37; Run-TorRealApp:32,40); credentials ×2 (vm_win11_credential.xml vs vm11-audit-credential.xml); 10.0.117.0/24 и 10.0.117.7/32 — 4 скрипта (Test-10:22, Test-14:73, Test-16-18:35, Test-19:69) при валидации CorporatePrefix в Get-PrivateAcceptanceTargets:16-21; цепочка site-a (Set-SiteA:10 → только C26; Invoke-RouteExperiment:156 → C25; Deploy-Candidate28:25-27 → каскад); SHA256 ×3 (Measurements:2, Test-RealUiAcceptance:18, Collect-GlobalTorFinalEvidence:56); Sync-VerificationScripts:11 (только верхний уровень) vs Run-Candidate25:78 (своя копия) | Пучок машинных якорей подтверждён построчно; все 6 подпунктов живы. |
| 11q | P3 | TRUE | Get-PrivateAcceptanceTargets.ps1:13 ('Invalid target'), :15 ('Invalid domain'), :21 ('Invalid prefix'), :23 (catch → единое сообщение); тест :38 закрепляет сообщение | Три причины схлопнуты в одно сообщение — внутренние throw никогда не всплывают; намеренно (приватность) и протестировано. Подтверждено. |

## Сводка P1/P2/P3 (по заголовкам находок, grep подтверждён)

- **P1 — 1:** ERR-11a (TRUE). Единственный P1 батча: вердикт «CONFIRMED FAIL» → exit 0 → SUCCESS агрегатора; ноль `exit`/`LASTEXITCODE` среди 21 приёмочного скрипта.
- **P2 — 28:** ERR-7a…7e (5), ERR-8a,8b (2), ERR-8b-a,b,c (3), ERR-9a…9d (4), ERR-10a…10g (7), ERR-11b…11h (7). Все TRUE.
- **P3 — 117:** ERR-7f…7ad (25), ERR-8c…8y (23), ERR-8b-d…o (12), ERR-9e…9z (21), ERR-10h…10ah (27), ERR-11i…11q (9). Все TRUE.
- Арифметическая пометка: сводка самого ERR-7.md:269 говорит «P3: 24», фактически 25 (7f–7z = 21 + 7aa–7ad = 4; 5+24=29≠30) — ошибка автора сводки, на вердикты не влияет.

## Расхождения с прежним `.review\stage3\citecheck-err7-11.md`

На диске лежал ранний черновик этого же cite-check (internally противоречивый: шапка «132/13/1» не сходится с собственной таблицей). Опровергнуто свежей сверкой:
1. **ERR-7ad: был FIX → TRUE.** Обоснование черновика указывало на TorService.cs:1080/1082, но 7ad цитирует `UpdateProgressUiTests.cs:60` — цитата дословно на :60.
2. **ERR-11f: был FALSE → TRUE.** Черновик утверждал, что цитаты `$sidecarHealthy = …` и `$tunOk` «не найдены» — обе дословно на Test-15:61 (обе копии) и Test-01:44; все 7 подпунктов подтверждены.
3. Обоснования ERR-7 в черновике ссылались на TorService.cs вместо цитируемых тест-файлов — использованы заново не были; вердикты TRUE совпали.
4. Черновичная строка «ERR-9x не существует» — подтверждена (9w→9y, 25 находок).
5. Коллизия ID сохранена: находка ERR-8b (ERR-8.md, RealAppAcceptance) ≠ пакет ERR-8b-a..o.

## Назначено, но не прочитано

- **ERR-9:** MainViewModel.cs (~1500 строк) — только цитируемые фрагменты; тело OnStartup в App.xaml.cs; ProcessPickerWindow, WindowFrame, UiProjection, WindowManager, WindowPresentationSession, TrayIconService, TrayIntegration, JournalActionFeedback; Sta-раннер и smoke-классы не запускались (статика).
- **ERR-10:** ~20 файлов Network — на уровне grep; Engine/Updater — grep; фрагменты UI/Core; ~190 файлов тестов вне пакета не читались.
- **ERR-11** (из хвоста ERR-11.md:135-143, сверено): файлы UPD-4 (Deploy-Candidate26/28/30, Deploy-HelperToVm11, Deploy-Runner, Run-BuiltinTor/GlobalTorPackageSmoke, Run-NovemberVmSmoke/Targeted, Run-PreFlight, Run-TorRealApp, Test-Candidate26-*, Test-EnableOpenVpn, Test-OpenVpnStandaloneProbe, Test-Vm11Connection, Test-VmDirect, верхние Run-Candidate24/25-*) — только grep-строки и два фрагмента; середина VerificationModel.cs (Evaluate для Crash/Network/Soak); VerificationHarnessTests.cs — только :86-97; RoutingTests.cs — 1-30; OpenVpnService.cs — grep-строки; VM/скрипты не исполнялись.
- **ERR-7/ERR-8/ERR-8b:** гэпы — в хвостах соответствующих findings-файлов (прочитаны в сессии); для вердиктов критичных пробелов нет.
- **Глобально:** shell/VM/тесты не запускались, бинарники не исполнялись; секреты (configs.txt, gateway.json, *.ovpn, ключи, .env, artifacts/) не читались; старые отчёты о багах не использовались как доказательства.

**Итог батча: 146/146 TRUE, 0 FALSE, 0 СУЖЕНА, 0 cite-FIX; 16 пометок; действующий P1 — ERR-11a.**