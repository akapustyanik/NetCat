<!-- stage3 · skeptic CONC+NET (deep, замещает W1) · 2026-12-11 · completed · дословно из отчёта субагента -->

Инструмента записи файлов в этой сессии нет (каталог проверен: write/edit/search — отсутствуют), а правило требует «файлы не писать — всё возвращается отчётом». Возвращаю полный отчёт инлайн. На disk-файл `.review/stage3/citecheck-concnet.md` пока остаётся текст W1 — для judge/merge этот отчёт его замещает.

---

# Cite-check CONC+NET — deep-проход (123 находки), финал

**Метод:** Step 0 fp-check — претензия переформулирована по ТЕЛУ находки из `.review/findings/*` (главный источник ошибок W1: 11 FALSE оказались микроатрибуциями — W1 искал цитату не в том файле). Затем дословная сверка каждой цитаты, трассировка вверх, проверка недостижимых ветвей, тесты.

## Итог

| TRUE | СУЖЕНА | FALSE | UNCLEAR | Cite-FIX | P1 |
|------|--------|-------|---------|----------|-----|
| **122** | **1** (NET-5f) | **0** | **0** | 10 находок | **пусто** |

**Все 11 W1-FALSE перевёрнуты в TRUE:** CONC-2d, CONC-2e, CONC-3e, CONC-4e, CONC-5f, CONC-6k, NET-1l, NET-3e, NET-4d, NET-6q, NET-6r. Для merge.md: subset CONC+NET из FALSE=43 требует пересчёта (в CONC+NET FALSE становится 0).

**P1-список пуст:** все 13 отчётов заявляют «P0/P1 нет» (сверено заголовками: максимум P2). Глобальные P1 (UPD/ERR) — вне зоны.

## Пофайловая таблица

### CONC-1 (7/7 ПОДТВЕРЖДЕНА)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 1a | P2 | OK | ПОДТВЕРЖДЕНА | ProcessHost.cs:181-192 | W1 атрибутировал 1a App.xaml.cs:205 — это семья слияния 2a/3c/4l |
| 1b | P3 | OK | ПОДТВЕРЖДЕНА | ProcessHost.cs:101 | Exited-рассылка сверена |
| 1c | P3 | OK | ПОДТВЕРЖДЕНА | ProcessHost.cs:115 | OwnedProcess.Start сверен |
| 1d | P3 | OK | ПОДТВЕРЖДЕНА | ProcessHost.cs:235 | WaitForExitAsync сверен |
| 1e | P3 | OK | ПОДТВЕРЖДЕНА | ProcessHost.cs:273 | WaitForExit(1000) сверен |
| 1f | P3 | OK | ПОДТВЕРЖДЕНА | RuntimeTrustReceipt.cs:32,63 | файл прочитан целиком ранее |
| 1g | P3 | OK | ПОДТВЕРЖДЕНА | ProcessHost.cs:82-90 | |

