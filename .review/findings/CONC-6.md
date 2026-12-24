<!-- пакет CONC-6 · rev-concurrency · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт CONC-6 — probe-проекты (конкурентная линза)

Прочитаны целиком: `ComponentAcceptance\Program.cs` (73 стр.), `RealAppAcceptance\Program.cs` (1044 стр.), `RecoveryProbe\Program.cs` (79), `TrustProbe\Program.cs` (94), `VmAcceptance\Program.cs` (647), `ZapretParity\Program.cs` (69). Для подтверждения семантики хелперов фрагментарно прочитаны: `ProcessHost.cs:20-99,160-244`, `RouterService.cs:793-825` (WaitPortAsync), `NetworkOwner.cs:185-221` (ExitExistingAsync — внутренний дедлайн 5 с, ошибки глотает), `TorControlClient.cs:15-88`, `PortableUpdate.cs:54-103` (PrepareAsync), `ModuleUpdater.Progress.cs:20-40` (сигнатура InstallPreparedAsync), grep по `TorTransportCache.cs` (Save атомарен: tmp+Move), `ZapretService.cs`, `Candidate21AllocatorTests.cs`, grep по `scripts/`.

## Находки

### CONC-6a | P2 | tests\NetCat.RealAppAcceptance\Program.cs:685-687

```csharp
                try { await NetworkOwner.ExitExistingAsync(); await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(35)); }
                catch { if (!app.HasExited) { app.Kill(); await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); } }
                app.Dispose();
```

**Условия.** NetCat-приложение не выходит за 35 с после EXIT-IPC (например, завис на teardown TUN/драйвера в нагруженной VM) → срабатывает catch → Kill → второй `WaitAsync(10s)` тоже исткает (процесс-зомби,media-пауза) → `TimeoutException` выбрасывается **внутри catch, не перехватываясь**. finally-блок не обёрнут в защищающий try.

**Что сломается.** Исключение убегает из всего finally: пропускаются `app.Dispose()` (687), восстановление settings-директории (708-735 — settingsRoot остаётся перемещённым в `evidence\tested-settings`, бэкап пользователя не возвращается), постусловия (690-763) и запись `result-private.json` (773), консольный JSON (786). То есть при самом «интересном» сценарии (зависшее приложение) прог глотает не только отчёт, но и состояние VM, и исключение уходит из `Main` через `GetResult()` (36). Кто выигрывает окно: зависший NetCat против двух последовательных таймаутов — таймауты истекают по порядку, второй пробивает finally. Соседний паттерн в session-1 finally (169-171) мягче: там catch без внутреннего await, но `s1App.Kill()` без ожидания выхода прикрывается лишь эвристикой `await Task.Delay(1000)` (172).

**Как опровергнуть.** Если NetCat на всех прогонах выходил за 35 с либо убивался за 10 с — ветка не срабатывала; проверить: существуют ли в evidence-каталогах прогонов `failure-private.txt`/`result-private.json` для случаев, где NetCat зависал (логи VM).

### CONC-6b | P2 | tests\NetCat.ZapretParity\Program.cs:20, 67-68

```csharp
using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(4));var ct=deadline.Token;
```
```csharp
File.WriteAllText(Path.Combine(root,"parity.json"),JsonSerializer.Serialize(comparison,new JsonSerializerOptions{WriteIndented=true}));
File.WriteAllLines(Path.Combine(root,"probe-diagnostics.log"),logs);
```

**Условия.** Один 4-минутный дедлайн поделён между всеми фазами: `WaitPortAsync` sing-box (22), baseline-проба (24), manual-фаза с `Task.Delay(1500)` и пробой (47), остановкой хоста (48), ожиданием исчезновения winws (50-51), managed `ApplyAsync`+проба (55-57). Плюс весь Körper без try/finally: любое исключение посередине (OCE дедлайна, `Single()` — см. CONC-6i, `GetProcessById` — CONC-6j, IOException «Physical path changed» из `Probe`, 28/30) убегает до строк 67-68.

