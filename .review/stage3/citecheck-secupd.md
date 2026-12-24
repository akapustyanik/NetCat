<!-- stage3 · skeptic SEC+UPD · 2026-12-11 · completed · дословно из отчёта субагента -->

Все хвосты закрыты. Запись-инструмента в каталоге нет (search по write/file не дал writer), поэтому возвращаю отчёт текстом — это содержимое `.review/stage3/citecheck-secupd.md`.

---

# Stage 3 cite-check — SEC-1..7 + UPD-1..4 (117 находок)

**Метод.** Цитаты сверены дословно с файлами рабочего дерева (HEAD b435190f). Выявлена систематическая линейная редукция номеров строк субагентов: **MainViewModel.cs** — цитаты ≥~1450 отстают на 9 строк (находка+9 = факт), ≤~1204 совпадают точно; **TorService.cs** — +8; **Beta1RuntimeTests.cs** — +2; MainWindow.xaml.cs — сдвига нет. Вердикты: TRUE (механизм реален, условие достижимо через ручной/CI/edge-сценарий), FALSE (опровергающее условие выполнено, сценарий недостижим/латентен), UNCLEAR (гап назван). Тесты не запускались.

## SEC-1 (NetCat.Core) — 10

- `SEC-1a | P2 | cite: OK | verdict: TRUE | SettingsStore.cs:366,180,287,32-35; MainViewModel.cs:1543-1550,251,1201,787-794` | три файла состояния пишутся раздельно без транзакции; стартовая заплатка (:787-794) лечит только `SelectedVpnProfileId==null`; победитель failover молча теряется.
- `SEC-1b | P2 | cite: OK | verdict: TRUE | ProfileSecurity.cs:40-47; ProfileImporter.cs:235-236` | regex требует 32 пары (SHA256), SHA1/name-форма отклоняется ValidateNewImport; частная заметка «скорее ложная» не подтвердилась — механизм достижим через .ovpn с SHA1.
- `SEC-1c | P3 | cite: OK | verdict: TRUE | SettingsStore.cs:61; VpnHealthMonitorService.cs:159,126-129; ConnectionLatency.cs:18-19` | путь чтения без Validate; TestTimeoutSeconds≤0 ломает health-наблюдение (ArgumentOutOfRange/мгновенная отмена).
- `SEC-1d | P3 | cite: OK | verdict: TRUE | AutostartService.cs:187,210-223,250-291,29-54` | schtasks-fallback не выставляет ExecutionTimeLimit; IsMatch его не сверяет — задача отличается от спеки или verify-откат.
- `SEC-1e | P3 | cite: OK | verdict: TRUE | SettingsStore.cs:85-93,349` | `.corrupt-*` накапливается без очистки и лимита.
- `SEC-1f | P3 | cite: OK | verdict: TRUE | WindowsExecutableTrust.cs:82-90; NetworkOwner.cs:12-14` | CA5392 подтверждён; риск формален — каталог приложения и так корень доверия.
- `SEC-1g | P3 | cite: OK | verdict: TRUE | BufferedLog.cs:78,82,87,158-203` | «голые» коды 10065/10053/10054 ищутся подстрокой по недоверенному выводу — числа-данные попадают в категорию и коалесцируются.
- `SEC-1h | P3 | cite: OK | verdict: TRUE | NetworkOwner.cs:37; App.xaml.cs:54` | утечка одного хендла Mutex на процесс — CA2000-гигиена, наблюдаема только через object manager.
- `SEC-1i | P3 | cite: OK | verdict: TRUE | NetworkLifecycleStateMachine.cs:18-54; Beta1Tests.cs:309+` | мёртвый в проде класс; check-then-set без lock; тесты дают уверенность в машине, которой нет в рантайме.
- `SEC-1j | P3 | cite: OK | verdict: TRUE | ProfileSettingsMerge.cs:28; Models.cs:64-75; MainViewModel.cs:1462,1497` | `[JsonIgnore]`-поля Result/Traffic обнуляются при merge на каждом refresh.

## SEC-2 (NetCat.Engine) — 9

