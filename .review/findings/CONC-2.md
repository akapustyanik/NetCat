<!-- пакет CONC-2 (перезапуск) · rev-concurrency · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-concurrency — пакет CONC-2 (UI-вайринг и жизненный цикл состояния)

Прочитано полностью: App.xaml, App.xaml.cs (304), MainViewModel.cs (2045), MainWindow.xaml.cs (1265), TrayIconService.cs, TrayIntegration.cs, UiProjection.cs, UiResponsivenessMonitor.cs, WindowManager.cs, WindowPresentationSession.cs, JournalActionFeedback.cs, DesktopIdentity.cs, ExplorerDesktopShell.cs, WindowFrame.cs, ProcessPickerWindow.xaml.cs, SmoothScroll.cs, ScrollSmoke.cs, StateSmoke.cs, LiveRulesSmoke.cs, HeaderSmoke.cs, ModuleProgressFill.cs. Кросс-ссылки (для подтверждения условий, вне пакета): ApplicationMaintenanceScheduler.cs, AutomaticApplicationUpdate.cs, Repositories.cs, TelegramService.cs, PhysicalNetworkMonitor.cs, SettingsStore.cs (фрагменты), Models.cs (фрагмент), ProcessHost.cs (grep), VpnHealthMonitorService.cs (grep).

Общая картина, важная для всех находок: запись рантайм-флагов (Busy/TestsBusy/CheckingUpdates, `committed`, `runtimeSnapshot`, `pendingMainProfileId`) в норме **dispatcher-affine** — все фоновые мутации convergent-ятся через `UiProjection.Post` (MainViewModel.cs:825-831, UiProjection.cs:24-25), все Click-хендлеры и таймеры — на UI-потоке. Поэтому настоящие находки — не data races, а **жизненный цикл**: fire-and-forget мимо гейта, порядок остановки при выходе и не-await-нутые хвосты.

---

## Находки

### CONC-2a | P2 | App.xaml.cs:205 (+ TelegramService.cs:31,43,51,75; MainViewModel.cs:1176-1187,1841; MainWindow.xaml.cs:833-837)

`new("Telegram · WS proxy", vm.TelegramRunning, vm.Idle, () => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None))`

**Условия возникновения.** Клик по «Telegram · WS proxy» в трей-меню. (1) Любое падение `Telegram.StartAsync` — например, порт занят (`if (LocalListener.Owner(Port) != 0) throw new IOException(...)` TelegramService.cs:36, это бросок до первого await) — даёт faulted task, выброшенный через `_ =`: исключение не наблюдает никто. (2) `CancellationToken.None` — старт не отменяется ни `CancelCurrentOperation` (MainViewModel.cs:138-144), ни `ExitAsync` (`VM.WorkCancellation.Cancel(); VM.TestsCancellation.Cancel();` MainWindow.xaml.cs:1167), ни `StopForExitAsync`. (3) Busy-гейт обходится: `Enabled=vm.Idle` — снимок на момент открытия меню (TrayIconService.cs:167 `menu = CreateMenu(openWindow, exitApp, getCommands());`), клик выполняется позже. (4) Внутреннего гейта у сервиса нет: `if (Running) return;` (TelegramService.cs:31) — check-then-act, первый await — `await WriteLockedAsync(...)` (TelegramService.cs:43), `process.Start` только на :51; при реальном yield до :51 второй клик/трей-вызов получает коллизию `FileMode.CreateNew` (TelegramService.cs:75).

**Что сломается.** (а) Тихий провал: у UI-пути `StartTelegram_Click` ошибка попадает в Status+лог через `RunAsync` (`catch (Exception e) { Status = ProcessHost.Redact(e.Message); WriteLog(Status); }` MainViewModel.cs:1089), у трей-пути — нет ни Status, ни лога; пользователь жмёт «Включить» и не получает ни запуска, ни ошибки. (б) При выходе `try { await RuntimeCoordinator.StopForShutdownAsync(); await Telegram.StopAsync(); }` (MainViewModel.cs:1841) может завершиться **до** того, как отставший `StartAsync` дойдёт до `process.Start` (:51) — python-процесс поднимется после «остановки» и будет убит только в `Telegram.Dispose` (TelegramService.cs:80 → TerminateJobObject ProcessHost.cs:250-263); исключение из этого позднего старта снова растворится в `_ =`.