**Что сломается.** `parity.json` и `probe-diagnostics.log` не пишутся вовсе — вся ценная диагностика фаз теряется, остаётся только непустой exit code. Using-ы (21, 38, 53) процессы не течют (job kill-on-close), но данные — да. Кто выигрывает окно: часы (4 минуты против трёх полных наборов проб с 8-секундными HTTP-таймаутами) либо любое серединное исключение.

**Как опровергнуть.** Если все фазы детерминированно укладываются в 4 минуты и не бросают — не проявляется. Оценка вероятности неполная: число URI в `ZapretProbes.Defaults` и internals `RunAsync` не читались, поэтому фактический бюджет фаз не сведён.

### CONC-6c | P3 | tests\NetCat.RealAppAcceptance\Program.cs:830-834 (+170-172)

```csharp
                var pid = LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, port));
                if (pid <= 0) continue;
                using var process = Process.GetProcessById(pid);
                if (Parent(process) != owner.Id || !string.Equals(process.MainModule!.FileName, Path.Combine(Path.GetDirectoryName(exe)!, "modules", "tor", "tor.exe"), StringComparison.OrdinalIgnoreCase) || process.StartTime < owner.StartTime)
                    throw new IOException("Tor process ownership did not match actual EXE.");
```

**Условия (гонка probe против дочернего процесса).** Сценарий auto-warm: session-1 убит по Kill-пути (170), единственный барьер против ещё живого старого tor — `s1App.Dispose(); await Task.Delay(1000)` (171-172). Дальше session-2: `WaitForOwnedTorAsync(app, ct)` (313) сканирует ВСЕ каталоги `runtime/tor/run-*` (824). Если старый tor ещё не ужат job-kill'ом старого NetCat, его control-port ещё существует, `Owner(port)>0`, `Parent(старый tor)=s1App.Id ≠ app.Id` → **throw, а не continue/retry**. Кто выигрывает окно: медленный reap старого tor против скана session-2. Окно частично прикрывается baseline-`HttpsAsync` на строке 216 (секунды), поэтому вероятность мала, но достижима в нагруженной VM. Тот же цикл: `process.MainModule!` — NRE, если tor вышел между `GetProcessById` и чтением образа (окно микроскопическое, но `!` маскирует null в NullReferenceException вместо осмысленной ошибки). Показательно, что retry-путь в `WaitForReadyWithStageTransitionsAsync:874` тот же `WaitForOwnedTorAsync` обрабатывает как транзиентный — а прямой вызов на 313 нет.

**Что сломается.** Весь прогон → FunctionalFail с «Tor process ownership did not match» вместо ожидания нового tor; для flaky-приёмки это ложный вердикт.

**Как опровергнуть.** Если TorService при штатной остановке удаляет control-port, а Kill-путь всегда успевает ужать tor за <1-2 с (internals TorService не читались) — гонка недостижима. Проверить: были ли в истории прогонов failures с этим IOException и пустым Tor-сегментом.

### CONC-6d | P3 | tests\NetCat.RealAppAcceptance\Program.cs:165, 524, 652

```csharp
                    s1Ready.Control.Dispose();
```
```csharp
                ready.Control.Dispose();
```

**Условия.** `TorControlClient.ConnectAsync` открывается только на success-путях: dispose стоит после всех проверок (165 — внутри try session-1; 524 — после UI-сверок; 652 — в blocked-ветке). Если между получением `ready` (314) и dispose бросит (например, `HttpsAsync` на 326, `ProjectAsync` 328, таймауты UI) — control-соединение не освобождается.

**Что сломается / что течёт.** Утекает TCP-соединение control-порта tor и аутентифицированная control-сессия на стороне tor; становится заметно только при выходе процесса (сокет закроется автоматически). Влияние минимально, пока probe не переиспользуется надолго — он и не переиспользуется, поэтому P3.

**Как опровергнуть.** Если все исключения в окне 314→524/652 невозможны по построению проверок (не так: там сеть и UI-опросы) — не течёт. Достаточно навесить finalizer-лог или считать открытые сокеты tor на момент big-catch.

### CONC-6e | P3 | tests\NetCat.RecoveryProbe\Program.cs:40-42