- `SEC-2a | P2 | cite: OK | verdict: TRUE | OwnedProcess.cs:86; ProcessHost.cs:126-158,192-193,235; ZapretService.cs:420-422` | строгий UTF-8-декодер без catch → DecoderFallbackException проскакивает наружу (StopAsync/RunAsync ловят только TimeoutException); pipe не drains-ится.
- `SEC-2b | P2 | cite: OK | verdict: TRUE | ProfileImporter.cs:355,245-252,278; OpenVpnService.cs:121,175; Candidate20OpenVpnModuleTests.cs:20` | `pull-filter` не в Allowed, выход Prepare не валидируется — привилегированная граница отвергает то, что класс сам генерирует.
- `SEC-2c | P3 | cite: OK | verdict: TRUE | PackageStagingValidator.cs:162,59,226,84,155; ReleaseTool Program.cs:67-68` | **сужена**: fail-open `Count==0` латентен (allowlist встроен и непуст), но `""` в AllowedExtensions обнуляет проверку файлов без расширения (:155, короткое замыкание; AllowedExtensionlessFiles мёртв) — это и есть остающееся ядро.
- `SEC-2d | P3 | cite: OK | verdict: TRUE | ProfileIdentity.cs:36; SubscriptionMerge.cs:177,188; Models.cs:56` | пароль OpenVPN в SubscriptionItemId открытым текстом — третья копия секрета (остальные протоколы свёрнуты в CredentialHash :19-33).
- `SEC-2e | P3 | cite: OK | verdict: TRUE | ProfileIdentity.cs:36; SubscriptionMerge.cs:178` | неэкранированный `|`-join → коллизия ключей → дедупликация подписки удаляет разные профили.
- `SEC-2f | P3 | cite: OK | verdict: TRUE | ProfileImporter.cs:141` | `Uri.Port==-1` (ссылка без порта) → тихий fallback 443; для shadowsocks (8388) неверный порт без ошибки.
- `SEC-2g | P3 | cite: OK | verdict: TRUE | SubscriptionDocument.cs:120,106-107,87-99,105` | `alpn` скаляр → JsonValue, не JsonArray → тихо выбрасывается; alpn в allowed-наборе (:106) проходит fail-closed; противоречит комментарию «never silently lose» (:105). Достижим через провайдерский Clash-YAML со скалярным alpn.
- `SEC-2h | P3 | cite: OK | verdict: FALSE | WinDivertDriverCleanup.cs:96,105-115; windivert.c v2.2.2 :5993,6266-6316,6176-6229,6286-6300` | опровергнута по自家 пути отчёта: worker дренирует очередь событий по мере появления (:6266-6313), CLOSE удаляет контекст из списка (:6299), а новому REFLECT-rdr-у established_notify выдаёт снимок **только открытых** хендлов (:6176-6229); FIFO — CLOSE мёртвого winws предшествует OPEN самого cleanup-хендла. «Залипших OPEN в буфере» не существует. Ложный микрейс (хендл, закрытый сразу после снимка, всё равно считается — CLOSE игнорируется) — не claim отчёта. Тесты мокают платформу (WinDivertCleanupTests.cs:8-17), но семантика драйвера семантику закрыла.
- `SEC-2i | P3 | cite: OK | verdict: TRUE | RuntimeTrustReceipt.cs:60-65; UpstreamRuntimeTrust.cs:212; UserApprovedCoreTrust.cs:218` | исключение Delete в finally маскирует исходное — вызывающие получают неверную ошибку.

## SEC-3 (NetCat.Updater) — 10

- `SEC-3a | P3 | cite: OK | verdict: FALSE | PublisherTrust.cs:13,21; PublisherCertificateTrust.cs:41-42` | опровергнута: закреплённый self-signed сертификат (Issuer==Subject) не имеет CRL-точки — ревокационная проверка вернула бы тот же статус; «отзыв не останавливает» не различим на самом сертификате.
- `SEC-3b | P3 | cite: OK | verdict: TRUE | PublisherTrust.cs:13,19,21` | TrustData=80 против sizeof(WINTRUST_DATA)=88 (pSignatureSettings): работает, только пока wintrust терпит укороченный cbStruct и не читает 8 байт за AllocHGlobal — латентный риск, не поломка сегодня.
- `SEC-3c | P3 | cite: OK | verdict: TRUE | RecoveryChannel.cs:53-57; PortableUpdate.cs:216-226,223-224; App.xaml.cs:48` | асимметрия catch: родственный путь глотает InvalidOperationException/Win32Exception(6/87/1168), здесь — сырое исключение, журнал в Applying.
- `SEC-3d | P3 | cite: OK | verdict: TRUE | PortableUpdate.cs:147-148,351; RecoveryChannel.cs:66; AutostartService.cs:23; SettingsStore.cs:276; App.xaml.cs:179-180` | перезапуск не наследует `--autostart` → HiddenToTray конвертируется в VisibleNormal после каждого обновления; «намеренность» не подтверждена.
- `SEC-3e | P3 | cite: OK | verdict: UNCLEAR | StagedExecutableTrustPolicy.cs:57-63; ModuleUpdater.cs:587-592; PackageLimits.cs:49,56` | гап: может ли upstream-zip содержать регистровый вариант wintun.dll (NTFS регистронечувствителен, дедуп OrdinalIgnoreCase копию не видит → ArgumentException из ToDictionary). Нужен состав реальных zip или тест.
- `SEC-3f | P3 | cite: OK | verdict: TRUE | ModuleUpdater.cs:886,892; SignedComponentUpdates.cs:34-35; PackageLimits.cs:8` | blob'ы Telegram без лимита размера; метка прогресса по объявленному `size` не enforced.
- `SEC-3g | P3 | cite: OK | verdict: TRUE | ZapretUpdatePreflight.cs:15,8-9,17; ModuleUpdater.cs:554-561,1139` | WinDivert.dll не проверяется (winws — да); сырой FileNotFoundException вместо UnsupportedLibraryMessage.
- `SEC-3h | P3 | cite: OK | verdict: TRUE | SignedComponentUpdates.cs:88-89; ModuleUpdater.cs:507-510,410-412; TorUpdates.cs:19` | мёртвые ветки binaryName для zapret/tg-ws-proxy: signed-путь достижим только для sing-box/xray/tor; обманывает разработчика.
- `SEC-3i | P3 | cite: OK | verdict: TRUE | SignedComponentUpdates.cs:40-41; ModuleUpdater.cs:435-436,481-488,503-504` | 404 манифеста → тихий unsigned upstream; для tor нет forceUnreviewed-спасения.
- `SEC-3j | P3 | cite: OK | verdict: TRUE | UpdateChannel.cs:16,18; UpdateCleanup.cs:7,10-12; PortableUpdate.cs:61-62` | SecureRoot определён трижды; при расхождении ValidateStage отвергает каждый стейдж.

## SEC-4 (NetCat.UI) — 9