**Как опровергнуть.** Показать, что `SetTelegramEnabledAsync`/`StartAsync` не могут бросить до первого await (опровергается :36 — бросок синхронный), или что `_ =`-продолжение логирует ошибку (его нет), или что `Telegram.StopAsync` в StopForExitAsync ждёт инстрим-start (гейта/учёта task нет — TelegramService.cs:29-66).

---

### CONC-2b | P2 | MainViewModel.cs:516-539, 1086, 1818, 1835 (+ MainWindow.xaml.cs:1167,1170,1174)

`while (!disposed)` / `while ((Busy || TestsBusy || pendingMainProfileId.HasValue) && !disposed) await Task.Delay(50);` (MainViewModel.cs:529-531) и `if (Busy) return; Busy = true; WorkCancellation.Dispose(); WorkCancellation = new();` (MainViewModel.cs:1086)

**Условия возникновения.** Цикл `ApplyScenarioAsync` отменяется **только** флагом `disposed`, который выставляется в `MainViewModel.Dispose` (`disposed=true` MainViewModel.cs:1818) — то есть **после** `StopForExitAsync`, который включает `StopForShutdownAsync` и `Telegram.StopAsync` (MainViewModel.cs:1840-1842). `StopForExitAsync` читает `PendingRoutes` один раз: `try {await PendingInterfaceScaleSave;await PendingAppearanceSave;await PendingSelection;await PendingRoutes;await SaveAsync();}` (MainViewModel.cs:1835). Если во время awaits `StopForExitAsync` (dispatcher свободен) произойдёт вызов `ScheduleRoutesApply` — из `StateChanged` при смене routing-свойства (`if (!HasDomainConflict) ScheduleRoutesApply();` MainViewModel.cs:511; источник — projection-post `PublishSettingsCore` от коммита, лёгшего в окно выхода, или `SettingsValidation.RepairSelections(State)` в `RefreshCore` :1031) — стартует **новый** `ApplyScenarioAsync` (task B), чей `RunAsync` создаёт **свежий** `WorkCancellation` (:1086), и отмена из `ExitAsync` (:1167) до него не достаёт. Task B не await-ится (PendingRoutes перезаписан :520 после чтения на :1835). Окно гонки: от `maintenanceLifetime.Cancel()` (:1832) до `disposed=true` (:1818 via ExitAsync finally :1174); гоняет его dispatcher-post против `settingsGate`/`StopForShutdownAsync` — task B ждёт семафор, который удерживает StopForExitAsync до :1842, и проходит **после** `StopForShutdownAsync`.

**Что сломается.** Лишний проход ApplyRoutes в окне выхода: `ReconcileAsync(UserChangedSettings)` (:1457) может поднять sing-box уже **после** `StopForShutdownAsync`, а затем `VM.Dispose` убьёт его `Router.Dispose()` (:1827) — лишняя перестройка процессов на выходе; либо `ReconcileAsync` попадёт в только что disposed-координатор (исключение проглотится `catch` в RunAsync :1089, Statusпишется в мёртвый VM, лог — в остановленный pump). Второй триггер того же окна: пользовательский клик по кнопке без `IsEnabled="{Binding Idle}"` (например «＋ Импорт», MainWindow.xaml.cs:43) во время `StopForExitAsync` — аналогично обходит уже пройденный drain (:1170).

**Как опровергнуть.** Показать, что в окне выхода `StateChanged` ни разу не fired для RoutingProperties (:473): `CopyFrom` использует `SetField` с равенством (Models.cs:111-119), Profiles/Rules/Subscriptions — plain-свойства без событий; достаточно, чтобы в этом окне не было ни коммита с diff по routing-полям, ни RepairSelections, правящего их. Для триггера с кликом — показать, что все кнопки main-окна disabled при выходе (напр. `Import` не привязан к Idle).