```csharp
    using var child = Process.Start(start)!;
    var details = await child.StandardOutput.ReadToEndAsync();
    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25));
```

**Условия.** Дедлайн 25 с стоит ПОСЛЕ неограниченного `ReadToEndAsync`: EOF на stdout наступает только при выходе потомка (`--self-recovery`), а если `DurableUpdate.Recover(installed)` (12) где-то заблокируется (файловая блокировка, ожидание внешнего помощника) — потомок не выйдет, EOF не будет, `ReadToEndAsync` висит вечно, и 25-секундный бюджет никогда не применяется. Кто выигрывает: потомок — probe ждёт бессрочно.

**Что сломается.** Весь прогон зависает без exit code и без JSON-доказательства (66-68); скрипт-обёртка с `-Wait` повиснет. Заодно: если бы таймаут сработал на `WaitForExitAsync`, потомок всё ещё держал бы `root\installed\NetCat.exe` (копия себя), и `Directory.Delete(root, true)` в finally (71) бросил бы IOException, подменив исходное исключение.

**Как опровергнуть.** Если `Recover` гарантированно недолго (только файловые операции + fast-fail «внешний помощник» через IOException, 13) — потомок всегда быстро выходит и ReadToEndAsync возвращается на EOF; тогда дедлайн просто декоративен.

### CONC-6f | P3 | tests\NetCat.VmAcceptance\Program.cs:578

```csharp
        try {if(method.Invoke(instance,input) is Task task)await task.WaitAsync(TimeSpan.FromSeconds(90));}
```

**Условия.** `WaitAsync(TimeSpan)` без CancellationTokenSource: по истечении 90 с harness получает TimeoutException (579) и **бросает задачу на произвол судьбы** — она продолжает выполняться, пока следующий тест уже стартовал. Асинхронные тесты в списке есть (проверено: `Candidate22Tests.cs:148,205`, `Candidate24Tests.cs:217`, `Candidate25Tests.cs:21,185,216,245,273,305,383,421`), так что ветка достижима. Кто выигрывает окно: таймер (harness идёт дальше), брошенная задача — нет.

**Что сломается.** Два теста физически пересекаются по времени в harness, спроектированном последовательным: брошенный тест может держать порты/файлы/`SettingsStore`-корень, которые нужны следующему; его eventual fault становится unobserved (тихо); в `native-results.json` queda `TimeoutException`, хотя тест может позже завершиться успешно — доказательство расходится с реальностью.

**Как опровергнуть.** Если все перечисленные тесты детерминированно <90 с (быстрые native-проверки) — ветка никогда не срабатывает, и тогда 90 с — мёртвый бюджет. Тела Candidate22/24/25 не читались — точная оценка невозможна.

### CONC-6g | P3 | tests\NetCat.VmAcceptance\Program.cs:440, 466, 481, 509

```csharp
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
```
```csharp
    await router.ApplyAsync(s, cts.Token);
```
```csharp
    await router.SetVpnAsync(s, false, cts.Token, physical: capturedPhysical);
```

**Условия.** Один 30-секундный токен на три последовательные операции (`SetVpnAsync` → `ApplyAsync` → `SetVpnAsync(false)`) внутри `--test-continuity`, без catch. `SetVpnAsync` внутри ждёт несколько портов через `WaitPortAsync` (до ~10 с на порт, RouterService.cs:795-816), так что бюджет теоретически съедается первой операцией; тогда `ApplyAsync` получает уже отменённый токен и бросает OCE на первой проверке.

**Что сломается.** OCE убегает до записи `main-vpn-continuity.json` (509) — verdict continuity теряется, хотя `using var router` (439) корректно убьёт sing-box/xray. Кто выигрывает: часы против холодного старта ядра.

**Как опровергнуть.** Если SetVpnAsync+ApplyAsync стабильно укладываются в секунды (тёплые модули, локальные порты) — не проявляется; интервалы internals `SetVpnAsync`/`ApplyAsync` не измерялись.

### CONC-6h | P3 | tests\NetCat.VmAcceptance\Program.cs:55, 71

