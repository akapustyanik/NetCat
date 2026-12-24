<!-- пакет CONC-3 · rev-concurrency · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-concurrency — пакет CONC-3 (UI-планировщики и обновления)

Прочитаны все 4 файла пакета: `ApplicationMaintenanceScheduler.cs`, `AutomaticApplicationUpdate.cs`, `ApplicationUpdateHandoff.cs`, `SelectedUpdateInstaller.cs` + якоря: `MainWindow.xaml.cs` (таймер 1 с, ExitAsync, InstallModule_Click), `MainViewModel.cs` (wiring :877-904, logPump :264-337, StopForExitAsync :1820-1836, LaunchApplicationUpdateAsync :1190-1205, CheckUpdatesAsync :1125-1139, RunAsync :1084-1091), `UiProjection.cs`, `TrayIconService.cs` (полностью), `UpdateChannel.cs`, `PortableUpdate.cs`, `ApplicationUpdateResumeStore.cs`, `SubscriptionScheduler.cs`, `UpdateCleanup.cs`, `WindowManager.cs`, `PhysicalNetworkMonitor.Dispose`, `App.xaml.cs` (OnStartup/OnExit/обработчик ApplicationUpdatePrepared).

## Находки

### CONC-3a | P2 | Reentrant ExitAsync теряет shutdown-proof автообновления → откат + непреднамеренный перезапуск

**Цитаты:**
- `MainWindow.xaml.cs:1165` — `if (exiting) return;`
- `MainViewModel.cs:1202` — `{ applicationUpdateShutdownCompleted = handoff.RecordSuccessfulShutdown; Busy = false; return exit(); }, ct);`
- `App.xaml.cs:142` — `if (windowManager.CurrentWindow is MainWindow updateWindow) await updateWindow.ExitAsync();`
- `ApplicationUpdateHandoff.cs:46` — `finally { activeJob = null; }`
- `MainViewModel.cs:1835` — `Interlocked.Exchange(ref applicationUpdateShutdownCompleted, null)?.Invoke();`
- `PortableUpdate.cs:140` — `if (exitCode.HasValue && exitCode != 0 || !File.Exists(ShutdownProof(job)) ||`

**Условия возникновения (окно гонки и кто выигрывает).** Автообновление готово → `ready()` (`AutomaticApplicationUpdate.cs:44` `queued = true; ready(prepared);`) → обработчик `App.xaml.cs:133` ставит `Dispatcher.BeginInvoke(..., Background)`. Параллельно пользователь уже вышел: X-кнопка (`MainWindow.xaml.cs:1161` `_ = ExitAsync();`), трей («Полностью выйти», `App.xaml.cs:192`), EXIT-IPC (`App.xaml.cs:230`) — ExitAsync #1 выставил `exiting=true` (:1165) и дренажится в `StopForExitAsync` (секунды: logPump, settingsGate, `StopForShutdownAsync`). Гонка: dequeue обработчика против старта ExitAsync #1. Если обработчик dequeued **во время дренажа ExitAsync #1** (диспетчер паузится на всех await'ах StopForExitAsync — гарантированно), то его `exit()` → `ExitAsync` → `if (exiting) return;` → **completed task** → вся цепочка `await exit()` → `finally { activeJob = null; }` (Handoff:46) → `finally { applicationUpdateShutdownCompleted = null; Busy = false; }` (MainViewModel:1204) выполняется **синхронно в одном dispatcher-callback, безyield** — и `Interlocked.Exchange` на :1835 всегда получает null. Проигрывает обновление — детерминированно внутри окна.

**Что сломается.** Proof-файл `shutdown-<token>.ok` не записывается → хелпер: `RequireSuccessfulShutdown` бросает IOException (PortableUpdate.cs:140-142) → `DurableUpdate.Recover` → `restartSafe=true` → **хелпер перезапускает NetCat.exe со старой версией сразу после того, как пользователь нажал «выйти»**; обновление молча откатывается ( ticket resume при этом не отменён — handoff завершился «успешно»). Логи: «Обновление отменено: IOException» в `metadata/last-update.txt`.

