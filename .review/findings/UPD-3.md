<!-- пакет UPD-3 · rev-updates · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт UPD-3 — UI: поток обновления (жизненный цикл глазами пользователя)

Файлы пакета прочитаны целиком: `AutomaticApplicationUpdate.cs` (52), `ApplicationUpdateHandoff.cs` (48), `SelectedUpdateInstaller.cs` (38), `ModuleProgressFill.cs` (33). Для цепочки прочитаны также: `ApplicationUpdateResumeStore.cs`, `ApplicationMaintenanceScheduler.cs`, `UpdateChannel.cs`, `PortableUpdate.cs`, `RecoveryChannel.cs`, `UpdateProgress.cs`, `UpdateCleanup.cs`, `ModuleUpdater.Progress.cs`, `SignedComponentUpdates.cs`, релевантные фрагменты `MainViewModel.cs`, `MainWindow.xaml.cs`, `App.xaml.cs`, `Theme.xaml`, `MainWindow.xaml` (grep).

**Открытый вопрос MAP закрыт**: `--update-resume-job=` создаётся `PortableUpdate.RestartArguments` (`PortableUpdate.cs:145-153` — оба аргумента: `TokenArgument + token` и `JobArgument + ResumeIdentity(job)`), потребляется `ConsumeArguments` (`ApplicationUpdateResumeStore.cs:54-60`, требование ровно одного каждого — `:58-59`), сверка JobIdentity — `:89`. Противоречия нет.

**ModuleProgressFill — находок нет**: `Changed` (`ModuleProgressFill.cs:18-24`) читает `old` до сброса анимации (непрерывность сохранена), клампит неконечные значения (`:20`), прыжок вниз без анимации корректен (`:22`), `OnRender` рисует только `[0,100]` (`:30`). Проверено — чисто.

---

## Находки

### UPD-3a | P2 | MainViewModel.cs:1978 + UpdateProgress.cs:10

```
public bool UpdateActive=>update!=null&&update.Phase is not (UpdateProgressPhase.Completed or UpdateProgressPhase.Failed or UpdateProgressPhase.Cancelled);
```
```
public bool Active => Phase is not (UpdateProgressPhase.Completed or UpdateProgressPhase.Failed or UpdateProgressPhase.Cancelled or UpdateProgressPhase.Prepared);
```

**Условия возникновения.** Фаза `Prepared` — терминальная для сессии прогресса: `PortableUpdate.PrepareAsync` заканчивает ей (`PortableUpdate.cs:89` — `reporting.Stage(UpdateProgressPhase.Prepared, 85);`), как и `InstallAsync(prepareOnly:true)` (`ModuleUpdater.Progress.cs:19`). `UpdateProgress.Active` исключает `Prepared`, а `ModuleRow.UpdateActive` — нет. Сценарии «prepared, но не запущен»: (1) handler отложил запуск — `App.xaml.cs:137` (`if (!vm.CanAutomaticallyUpdate) { vm.AutomaticUpdateLaunchFailed(); return; }`), причина держится (выключен `AutoUpdateNetCat`, netcat закреплён, `CanSelectUpdate=false`) → tick возвращается на `AutomaticApplicationUpdate.cs:31` и **больше никогда не доходит до ready**; (2) запуск постоянно падает (`LaunchApplicationUpdateAsync` → `ApplicationUpdateHandoff.cs:29-44`) → retry каждые 5 мин вечно (`AutomaticApplicationUpdate.cs:47,51`); (3) ручная отмена в `MainWindow.xaml.cs:745` (`if (launch != null && !VM.WorkCancellation.IsCancellationRequested)`) — prepared-джоб осиротел, строка осталась.

**Что сломается.** Строка навсегда «активна»: `CanCleanupResources=false` (`MainViewModel.cs:346`) → кнопка «Очистить временные ресурсы» disabled (`MainWindow.xaml:297` — `IsEnabled="{Binding CanCleanupResources}"`), а guard бросает `"Дождитесь завершения обновления. Его staging и rollback не очищаются."` (`MainViewModel.cs:349`), хотя ничего не идёт. Картбейдж навсегда «Проверено · готово к установке» (`UpdateProgress.cs:14`), прогресс-бар виден (`ShowProgress`, `MainViewModel.cs:1977`). Снимается только рестартом приложения или более новым релизом того же ключа (версионный guard `MainViewModel.cs:1987`).