```csharp
        if(File.Exists(backup)) throw new InvalidOperationException("Restore previous autostart scenario first");
```
```csharp
        File.Delete(backup);return 0;
```

**Условия.** Файл `autostart-private.json` одновременно является и снимком состояния, и «блокировкой» между запусками prepare/restore. Крах (или исключение в restore-ветке между 64 и 71: `tasks.Write`, `SaveAsync`, запись evidence) оставляет backup нетронутым.

**Что сломается.** Следующий `--autostart-prepare` детерминированно бросает «Restore previous autostart scenario first» — цепочка скрипта встаёт до ручного вмешательства. Кто выигрывает окно: крах между записью backup (60) и его удалением (71). Состояние между запусками — ровно этот класс.

**Как опровергнуть.** Если restore в скриптах-обёртках (`Run-Candidate25-Autostart.ps1:56`) вызывается безусловно после prepare и сам не бросает — блокировка снимается всегда; но сам restore содержит несколько await-точек с potential throw.

### CONC-6i | P3 | tests\NetCat.ZapretParity\Program.cs:45-46

```csharp
    for(int i=0;i<100&&Process.GetProcessesByName("winws").Length==0;i++)await Task.Delay(100,ct);
    using var winws=Process.GetProcessesByName("winws").Single();manualCommand=ProcessIdentity.CommandFingerprint(winws);
```

**Условия.** Цикл ждёт появления winws максимум 10 с, но по истечении цикла (и между итерациями `GetProcessesByName`) вызывается `Single()`: (а) winws так и не появился → `InvalidOperationException("Sequence contains no elements")`; (б) winws успел крашнуться между последней проверкой цикла и Single → то же; (в) два winws (гипотетически) → "more than one element". Все три — неаккуратное исключение вместо диагностики «winws не стартовал». Кто выигрывает окно: крах/отсутствие winws против harness-потока.

**Что сломается.** Прогон падает с неинформативным сообщением, `parity.json` не пишется (см. CONC-6b).

**Как опровергнуть.** Если BAT-стратегия детерминированно поднимает ровно один winws за <10 с и он не падает до probe — не проявляется.

### CONC-6j | P3 | tests\NetCat.ZapretParity\Program.cs:56

```csharp
    using var child=Process.GetProcessById(zapret.ProcessId);managedCommand=ProcessIdentity.CommandFingerprint(child);
```

**Условия.** Гонка probe против дочернего процесса: между возвратом `zapret.ApplyAsync` (55) и `GetProcessById` managed winws может крашнуться (или PID переиспользован) → `ArgumentException`. Дополнительно `ZapretService.ProcessId => process.Id` (ZapretService.cs:320) — NRE, если `process` не инициализирован (ветки с `ProcessId: 0` видны на ZapretService.cs:351, 707 — но они, вероятно, до/после ApplyAsync, не подтверждено).

**Что сломается.** Исключение убегает до `parity.json` (CONC-6b); `using(var zapret=...)` (53) сервис корректно диспоунит, процессы не течут — теряется только evidence. Кто выигрывает: краш winws в окне между ApplyAsync и GetProcessById.

**Как опровергнуть.** Если ApplyAsync возвращает только при живом удерживаемом процессе и окно до GetProcessById микроскопическо — не проявляется; поведение winws под managed-стратегией во время probe не наблюдавалось.

### CONC-6k | P3 | tests\NetCat.ComponentAcceptance\Program.cs:26 (+ отсутствие ExitCode)

```csharp
    catch(Exception e){results.Add(new{Name=name,Passed=false,ErrorClass=e.GetType().Name});}
```

**Условия.** `Run` глотает все исключения трёх тестов в `result.json`; в файле нет ни `Environment.ExitCode`, ни возврата из top-level statements (последняя строка 73 — запись result.json). Невалидные аргументы/битая подпись (9-20) дают ненулевой exit code, упавшие ТЕСТЫ — нулевой.

**Что сломается.** Потребитель, сверяющий только exit code, примет полностью провальный прогон за успешный. Поток заметен с первого failed-теста. Grep по scripts/ вызовов ComponentAcceptance не нашёл (проект не в sln, запускается вручную) — поэтому P3, а не P2.

