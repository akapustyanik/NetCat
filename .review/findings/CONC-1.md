<!-- пакет CONC-1 · rev-concurrency · 2026-12-11 · completed · дословно из отчёта субагента -->

CONC-1a | P2 | ProcessHost.cs:190-193 (связь: :158, :85, :175, :196, :89)

```
            if(readers!=null)
            {
                try { await readers.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch(TimeoutException readersTimeout) { ReportObserverError(readersTimeout); }
```

- **Условия/окно гонки.** `StopAsync` читает поле `readers` (:190) **вне** `lock(sync)` и не снимает его в первом lock-блоке (:169-176); `stopping` (:175) — один bool, сбрасываемый первым завершившимся Stop (:196), а не счётчик. Если процесс P уже exited, `wasRunning=false` (:173) → `stopping` не ставится → параллельный `Start` того же хоста проходит guard `if (Running || stopping) throw` (:85) и переназначает `readers` (:158). Пары одновременно идущих StopAsync доказуемы: делегат менеджера ресурсов вызывает `owner.StopAsync()` в обход замка сервиса (ProcessHost.cs:36 `stop=includeActive&&owner.Running?owner.StopAsync():Task.CompletedTask;` ← NetCatResourceManager.cs:79 ← MainViewModel.cs:372), тогда как штатные остановки идут под замками/гейтами — и делегат их не держит: worker TorService (TorService.cs:562 `try{await process.StopAsync()...` в finally эпохи, хост per-epoch :276), OpenVpnSidecar.DeactivateAsync (OpenVpnSidecar.cs:287; fire-and-forget `_ = DeactivateLostOpenVpnAsync()` из события Exited — RouterService.cs:211, вне reconcileGate), TelegramService.StopAsync (TelegramService.cs:70 — у сервиса вообще нет гейта). Деструктивный вариант требует ещё и Start того же хоста между Stop#1 и чтением :190 — единственный безгейтовый Start: TelegramService.StartAsync (TelegramService.cs:51 `process.Start(...)`, check-then-act `if (Running) return;` :31).
- **Кто выигрывает.** Start (поток B) выигрывает у continuations Stop#1, приостановленного на `WaitForExitAsync` (:181): к моменту, когда Stop#1 доходит до :190, `readers` уже новый.
- **Что сломается.** Stop#1 ждёт readers *нового* поколения: для живущего процесса (telegram/winws) — полные 10 с таймаута + ложный `ObserverError` (:192-193) на пути очистки ресурсов/shutdown. Второй поток того же корня: readers, пережившие таймаут StopAsync (:192-193), продолжают `output.Enqueue` (:121) в очередь, которую новый Start очистил (:89 `output.Clear()`), и зовут `Line`-подписчиков строками старого процесса — в `LastOutput` и логи попадает смешанное поколение.
- **Как опровергнуть.** Показать, что на одном хосте Start и параллельный Stop в проде не пересекаются: для core/xray/tor/zapret все Start и Stop под reconcileGate, а `RunResourceMaintenanceAsync` ждёт тот же гейт (RuntimeCoordinator.cs:228) — пересечение невозможно; тогда остаётся только безвредный двойной wait. Для Telegram-хоста пересечение зависит от семантики `Busy` в MainViewModel (не прочитано).

CONC-1b | P3 | ProcessHost.cs:100-111 (связь: :196)

```
                        lock (sync)
                        {
                            if (stopping || disposed || generation != currentGeneration) break;
                        }
                        try { handler(pid, exitCode); } catch (Exception error) { ReportObserverError(error); }
```

- **Условия/окно гонки.** Check-then-act: проверка `generation != currentGeneration` под lock (:109), вызов `handler` — после освобождения lock (:111). Окно — между :110 и :111 (на каждом хендлере цикла). Если `Start` успевает взять sync в этом окне (инкремент generation :86, новый процесс :115), подписчики старого поколения вызываются уже после старта нового.
- **Кто выигрывает.** Thread-pool-диспетч `Process.Exited` (OwnedProcess.cs:65-66) против потока Start/reconcile — порядок не гарантирован.
- **Что сломается.** (а) Устаревший Exited-хендлер перезаписывает состояние нового процесса: ZapretService.Exited (ZapretService.cs:79-94) ставит `ObservedState.IsRunning=false` после того, как StartInternal уже опубликовал `IsRunning:true` (:406-415) → `EnsureRunningAsync` (ZapretService.cs:678-680) не делает ранний выход → лишний перезапуск winws. (б) Не-детерминизм плановой остановки: Exited-диспетч, выполнившийся при `stopping==true`, подавляется (:100), а выполнившийся после finally (:196 `stopping=false`) — срабатывает; одинаковая остановка по-разному уведомляет подписчиков (RuntimeCoordinator.cs:137, :142 → RequestReconcile).
- **Как опровергнуть.** Показать, что между :110 и :111 Start не влезает (например, что Exited-диспетч всегда завершается до следующего Start под гейтом) — но StopAsync за dispatch не ждёт, а Telegram/OpenVpnSidecar-пути вне гейта.

CONC-1c | P3 | ProcessHost.cs:115-116