- `SEC-4a | P2 | cite: OK | verdict: TRUE | App.xaml.cs:54,56-60,226-232; NetworkOwner.cs:109-114,184-187` | вторая инстанция в окно OnStartup: pipe SHOW ещё не слушает → неверное сообщение + выход; опровержение требует замера интервала мьютекс→listen (не сделан).
- `SEC-4b | P3 | cite: OK | verdict: TRUE | App.xaml.cs:17-25,29,39-44; Remove-NetCatModules.ps1:51,53` | паттерн точной арности; опечатка → тихий fall-through к полному UI-старту (в отличие от --probe-system-traffic, код 2).
- `SEC-4c | P3 | cite: OK | verdict: TRUE | NetworkOwner.cs:116-120,199-200; App.xaml.cs:39-44` | ack-before-run: код 0 у «--exit» = «запрос принят», не «владелец остановлен».
- `SEC-4d | P3 | cite: OK | verdict: TRUE | JournalActionFeedback.cs:108-110; MainWindow.xaml.cs:1008; SettingsStore.cs:28-31` | folder-ветка: `target==root` → цикл ни разу → reparse-проверка мертва; асимметрия с file-ветвью.
- `SEC-4e | P3 | cite: OK | verdict: TRUE | DesktopIdentity.cs:10-11,18,22-23; App.xaml.cs:177` | fail-open `""` — предупреждение о чужой учётке исчезает именно при недоступном DC.
- `SEC-4f | P3 | cite: OK | verdict: TRUE | TrayIntegration.cs:7; MainWindow.xaml.cs:1247; TrayIconService.cs:62,123-128` | TrayIntegration не инстанцируется (grep src+tests); вторая копия interop без UIPI-фильтра и retry.
- `SEC-4g | P3 | cite: OK | verdict: TRUE | JournalActionFeedback.cs:38,40-44,78,94; ExplorerDesktopShell.cs:140-141,162-163` | Open не фильтрует Win32Exception, OpenTelegramProxy фильтрует — асимметрия fallback'ов.
- `SEC-4h | P3 | cite: OK | verdict: TRUE | App.xaml.cs:249-250; MainWindow.xaml.cs:1186` | `--snapshots=` пустое → `Directory.CreateDirectory("")` бросает; `12` — магическая длина префикса.
- `SEC-4i | P3 | cite: OK | verdict: TRUE | TrayIconService.cs:210-227; TrayIntegration.cs:60-74; PortableUpdate.cs:331-332` | **сужена**: CA5392-семейство (9 файлов); риск формален — каталог приложения корень доверия, но portable-каталог перезаписываем и апдейтер кладёт туда exe.

## SEC-5 (NetCat.Network) — 10

- `SEC-5a | P2 | cite: OK | verdict: TRUE | LocalListener.cs:152-153,95,125,19,39; TorService.cs:410; RouterService.cs:498-503,798-812; TelegramService.cs:36` | Owner(port) возвращает PID первой совпавшей строки (порядок таблицы не гарантирован, family=2 только); родственные перегрузки неоднозначность отвергают.
- `SEC-5b | P3 | cite: OK | verdict: TRUE | TelegramService.cs:38,51; app.manifest:1; OwnedProcess.cs:63; RouterService.cs:338,596; TorService.cs:372; ZapretService.cs:375` | наблюдение: requireAdministrator + CreateProcess без dropping-token → все дети с admin-токеном; IsInRole-ветвление вырождено.
- `SEC-5c | P3 | cite: OK | verdict: TRUE | ZapretService.cs:395-398,132-135,99,249-251; ProcessIdentity.cs:21-27` | owner.json не пишется (catch{} + глотание записи) → на следующем старте «сторонний Zapret» про свой же процесс.
- `SEC-5d | P3 | cite: OK | verdict: TRUE | ZapretProbes.cs:92,96-97,76,65,40; ZapretService.cs:475,502` | GetInt32 на не-числе → InvalidOperationException вне catch-фильтра → роняет весь тест вместо одного пробa.
- `SEC-5e | P3 | cite: FIX→ MainViewModel.cs:1821 (в отчёте :1812; текст на указанной строке) | verdict: TRUE | SystemTunnelHealth.cs:22,61-79,83; MainViewModel.cs:1821; PhysicalNetworkMonitor.cs:72` | ObjectDisposedException (Dispose в полёте / второй sourcePort) вне фильтра → faulted task → монитор тихо деградирует в строку лога.
- `SEC-5f | P3 | cite: FIX→ TorService.cs:526 (в отчёте :518; текст на указанной строке) | verdict: TRUE | TorConfiguration.cs:77,79,51,93; TorService.cs:346,526` | inesperadoная форма pt_config → InvalidOperationException мимо фильтров → catch-all потребляет попытку восстановления.
- `SEC-5g | P3 | cite: OK | verdict: TRUE | PhysicalNetwork.cs:99-104,113-117,191; TorConfiguration.cs:32` | IPv4-mapped (первый байт 0) / Teredo → HasGlobalUnicastIpv6=true без реального v6.
- `SEC-5h | P3 | cite: OK | verdict: FALSE | RouteTable.cs:136-137,103-106,124-127; DefaultRoutes.cs:45,16-19,29` | count приходит из того же вызова GetIpForwardTable2, который заполнил выделение — несогласованность только при повреждении памяти (теоретично); вызывающие всё равно catch-all → тихая деградация. Опровергающее условие отчёта выполнено.
- `SEC-5i | P3 | cite: FIX→ Beta1RuntimeTests.cs:102,108 (в отчёте :100,106) | verdict: TRUE | RouterService.cs:828,836-841,860-872; Beta1RuntimeTests.cs:102,108` | RefreshNetworkAsync бросает не-bool вместо контракта Task\<bool\>; вызывающие только тесты — мёртвый рантайм-путь, находка о контракте.
- `SEC-5j | P3 | cite: FIX→ TorService.cs:914-915,919-920 (в отчёте :906,911) | verdict: FALSE | LocalListener.cs:161-162; DefaultRoutes.cs:5-7; RouteTable.cs:52-56; PortableUpdate.cs:331-332` | модули пакуются в подкаталоги `bin/<module>/`, в корне приложения только NetCat.exe — имён iphlpapi/ntdll/kernel32 в корне нет; латентно.