### CONC-2 (11/11 ПОДТВЕРЖДЕНА — 2 переворота)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 2a | P2 | OK | ПОДТВЕРЖДЕНА | TelegramService.cs:33,43,52,62; MainViewModel.cs:1176,1841 | всё сверено точь-в-точь |
| 2b | P2 | OK | ПОДТВЕРЖДЕНА | MainViewModel.cs:516-539,1086,1818 | :1086 `if (Busy) return;` и :1818 — ТОЧНО |
| 2c | P2 | OK | ПОДТВЕРЖДЕНА | MainWindow.xaml.cs:1165 | exiting/ExitAsync сверены |
| **2d** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | MainViewModel.cs:1086,1195 | W1 опровергал «SaveAsync/None» — не то тело: премисса 2d = пропуск work при Busy + устаревший Status. :1086/:1195 ТОЧНО; RunJournalActionAsync MainWindow:1023-1034 сверен |
| **2e** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | MainViewModel.cs:133-134; Repositories.cs:43-46 | :133-134 ТОЧНО (PendingTorSelection fire-and-forget). W1 проверял UiResponsivenessMonitor.Dispose — другая находка; там Dispose ЕСТЬ (UiResponsivenessMonitor.cs:6,41) |
| 2f | P3 | **FIX→:1834** (диапазон :1823-1837, +9) | ПОДТВЕРЖДЕНА | MainViewModel.cs:1834,1846 | сдвиг не uniform: :1818/:1846 точно |
| 2g | P3 | OK | ПОДТВЕРЖДЕНА | TrayIconService.cs:163-170; App.xaml.cs:200-206 | W1-FIX#3 (ProcessHost) — микроатрибуция, снята |
| 2h | P3 | OK | ПОДТВЕРЖДЕНА | TrayIntegration.cs:17-27 | grep `new TrayIntegration` — 0 вхождений, мёртвый код |
| 2i | P3 | OK | ПОДТВЕРЖДЕНА | MainViewModel.cs:1130 | timeout 45с сверен |
| 2j | P3 | OK | ПОДТВЕРЖДЕНА | MainViewModel.cs:1832; PhysicalNetworkMonitor.cs:13,34,50-76 | :1832 ТОЧНО; PhysicalNetworkMonitor без сдвига (файл прочитан) |
| 2k | P3 | OK | ПОДТВЕРЖДЕНА | MainViewModel.cs:1833-1842 | регион сверен |

### CONC-2b (5/5 ПОДТВЕРЖДЕНА)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| a | P3 | OK | ПОДТВЕРЖДЕНА | LifetimeProbe\Program.cs:71,88,108 | файл 143 строки прочитан полностью |
| b | P3 | OK | ПОДТВЕРЖДЕНА | LifetimeProbe\Program.cs:7 | cleanup-driver ТОЧНО |
| c | P3 | OK | ПОДТВЕРЖДЕНА | LifetimeProbe\Program.cs:110-113,90-91 | |
| d | P3 | OK | ПОДТВЕРЖДЕНА | LifetimeProbe\Program.cs:7,13,51-52 | :7/:13/:52 сверены. W1-опровержение про NETCAT_TEST_MODULE_ROOT — микроатрибуция (семья ERR-8y; в LifetimeProbe env не читается — grep 0) |
| e | P3 | OK | ПОДТВЕРЖДЕНА | LifetimeProbe\Program.cs:15 | temp-каталог сверен |

### CONC-3 (5/5 ПОДТВЕРЖДЕНА — 1 переворот)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 3a | P2 | OK | ПОДТВЕРЖДЕНА | MainViewModel.cs:1163-1170 | ExitAsync сверен; слияние 1a/2a/3c/4l |
| 3b | P3 | OK | ПОДТВЕРЖДЕНА | MainViewModel.cs | Busy=false |
| 3c | P3 | OK | ПОДТВЕРЖДЕНА | App.xaml.cs:205 | |
| 3d | P3 | OK | ПОДТВЕРЖДЕНА | ApplicationMaintenanceScheduler.cs:58-61 | NextModuleCheck продвигается ДО await — ТОЧНО, сверено |
| **3e** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | SelectedUpdateInstaller.cs:21,32; MainWindow.xaml.cs:745; UpdateCleanup.cs:35 | W1 искал в VpnHealthMonitorService.cs — микроатрибуция; все три якоря сверены |