**Как опровергнуть.** Сценарий: подготовить автообновление, в момент `ApplicationUpdatePrepared` вызвать ExitAsync (трей/X) — проверить существование `<stage>\shutdown-<token>.ok` и `last-update.txt`. Опровергается, если proof существует или ExitAsync реентрантен (возвращает task первого вызова — тогда :1835 исполнится при непустом `activeJob` и потеря исчезнет).

### CONC-3b | P3 | `Busy = false` в колбэке выхода переоткрывает RunAsync на время дренажа StopForExitAsync

**Цитаты:**
- `MainViewModel.cs:1202` — `{ applicationUpdateShutdownCompleted = handoff.RecordSuccessfulShutdown; Busy = false; return exit(); }, ct);`
- `MainViewModel.cs:1086` — `if (Busy) return; Busy = true; WorkCancellation.Dispose(); WorkCancellation = new();`
- `MainWindow.xaml.cs:1170` — `try { for (int i = 0; i < 100 && (VM.Busy||VM.TestsBusy); i++) await Task.Delay(100); await VM.StopForExitAsync(); }`

**Условия возникновения.** После :1202 `Busy=false`, но ExitAsync #1 ещё дренажится (`StopForExitAsync` — awaits). Диспетчер паузится → клик команды через `RunAsync` (Apply/Save/импорт) проходит guard `if (Busy) return` → новая операция стартует **уже с новым, неотменённым `WorkCancellation`** (отмена :1167 уже позади). Кто выигрывает окно: клик пользователя против завершения дренажа — может выиграть и тот, и другой.

**Что сломается.** Операция исполняется параллельно с `StopForExitAsync` и может пережить `VM.Dispose()` (MainWindow.xaml.cs:1174): `RuntimeCoordinator` уже Disposed (:1814) → ObjectDisposedException внутри работы → RunAsync гасит её в `catch` и пишет Status; `SaveAsync` может записать settings после `FlushDesiredState`/`SaveAsync` дренажа (:1826, :1829). Ограниченный сбой: шум в Status/журнале, возможная гонка записи settings. (Частично пересечение с CONC-2: окно существует и при обычном выходе из idle, но апдейт-путь гарантированно его открывает сбросом Busy.)

**Как опровергнуть.** Логировать старт `RunAsync` после `exiting=true`; если все команды за дренажем реально гасятся токенами/гейтами без исключений — находка отпадает.

### CONC-3c | P3 | Снимок `Telegram.Running` устаревает между handoff и resume-тикетом; tray-переключение — fire-and-forget мимо Busy

**Цитаты:**
- `MainViewModel.cs:1200` — `await handoff.RunAsync(jobPath, BuildIdentity.Version, Telegram.Running,`
- `ApplicationUpdateHandoff.cs:32` — `var token = resumeStore.Create(job.Root, PortableUpdate.ResumeIdentity(job), sourceVersion, job.Version, telegramEnabled);`
- `App.xaml.cs:205` — `new("Telegram · WS proxy", vm.TelegramRunning, vm.Idle, () => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None))`
- `App.xaml.cs:163` — `if (updateResume?.TelegramEnabled == true)`

**Условия возникновения.** `Telegram.Running` читается в :1200 **до** `inspect`/`persistIntent`/`launch` (disk-IO + pipe-хендшейк, секунды). Tray-пункт Telegram — единственный, который не идёт через `RunAsync`/Busy-гейт (`SetTelegramEnabledAsync` :1176-1187 без проверки Busy); `IsEnabled` у MenuItem вычисляется один раз при построении меню (`TrayIconService.cs:181`), т.е. меню, открытое до `Busy=true`, остаётся кликабельным во время handoff. Гонка: tray-клик против снимка :1200 — может выиграть клик.

**Что сломается.** Тикет resume фиксирует устаревший `TelegramEnabled` → после обновления `App.xaml.cs:163-175` перезапускает Telegram вопреки последнему намерению пользователя (включает выключенный или не включает включённый). Dodatkowo `_ = vm.SetTelegramEnabledAsync(...)` — unobserved task: ошибка переключения молчит.