**Как опровергнуть.** Показать, что prepared-фаза сбрасывается при отмене/закреплении (нет — `moduleProgress` не чистится нигде, только перезаписывается в `MainViewModel.cs:993`), либо что `UpdateActive` потребляется где-то ещё, где Prepared-активность оправдана (единственные потребители — `:346`, `:349`). Контраргумент «активность защищает stage от очистки» виден (`UpdateCleanup.RetainRecent` — 7 дней, `UpdateCleanup.cs:35`), но тогда защита должна быть scoped на очистку, а не в вечном UI-состоянии.

---

### UPD-3b | P2 | PortableUpdate.cs:317-321 (нет читателя)

```
            await TryWriteUpdateStatusAsync(
                Path.Combine(meta, "last-update.txt"),
                "Обновление отменено: " +
                error.GetType().Name + ": " +
                error.Message);
```

**Условия возникновения.** Helper принял задание («ready» — `UpdateChannel.cs:48,80`), приложение штатно завершилось, но применение упало или `RequireSuccessfulShutdown` не прошёл (`PortableUpdate.cs:293-322`) ⇒ результат пишется **только** в `metadata/last-update.txt`. Grep `last-update` по src — единственные места: запись `PortableUpdate.cs:287` и `:318`; читателя в UI нет. Хелпер — отдельный процесс без `MainViewModel`/logPump (`App.xaml.cs:45-50` → ранний выход в `ReceiveAndApplyAsync`), в `diagnostic.log` ничего не попадает.

**Что сломается.** Пользователь не видит ни отмену, ни успех. Статус-обещание `"Перезапускаю NetCat для установки проверенного обновления; подключения восстановятся автоматически…"` (`MainViewModel.cs:1198`) умирает вместе со старым процессом; новый процесс стартует со значением по умолчанию `"Проверка обновлений ещё не выполнялась"` (`MainViewModel.cs:613`). При отмене helper перезапускает **старую** версию с resume-аргументами (`PortableUpdate.cs:329-356`, `:145-153`) — окно открывается, Telegram поднимается, выглядит как обычный успех; версия на карточках — старая, без объяснения.

**Как опровергнуть.** Найти чтение `last-update.txt` в UI (не найдено) либо пост-рестартовое уведомление о результате обновления (не найдено: `startupMessages` покрывают только `DurableUpdate`/`RecoverInterruptedInstalls` — `App.xaml.cs:83-90`).

---

### UPD-3c | P2 | MainWindow.xaml.cs:1165 + MainViewModel.cs:1202,1835

```
    public async Task ExitAsync()
    {
        if (exiting) return;
```
```
                { applicationUpdateShutdownCompleted = handoff.RecordSuccessfulShutdown; Busy = false; return exit(); }, ct);
```
```
        Interlocked.Exchange(ref applicationUpdateShutdownCompleted, null)?.Invoke();
```

**Условия возникновения.** Гонка (территория CONC-3, но исход — жизненный цикл): пользователь закрывает окно (`WindowClosing` → `_ = ExitAsync()`, `MainWindow.xaml.cs:1161`), трей-«Выход» (`App.xaml.cs:188-198`) или EXIT-IPC (`App.xaml.cs:228-232`) запускает `ExitAsync#1`, который зависает на awaits внутри `StopForExitAsync` (`MainViewModel.cs:1824-1832`). В это время dispatcher обрабатывает отложенный `ApplicationUpdatePrepared`-continuation (`App.xaml.cs:133`, `DispatcherPriority.Background`) → handoff → `launch` (pipe, до 15 с — `UpdateChannel.cs:39-48`) → exit-лямбда ставит делегат и вызывает `ExitAsync#2` → `if (exiting) return;` — **ноль работы**. Далее синхронно (completed-task continuation): `finally { activeJob = null; }` (`ApplicationUpdateHandoff.cs:46`) и `finally { applicationUpdateShutdownCompleted = null; Busy = false; }` (`MainViewModel.cs:1204`). Установление→сброс делегата — один синхронный dispatcher-блок, поэтому `ExitAsync#1` на строке `:1835` застает **null** в любом переплетении ⇒ `RecordSuccessfulShutdown` (`ApplicationUpdateHandoff.cs:23-24`) не вызывается ⇒ proof-файл `shutdown-<token>.ok` (`PortableUpdate.cs:123-135`) не создан.