```
            try { started=OwnedProcess.Start(job,executable,args,directory,environment,OnProcessExited); process=started.Process; resources.SetGeneration(currentGeneration,process.Id,process.StartTime.ToUniversalTime()); }
            catch { moduleLease?.Dispose(); moduleLease=null; throw; }
```

- **Условия.** Исключение после успешного `OwnedProcess.Start` (CreateProcess уже прошёл, процесс в job): бросает `resources.SetGeneration` или `process.StartTime`. Catch (:116) чистит только `moduleLease`.
- **Что сломается/что утекает.** `process` остаётся присвоенным (:115), readers не запущены (:158), `started.Output/Error` (дублированные handle'ы pipe'ей, OwnedProcess.cs:68, :83-87) не освобождаются — утечка handle до финализатора FileStream; потомок с нечитаемым stdout встаёт на записи при заполнении pipe (~4 КБ) — заметно, если NextStart получает «Процесс уже запущен или останавливается» (:85) и хост выживает только через StopAsync.
- **Как опровергнуть.** Показать не-бросаемость `SetGeneration`/`StartTime` (ambitious-тверд: оба на практике почти не бросают) — ветка мертва.

CONC-1d | P3 | ProcessHost.cs:232-235

```
            await host.process!.WaitForExitAsync(ct); var code=host.process.ExitCode;
            // One-shot commands must not retain detached descendants holding the output pipes.
            if(!TerminateJobObject(host.job,1)) throw new System.ComponentModel.Win32Exception();
            await host.readers.WaitAsync(ct); return(code,text.ToString());
```

- **Условия/окно гонки.** Одноshot-процесс завершился; параллельно `CleanupAsync` (MainViewModel.cs:372) → делегат (ProcessHost.cs:36-37) → `ReleaseIdleResourcesAsync` (:40-52): `job.Dispose()` (:48), `process=null` (:49). Окно — от возврата `WaitForExitAsync` до чтения :232/:234.
- **Кто выигрывает.** Поток очистки, если `ReleaseIdleResourcesAsync` успел до :232-234.
- **Что сломается.** Успешная команда возвращает исключение вызывающему: NRE на `host.process.ExitCode` (:232, поле обнулено) либо Win32Exception на `TerminateJobObject` закрытого handle (:234); catch (:237) → StopAsync (no-op) → rethrow. Пострадают валидаторы (`ModuleUpdater.cs:611, 740`, `SignedComponentUpdates.cs:102`) — сбой установки/проверки из-за гонки, а не из-за команды.
- **Как опровергнуть.** Почти все вызовы RunAsync под reconcileGate/Busy, которые очистка исключает (`CanCleanupResources=>!Busy...` MainViewModel.cs:346; `RunResourceMaintenanceAsync` ждёт гейт :228) — тогда пересечение недостижимо; исключение — startup-путь App.xaml.cs:109 (`OpenVpnService.RecoverAsync` → PhysicalNetwork.cs:200 → RunAsync, вне reconcileGate).

CONC-1e | P3 | ProcessHost.cs:247-273 (связь: :181-182)

```
        if(procToWait != null)
        {
            try { procToWait.WaitForExit(1000); } catch { }
            try { procToWait.Dispose(); } catch { }
        }
```

- **Условия.** `Dispose` при идущем StopAsync того же хоста: доказуемая пара — TorService.Dispose (:581-594, `owned?.Dispose()` :589 под stateGate), пока worker эпохи находится в `await process.StopAsync()` (TorService.cs:562) или до неё. Dispose берёт `procToWait=process` (:262) — тот самый `Process`, который StopAsync ждёт на `current.WaitForExitAsync()` (:181), catch которого ловит только TimeoutException (:182).
- **Кто выигрывает.** Поток Dispose — обгоняет continuations StopAsync.
- **Что сломается.** (а) `Process.Dispose` под pending-ожиданием: если рантайм бросает ObjectDisposedException на disposed Process — он просочится из StopAsync (не TimeoutException); если нет — исход всё равно гонки двух потоков. (б) `readers` не дренируются Dispose'ом → `Line`/`ResourcePressureDetected` (:117-125) могут сработать после Dispose — подписчики получают строки «мёртвого» хоста (ограниченно: job-kill закрывает pipe'ы). (в) `WaitForExit(1000)` (:270) блокирует вызывающий поток до 1 с на хост — TorService.Dispose добавляет сюда `drain.Wait(5s)` (:593); на UI-пути shutdown это фриз до ~6 с.
- **Как опровергнуть.** Показать, что `Process.WaitForExitAsync` терпит disposed handle (завершается без исключения) и job-kill укладывает в 1 с — остаются (б)/(в).

CONC-1f | P3 | RuntimeTrustReceipt.cs:32, 63

```
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
```
```
            File.Move(temporary, path, true);
```