**Как опровергнуть.** Переключить Telegram через трей во время handoff и сверить поле тикета (`update-resume/*.dpapi`) с фактическим `Telegram.Running` на момент выхода; если окно < одного dispatcher-шага и клик не может попасть внутрь — сузить до P3-замечания.

### CONC-3d | P3 | Планировщик продвигает `NextModuleCheck` до await — пропуск/провал проверки стоит 6 часов

**Цитаты:**
- `ApplicationMaintenanceScheduler.cs:58-61` — `if ((settings().CheckModuleUpdates || settings().AutoUpdateNetCat) && now() >= NextModuleCheck)` / `{` / `NextModuleCheck = now().AddHours(6);` / `await checkUpdates(lifetime.Token);`
- `MainViewModel.cs:1127` — `if(CheckingUpdates) return; CheckingUpdates=true; UpdateStatus="Проверяю обновления компонентов…";`

**Условия возникновения.** (а) Пользователь запустил ручную проверку (`CheckModule_Click`, `MainWindow.xaml.cs:668`) ровно в момент 6-часового рубежа → фоновый `checkUpdates` — no-op из-за `CheckingUpdates`, но слот уже продвинут на 6 ч. (б) `checkUpdates` бросает (офлайн/GitHub) → `failed(ex)` (:66), слот не откатывается. Выигрывает: таймер против ручной проверки — whoever先到.

**Что сломается.** Автопроверка модулей/автообновление NetCat задерживаются на 6 часов после одного пропуска — асинхронность «проверка раз в 6 ч» деградирует до «раз в 6 ч после каждого неудачного стечения». Для сравнения: `AutomaticApplicationUpdate` ретраит失败 через 5 минут (`AutomaticApplicationUpdate.cs:47`).

**Как опровергнуть.** Довести проверку до ошибки и убедиться, что следующий фон — через 6 ч (лог `BACKGROUND_MAINTENANCE`/`SUBSCRIPTION`-аналог); если где-то есть сброс `NextModuleCheck` — опровергается (поле `{ get; private set; }`, пишется только в :31 и :60).

### CONC-3e | P3 | Отмена `SelectedUpdateInstaller` теряет `applicationJob` и осиротачивает подготовленный stage

**Цитаты:**
- `SelectedUpdateInstaller.cs:21` — `ct.ThrowIfCancellationRequested();`
- `SelectedUpdateInstaller.cs:32` — `ct.ThrowIfCancellationRequested();`
- `MainWindow.xaml.cs:745` — `if (launch != null && !VM.WorkCancellation.IsCancellationRequested)`
- `UpdateCleanup.cs:35` — `if(activeStages?.Contains(stage)==true || Directory.GetLastWriteTimeUtc(stage)>(utcNow ?? DateTime.UtcNow).AddDays(-7)) continue;`

**Условия возникновения.** `ct` = `WorkCancellation.Token` работы `InstallModule_Click`; клик «Отмена» (`Cancel_Click` → `CancelCurrentOperation`) во время prepare-цикла или install-цикла → OCE с :21/:32 прерывает `RunAsync` → `launch` остаётся null; даже если `applicationJob` уже присвоен (:24), gate :745 отбрасывает запуск. Кто выигрывает: отмена против прогресса установщика.

**Что сломается.** Подготовленный netcat-stage (до 1 ГБ в `%ProgramData%\NetCat\updates\<guid>`) и подготовленные, но не установленные модули остаются; `PortableUpdate.PrepareAsync` удаляет stage только при своём собственном сбое/отмене (PortableUpdate.cs:92-93). Уборка — только `UpdateCleanup.RetainRecent` на следующем старте и лишь для stage старше 7 дней (:35). Ограниченный сбой: диск + потерянная работа догрузки.

**Как опровергнуть.** Отменить во время prepare и проверить: каталог stage существует, `launch`-запуска не было; после 7 дней + рестарт stage удалён.

## Проверено, находок нет (якоря)