**Что сломается.** Helper: `RequireSuccessfulShutdown(job, 0)` — proof отсутствует → `throw new IOException("Подключения NetCat не удалось безопасно остановиться. Обновление отменено.")` (`PortableUpdate.cs:140-142`) ⇒ **хорошее prepared-обновление отменяется**, `DurableUpdate.Recover` + перезапуск старой версии (`PortableUpdate.cs:300-305,329-356`). Пользователь, который просто закрыл окно, видит reopen со старой версией и нигде не видит причину (см. UPD-3b).

**Как опровергнуть.** Показать переплетение, где `:1835` исполняется при непустом делегате (невозможно: блок set→null синхронен, а `ExitAsync#2` при `exiting==true` завершается без awaits) — либо что proof пишется по другому пути при re-entry (не найдено).

---

### UPD-3d | P2 | MainWindow.xaml.cs:716 vs MainViewModel.cs:879-880

```
                    return await PortableUpdate.PrepareAsync(release, AppContext.BaseDirectory, VM.State.PinnedModules, token,
```
```
            (release, ct) => PortableUpdate.PrepareAsync(release, AppContext.BaseDirectory,
                State.PinnedModules.Concat(ModuleUpdater.Keys.Where(key => key != "netcat")).ToHashSet(StringComparer.OrdinalIgnoreCase), ct,
```

**Условия возникновения.** Ручной путь «Обновить выбранные» с netcat в выборке: `job.Pinned = State.PinnedModules` (`PortableUpdate.cs:86` — `pinned.ToArray()`). Автопуть для того же ключа "netcat" присоединяет к пинам **все** ключи кроме netcat. Helper применяет `Plan(manifest, installed, job.Pinned)` (`PortableUpdate.cs:267-271`; `Plan` — `:53`: все компоненты пакета новее установленных и не закреплённые).

**Что сломается.** Если пользователь снял галку с, скажем, xray (а netcat оставил), хелпер **всё равно** обновит xray до версии из пакета: выбор не соблюдается. Статус `"Установлено компонентов: {result.InstalledModules}"` (`MainWindow.xaml.cs:737`) недосчитывает — после рестарта на карточке несанкционированный модуль с новой версией и записью в journal отката. Альтернативное чтение («пакет — связное целое, докатка остального намеренна») не снимает асимметрию: два call-site одного ключа пишут разный `job.Pinned`, а UI-текст обещает «Выберите компоненты и нажмите «Обновить выбранные»» (`MainViewModel.cs:620`).

**Как опровергнуть.** Показать, что `Plan`/`ApplyFiles` ограничивается компонентами фазы 2 (нет — `Plan` берёт весь манифест), или что ручной путь фильтрует `selected` в `job.Pinned` (нет — передаётся `VM.State.PinnedModules` как есть).

---

### UPD-3e | P3 | MainViewModel.cs:1142-1147 + 2033-2034

```
        Modules.Clear();
        foreach (var check in checks)
        {
            var row = CreateModuleRow(check);
            if (moduleProgress.TryGetValue(check.Key, out var progress)) row.ApplyProgress(progress);
            Modules.Add(row);
        }
```
```
        Selected =
            CanSelectUpdate;
```