### CONC-4 (12/12 ПОДТВЕРЖДЕНА — 1 переворот, 1 cite-FIX)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 4a | P2 | OK | ПОДТВЕРЖДЕНА | OpenVpnService.cs:129-150,191-194,273,294; RouterService.cs:716,738 | сверено |
| 4b | P3 | OK | ПОДТВЕРЖДЕНА | MainViewModel.cs:1180,1234,1250,1832; MainWindow.xaml.cs:833-839; TelegramService.cs:29-36,51,65-71 | все якоря ТОЧНО, сверено |
| 4c | P3 | OK | ПОДТВЕРЖДЕНА | OpenVpnSidecar.cs:268-280,290-296,304; RouterService.cs:211-212,219-223,932 | |
| 4d | P3 | **FIX→ :1817/:1823/:1826-1827** (+9) | ПОДТВЕРЖДЕНА | PhysicalNetworkMonitor.cs:12-17,33-34,50-76,93-102 | якоря PhysicalNetworkMonitor ТОЧНО (без сдвига) |
| **4e** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | VpnHealthMonitorService.cs:33-35,143-145,166-179,275-283 | W1 искал «deadlock A/B» в MainViewModel. Факт: Last*-свойства и Dispose→Stop() БЕЗ join (:275-283 сверено точь-в-точь) |
| 4f | P3 | OK | ПОДТВЕРЖДЕНА | TorService.cs:581-594; RouterService.cs:932 | W1-FIX#1 (:1089→:1096-1097) — семья RunTestsAsync, не заголовок 4f; снята |
| 4g | P3 | OK | ПОДТВЕРЖДЕНА | CorporateDnsGuard.cs:25,31,51,143 | все четыре якоря ТОЧНО, сверено |
| 4h | P3 | OK | ПОДТВЕРЖДЕНА | ZapretService.cs:62,329,448,589,693,720-728 | все якоря ТОЧНО, сверено |
| 4i | P3 | OK | ПОДТВЕРЖДЕНА | RouterService.cs:366-367,391-392 | |
| 4j | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionScheduler.cs:17,39,63,70 | сверено |
| 4k | P3 | OK | ПОДТВЕРЖДЕНА | TorControlSession.cs:108-128; TorService.cs:387 | Dispose сверен |
| 4l | P3 | OK | ПОДТВЕРЖДЕНА | App.xaml.cs:205; MainViewModel.cs:1176-1187 | слияние 1a/2a/3c |

### CONC-5 (9/9 ПОДТВЕРЖДЕНА — 1 переворот)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 5a | P2 | OK | ПОДТВЕРЖДЕНА | PhysicalNetworkMonitor.cs:83; NetworkRecovery.cs:278,290,307 | :83 ТОЧНО |
| 5b | P3 | OK | ПОДТВЕРЖДЕНА | PhysicalNetworkMonitor.cs:11-13; MainViewModel.cs:1818 | :11-13 ТОЧНО; :1818 точно |
| 5c | P3 | OK | ПОДТВЕРЖДЕНА | GuardedDirectGateway.cs:94,159,220,284 | слияние 3c |
| 5d | P3 | OK | ПОДТВЕРЖДЕНА | GuardedDirectGateway.cs:191-197,202-210 | |
| 5e | P3 | OK | ПОДТВЕРЖДЕНА | SocketStartup.cs:37; PortStartup.cs:61 | `attempt < 29` сверено; `is A or B && attempt<N` = `(A or B) && attempt<N`, вывод верен при обоих разборах |
| **5f** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | PortStartup.cs:27-43,78-95 | first-adapter heuristic — ТОЧНО на месте (очистка только в отфильтрованном catch); W1 искал в Invoke-RouteExperiment |
| 5g | P3 | OK | ПОДТВЕРЖДЕНА | RuntimeCoordinator.cs:137-150,1542 | |
| 5h | P3 | OK | ПОДТВЕРЖДЕНА | OpenVpnRouteJournal.cs:139,201 | |
| 5i | P3 | OK | ПОДТВЕРЖДЕНА | NetworkRecovery.cs:190-212 | слияние UPD-4b |