**Как опровергнуть.** Если ручной регламент чтения result.json (поля `Passed`) — exit code никого не обманывает; проверить по процедуре запуска/README проекта (не читался).

### CONC-6l | P3 | tests\NetCat.ComponentAcceptance\Program.cs:48-51

```csharp
    await updater.InstallPreparedAsync(release,new(),default,async ct=>
    {
        using var lease=ModuleIntegrity.Acquire("sing-box",Path.Combine(bin,"sing-box"));
        var result=await ProcessHost.RunAsync(Path.Combine(bin,"sing-box","sing-box.exe"),["version"],ct);Require(result.Code==0);health++;
```

**Условия.** Токен `default` (никогда не отменяется) прокинут в `InstallPreparedAsync` (сигнатура подтверждена: `ModuleUpdater.Progress.cs:25-26` — третий параметр ct, четвёртый — health-колбэк, получающий этот же ct), а внутри health — `ProcessHost.RunAsync` без собственного таймаута (`ProcessHost.cs:232`: `WaitForExitAsync(ct)`). В отличие от пяти других probe, у ComponentAcceptance нет ни одного CTS.

**Что сломается.** Если `sing-box.exe version` зависнет (поломка бинарника — ровно то, что приёмка и должна ловить), вся приёмка виснет вечно вместо fail. Заметно только при зависшем потомке; в нормальном сценарии не проявляется.

**Как опровергнуть.** Если внутри `InstallPreparedCoreAsync` есть собственные таймауты/обёртки (internals не читались) или sing-box version гарантированно one-shot — не зависнет.

## Где находок нет

**TrustProbe** — чисто: accept-loop (78-81) с `stop.Cancel(); await serving` (90) корректен, OCE глотается внутри serving, 3-секундный токен (83-89) на практике observes-ится `PortableUpdate.PrepareAsync` по всем сетевым await'ам (`PortableUpdate.cs:69,74,77,79-82`), `using`-ы покрывают TcpListener/CTS/updater/lease, `finally` (94) чистит root. Единственная оговорка — если PrepareAsync когда-нибудь заблокируется на同步ном участке без ct, дедлайн станет декоративным (как в CONC-6e), но сегодня это не так.

Попутно подтверждено (не находки): `TorTransportCache.Save` атомарен (tmp+Move, `TorTransportCache.cs:53-55`) — гонки чтения кэша в RealAppAcceptance:152-162 нет; `NetworkOwner.ExitExistingAsync` глотает OCE/IO/UA и имеет внутренний дедлайн 5 с (`NetworkOwner.cs:193-205`) — в finally RealAppAcceptance он не бросает; `ProcessHost.RunAsync` при отмене/исключении зовёт `StopAsync` (`ProcessHost.cs:237`), job kill-on-close (0x2000, `ProcessHost.cs:76`) прикрывает внуков.

## Не прочитано

- **Назначено (CONC-6), прочитано полностью:** все 6 Program.cs — да.
- **Назначено косвенно, прочитано фрагментарно:** `ProcessHost.cs` (20-99, 160-244 из ~250), `RouterService.cs` (793-825), `NetworkOwner.cs` (185-221), `TorControlClient.cs` (15-88), `PortableUpdate.cs` (54-103), `ModuleUpdater.Progress.cs` (20-40), `TorTransportCache.cs`/`ZapretService.cs` (только grep-строки), `Candidate21AllocatorTests.cs` (1-40).
- **Не прочитано, но влияло бы на оценку:** internals `InstallPreparedCoreAsync` (для CONC-6l), internals `RouterService.SetVpnAsync/ApplyAsync` и число URI в `ZapretProbes.Defaults` (для CONC-6b/6g), поведение TorService по удалению control-port при остановке (для CONC-6c), тела Candidate22/24/25Tests (для CONC-6f), csproj и README probe-проектов, скрипты-обёртки (зона ERR-11/UPD-4 — взят только grep), `NetCat.LifetimeProbe` (пакет CONC-2b, слепой), `VerificationModel.cs` (ветки `--evaluate`/`--validate-evidence` VmAcceptance осмотрены только по Program.cs).