---

### CONC-2c | P2 | MainWindow.xaml.cs:1161,1165-1170 (+ MainViewModel.cs:256-262; SettingsStore.cs:366-387)

`if (exiting) return; SaveCurrentPresentationState(); exiting = true; timer.Stop(); lifetime.Cancel(); VM.WorkCancellation.Cancel(); VM.TestsCancellation.Cancel(); VM.FlushDesiredState();` (MainWindow.xaml.cs:1165-1168)

**Условия возникновения.** `VM.FlushDesiredState()` стоит **до** `try` (:1170) и после `exiting = true` (:1167). Внутри — `Store.SaveDesiredState(DesiredState)` под `lock(desiredLock)` (MainViewModel.cs:258-261), а `SaveDesiredState` **не перехватывает IO**: `using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))` (SettingsStore.cs:375), `File.Replace(temp, desiredPath, backup, true)` (:378) — IOException/UnauthorizedAccessException идут наружу (в отличие от `SavePresentationState`, который IO гасит: SettingsStore.cs:299-300). Диск/антивирус/ACL на `desired-state.json` → бросок.

**Что сломается.** `ExitAsync` фолтится на :1168, но `exiting` уже true. Все вызывающие fault выбрасывают: `_ = ExitAsync();` из WindowClosing (MainWindow.xaml.cs:1161) и `await win.ExitAsync();` в трей-exitApp под `Dispatcher.InvokeAsync(async () => ...)` без наблюдателя (App.xaml.cs:188-193). Далее каждая новая попытка — X-клик или трей-«выйти» — упирается в `if (exiting) return;` (:1165) и молча выходит: **окно не закрывается, приложение не завершается, ошибки не видно нигде**; `StopForExitAsync` не вызывался, компоненты не остановлены. Заметно только когда IO-ошибка повторима (диск-фолл, залоченный файл) — тогда exit мёртв до kill процесса.

**Как опровергнуть.** Показать, что `SaveDesiredState` не бросает (все IO в try/catch) — но catch у него только `finally { TryDeleteTemporary(temp); }` (:385); или что `_ =`/InvokeAsync где-то логирует fault — не логируют.

---

### CONC-2d | P3 | MainWindow.xaml.cs:1023-1034, 75 (+ MainViewModel.cs:1086,1195; App.xaml.cs:133-157)

`await VM.RunAsync(work); VM.JournalActionStatus = VM.Status; VM.WriteLog($"UI_ACTION page=log action={action} result={(VM.Status == "Готово" ? "ok" : "failed")}");` (MainWindow.xaml.cs:1029-1031)

**Условия возникновения.** `RunAsync` при `Busy` возвращает молча (`if (Busy) return;` MainViewModel.cs:1086), не трогая `Status`. `RunJournalActionAsync` затем читает устаревший `Status` — «Готово» от **предыдущей** операции — и пишет в журнал `result=ok` для работы, которая не выполнялась. Busy в этот момент может держать `LaunchApplicationUpdateAsync` (`Busy = true;` MainViewModel.cs:1195), запущенный из `vm.ApplicationUpdatePrepared += job => Dispatcher.BeginInvoke(...)` (App.xaml.cs:133) — авто-апдейт подготовился, пока пользователь на вкладке «Журнал» ждёт на «Повторить»/«Проверить физсеть». Тот же корень: `_ = VM.RunAsync(async _ =>` в `ImportFiles` (MainWindow.xaml.cs:75) — файлы уже выбраны в диалоге, а импорт молча исчезает, если Busy; кнопка «＋ Импорт» не привязана к Idle (MainWindow.xaml.cs:43).

**Что сломается.** Ложный `result=ok` в diagnostic.log и в `JournalActionStatus` (пользователь видит статус прежней операции); молчаливая потеря импорта.