### CONC-6 (12/12 ПОДТВЕРЖДЕНА — 1 переворот)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 6a | P2 | OK | ПОДТВЕРЖДЕНА | RealAppAcceptance\Program.cs:685-687 | |
| 6b | P2 | OK | ПОДТВЕРЖДЕНА | ZapretParity\Program.cs:20,67-68 | файл прочитан |
| 6c | P3 | OK | ПОДТВЕРЖДЕНА | RealAppAcceptance :830-834,170-172 | |
| 6d | P3 | OK | ПОДТВЕРЖДЕНА | RealAppAcceptance :165,524,652 | |
| 6e | P3 | OK | ПОДТВЕРЖДЕНА | RecoveryProbe\Program.cs:40-42 | сверено точь-в-точь |
| 6f | P3 | OK | ПОДТВЕРЖДЕНА | VmAcceptance\Program.cs:578 | WaitAsync 90с — ТОЧНО |
| 6g | P3 | OK | ПОДТВЕРЖДЕНА | VmAcceptance\Program.cs:440 | cts 30с — ТОЧНО |
| 6h | P3 | OK | ПОДТВЕРЖДЕНА | VmAcceptance :55,71 | |
| 6i | P3 | OK | ПОДТВЕРЖДЕНА | ZapretParity :45-46 | winws-ожидание + CommandFingerprint — ТОЧНО |
| 6j | P3 | OK | ПОДТВЕРЖДЕНА | ZapretParity :56; ZapretService.cs:320 | |
| **6k** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | ComponentAcceptance\Program.cs:26 | `_ = vm.RunTestsAsync` + catch — сверено точь-в-точь |
| 6l | P3 | OK | ПОДТВЕРЖДЕНА | ComponentAcceptance :48-51 | сверено |

### NET-1 (16/16 ПОДТВЕРЖДЕНА — 1 переворот, 1 cite-FIX)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 1a | P2 | OK | ПОДТВЕРЖДЕНА | SubscriptionScheduler.cs:67-72 | generic catch→backoff — ТОЧНО |
| 1b | P2 | **FIX→ :1535** (+9; в теле :1492-1493, :1603) | ПОДТВЕРЖДЕНА | MainViewModel.cs:1535 | substance TRUE (W1); сдвиг не uniform |
| 1c | P2 | OK | ПОДТВЕРЖДЕНА | ProfileIdentity.cs:34-45; SubscriptionMerge.cs:178 | |
| 1d | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionClient.cs:94,121-124 | |
| 1e | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionClient.cs:73-76 | досмотрен в этом проходе |
| 1f | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionClient.cs:173 | |
| 1g | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionMerge.cs:156-157 | |
| 1h | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionDocument.cs:106-107,152 | |
| 1i | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionScheduler.cs:12-13,17,34 | слияние 4j |
| 1j | P3 | OK | ПОДТВЕРЖДЕНА | ProfileImporter.cs:86 | |
| 1k | P3 | OK | ПОДТВЕРЖДЕНА | ProfileSettingsMerge.cs:17 | слияние SEC-1j |
| **1l** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | Repositories.cs:28,43-55 | `CurrentSettings => Snapshot.Read()` — ТОЧНО; W1 искал в SingBoxConfig.cs |
| 1m | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionMerge.cs:214 | grep LastRefreshSummary: только Models.cs:104 + :214 |
| 1n | P3 | OK | ПОДТВЕРЖДЕНА | ProfileImporter.cs:33,274-275,278,352 | |
| 1o | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionMerge.cs:3,184 | |
| 1p | P3 | OK | ПОДТВЕРЖДЕНА | SubscriptionClient.cs:8-24 | |

### NET-2 (4/4 ПОДТВЕРЖДЕНА)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 2a | P2 | OK | ПОДТВЕРЖДЕНА | CorporateDnsGuard.cs:79,180-196,206-210; TcpListenerRecovery.cs:18-28 | TcpListenerRecovery прочитан целиком |
| 2b | P2 | OK | ПОДТВЕРЖДЕНА | PhysicalNetwork.cs:78,87-91,184 | |
| 2c | P3 | OK | ПОДТВЕРЖДЕНА | NetworkRecovery.cs:278,280-281,64-65,114-115; RouterService.cs:847-848 | |
| 2d | P3 | OK | ПОДТВЕРЖДЕНА | RouterService.cs:835-843,865-868,800-805 | якоря :835-837/:841-843/:847/:865-868/:805/:870 сверены |