## SEC-6 (ReleaseTool) — 7

- `SEC-6a | P2 | cite: OK | verdict: TRUE | Program.cs:86-91,65-66,89,94,69; ReleaseTrust.cs:75,78; Pack-Portable.ps1:107-114,128` | манифест связывает «хэши папки» и «хэш ZIP» по отдельности, но не связывает их друг с другом; на границе CLI (любые `<folder> <zip>`) дыра остаётся — собственный путь отчёта это признаёт.
- `SEC-6b | P3 | cite: OK | verdict: TRUE | Program.cs:26,19; ReleaseTrust.cs:32-34; ComponentManifest.cs:24-25` | потеря ключ-файла + повторный init → hex перезаписывается безусловно, старые sig перестают верифицироваться; латентно (CI-ключ через base64 не подтверждён).
- `SEC-6c | P3 | cite: OK | verdict: FALSE | Program.cs:12-16,26; Pack-Portable.ps1:128` | на :12 ровно пять `..` — для стандартной глубины `src\NetCat.ReleaseTool\bin\<cfg>\<tfm>\` это корень репозитория; единственный вызов — `dotnet run --project`. Верно только для скопированной сборки иной глубины — латентно.
- `SEC-6d | P3 | cite: OK | verdict: TRUE | Program.cs:105-107` | пара manifest+sig двумя CreateNew без транзакции → сирота при краше между :106 и :107; разбор — только вручную (контракт «No overwrites» :105).
- `SEC-6e | P3 | cite: OK | verdict: FALSE | Program.cs:67-68; PackageStagingValidator.cs:162,226; PackageComponentAllowlist.json (встроен, ~500 записей); NetCat.Engine.csproj:1` | инвентарь встроен и непуст → fail-open-ветка `Count==0` латентна; срабатывает только при пустом JSON.
- `SEC-6f | P3 | cite: OK | verdict: TRUE | Program.cs:13-14,20; PrivateFiles.cs:8,13,22; Pack-Portable.ps1:14` | относительный NETCAT_RELEASE_KEY_FILE → `ProtectDirectory("")` перезаписывает ACL CWD, а не каталог ключа; «CI всегда абсолютный» не подтверждён.
- `SEC-6g | P3 | cite: OK | verdict: FALSE | Program.cs:88-90,54; Pack-Portable.ps1:109-113; Pack-Candidate25-VmInput.ps1:31` | релизный ZIP всегда из цикла CreateEntryFromFile (без записей-каталогов); другой продюсер (component-ветка) в main-ветку не попадает — латентно.

## SEC-7 (sweep) — 4

- `SEC-7a | P3 | cite: FIX→ TorService.cs:594,598-599 и MainViewModel.cs:1823,1827 (в отчёте :586, :590-591; :1814, :1818) | verdict: TRUE | OpenVpnDestinationGateway.cs:276,83; TcpListenerRecovery.cs:18-21,116; TorService.cs:594,598-599` | **сужена**: запросы cancellation-aware → «drain завис >15 с» почти недостижим; реальный путь — faulted-задача мимо фильтров :83/:116 → GetResult бросает внутри lock(stateGate), `resources.Dispose`/`ready.TrySetCanceled` не выполняются.
- `SEC-7b | P3 | cite: OK | verdict: TRUE | PortStartup.cs:142; OpenVpnGenerationMonitor.cs:79-80,101; SubscriptionClient.cs:84; RouterService.cs:804; OpenVpnSidecar.cs:253` | семейство строковых классификаторов вывода внешних бинарников; смена формулировок апстримом → тихий fall-through в default.
- `SEC-7c | P3 | cite: OK | verdict: FALSE | AutostartService.cs:262-263,283-285,210-214` | дедлок требует >4 КБ в stdout, пока читается stderr; schtasks /Create /F печатает «SUCCESS: …» порядка сотен байт — недостижимо (собственный путь опровержения отчёта).
- `SEC-7d | P3 | cite: OK | verdict: FALSE | PackageStagingValidator.cs:162,41-59; NetCat.Engine.csproj:1; PackageComponentAllowlist.json` | встроенный инвентарь непуст → сентинел «фильтра нет» латентен.

## UPD-1 (журналы/модули updater) — 12, все TRUE

- `UPD-1a | P2 | cite: OK | verdict: TRUE | PortableUpdate.cs:204-205,212-226,300-315,329,384-385` | таймаут 90 с ожидания родителя → TimeoutException мимо внутренних catch → originalProcessGone=false, автоперезапуска нет; stage доживает до RetainRecent.
- `UPD-1b | P2 | cite: OK | verdict: TRUE | UpdateJournal.cs:63-64; PortableUpdate.cs:389-390; ReleaseTool Program.cs:73-82; ReleaseTrust.cs:68-78` | ExtraFiles в Apply не копируются → `previous`-ветка мертва, README/.cer/modules.lock.json в корне стареют навсегда; grep-писателя корневого манифеста в автопотоке нет.
- `UPD-1c | P2 | cite: OK | verdict: TRUE | UpdateJournal.cs:99; App.xaml.cs:74,266; RecoveryChannel.cs:15` | перенос папки при незавершённом журнале → Read бросает на каждом старте, «ошибка запуска» до ручного удаления.
- `UPD-1d | P2 | cite: OK | verdict: TRUE | ModuleUpdater.cs:1295-1303,1171,1136; ComponentInstallJournal.cs:63; App.xaml.cs:87-90` | пользовательский Rollback до Recover при pending-журнале → журнал застревает, EnsureNoPending блокирует все установки ключа.
- `UPD-1e | P2 | cite: OK | verdict: TRUE | App.xaml.cs:76-81,266; UpdateChannel.cs:39; UpdateJournal.cs:112-114; PublisherTrust.cs:28-29` | восстановление только через хелпера (inline-путь бросает IOException); сбой запуска хелпера → цикл «ошибка запуска» на каждом старте.
- `UPD-1f | P3 | cite: OK | verdict: TRUE | UpdateJournal.cs:93,154-158,163` | DeleteTree(rollback) безусловно после успешного коммита → окно отмены приложения ≈ 0 (асимметрия с модулями).
- `UPD-1g | P3 | cite: OK | verdict: TRUE | ModuleUpdater.cs:1223,1194,1212,264-270; UpdateJournal.cs:24-27` | installed.json неатомарен (родственники — temp+move) → обрезанный JSON → все компоненты «Не установлен».
- `UPD-1h | P3 | cite: OK | verdict: TRUE | ModuleUpdater.cs:703-707,1158,1170,754-757,924-926; UpdateJournal.cs:68-75` | generic/install-signed-windows/telegram-пути не зовут RecordOwnership → receipts устаревают, installed.json расходится с состоянием.
- `UPD-1i | P3 | cite: OK | verdict: TRUE | UpdateJournal.cs:44-45,107; UpdateCleanup.cs:32` | краш между CreateDirectory(backup) и Save → осиротевший каталог rollback\<guid> без журнала; не удаляется никогда.
- `UPD-1j | P3 | cite: OK | verdict: TRUE | UpdateJournal.cs:85-92,118; PortableUpdate.cs:309-313` | исключение Recover замещает первопричину; versions не синхронизируются.
- `UPD-1k | P3 | cite: OK | verdict: TRUE | PortableUpdate.cs:286-291 (сверено :286-291 дословно), :317-321` | grep src+scripts+tests: писатели last-update.txt :287/:318, читателей 0 — единственное персистентное свидетельство результата никем не потребляется.
- `UPD-1l | P3 | cite: OK | verdict: TRUE | UpdateJournal.cs:159-161 (сверено дословно); RecoveryProbe\Program.cs:15` | мёртвая ветка: писателя `NetCat.exe.netcat-displaced` в src нет, единственный читатель — File.Exists в RecoveryProbe (всегда false); ранний return отложил бы stage+журнал, если бы писатель нашёлся.

## UPD-2 (скрипты сборки/приёмки) — 13

- `UPD-2a | P1 | cite: OK | verdict: TRUE | Build-Release.ps1:13-15; Build-Test.ps1:15; Pack-Portable.ps1:12,127; ReleaseTool Program.cs:65-110; PortableUpdate.cs:60; PublisherTrust.cs:26-29; Sign-Release.ps1:55(grep RELEASE_GUIDE.md)` | **P1 подтверждена**: Build-Release → Build-Test (publish без подписи :15) → Pack-Portable (:12, без -TestBuild) → sign-ветка ReleaseTool БЕЗ проверки Authenticode (:65-110) → «Signed assets prepared» (:13); Sign-Release никем не зван (grep: только RELEASE_GUIDE.md:55); -RequireSignature не передаётся; runtime-самообновление упирается в RequireSamePublisher (PrepareAsync:60 → PublisherTrust.cs:26-27). **Сужена**: ручной порядок RELEASE_GUIDE.md:55 — документированный фикс.
- `UPD-2b | P2 | cite: OK | verdict: FALSE | ReleaseTool Program.cs:12,26` | **арифметическая ошибка отчёта**: «четыре `..` дают src» — на :12 ровно пять `..`, и это корень репозитория для стандартной глубины; DirectoryNotFoundException не возникает. (Ср. SEC-6c — та же строка верифицирована.)
- `UPD-2c | P2 | cite: OK | verdict: TRUE | Build-Test.ps1:6-8; Write-PackageManifest.ps1:38; PortableUpdate.cs:16,38,42; Pack-Portable.ps1:128-129; ModuleUpdater.cs:237` | Keys=10 (:16) при отсутствии bin/tor → «Неполный пакет» (:38) уже после создания zip+sha256 (:128-129); повтор упирается в «Archive already exists»; вариант — NRE в ParseVersion(null) (:237).
- `UPD-2d | P2 | cite: OK | verdict: TRUE | Fetch-TelegramHeadless.ps1:1-38; PackageComponentAllowlist.json:102-113,408-420; Pack-Portable.ps1:82-86; Write-PackageManifest.ps1:5-7,28` | fetch использует голый системный `python` (PATH не менялся), его certifi не запинен; allowlist пакетирует certifi 2026.7.22 с PEM-хэшем (:84-85) — две разные Python-среды.
- `UPD-2e | P2 | cite: OK | verdict: TRUE | Build-Release.ps1:7-10; Build-Test.ps1:12; листинг artifacts\` | immutable-throw ловит и ТЕСТОВЫЕ папки (Build-Test:12 то же имя): в artifacts есть NetCat-1.0.6-tor.10/11, release-tor.10/11 нет — тестовый прогон блокирует релизный.
- `UPD-2f | P3 | cite: OK | verdict: TRUE | Pack-Candidate25-Release.ps1:7-8,13,17-27; Build-Test.ps1:15,21; Measurements.ps1:2; Invoke-GuestStage.ps1:15` | **сужена**: хэш-пин Measurements:2 + репак ломает приёмку; одноразовые скрипты приёмки.
- `UPD-2g | P3 | cite: OK | verdict: TRUE | Test-Candidate25Evidence.ps1:7; Test-ZapretLifetime.ps1:15; Run-Candidate25-FullSystemAcceptance.ps1:101-104; Run-Candidate24-FullAcceptance.ps1:27,31` | **сужена**: Debug-пути при Release-сборке; у VmAcceptance bin отсутствует вовсе.
- `UPD-2h | P3 | cite: OK | verdict: TRUE | global.json:1-7 (8.0.425, latestPatch); coverage.md:4; Pack-Candidate25-SourceSnapshot.ps1:26` | **сужена**: global.json НА ДИСКЕ, а coverage.md:4 утверждает «удалён из дерева» — расхождение учёта; SDK фактически запинен.
- `UPD-2i | P3 | cite: OK | verdict: TRUE | SignedComponentUpdates.cs:15,40-41; ModuleUpdater.cs:103-104; ReleaseTool Program.cs:35,37` | 404 при рассинхроне версии → тихий `result=blocked` без эскалации.
- `UPD-2j | P3 | cite: OK | verdict: TRUE | NetCat.sln:8-23; Build-Test.ps1:10; Pack-Portable.ps1:128` | ReleaseTool + 6 probe вне sln (в sln только Core/Engine/Network/Updater/UI/Tests/LifetimeProbe); -warnaserror их не касается.
- `UPD-2k | P3 | cite: OK | verdict: TRUE | Test-ZapretLifetime.ps1:26-28; LifetimeProbe\Program.cs:87` | **сужена**: гонка Test-Path→Get-Content реальна, но probe пишет одним WriteAllText (:87) → false-negative мал.
- `UPD-2l | P3 | cite: OK | verdict: TRUE | Remove-NetCatModules.ps1:44-46; NetCat.Updater.csproj:3 (PublisherCertificate.cer embedded)` | **сужена**: thumbprint-литерал ломается только при ротации сертификата.
- `UPD-2m | P3 | cite: OK | verdict: TRUE | Build-Test.ps1:42; ModuleUpdater.cs:388; Pack-Portable.ps1:127` | **сужена**: три конвенции имён артефактов; спасает -TestBuild (:127) — латентно.

## UPD-3 (UI-поток обновления) — 7, все TRUE

- `UPD-3a | P2 | cite: FIX→ MainViewModel.cs:1987 (в отчёте :1978; текст на указанной строке) | verdict: TRUE | UpdateProgress.cs:10; PortableUpdate.cs:89; ModuleUpdater.Progress.cs:19; MainViewModel.cs:346,349,993` | `UpdateActive` не исключает Prepared → строка навсегда «активна», очистка ресурсов disabled; сценарии «prepared, но не запущен» достижимы (отложенный запуск App.xaml.cs:137, вечно падающий launch).
- `UPD-3b | P2 | cite: OK | verdict: TRUE | PortableUpdate.cs:317-321 (сверено дословно); MainViewModel.cs:613,1198; App.xaml.cs:45-50` | результат обновления (успех/отмена) пишется только в last-update.txt без читателей; хелпер без UI; пользователь не видит ни отмены, ни успеха — окно выглядит как обычный успех.
- `UPD-3c | P2 | cite: FIX→ MainViewModel.cs:1844 (в отчёте :1835; текст на указанной строке) | verdict: TRUE | MainWindow.xaml.cs:1161,1165; App.xaml.cs:188-198,228-232; ApplicationUpdateHandoff.cs:23-24,46; PortableUpdate.cs:123-135,140-142` | гонка ExitAsync#1/#2: set→null делегата синхронен, `Interlocked.Exchange` на :1844 застает null в любом переплетении → proof-файл не создан → prepared-обновление отменяется.
- `UPD-3d | P2 | cite: OK | verdict: TRUE | MainWindow.xaml.cs:716,737; MainViewModel.cs:879-880,620; PortableUpdate.cs:53,86,267-271` | ручной путь передаёт PinnedModules как есть, автопуть для netcat присоединяет все ключи → снятая галка xray не соблюдается; счётчик «Установлено компонентов» недосчитывает.
- `UPD-3e | P3 | cite: FIX→ MainViewModel.cs:2042-2043 (в отчёте :2033-2034) | verdict: TRUE | MainViewModel.cs:1142-1147,1110-1124; ApplicationMaintenanceScheduler.cs:58-61; MainWindow.xaml.cs:668,709,732` | Modules.Clear()+пересборка с `Selected=CanSelectUpdate` на каждой проверке → выбор пользователя теряется; перенос Selected из старой строки отсутствует.
- `UPD-3f | P3 | cite: OK | verdict: TRUE | RecoveryChannel.cs:27-28,66; App.xaml.cs:96,159,163-175; ApplicationUpdateResumeStore.cs:91; ApplicationUpdateHandoff.cs:32; UpdateCleanup.cs:31-32` | recovery-рестарт без resume-аргументов → тикет update-resume не потребляется, Telegram не поднимается, свипа у папки тикетов нет.
- `UPD-3g | P3 | cite: OK | verdict: TRUE | MainWindow.xaml.cs:68; MainViewModel.cs:141,742,1167,1195; ApplicationUpdateHandoff.cs:31,36-39; UpdateChannel.cs:39; App.xaml.cs:150` | отмена во время launch/exit не потребляется (ct нет; авто-путь — CancellationToken.None) → кнопка обещает отмену, которой не происходит.

## UPD-4 (VM-приёмка) — 26

- `UPD-4a | P1 | cite: OK | verdict: TRUE | Deploy-Candidate26.ps1:29; Test-Candidate26-Startup.ps1:26,104-106; Deploy-Candidate28.ps1:15; Deploy-Candidate30.ps1:15; Run-PreFlight.ps1:17` | **P1 подтверждена**: Deploy-C26 делает Copy-Item без Stop-Process (C28:15/C30:15/PreFlight:17 — имеют), а Test-C26-Startup оставляет NetCat живым (finally :104-106 только Remove-PSSession) → Copy-Item -Force поверх живого exe падает.
- `UPD-4b | P2 | cite: OK | verdict: TRUE | Run-Candidate30-Acceptance.ps1:26-56 (:30,:34)` | «SUCCESS» печатается безусловно; $LASTEXITCODE внутреннего шага не проверяется.
- `UPD-4c | P2 | cite: OK | verdict: TRUE | Run-Candidate25-Autostart.ps1:43,46; Measurements.ps1:2` | throw только `-not $observed`; BootChanged=false даёт exit 0 — приёмка не отличает «не изменилось» от «успех».
- `UPD-4d | P2 | cite: OK | verdict: FALSE | Run-TorRealApp.ps1:54,99,126,136; RealAppAcceptance Program.cs:54-61,59-60,773` | helper сам создаёт `real-app-$run` (immutable :59-60) и пишет result-private.json (:773) → $Run-details.json появляется; `launcher-$run` (:54-56) — только редирект stdout/stderr.
- `UPD-4e | P2 | cite: OK | verdict: TRUE | Run-TorRealApp.ps1:41,105,107` | guard :41 не проверяет dotnet; таймаут :107 не убивает процесс — зависший app-процесс остаётся.
- `UPD-4f | P2 | cite: OK | verdict: TRUE | Run-NovemberVmTargeted.ps1:27-28,52-53` | full-copy гостевых каталогов один раз; далее копируются только 7 dll — рассинхрон при изменении состава.
- `UPD-4g | P2 | cite: OK | verdict: TRUE | Run-Candidate25-FullSystemAcceptance.ps1:415,94; VmAcceptance Program.cs:82` | :415 без Test-Path; site-a.txt пишет только стадия 1 (:94); VmAcceptance читает с fallback «Site-A» — проверка стадии может молча использовать fallback.
- `UPD-4h | P2 | cite: OK | verdict: TRUE | Run-Candidate24-FullAcceptance.ps1:69,109-111,119; Run-Candidate25-FullSystemAcceptance.ps1:202,227,241,276,302` | Invoke-Command без таймаута в 6 местах; в том же C24 (:109-111,:119) таймаут есть — несогласованная практика.
- `UPD-4i | P2 | cite: OK | verdict: TRUE | Test-Candidate26-Startup.ps1:61; OpenVpnService.cs:21,39,356,399,434,502` | гость ищет `openvpn-route-journal.json`, сервис пишет/читает `openvpn-route.json` (grep: единственное вхождение «-journal» — сам тест) → Journal всегда $null, секция «OPENVPN ROUTE JOURNAL» пуста.
- `UPD-4j | P2 | cite: OK | verdict: UNCLEAR | Test-OpenVpnStandaloneProbe.ps1:24-29,127-129; Run-NovemberVmTargeted.ps1:57` | cleanup :127-129 inline (без finally) — факт; гостевой EAP=Continue (EAP не пропагируется через Invoke-Command; семья это знает — NovTargeted:57 ставит внутри) → cmdlet-ошибки гостя не abort'ят; .NET-исключения guarded (:71-86,:90-106,:110-125). **Гап**: убивает ли host EAP=Stop + Remove-PSSession гостевой scriptblock до :127 (рантайм-семантика PS 5.1, не проверена).
- `UPD-4k | P2 | cite: OK | verdict: TRUE | Test-EnableOpenVpn.ps1:7-8` | ExitCode напечатан и забыт — скрипт не превращает его в failed.
- `UPD-4l | P2 | cite: OK | verdict: TRUE | Test-Vm11Connection.ps1:19-21` | ErrorRecord → exit 0: сбой подключения не виден вызывающему.
- `UPD-4m | P2 | cite: OK | verdict: TRUE | Test-Candidate25Evidence.ps1:7; Test-ZapretLifetime.ps1:15; Deploy-HelperToVm11.ps1:3; Run-TorRealApp.ps1:12; Run-NovemberVmTargeted.ps1:7; листинг tests\NetCat.VmAcceptance` | Debug/Release-пути без единой конвенции между скриптами; у VmAcceptance bin отсутствует вовсе — часть ссылок указывает в никуда.
- `UPD-4n | P2 | cite: OK | verdict: TRUE | Deploy-Candidate30.ps1:60,67; Deploy-Candidate26.ps1:44; Deploy-Runner.ps1:10-12` | RunnerExists информационный; C28-acceptance\work\runner никем не заполняется (grep: только чтение Deploy-C30:35, Test-10:24, Test-11:26; Deploy-Runner заполняет C26) — счётчик/merge вводят в заблуждение.
- `UPD-4o | P2 | cite: OK | verdict: TRUE | Run-Candidate24-FullAcceptance.ps1:21,77,346,379,6,14` | «completed successfully» (:379) безусловно; wipe-first (:19-23) до проверок (:27-28); EAP=Stop (:6), но New-PSSession (:14) вне try.
- `UPD-4p | P2 | cite: OK | verdict: TRUE | Test-Candidate26-Startup.ps1:83-85,1; Run-PreFlight.ps1:69-70; листинг artifacts\` | Set-Content без New-Item; каталог создаёт только PreFlight:70 — одиночный запуск теста при EAP=Stop (:1) падает на :85; Candidate26-acceptance-evidence в artifacts/ отсутствует.
- `UPD-4q | P2 | cite: OK | verdict: TRUE | Test-Candidate26-Startup.ps1:39,66,68` | `OpenVpnReady = $ready` (:68) дублирует `Ready` (:66) — поле не несёт независимой семантики, Test A опирается на одно и то же значение дважды.
- `UPD-4r | P2 | cite: OK | verdict: TRUE | Run-PreFlight.ps1:17; Test-Candidate26-Startup.ps1:19; Test-OpenVpnStandaloneProbe.ps1:14` | списки процессов содержат `zapret`, фактический процесс ядра — winws.exe → Owned/владение недодостирает.
- `UPD-4s | P3 | cite: OK | verdict: TRUE | Run-NovemberVmSmoke.ps1:36; Run-BuiltinTorPackageSmoke.ps1:71` | проверка StderrBytes отсутствует, тогда как BuiltinTor-smoke её имеет (:71) — расхождение практики внутри семьи.
- `UPD-4t | P3 | cite: OK | verdict: TRUE | Deploy-HelperToVm11.ps1:9-18,20-24` | clean-then-copy без отката: сбой между удалением и копированием оставляет VM без helper'а; верификация без хэша.
- `UPD-4u | P3 | cite: OK | verdict: TRUE | Run-BuiltinTorPackageSmoke.ps1:14,62-69; Run-GlobalTorPackageSmoke.ps1:67` | per-run review-каталоги копятся; json до png; GlobalTor-своп-фильтр `builtin-*` не чистит каталоги одногода.
- `UPD-4v | P3 | cite: OK | verdict: FALSE | Run-Candidate25-FullSystemAcceptance.ps1:390,448-460,566-568,75` | grep-структура: top-level catch нет (только finally :566) → исключение уходит наверх, скрипт завершается, PSSession :75 умирает вместе с процессом; «второй набор сессий» при повторном запуске не появляется.
- `UPD-4w | P3 | cite: OK | verdict: TRUE | Test-ZapretLifetime.ps1:6-8,36-39; ProcessHost.cs:75-77 (KILL_ON_JOB_CLOSE)` | per-run каталоги копятся; sweep-фильтр по hostlist — by design по комментарию :36-37; Job-objet в самом LifetimeProbe не используется (grep: 0 совпадений Job/KILL_ON_JOB_CLOSE) — осиротевший leaf-процесс возможен, но claim отчёта про накопление каталогов верен.
- `UPD-4x | P3 | cite: OK | verdict: TRUE | Run-Candidate25-Autostart.ps1:46,51-53` | finally создаёт New-PSSession на уже мёртвой VM — внятное сообщение о недоступности заменяется второй ошибкой подключения.
- `UPD-4y | P3 | cite: OK | verdict: TRUE | Test-Candidate26-DefaultRoute.ps1:85-87,100` | Set-NetIPInterface в finally без страховки собственным try → исключение restaura-шага теряет result.json.
- `UPD-4z | P3 | cite: OK | verdict: TRUE | Run-NovemberVmTargeted.ps1:75-76,84-85` | throw до copy (:84-85) — артефакты проигравшего run не собираются; Inspect-FailedTrx читает хостовый trx и с гостя не собирает.

---

## Сводка

**Counts (117):** TRUE = **103** · FALSE = **12** · UNCLEAR = **2**. По отчётам: SEC-1 10T; SEC-2 8T/1F; SEC-3 8T/1F/1U; SEC-4 9T; SEC-5 8T/2F; SEC-6 4T/3F; SEC-7 2T/2F; UPD-1 12T; UPD-2 12T/1F; UPD-3 7T; UPD-4 23T/2F/1U.

**P1-вердикты (до двух раундов, финал):**
- **UPD-2a — TRUE** (сужена): подпись release-пакета без проверки Authenticode в CI-пути; ручной фикс документирован (RELEASE_GUIDE.md:55).
- **UPD-4a — TRUE**: Deploy-C26 копирует поверх живого NetCat без Stop-Process.

**FALSE (12):** SEC-2h (семантика REFLECT: снимок = только открытые хэндлы, windivert.c :6176-6316), SEC-3a (self-signed без CRL), SEC-5h (count из того же вызова API), SEC-5j (системные DLL-имена не в корне приложения), SEC-6c (пять `..` верны), SEC-6e (allowlist встроен), SEC-6g (единый продюсер ZIP), SEC-7c (schtasks-вывод <4 КБ), SEC-7d (инвентарь непуст), UPD-2b (арифметика `..`), UPD-4d (helper сам создаёт каталог run), UPD-4v (нет top-level catch → сессии умирают со скриптом).

**UNCLEAR (2):** SEC-3e (гап: регистровый вариант wintun.dll в upstream-zip), UPD-4j (гап: прерывает ли Remove-PSSession гостевой scriptblock до inline-cleanup, PS 5.1).

**Cite FIX (8):** SEC-5e (MainViewModel :1812→:1821), SEC-5f (TorService :518→:526), SEC-5i (Beta1RuntimeTests :100/106→:102/:108), SEC-5j (TorService :906/911→:914-915/:919-920), SEC-7a (TorService :586→:594, :590-591→:598-599; MainViewModel :1814/1818→:1823/:1827), UPD-3a (MainViewModel :1978→:1987), UPD-3c (MainViewModel :1835→:1844), UPD-3e (MainViewModel :2033-2034→:2042-2043). Все остальные 109 цитат — OK (дословно). Паттерны сдвига: MainViewModel +9 (≥~1450), TorService +8, Beta1RuntimeTests +2.

**Сужения TRUE (суть уже, чем claim):** SEC-2c (ядро — `""` в AllowedExtensions, не fail-open), SEC-7a (faulted-task мимо фильтров, не «зависание >15 с»), UPD-2f/2g/2h/2k/2l/2m (латентность/учёт), SEC-4i (формальный CA5392).

---

Примечание: файл `.review/stage3/citecheck-secupd.md` записать не могу — в моём каталоге инструментов нет writer'а (search подтвердил: read/grep/glob/execute/web*/question + opencode-менеджмент). Отчёт выше готов к сохранению как есть; рядом лежит `citecheck-err1-6.md`姊妹ного захода.