**Как опровергнуть.** Показать, что Busy гарантированно false в точке вызова всех трёх journal-действий (не выполняется: `LaunchApplicationUpdateAsync` держит Busy на протяжении всего `handoff.RunAsync` до колбэка exit :1202) или что `RunAsync` в случае пропускa пишет в Status/лог (пишет только в ветках work).

---

### CONC-2e | P3 | MainViewModel.cs:133-135 (+ App.xaml.cs:203; MainWindow.xaml.cs:65)

`PendingTorSelection=ConfigRepository.UpdateSettingsAsync(next=>{next.Tor.Enabled=GetCurrentDesiredState().TorEnabled;return next;});` (MainViewModel.cs:133) и siguiente `RuntimeCoordinator.RequestReconcile(ReconcileReason.UserToggledTor);` (:134)

**Условия возникновения.** Тоггл Tor из трея (`new("Tor",vm.DesiredState.TorEnabled,true,()=>vm.UserRequestedTorChange(!vm.DesiredState.TorEnabled))` App.xaml.cs:203) или из UI (`ToggleTor_Click` MainWindow.xaml.cs:65) вызывает `UserRequestedTorChange`, который создаёт task и **не await-ит и не наблюдает его здесь**. Опровержение repository-коммита (IOException при `store.SaveAsync`, Repositories.cs:46) делает `PendingTorSelection` faulted; fault увидит только последующий `await PendingTorSelection` в `StartTorAsync`/`StopTorAsync` (:963/:967), а `CanAutomaticallyUpdate` (:48) и гейт `LaunchApplicationUpdateAsync` (:1193) видят `IsCompleted=true` и не блокируются.

**Что сломается.** При сбое записи намерение Tor не доехало до диска, но `RequestReconcile` (:134) уже ушёл — reconcile применяется по старым settings; исключение «unobserved» до GC; следующий `StartTorAsync` упадёт на чужом, уже забытом исключении.

**Как опровергнуть.** Показать, что `ConfigRepository.UpdateSettingsAsync` не бросает IO (бросает — `store.SaveAsync` без catch, Repositories.cs:46) или что fault когда-то логируется по месту присвоения (нет).

---

### CONC-2f | P3 | MainViewModel.cs:1814-1828 (+ App.xaml.cs:288-295)

`selectionChange.Cancel(); WorkCancellation.Cancel(); TestsCancellation.Cancel();` (MainViewModel.cs:1825)