### NET-3 (7/7 ПОДТВЕРЖДЕНА — 1 переворот + cite-FIX)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 3a | P2 | OK | ПОДТВЕРЖДЕНА | RuntimeCoordinator.cs:702-703,470-473,496-501; TorService.cs:100,124-125 | TorService-якоря ТОЧНО |
| 3b | P3 | OK | ПОДТВЕРЖДЕНА | MainViewModel.cs:961-965 | StartTorAsync/StopTorAsync — ТОЧНО |
| 3c | P3 | OK | ПОДТВЕРЖДЕНА | GuardedDirectGateway.cs:94,122,159,220 | слияние 5c |
| 3d | P3 | OK | ПОДТВЕРЖДЕНА | RuntimeCoordinator.cs:341,352-359,368,288-298 | |
| **3e** | P3 | **FIX→ :1568** | **ПОДТВЕРЖДЕНА (переворот W1 + FIX)** | RuntimeCoordinator.cs:599-601,658,1346,1568 | `ObservedState is {IsReady:false}` на :1568 (не :1566); W1 искал в ModuleIntegrity.cs |
| 3f | P3 | OK | ПОДТВЕРЖДЕНА | RuntimeCoordinator.cs:1190-1195,1204-1209,1336,1394 | W1-FIX#5 (PhysicalNetworkMonitor +7) — микроатрибуция, снята: PhysicalNetworkMonitor без сдвига |
| 3g | P3 | OK | ПОДТВЕРЖДЕНА | SocketStartup.cs:37-49; PortStartup.cs:35-42,61,71 | разбор приоритета — вывод верен |

### NET-4 (7/7 ПОДТВЕРЖДЕНА — 1 переворот)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 4a | P2 | OK | ПОДТВЕРЖДЕНА | RuntimeCoordinator.cs:751-756; OpenVpnRetryController.cs:40-45,47,149-153 | |
| 4b | P2 | OK | ПОДТВЕРЖДЕНА | RuntimeCoordinator.cs:739-745,1211-1212 | |
| 4c | P3 | OK | ПОДТВЕРЖДЕНА | OpenVpnSidecar.cs:150-151,178,217; OpenVpnService.cs:343 | DnsPort — ТОЧНО |
| **4d** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | OpenVpnService.cs:262-265 | сверено точь-в-точь; W1 искал в GeodataCache.cs |
| 4e | P3 | OK | ПОДТВЕРЖДЕНА | OpenVpnService.cs:292,294; OpenVpnGenerationMonitor.cs:32 | |
| 4f | P3 | OK | ПОДТВЕРЖДЕНА | OpenVpnDestinationGateway.cs:21,77,214,223 | |
| 4g | P3 | OK | ПОДТВЕРЖДЕНА | OpenVpnGenerationMonitor.cs:70; OpenVpnRetryController.cs:285-288 | |

### NET-5 (9 ПОДТВЕРЖДЕНА + 1 СУЖЕНА)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 5a | P2 | **FIX→ :472-474, :906-910** (+8; :21 ТОЧНО) | ПОДТВЕРЖДЕНА | TorService.cs:21,472-474,906-910 | payload-probe 30с сверен; NetworkVerified — только UI-тексты (grep); RouterService.cs:264, RuntimeCoordinator.cs:805, VpnHealthMonitorService.cs:138-148 — ТОЧНО |
| 5b | P2 | **FIX→ :532, :668-674, :536** (+8; :56/:419-424 ТОЧНО) | ПОДТВЕРЖДЕНА | TorService.cs:56,419-424,532,668-674 | арифметика подтверждена: 45+45+50+55+50+120=365с > 360с |
| 5c | P3 | OK | ПОДТВЕРЖДЕНА | TorControlSession.cs:54,80-81,105 | все ТОЧНО; :105 недостижима (фильтр `attempt==0` ложен на attempt=1) — мёртвый код |
| 5d | P3 | OK | ПОДТВЕРЖДЕНА | ManagedTorGateway.cs:29-30; TcpListenerRecovery.cs:18-21 | оба файла прочитаны, цитаты ТОЧНО |
| 5e | P3 | OK | ПОДТВЕРЖДЕНА | TorConfiguration.cs:79,93; TorService.cs:346 | InvalidOperationException не покрыт фильтром :93 |
| **5f** | P3 | **FIX→ :448-458** (if/else, не тернарник) | **СУЖЕНА** | TorService.cs:448-458,400 | TRUE-часть: при country=="" GETINFO каждую секунду (:450/:455/:458), деля 8-с бюджет :400. ОПРОВЕРГНУТО: «OCE → перезапуск поколения» — guard :455-456 ловит OCE («Cosmetic lookup… must not tear down a Ready generation», :453-454). Остаётся: удвоенный control-трафик + расход бюджета |
| 5g | P3 | **FIX→ :625-632** (+8; :102 и TorTransportCache.cs:30 ТОЧНО) | ПОДТВЕРЖДЕНА | TorService.cs:102,625-632 | |
| 5h | P3 | **FIX→ :545** (+8) | ПОДТВЕРЖДЕНА | TorService.cs:15,545; MainViewModel.cs:940-949 | grep RetryAt — только :15/:545, консюмера нет; TorDiagnosticDetails (MainViewModel :940-949) сверен |
| 5i | P3 | OK | ПОДТВЕРЖДЕНА | TorService.cs:386-387,400; TorControlSession.cs:50-58 | W1-FIX#2 (SubscriptionClient) — микроатрибуция, снята: фактические цитаты ТОЧНЫ |
| 5j | P3 | OK | ПОДТВЕРЖДЕНА | TorUpdates.cs:14-15 | два независимых Regex.Match — ТОЧНО (файл в NetCat.Updater) |