- **Условия.** Read держит открытый handle с `FileShare.Read` (без Delete-share) на receipt; Write заменяет цель `File.Move(..., true)` — на Windows это требует удаления/пометки цели и даёт sharing violation, пока читатель не закрыт. Писатели — ModuleUpdater (`ModuleUpdater.cs:658, 695, 909`), читатели — любой `Acquire`→Read при старте процесса.
- **Кто выигрывает.** Читатель — его handle блокирует Move.
- **Что сломается.** IOException: либо не обновился receipt (следующий Acquire видит старый состав), либо не стартовал процесс (Acquire упал). Проявляется только при пересечении обновления модуля и старта процесса на том же receipt.
- **Как опровергнуть.** Поток обновления последователен под reconcileGate (stop router → Write → restore Start) — если ни один Start/Acquire не убегает из-под гейта, одного файла Write и Read не пересекаются.

CONC-1g | P3 | ProcessHost.cs:82-90

```
            moduleLease=trustPolicy==null?ModuleIntegrity.AcquireForExecutable(executable):trustPolicy.AcquireExecutable(executable);
```

- **Условия.** Любой `Start`: весь `lock(sync)` (:82) включает полный hash бандла и ACL-защиту. `AcquireForExecutable` (ModuleIntegrity.cs:33-45) → для zapret `ReviewedRuntimeTrust.Acquire` — SHA256 **всех** файлов бандла, включая .lua (ReviewedRuntimeTrust.cs:55-68) + `PrivateFiles.ProtectDirectory` на каждую директорию (:51); для sing-box/xray — `UserApprovedCoreTrust.Acquire` — хэш всех non-control файлов (UserApprovedCoreTrust.cs:357-390); для pinned — ModuleIntegrity.cs:71-84.
- **Что сломается.** На время хэширования блокируются `Running`/`Id`/`TryGetExited` (:25-28), делегат очистки (`lock(owner.sync)` :36) и `Snapshot`→`IsActive` (NetCatResourceManager.cs:43, 46 — вызывается из MainViewModel.cs:353). Дедлока нет (проверено: вложенности gate→sync не существует — Snapshot копирует под gate и зовёт активы после освобождения, NetCatResourceManager.cs:42-43; `item.Cleanup` — вне gate, :79), только латентность: десятки-сотни МБ → десятые доли секунды и более на каждый рестарт, кэша нет.
- **Как опровергнуть.** Показать, что бандлы малы и хэш imperceptible, либо что вызывающие из UI-потока отсутствуют (Snapshot уходит в Task.Run — RuntimeCoordinator.cs:230; но `Running` читают и bindings).

**Контрактные замечания (не находки).** `Line`/`ResourcePressureDetected` могут срабатывать из **двух** reader-потоков одновременно (stdout+stderr, ProcessHost.cs:158, ProcessLine :117-125) — проверенные подписчики thread-safe: RoutingTraceCapture (lock, RoutingTraceCapture.cs:44), parser OpenVpnService (lock(candidateGate), OpenVpnService.cs:265), `output` — ConcurrentQueue (:20). `Exited` приходит из thread-pool (OwnedProcess.cs:65-66 `process.Exited += exited; process.EnableRaisingEvents=true;`). Освобождение handle'ей в OwnedProcess.complete (using/finally :21-25, :73-79); WinDivertDriverCleanup: мьютекс+AbandonedMutexException корректны (:36-42), все handle/service закрыты (using/finally :78-121, :157-159); Lease/Pair disposal идемпотентны (ReviewedRuntimeTrust.cs:83-86, UpstreamRuntimeTrust.cs:413-422, UserApprovedCoreTrust.cs:437-446); ProcessIdentity — buffer freeing в finally (:32).

**Не прочитано.**
- Остальные 16 файлов Engine (пакет SEC-2): AssemblyInfo, ComponentManifest, FrontProxyConfig, Geodata, GeodataCache, OpenVpnBundle, PackageStagingValidator, ProfileIdentity, ProfileImporter, ReviewedPackageHistory, SingBoxConfig, SubscriptionDocument, SubscriptionMerge, TorBundleTrust, ZapretArguments.
- Зависимости Acquire (только сигнатуры/вызовы): TorBundleTrust.Acquire, WindowsExecutableTrust.Acquire/IsElevated, ComponentTrust.Read/VerifyFiles, ReviewedPackageHistory.Inventories/Matches, PrivateFiles.ProtectDirectory, JsonSettings.Options.
- Точечно прочитаны (фрагменты, не сплошняком): TorService (95-164, 255-429, 538-597), ZapretService (55-139, 315-434, 585-714), OpenVpnService (252-281, 455-519), OpenVpnSidecar (215-299), TelegramService (25-81), RouterService (195-254, 440-479, 630-659), RuntimeCoordinator (210-254, 1505-1564), MainViewModel (340-389), App.xaml.cs:109 / MainWindow.xaml.cs:1070 — только grep. Сплошное: ModuleIntegrity.cs, NetCatResourceManager.cs, RoutingTraceCapture.cs, ProcessHostStopAsyncTests.cs, все 9 файлов пакета.
- Не выяснено: семантика `Busy`/сериализация journal-команд в MainViewModel (влияет на достижимость CONC-1a/1d); internals OpenVpnRouteJournal и EndpointCircuit.RecordNativeFailure; остальные 206 тест-файлов; кто ещё вызывает `TryCleanup` (известен App.xaml.cs:300 из MAP).