**Условия возникновения.** `ApplyModuleChecks` вызывается на каждой проверке: фоновой каждые 6 часов (`ApplicationMaintenanceScheduler.cs:58-61` — `NextModuleCheck = now().AddHours(6); await checkUpdates(lifetime.Token);`), ручной кнопкой (`MainWindow.xaml.cs:668`) и после установки (`MainWindow.xaml.cs:732`). Старые строки выбрасываются, новые конструируются с `Selected = CanSelectUpdate` (true для всех доступных).

**Что сломается.** Выбор пользователя (снятые галки) теряется при каждой проверке; следующий «Обновить выбранные» (`MainWindow.xaml.cs:709` — `VM.Modules.Where(m => m.Selected && m.CanSelectUpdate)`) ставит всё доступное, а не выбранное. Ограниченный, видимый сбой.

**Как опровергнуть.** Показать перенос `Selected` старой строки в новую (нет — `CreateModuleRow` не смотрит на прежнюю строку, `MainViewModel.cs:1110-1124`).

---

### UPD-3f | P3 | RecoveryChannel.cs:27-28, 66

```
        var job = new UpdateJob(root, "", Environment.ProcessId, Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks,
            hash, [], RecoveryOnly: true);
```
```
        using var restarted = Process.Start(new ProcessStartInfo(executable) { UseShellExecute = false })
```

**Условия возникновения.** Падение посреди фазы Applying: при следующем старте срабатывает recovery-ветка (`App.xaml.cs:74-81`), job строится с пустым `ResumeToken`, рестарт — без `ArgumentList` ⇒ ни `--update-resume=`, ни `--update-resume-job=` в командной строке нового процесса. Потребление resume ключится только на аргументах (`App.xaml.cs:96`).

**Что сломается.** Тикет в `update-resume/` (созданный `ApplicationUpdateHandoff.cs:32`, TTL 30 мин — `ApplicationUpdateResumeStore.cs:91`) не потребляется: Telegram, работавший до падения, не поднимается (`App.xaml.cs:163-175`), принудительный reconcile — только по настройке (`:159`). Просроченные тикеты убираются некому: `Consume` вызывается лишь при наличии токена-аргумента, свипа у папки `update-resume/` нет (`UpdateCleanup.RetainRecent` работает только по корню `updates/` — `UpdateCleanup.cs:31-32`).

**Как опровергнуть.** Показать, что recovery-рестарт читает папку `update-resume/` сам (нет), или что тикет потребляется по другому пути (нет).

---

### UPD-3g | P3 | MainWindow.xaml.cs:68 + ApplicationUpdateHandoff.cs:36-39

```
    private void Cancel_Click(object sender, RoutedEventArgs e) => VM.CancelCurrentOperation();
```
```
            ct.ThrowIfCancellationRequested();
            // Launch returns only after the authenticated helper has accepted the verified package.
            await launch(jobPath, token);
            await exit();
```

**Условия возникновения.** Во время handoff `Busy=true` (`MainViewModel.cs:1195`) ⇒ «Отменить операцию» enabled (`MainViewModel.cs:742` — `CanCancelOperation => Busy || CanCancelOpenVpn`). Клик → `WorkCancellation.Cancel()` (`MainViewModel.cs:141`). Но: авто-путь передаёт `CancellationToken.None` (`App.xaml.cs:150`) — отмена невидна вообще; ручной путь — ct читается только до `launch` (`ApplicationUpdateHandoff.cs:31,36`), а `launch` (pipe, до 15 с — `UpdateChannel.cs:39`) и `exit()` ct не имеют.

**Что сломается.** Отмена во время самой долгой фазы (handshake/выход) ничего не отменяет: приложение всё равно перезапускается под обновление. Кнопка обещает отмену, которой не происходит — скрытая рассинхронизация UI/фактического состояния.