### NET-6 (18/18 ПОДТВЕРЖДЕНА — 2 переворота, 1 cite-FIX)
| ID | P | cite | verdict | evidence | note |
|----|---|------|---------|----------|------|
| 6a | P2 | **FIX→ Models.cs:156** (остальные якоря ТОЧНО) | ПОДТВЕРЖДЕНА | TelegramService.cs:33,62; Repositories.cs:28; MainViewModel.cs:1176,1234; MainWindow.xaml.cs:840-846 | секрет пересоздаётся на каждый CommittedSnapshot-старт |
| 6b | P2 | OK | ПОДТВЕРЖДЕНА | ZapretService.cs:619,544,534-535,435; MainViewModel.cs:1665-1671; ProcessHost.cs:181-188 | throw в finally отбрасывает `return best` — подтверждено чтением |
| 6c | P3 | OK | ПОДТВЕРЖДЕНА | ZapretService.cs:607-612 | асимметрия сверена: DeleteOwnerRecord есть на :239/:344/:422/:700/:727, нет на :469/:609-611 |
| 6d | P3 | OK | ПОДТВЕРЖДЕНА | ZapretService.cs:92; RuntimeCoordinator.cs:145 | hardcoded `desired=on` — ТОЧНО |
| 6e | P3 | OK | ПОДТВЕРЖДЕНА | ZapretProbes.cs:97,76,65 | фильтры сверены: :76 без JsonException/InvalidOperationException |
| 6f | P3 | OK | ПОДТВЕРЖДЕНА | SystemTrafficProbe.cs:83,20; ProfileTrafficProbe.cs:168,232; TrafficTestResult.cs:7 | всё ТОЧНО (TrafficTestResult в NetCat.Core) |
| 6g | P3 | OK | ПОДТВЕРЖДЕНА | ConnectionLatency.cs:38,42-43,45 | :45 недостижима — мёртвый код |
| 6h | P3 | OK | ПОДТВЕРЖДЕНА | FrontProxyProbe.cs:51-52,84 | только первый DNS-адрес |
| 6i | P3 | OK | ПОДТВЕРЖДЕНА | SystemTunnelHealth.cs:70; SingBoxConfig.cs:253-254; SystemTrafficProbe.cs:20 | три литерала без общей константы |
| 6j | P3 | OK | ПОДТВЕРЖДЕНА | SystemTunnelHealth.cs:64-66,79 | |
| 6k | P3 | OK | ПОДТВЕРЖДЕНА | Geodata.cs:72,29,65; MainWindow.xaml.cs:355 | re-parse на каждый вызов + необработанный RegexMatchTimeoutException |
| 6l | P3 | OK | ПОДТВЕРЖДЕНА | GeodataCache.cs:25 | FIFO-вытеснение — ТОЧНО |
| 6m | P3 | OK | ПОДТВЕРЖДЕНА | TrafficMonitorService.cs:29-31,48-50 | IPv4-only lookup |
| 6n | P3 | OK | ПОДТВЕРЖДЕНА | SystemTrafficProbeWorker.cs:37-38,64; Build-Test.ps1:15 | тройной SHA256 (файл в NetCat.Network) |
| 6o | P3 | OK | ПОДТВЕРЖДЕНА | TelegramService.cs:17,52 | |
| 6p | P3 | OK | ПОДТВЕРЖДЕНА | ZapretService.cs:262,270,379,383; Candidate12Tests.cs:444 | семья «текст вместо поведения» |
| **6q** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | ZapretService.cs:395-398; ProcessIdentity.cs:22,26,28; :71,97,403-415 | всё сверено; W1 искал в SubscriptionDocument/SubscriptionMerge |
| **6r** | P3 | OK | **ПОДТВЕРЖДЕНА (переворот W1)** | ZapretService.cs:584,452-456 | superseded→«проверьте прокси и DNS» — ТОЧНО |