**Условия возникновения.** `Dispose` отменяет CTS, но ни один из них не диспозит: `maintenanceLifetime` (:32, Cancel :1817/:1824), `selectionChange` (:540), `WorkCancellation` (:767), `TestsCancellation` (:768); семафоры `settingsGate` (:460), `profileCommitGate` (:37), `subscriptionRefreshGate` (:57), `stopComponentsGate` (:1846) тоже без Dispose. Двойной Dispose (ExitAsync :1174 → OnExit `appVm?.Dispose()` App.xaml.cs:294) безопасен: три语句 до guard-а (`maintenance.Dispose(); maintenanceLifetime.Cancel(); NetworkMonitor.Dispose();` :1816-1817) идемпотентны — проверено (ApplicationMaintenanceScheduler.cs:76-84 `if (disposed) return`; PhysicalNetworkMonitor.cs:93-102 `subscribed`-guard). Но в `App.OnExit` у `appVm?.Dispose()` есть только try/**finally**, без catch (:290-295) — бросок из Dispose (например `Telegram.Dispose` → `process.Dispose`) уходит наружу во время Exit-события.

**Что сломается.** Утечка хендлов CTS/семафоров до конца процесса — заметно только при повторном создании VM (smoke: `using var vm=new MainViewModel(...)` StateSmoke.cs:42; в бою VM одна); potential unhandled-throw в OnExit.

**Как опровергнуть.** Process-lifetime的对象 — leak невидим; показать, что все Disposes в цепочке тотально (не проверено полностью — Router/Zapret/Telegram/Updater Dispose наружу не смотрелись, это CONC-1/4).

---

### CONC-2g | P3 | TrayIconService.cs:163-170 (+ App.xaml.cs:200-206)

`SetForegroundWindow(hwnd); menu?.SetCurrentValue(ContextMenu.IsOpenProperty, false); menu = CreateMenu(openWindow, exitApp, getCommands());` (TrayIconService.cs:165-167)

**Условия возникновения.** Меню строится один раз на правый клик; `Checked`/`Enabled` команд — снимок состояния на момент создания (`vm.Router.VpnRequested, vm.Idle, ...` App.xaml.cs:201-205). Пока меню открыто, фоновый reconcile/health-монитор могут поменять `Zapret.Running`, `TelegramRunning`, `Idle` — пункты меню не обновляются (привязок нет), а `Toggle` читает живое состояние только там, где оно читается внутри лямбды (Telegram/Zapret — да, но Enabled — уже устаревший).

**Что сломается.** Чекбокс/доступность пункта не соответствует состоянию в момент клика; в сочетании с CONC-2a — клик по «на вид» disabled-пункту всё равно выполняет негейтовый toggle.

**Как опровергнуть.** Меню закрывается при любом изменении состояния (не закрывается — `ContextMenu` живёт до клика/потери фокуса) или `Enabled` пересчитывается перед кликом (не пересчитывается — `item.Click += (_, _) => action();` TrayIconService.cs:183).

---

### CONC-2h | P3 | TrayIntegration.cs:17-27, 59

`public void Dispose() { if(menu!=null) menu.IsOpen=false; Shell_NotifyIcon(2, ref data); source.RemoveHook(Hook); if(ownedIcon!=IntPtr.Zero) DestroyIcon(ownedIcon); }` (TrayIntegration.cs:59)

**Условия возникновения.** Экземплярный класс `TrayIntegration` **никем не конструируется**: grep `new TrayIntegration` по src и tests пуст; используется только статический `CreateMenu` (MainWindow.xaml.cs:1247 в smoke). Если кто-то начнёт инстанцировать: `Dispose` не диспозит `source` (HwndSource, создан на :20) и не имеет guard-а (в отличие от TrayIconService.cs:196), двойной Dispose даст второй `Shell_NotifyIcon(2)`.

**Что сломается.** Сегодня — ничего (мёртвый код). Потенциально — утечка HwndSource на каждый трей и повторный NIM_DELETE.

**Как опровергнуть.** Найти инстанцирование в тестах/probe — не найдено; либо считать класс публичным API на вырост (тогда замечание остаётся).

---

### CONC-2i | P3 | MainWindow.xaml.cs:47-61, 668 (+ MainViewModel.cs:1125-1139)

`if (repaired) { VM.State.ProfileFormatVersion = 1; await VM.SaveAsync(); }` (MainWindow.xaml.cs:59)

**Условия возникновения.** `Loaded += async (_,_) => {...}` — async void вне try: любой non-OCE бросок из `VM.SaveAsync()` (:59; `UpdateSettingsAsync` ретранслирует `throw;` MainViewModel.cs:1520) уходит в DispatcherUnhandledException → падение приложения. Ветка достижима только при `ProfileFormatVersion < 1` (легаси-миграция). Аналогично `CheckModule_Click` (:668) → `CheckUpdatesAsync` ловит **только** `catch(OperationCanceledException)` (MainViewModel.cs:1137) — non-OCE от `Updater.CheckAllAsync` (сеть/диск) пробьётся через async void.

**Что сломается.** Падение приложения вместо degraded-статуса — на легаси-конфигурации и при сетевой ошибке проверки обновлений.

**Как опровергнуть.** Показать, что `SaveAsync`/`CheckAllAsync` тотально глотают IO внутри себя: `SaveAsync` — нет (ретранслирует :1520); `CheckAllAsync` (UPD-1) — не читался, если там свой catch-all, вторая половина находки умирает.

---

### CONC-2j | P3 | MainViewModel.cs:1832 (+ PhysicalNetworkMonitor.cs:13,34,50-76)

`maintenanceLifetime.Cancel(); NetworkMonitor.Dispose(); HealthMonitor.Stop(); TrafficMonitor.StopSampling();` (MainViewModel.cs:1832)

**Условия возникновения.** `StopForExitAsync` диспозит `NetworkMonitor` (отмена `lifetime`), но `loop`-task (PhysicalNetworkMonitor.cs:13 `private Task? loop;`, :34 `loop = Task.Run(RunAsync);`) нигде в UI-жизненном цикле не await-ится/join-ится. In-flight `ObserveAsync` может находиться внутри `coordinator.ReconcileAsync(...)` (:48) в момент, когда `StopForExitAsync` дойдёт до `RuntimeCoordinator.StopForShutdownAsync()` (:1841).

**Что сломается.** Пересечение «наблюдательный reconcile» с «остановкой на выход» — сериализуется только внутренним гейтом координатора (CONC-5); в худшем случае reconcile-хвост поднимет компонент уже после остановки. Заметно при остановке приложения сразу после события физической сети.

**Как опровергнуть.** Показать, что `ObserveAsync` при отменённом ct выходит до работы (проверка `ct.IsCancellationRequested` внутри `ReconcileAsync` на входе — CONC-5), или что `RuntimeCoordinator.Dispose` сам join-ит наблюдателей.

---

### CONC-2k | P3 | MainWindow.xaml.cs:1170 (+ MainViewModel.cs:1833-1842)

`try { for (int i = 0; i < 100 && (VM.Busy||VM.TestsBusy); i++) await Task.Delay(100); await VM.StopForExitAsync(); }` (MainWindow.xaml.cs:1170)

**Условия возникновения.** Ограничение в 10 секунд покрывает **только** Busy/TestsBusy. Следом `StopForExitAsync` await-ит `await maintenance.StopAsync(); await logPump; await subscriptionPump;` (:1833) и `await PendingSelection; await PendingRoutes; await SaveAsync();` (:1835) — без таймаутов и без общих токенов; `settingsGate.WaitAsync()` (:1840) — без ct. Если любой из этих awaits не observит отмену (например, `Router.TestProfileAsync` внутри PendingSelection не возьмёт отменённый `maintenanceLifetime.Token` сразу, или `store.SaveAsync` зальнёт диск), выход встанет навсегда: `exiting=true` уже выставлен, X-клик и трей-exit будут молча выходить на :1165.

**Что сломается.** Зависание выхода без диагностики (окно висит, компоненты не остановлены, app не завершается) — в отличие от CONC-2c, где сценарий тот же, но источник — бросок, здесь — hang.

**Как опровергнуть.** Показать, что все перечисленные задачи гарантированно observят отмену: pumps — да (`maintenanceLifetime.Token` в `Task.Delay` MainViewModel.cs:271, OCE-ловля :336); `maintenance.StopAsync` — да (lifetime.Cancel + OCE-фильтр ApplicationMaintenanceScheduler.cs:65); остаются PendingSelection/PendingRoutes (Token из `RunAsync` — новый, не отменённый! см. CONC-2b) и file IO — для них токена нет вообще.

---

## Проверено и НЕ явилось находкой (снимки опровержений)

- **Двойной `MainViewModel.Dispose`** (ExitAsync :1174 → OnExit App.xaml.cs:294; и путь авто-обновления App.xaml.cs:148 → OnExit): `maintenance.Dispose()` идемпотентен (ApplicationMaintenanceScheduler.cs:78 `if (disposed) return`), `NetworkMonitor.Dispose()` идемпотентен (PhysicalNetworkMonitor.cs:95-100), остальные — за guard-ом `if(disposed)return` (MainViewModel.cs:1818). Не баг.
- **Data race по Busy/TestsBusy/CheckingUpdates между UI и фоном**: фоновые мутации State идут только через `projection.Post` → dispatcher (Repositories.cs:51-55 → MainViewModel.cs:825-831); `ApplyScenarioAsync`/`RunAsync` стартуют с dispatcher (ScheduleRoutesApply :516 вызывается из StateChanged/Rules.CollectionChanged на UI-потоке); predicate-ы планировщика (`ready`/`testsIdle`/`CanAutomaticallyUpdate`) читаются с dispatcher-таймера (ApplicationMaintenanceScheduler.cs:32,43). Cross-thread окно — только visibility plain-bool, практически закрытое acquire-семантикой семафоров. Не баг.
- **`SaveCurrentPresentationState` в ExitAsync до try** (:1166): `SavePresentationState` гасит IO (`catch ... when (IOException or UnauthorizedAccessException or InvalidDataException)` SettingsStore.cs:299-300, `ReportStorage` с внутрен try/catch :21-23) — не бросает. Не баг (баг даёт соседний `FlushDesiredState` — CONC-2c).
- **Deadlock `settingsGate` ↔ dispatcher**: под gate нет awaits, требующих dispatcher, кроме `PublishSettingsAsync` (PostAsync → InvokeAsync — асинхронный, не блокирующий) (MainViewModel.cs:1519, 1703-1707). Не баг.
- **`UiProjection.PostCoalesced` после shutdown**: `scheduled=true` и непустой `latest` застревают, но все входы проверяют `disposed`/shutdown и просто перестают работать (UiProjection.cs:20,23,31) — в пределах процесса-однодневки безвредно. Не баг.
- **`TrayIconService` retry-таймер/HwndSource/иконка**: всё освобождается в Dispose (TrayIconService.cs:199-207), constructor-failure ветка чистит и ребросит (:98-106), App ловит (:219-223). Не баг.
- **`UserSelectedVpnProfile`**: revision-контроль (`selectionRevision` :152,180,200,206), отмена через `selectionChange` (:148-151), catch OCE (:196) — корректно; `pendingMainProfileId` очищается в projection-finally (:204-210), который до Dispose исполняется (dispatcher свободен во время awaits StopForExitAsync). Не баг (кроме связи с CONC-2b/2k).

---

## Не прочитано (назначено пакетом, но не прочитано / прочитано фрагментарно)

- **Внутри пакета — всё прочитано целиком**, кроме явных кросс-ссылок, которые оставлены другим ревьюерам: `ProcessHost.cs` — только grep-сигнатуры (Start/StopAsync/Dispose/Kill — CONC-1); `TelegramService.cs` — строки 1-81 из ~81 (остальное — нет, файл исчерпан? прочитан 1-81, файл короче — ок); `PhysicalNetworkMonitor.cs` — целиком; `Repositories.cs` — целиком (72 строки); `SettingsStore.cs` — только 255-388 (SaveAsync :180, constructor, ProtectedData — не читались, SEC-1); `Models.cs` — 100-234 (AppSettings/Profile — остальное не читалось); `ApplicationMaintenanceScheduler.cs` и `AutomaticApplicationUpdate.cs` — целиком, но это пакет CONC-3 (взят как контекст вайринга); `VpnHealthMonitorService.cs` — только grep (Stop/Dispose/lifecycleGate — CONC-4/5).
- **MainWindow.xaml** — только grep по IsEnabled/Binding (30 из ~N совпадений); полному чтению не подлежал (ERR-9), но привязки кнопок в CONC-2d/2b использовались выборочно — полная картина disabled-состояний не проверена.
- **RuntimeCoordinator.cs** — не читался в этом пакете вовсе (CONC-5): утверждения о сериализации ReconcileAsync/StopForShutdownAsync внутри координатора приняты по MAP, а не по коду.
- **EditorDialog.cs, RuleEditor.cs, FrontProxyEditor.cs, ColorPickerWindow.cs** — не читались (ERR-9): контракты их `OnAccept` (async, кто ловит исключения) не верифицированы — влияет на полноту CONC-2i.
- **TransactionSmoke.cs, Theme.cs, GlobalUsings.cs, AssemblyInfo.cs** — не назначены CONC-2, не читались.
- Тесты (`tests/NetCat.Tests`, 207 файлов) и LifetimeProbe (CONC-2b пакета) — в этом прогоне не читались; проверка «как опровергнуть» для lifecycle-сценариев опиралась только на код.