**Как опровергнуть.** Показать, что отмена после `:36` что-то прерывает (нет — `launch`/`exit` ct не потребляют; `ExitAsync` сам cancelling'ит `WorkCancellation` на `:1167`).

---

## Сводка по темам пакета (что проверено и чисто)

- **UpdateChannel-хендшейк (pipe+PID/токен)**: клиент PID сверяется с запущенным хелпером (`UpdateChannel.cs:44-45`), хост — с PID/StartTime отправителя и elevation (`:58-61`), hash-сверка exe (`:36,63`), дедлайн 15 с на всё (`:39`), отказ хелпера виден пользователю (`UpdateChannel.cs:48` → статус в `App.xaml.cs:155` / `MainWindow.xaml.cs:748`). Чисто.
- **Resume-тикет**: один-use через атомарный rename-claim (`ApplicationUpdateResumeStore.cs:77-83`), in-process дедупликация (`:62,67`), валидация root/identity/версии/TTL/сдвига часов (`:88-91`), accept обеих версий source/target (`:90`), отмена при сбое launch/exit (`ApplicationUpdateHandoff.cs:41-45`). `InvalidDataException` — наследник `IOException`, покрыт catch в `App.xaml.cs:102`. Чисто (кроме UPD-3f).
- **Двойной запуск автообновления**: `queued` блокирует повторный tick после ready (`AutomaticApplicationUpdate.cs:29,44`), сбрасывается только `LaunchFailed()` (`:51`), который вызывается на обеих ветках отказа handler'а (`App.xaml.cs:137,154`). `preparedRelease != candidate` — value-equality record (`ModuleUpdater.cs:37`), netcat-релиз стабилен между проверками (`ModuleUpdater.cs:385-395` — без manifest-полей). Двойного prepare нет.
- **Busy/CheckingUpdates-guard'ы**: guard `LaunchApplicationUpdateAsync` (`MainViewModel.cs:1192-1194`) ⊂ условий `CanAutomaticallyUpdate` (`:46-50`) → в авто-пути throw недостижим; `vm.Busy=false` в catch (`App.xaml.cs:154`) избыточен, но безвреден (finally `:1204` уже сбрасывает).
- **Progress-конвейер**: `Operation` — глобальный монотонный счётчик (`UpdateProgress.cs:39-40`), дедуп по (Operation, Sequence) в `ReportUpdateProgress` (`MainViewModel.cs:991-992`) и `ApplyProgress` (`:1988-1989`) корректен; терминальные фазы гарантированы (`ModuleUpdater.Progress.cs:21-22,36-37`); `UiProjection.Post` без коалесценции — порядок сохраняется (`UiProjection.cs:18-26`).
- Пересечение с CONC-3: UPD-3c — race-условная, исход сформулирован как состояние (потеря proof), не как гонка.

## Не прочитано

- **Файлы пакета UPD-3** — прочитаны все 4 полностью.
- **MainViewModel.cs** (~2036 строк): не прочитаны ~105-136, 154-336, 380-596, 626-860, 940-960, 1019-1075, 1270-1810 (в т.ч. тело `RollbackModuleAsync` от 1269, `RefreshCore`, гейты/CommitDraft).
- **MainWindow.xaml.cs** (1265): не прочитаны 64-382, 790-1075, 1210-1265; **MainWindow.xaml** — только grep; **Theme.xaml** — 50-79; **App.xaml.cs** — 1-53.
- **ModuleUpdater.cs**: 150-255 (InstallCoreAsync и пр.), 330-960 (CheckAsync-хвост, `PreparedRelease`, `InstallPreparedCoreAsync`); **UpdateJournal.cs/DurableUpdate, VersionedModuleUpdates, ComponentInstallJournal, UpdatePeer, ReleaseTrust, PublisherTrust, TorUpdates, ZapretUpdatePreflight, PackageLimits, ProxyHttpClientPool, PublisherCertificateTrust, StagedExecutableTrustPolicy** — семантика известна из coverage/MAP (пакет UPD-1), самостоятельно не перечитывались.
- **RuntimeCoordinator.RunResourceMaintenanceAsync** (:225-234) — только сигнатуры; **tests/NetCat.Tests** (207 файлов) — не читались; **ApplicationUpdateHandoff-тесты/фикстуры** — не искались.
- По правилу: `artifacts/`, `configs.txt`, `docs/`, скрипты — не читались.