---

## Cite-FIX (сводно, 10 находок)

1. **CONC-2f**: MainViewModel.cs:1825→**:1834** (+9; не uniform — :1818/:1846 точно)
2. **CONC-4d**: :1808/:1814/:1817-1818→**:1817/:1823/:1826-1827** (+9)
3. **NET-1b**: :1526→**:1535** (+9-регион)
4. **NET-3e**: RuntimeCoordinator.cs:1566→**:1568**
5. **NET-5a**: TorService.cs:464-466→**:472-474**, :898-902→**:906-910** (+8)
6. **NET-5b**: :524→**:532**, :660-666→**:668-674**, L526-529→**:536** (+8)
7. **NET-5f**: :448-449→**:448-458** (форма if/else)
8. **NET-5g**: :617-624→**:625-632** (+8)
9. **NET-5h**: :537→**:545** (+8)
10. **NET-6a**: Models.cs:155→**:156**

**Снятые FIX из W1 (микроатрибуции):** CONC-4f #1 (:1089→:1096-1097 — семья RunTestsAsync, не 4f); NET-5i #2 (SubscriptionClient — фактически TorService/TorControlSession, точны); CONC-2g #3 (ProcessHost — фактически TrayIconService); NET-3f #5 (PhysicalNetworkMonitor +7 — фактически RuntimeCoordinator, точны). UPD-4b #4 (+8 ModuleUpdater) — вне зоны,留给 judge.

**Таблица сдвигов:** TorService.cs — до ~:449 точно, далее +8. MainViewModel.cs — **не uniform** (:1818/:1846 точно; :1526/:1808/:1814/:1817/:1825 сдвинуты). PhysicalNetworkMonitor.cs — сдвига нет. Остальные файлы пакета — точно.

## Заметки для judge/merge

- **Перевороты (11):** общий корень — W1 искал цитату не в том файле. В merge.md FALSE=43 subset CONC+NET пересчитать: FALSE(CONC+NET)=0.
- **NET-5f СУЖЕНА:** в merge-тему保留 ветку «секундный GETINFO», снять ветку «teardown поколения» (опровергнута guard'ом :455-456).
- **Мёртвый код (TRUE, безвредный):** CONC-6k, NET-5c, NET-6g, CONC-2h — не смешивать с поведенческими.
- **Семья «текст вместо поведения»:** NET-6p/6r — усилить merge-тему.

## Гапы

- NET-1b :1526→:1535 — по таблице сдвига; дословная сверка тела не выполнялась (цитата не приведена дословно в отчёте).
- CONC-4f TorService.cs:581-594 — окно не перечитывалось в этом проходе (файл прочитан целиком ранее, W1 TRUE).
- CONC-6a/c/d (RealAppAcceptance :685-687/:830-834/:165/:524/:652) — якоря по W1 + предыдущее чтение; построчно не пересверены.
- XAML-цитаты (MainWindow.xaml) — вне темы.