- **TrayIconService retry-таймер** (`TrayIconService.cs:25-27, :47-48, :109-131, :194-208`): `RegisterIcon` всегда на UI-потоке (`source.Dispatcher.VerifyAccess()` :112), таймер остановлен перед каждым перезапуском и в `Dispose`; `TaskbarCreated` сбрасывает `retryIndex`; exhausted-ветка обрабатывается `availabilityChanged` → `ShowForTrayRecovery` (`App.xaml.cs:208-217`). Реентранси тика нет (DispatcherTimer синхронен, обработчик сам себе Stop/Start).
- **UpdateChannel pipe+PID/токен** (`UpdateChannel.cs:12-15, :28-49`): дедлайн 15 с покрывает connect/write/read; «осиротевший» хелпер самоограничивается своим дедлайном и EOF от.disposed-pipe; аутентификация client-PID/server-PID + elevation-токен — без общих мутабельных состояний.
- **UiProjection.Post/PostCoalesced** (`UiProjection.cs:18-45`): `latest`/`scheduled` под `gate`, batch-drain атомарен; drop при `HasShutdownStarted` (:23) ограницен двумя ключами («tor», «runtime» — `MainViewModel.cs:808, :1051`) и происходит только на выходе. `MaximumQueueMilliseconds` без lock — только метрика.
- **logPump/subscriptionPump** (`MainViewModel.cs:264-337, :896-901`): оба завершаются штатно по `maintenanceLifetime` (OCE-catch :336; `SubscriptionScheduler.cs:87`), `StopForExitAsync` их awaited (:1824).
- **Таймер 1 с MainWindow** (`MainWindow.xaml.cs:23, :46, :1075-1079`): синхронный, только UI-поток; остановлен в `ExitAsync` :1167 и `CloseTestWindow` :1181; работа в скрытом окне — осознанная (assert в `CaptureScreensAsync` :1192). `PollRuntimeState` (:1074-1083) — неатомарный снимок кортежа, но лаг самолечится следующим тиком (≤1 с).
- **ApplicationMaintenanceScheduler busy/disposed** (:18-19, :41-46, :76-84): все мутации `busy`/`pending`/`disposed` — на UI-потоке (таймер + синхронный контекст); `lifetime.Dispose()` через ContinueWith после завершения `pending` — happens-before через Task. Истинных data races нет; гонки — только порядка (CONC-3a/3d).
- **AutomaticApplicationUpdate** (`AutomaticApplicationUpdate.cs:27-51`): `busy`/`queued`/`prepared` — только UI-поток (вызывается из scheduler-tick и dispatcher-обработчика); `queued`consumится всегда ( either `LaunchFailed`, либо exit); повторный `ready()` блокирован.
- **ApplicationUpdateResumeStore** (`ApplicationUpdateResumeStore.cs:62-108`): static `ConcurrentDictionary`-claims + атомарный rename — защита от двойного консюма корректна; `Cancel` идемпотентен по сути (File.Delete).

## Не прочитано (назначено пакетом, но за рамки)

- `MainWindow.xaml.cs`: строки 111-679, 755-1049, 1240-1265 (остальные Click-обработчики, RunJournalActionAsync, журнал-шейл).
- `MainViewModel.cs`: ~2036 строк, прочитано ~28-127, 240-368, 800-949, 995-1024, 1060-1254, 1800-1879; не прочитаны середины (CommitDraftAsync :1450+, RefreshSubscriptionAsync, pending-пайплайны, UserRequested* :123+).
- `App.xaml.cs`: строки 1-29 (шапка OnStartup, CLI-ветки до :30).
- Файлы смежных пакетов, тронутые только как якоря: `RuntimeCoordinator`, `ModuleUpdater`/`SignedComponentUpdates` (UPD-1/SEC-2), `UiResponsivenessMonitor`, `JournalActionFeedback`, `ModuleProgressFill` (UPD-3), smoke-классы — не читались; `PhysicalNetworkMonitor.cs` — только :1-60 и :90-103.
- Тесты, probe-проекты, `docs/`, `artifacts/` — не назначены этому пакету.