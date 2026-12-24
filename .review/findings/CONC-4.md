<!-- пакет CONC-4 · rev-concurrency · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-concurrency — пакет CONC-4 (Network-службы)

**Прочитано полностью:** coverage.md 12 файлов (OpenVpnSidecar, OpenVpnService, OpenVpnGenerationMonitor, OpenVpnRetryController, TorService, TorControlClient, TorControlSession, ManagedTorGateway, ZapretService, SubscriptionScheduler, TelegramService, RouterService) + 9 якорей (VpnHealthMonitorService, PhysicalNetworkMonitor, SystemTunnelHealth, GuardedVpnGateway, GuardedDirectGateway, CorporateDnsGuard, TcpListenerRecovery, PortStartup, SocketStartup) + контекст (VpnEndpointCircuit, LocalSocksAdmission, TcpRelay, OpenVpnGatewayLease, OpenVpnDestinationLeases, ProcessHost, NetCatResourceManager, FailoverPolicy, OpenVpnRouteJournal) + wiring-фрагменты MainViewModel/MainWindow/App/RuntimeCoordinator.

## Находки

### CONC-4a | P2 | OpenVpnService.cs:129-150, 191-194, 273, 294, 481; ProcessHost.cs:85; RouterService.cs:716, 738; RuntimeCoordinator.cs:1177

**Цитаты:**
- `OpenVpnService.cs:131` — `if (Running) { if (ActiveProfileId == profile.Id) return Link!; throw new InvalidOperationException("Сначала остановите текущий OpenVPN-профиль."); }`
- `OpenVpnService.cs:140` — `if (parser != null) await StopAsync().ConfigureAwait(false);`
- `OpenVpnService.cs:192` — `processLifetime?.Dispose(); processLifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);`
- `OpenVpnService.cs:194` — `monitor = new OpenVpnGenerationMonitor(profile.AllowPublicPushedRoutes,()=>Interlocked.Increment(ref controlRevision));`
- `OpenVpnService.cs:273` — `host.Line += parser; host.Exited += OnProcessExited;`
- `OpenVpnService.cs:481` — `if (parser != null) { host.Line -= parser; parser = null; }`
- `OpenVpnService.cs:403-407` — `public Task<OpenVpnLink> EnsureRunningAsync(...) { if (Running && ActiveProfileId == profile.Id) return Task.FromResult(Link!); return StartAsync(profile, dnsOverride, ct); }`
- `RouterService.cs:738` — `if (!OpenVpn.Running) { await OpenVpn.StartAsync(profile, settings.OpenVpnDns, token); temporaryOvpn = true; }`
- `ProcessHost.cs:85` — `if (Running || stopping) throw new InvalidOperationException("Процесс уже запущен или останавливается.");`

**Условия возникновения.** У `StartAsync`/`StartCoreAsync` нет стартового гейта (в отличие от `StopAsync`, который сериализован `stopGate` :471). Два независимых вызывающих могут войти одновременно: (1) reconcile-проход координатора — `OpenVpnRuntime.EnsureRunningAsync` (RuntimeCoordinator.cs:1177) под `reconcileGate`; (2) тест OpenVPN-профиля — `RouterService.cs:738` под `gate` маршрутизатора (:716-717). Это разные локи: тест OpenVPN-профиля во время поднятия OpenVPN координатором достижим (прогон в TestsBusy не блокирует фоновый reconcile).

**Окно гонки и кто выигрывает.** Окно — от проверки `if (Running)` (:131) до `host.Start` (:287). Выигрывает тот, кто первым дойдёт до `host.Start`; проигравший получает `InvalidOperationException` из ProcessHost.cs:85 (он **не** ретраится `PortStartup.RetryAsync` — тот повторяет только `PortCollisionException`/`AddressAlreadyInUse`, PortStartup.cs:154-155). Проигравший затем выполняет свой `catch { await StopAsync(); }` (:294): `StopAsync` отменяет `readyLink` (:483) — возможно, уже TCS победителя (:191 перезаписал поле) — и может остановить процесс победителя (:490); тогда у победителя падают `WaitPortAsync` (:288) или ожидание по отменённому TCS (:292) — и он тоже не ретраится.

**Что сломается.** (а) Тест профиля или старт OpenVPN может провалиться целиком, хотя processes-ресурсы свободны (лечится только следующим тиком reconcile — тест в UI останется с ошибкой). (б) Утечка делегата: каждый `StartCoreAsync` делает `host.Line += parser` (:273), а `StopAsync` снимает ровно один (:481) — после конкурентного цикла один `parser` остаётся подписан навсегда и держит в замыкании мёртвый `monitor` (у `OpenVpnGenerationMonitor` есть Timer и Dispose — OpenVpnGenerationMonitor.cs:12, 122 — но на пути замены :194 старый монитор никогда не диспозится). (в) Проигравший `catch` (:149) затирает `ActiveProfileId`/`cryptoScope`/секреты победителя: `catch { ActiveProfileId = null; activePolicy = null; cryptoScope?.Dispose(); ... }`.

**Как опровергнуть.** Показать, что тест OpenVPN-профиля и reconcile-старт никогда не пересекаются (напр., TestsBusy подавляет reconcile — в коде не нашёл), либо что все варианты интерливинга самовосстанавливаются в пределах одного вызова (контраргумент: ISE/IOException не ретраятся, :154-155).

---

### CONC-4b | P3 | TelegramService.cs:29-36, 51, 65-71; MainViewModel.cs:1180, 1234, 1250, 1832; App.xaml.cs:205; MainWindow.xaml.cs:1170-1174, 833-839

**Цитаты:**
- `TelegramService.cs:31` — `if (Running) return;`
- `TelegramService.cs:51` — `process.Start(Path.Combine(bin,"tg-runtime","NetCat.Telegram.exe"), ["-I","-B","-u",runner,config]);`
- `TelegramService.cs:67-71` — `public async Task StopAsync() { connection = null; try { await process.StopAsync(); } finally { ReleaseLaunchFiles(); PrivateFiles.DeleteSecrets(runtime,"telegram.json","telegram_runner.py"); } }`
- `App.xaml.cs:205` — `new("Telegram · WS proxy", vm.TelegramRunning, vm.Idle, () => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None))`
- `MainWindow.xaml.cs:1170` — `try { for (int i = 0; i < 100 && (VM.Busy||VM.TestsBusy); i++) await Task.Delay(100); await VM.StopForExitAsync(); }`

**Условия возникновения.** В самом сервисе нет ни гейта, ни revision — только check-then-act `if (Running)` (:31). Конкурентные вызовы достижимы: трей-меню зовёт `SetTelegramEnabledAsync` **без** гейта Busy и с `CancellationToken.None` (App.xaml.cs:205, fire-and-forget `_ =`), тогда как кнопки идут через `RunAsync` (MainWindow.xaml.cs:833-839), а `StopForExitAsync` вызывает `Telegram.StopAsync()` (MainViewModel.cs:1832) уже **после** истечения 10-секундного ожидания Busy (MainWindow.xaml.cs:1170) — т.е. при долгом апдейте модуля команда ещё жива.

**Окно гонки и кто выигрывает.** Окно — между `process.StopAsync()` в StopAsync (:70) и `process.Start` в StartAsync (:51). Если Stop успевает первым — StartAsync (уже прошедший :31) поднимает процесс **после** остановки. Если `process.Start` попадает в середину StopAsync — ProcessHost отдаёт `InvalidOperationException` (:85), StartAsync сворачивается через `catch { await StopAsync(); throw; }` (:65).

**Что сломается.** (а) Оsirотевший процесс: `tg-runtime` запущен и слушает порт, хотя «остановка» уже прошла; `Running`/`Ready` снова true — состояние противоречит нажатию Stop, порт занят до следующего Stop. (б) Гонка `launchFiles`: `ReleaseLaunchFiles()` в StopAsync (:71, :79) диспозит FileStream'ы, пока параллельный StartAsync пишет в них (:77) → `ObjectDisposedException` → ошибка всплывает пользователю из команды. Утекает сам процесс tg-runtime — заметно сразу по несовпадению состояния в UI/трее.

**Как опровергнуть.** Показать, что все вызовы StartAsync/StopAsync сериализованы одним гейтом (контраргумент: трей-путь App.xaml.cs:205 и shutdown-путь :1832 не проходят через Busy-gate).

---

### CONC-4c | P3 | OpenVpnSidecar.cs:268-280, 290-296, 304; RouterService.cs:211-212, 219-223, 932

**Цитаты:**
- `OpenVpnSidecar.cs:268-275` — `catch (OperationCanceledException) { if (link is { ProfileId: null } && stillCurrent?.Invoke() == false) { Invalidate(); } throw; }`
- `OpenVpnSidecar.cs:278` — `if (transitioned) { active = false; destination.Invalidate(); lease.SetBackend(null); await process.StopAsync().ConfigureAwait(false); applied = null; }`
- `OpenVpnSidecar.cs:295-296` — `if (disposed || revision != invalidation || stillCurrent?.Invoke() == false || !process.Running)` / `throw new OperationCanceledException("Поколение OpenVPN изменилось во время запуска шлюза.");`
- `OpenVpnSidecar.cs:304` — `public void Dispose() { disposed = true; Invalidate(); try{destination.Dispose();}finally{lease.Dispose();process.Dispose();} }`

**Условия возникновения.** (а) `Publish` бросает OCE при `revision != invalidation` (:295), а `Invalidate()` (:303) зовётся **без** sidecar-гейта из обработчика `OpenVpn.LinkChanged` (RouterService.cs:212) — из любого потока, в т.ч. в момент, когда ApplyAsync уже поднял процесс (:248). Ветвь `catch (OperationCanceledException)` (:268-275), в отличие от общего `catch` (:278), процесс **не останавливает**. (б) `Dispose` (:304) не берёт `gate` и может исполняться параллельно с незавершённым `ApplyAsync` (вызов — RouterService.Dispose :932) и с fire-and-forget `DeactivateLostOpenVpnAsync` (RouterService.cs:211 `_ = DeactivateLostOpenVpnAsync();`).

**Окно гонки и кто выигрывает.** Для (а): окно — между `process.Start` (:248) и `Publish` (:260); выигрывает поток события LinkChanged, успевший сделать `Invalidate()`. Для (б): окно — между `RouterService.Dispose` и завершением Apply/Deactivate; выигрывает Dispose (гейт не берёт).

**Что сломается.** (а) Сирота-процесс: sidecar работает с новым конфигом, но `applied=null`/`active=false`/`lease.SetBackend(null)` (:234) — порт удерживается, трафик не маршрутизируется, пока следующий Apply (:225 видит `applied != config`) или Deactivate его честно не пересоздаст/остановит. Утекает процесс sidecar + занятый им SOCKS-порт — заметно по задержке до следующего Apply и по `OPENVPN_SIDECAR state=rejecting` в логе. (б) `process.Dispose()` (:304) во время `process.StopAsync()` внутри Apply — спасаетсяguard'ами ProcessHost (:84, :171), т.е. деградирует в ODE/но-op, а не в падение.

**Как опровергнуть.** Для (а): показать, что `Invalidate()` из :212 не может исполниться между :248 и :260 (контраргумент: LinkChanged приходит из потока монитора OpenVpnService — revalidateDataPath, OpenVpnService.cs:203). Для (б): показать, что Router.Dispose всегда предварён дренажом reconcile-прохода (нормальный shutdown его делает — StopForShutdownAsync, RuntimeCoordinator.cs:1516-1531, но `Dispose()` координатора только `Cancel()` :1542 и не ждёт).

---

### CONC-4d | P3 | PhysicalNetworkMonitor.cs:12-17, 33-34, 50-76, 93-102; MainViewModel.cs:1808, 1814, 1817-1818

**Цитаты:**
- `PhysicalNetworkMonitor.cs:101` — `lifetime.Cancel();`
- `PhysicalNetworkMonitor.cs:13` — `private Task? loop;`
- `PhysicalNetworkMonitor.cs:33-34` — `InitialCapture = Task.Run(() => coordinator.CaptureInitialPhysicalNetworkAsync(lifetime.Token));` / `loop = Task.Run(RunAsync);`
- `MainViewModel.cs:1808` — `maintenanceLifetime.Cancel(); NetworkMonitor.Dispose();`
- `MainViewModel.cs:1814` — `RuntimeCoordinator?.Dispose();`

**Условия возникновения.** `Dispose` (:93-102) отписывает события, отменяет `lifetime`, но **не ждёт** `loop` и `InitialCapture` и не диспозит сам CTS и семафор `signal` (:11-12). MainViewModel.Dispose диспозит монитор (:1808), затем координатор (:1814), затем Zapret/Telegram/Router (:1817-1818) — всё синхронно, пока цикл монитора ещё жив.

**Окно гонки и кто выигрывает.** Цикл монитора может находиться внутри `ObserveAsync`→`coordinator.ReconcileAsync` (:48) или `ObserveTunnelOnceAsync`→`coordinator.ObserveTunnelAsync` (:83) в момент Cancel; выигрывает цикл (он продолжает до следующей точки Observации токена).

**Что сломается.** Цикл переживает Dispose на одну итерацию: делает probing полуразобранного рантайма (после :1817-1818) и может дёрнуть `coordinator.RequestReconcile` (:91) после `RuntimeCoordinator.Dispose`. Утекает CTS `lifetime` и семафор `signal` (мелко, финализатор). Заметно только при быстром shutdown: лишний вызов в логе (`NETWORK_OBSERVATION`) либо ODE-хвост, который перехватывается на :71-72 и не роняет процесс.

**Как опровергнуть.** Показать, что `signal.WaitAsync(TimeSpan.FromSeconds(1), ct)` (:61) и linked-токен ReconcileAsync (RuntimeCoordinator.cs:213) гарантируют выход из цикла до конца MainViewModel.Dispose — фактически это почти так, поэтому уровень P3, а не P2.

---

### CONC-4e | P3 | VpnHealthMonitorService.cs:33-35, 143-145, 166-179, 76, 275-283; MainViewModel.cs:705-706; MainWindow.xaml.cs:1122

**Цитаты:**
- `VpnHealthMonitorService.cs:33-35` — `public DelayResult? LastHealthResult { get; private set; }` / `public DelayResult? LastSystemHealthResult { get; private set; }` / `public FrontProxyCheck LastFrontProxyCheck { get; private set; } = FrontProxyCheck.Direct;`
- `VpnHealthMonitorService.cs:169` — `LastHealthResult = result;`
- `MainViewModel.cs:705-706` — `if (HealthMonitor.LastFrontProxyCheck.State != FrontProxyHealth.NotUsed)` / `healthDetails += " · " + HealthMonitor.LastFrontProxyCheck.Detail;`
- `VpnHealthMonitorService.cs:281` — `Stop();` (всё тело Dispose :275-283)

**Условия возникновения.** Свойства пишутся из фонового цикла `MonitorLoopAsync`/`ProbeOnceAsync` (:143-145, :166, :169, :172, :179 — поток `Task.Run` из Start :70) и читаются из UI-потока (MainViewModel.cs:705-706, MainWindow.xaml.cs:1122). Авто-свойства без volatile/lock — барьеров нет.

**Что сломается.** UI может показать устаревший `LastFrontProxyCheck`/`LastHealthResult` (отсутствие гарантии видимости — на x64 practically редко,но логически гонка достижима: запись :169 и чтение :705 не упорядочены). Второй след того же паттерна: `Dispose` (:275-283) вызывает `Stop()` (отмена), но **не ждёт** `loopTask`, тогда как `Start`.draining предыдущего цикла (:76 `if (previous != null) await previous...`) — асимметрия: после Dispose probe может дописать Last*-свойства и дёрнуть `PublishHealth` (:268-273) — обработчик в MainViewModel:868-875 защищён revision-проверкой и `projection.Post`, т.е. гасится корректно (проверено).

**Как опровергнуть.** Показать, что единственные UI-чтения happen-before завершения цикла (контраргумент: MainWindow читает :1122 из обработчика в любой момент, Drain не выполняется).

Сам lifecycle (lifecycleGate, ReferenceEquals :83, дренаж :76) признан корректным.

---

### CONC-4f | P3 | TorService.cs:581-594; RouterService.cs:932; MainViewModel.cs:1818

**Цитата:** `TorService.cs:593` — `if(drain!=null)try{drain.Wait(TimeSpan.FromSeconds(5));}catch{}`

**Условия возникновения.** `Dispose` синхронно блокирует вызывающий поток на `drain.Wait(5s)`. Вызывающий — UI-поток: MainViewModel.Dispose :1818 → Router.Dispose (RouterService.cs:932, массив `{..., OpenVpn, Tor}`) → Tor.Dispose. Воркер (RunAsync-цикл) в это время может быть в очистке поколения: graceful-стоп, `process.StopAsync()` (:562 — внутри Terminate + 10с ожидание + kill + 5с, ProcessHost.cs:165-197), probe 3с, `Directory.Delete(run,true)` (:569).

**Окно гонки и кто выигрывает.** Окно — вся очистка поколения после `lifetime.Cancel()` (:587). Если она длиннее 5с — выигрывает Dispose (вернётся раньше воркера).

**Что сломается.** (а) До 5 секунд freeze UI-потока на shutdown — заметно только при медленной очистке Tor. (б) Если воркер не уложился, `Dispose` возвращает управление при живом воркере: последние шаги (:563-569) исполняются после `resources?.Dispose()` (:590) и `gateway?.Dispose()` (:589) — ODE/gone-ресурсы перехватываются на :560 и в finally, т.е. деградация в лог, не в падение. Publish после Dispose защищён (`if(disposed)return;` :158 — проверено).

**Как опровергнуть.** Показать ограничитель сверху на время очистки поколения (< 5с в худшем случае) — не нашёлся: StopAsync один может стоить 15с.

---

### CONC-4g | P3 | CorporateDnsGuard.cs:25, 31, 51, 143

**Цитаты:**
- `CorporateDnsGuard.cs:25` — `public int ReturnPort = returnPort;`
- `CorporateDnsGuard.cs:31` — `{ lock(gate) { direct.ReturnPort=directPort;vpn.ReturnPort=vpnPort; } }`
- `CorporateDnsGuard.cs:51` — `direct.ReturnPort = ports.Direct; vpn.ReturnPort = ports.Vpn;`
- `CorporateDnsGuard.cs:143` — `using var upstream = SocketStartup.CreateLoopbackUdp(u => u.Connect(IPAddress.Loopback, endpoint.ReturnPort));`

**Условия возникновения.** Публичное **поле** (не volatile, не под `gate` при чтении): записи — под `gate` (:31, :51), чтение в `Resolve` (:143) — вне `gate` (замок берётся только на :146 для send). Параллельный `ReallocateReturnPorts`/`CommitReturnPorts` во время DNS-резолва достижим (реаллокация — путь RouterService/координатора, резолв — accept-цикл гарда).

**Окно гонки и кто выигрывает.** Окно — между чтением :143 и `lock(gate)` :146. Выигрывает реаллокатор: DNS-запрос уйдёт на старый (уже `retiredReturns` :50) return-порт.

**Что сломается.** Один UDP-запрос corporate-DNS может получить отказ/ошибку соединения с retired-портом вместо ответа — клиент увидит `Refused`/повтор. Ограниченный, самовосстанавливающийся сбой; заметно только в логе DNS в момент реаллокации портов.

**Как опровергнуть.** Показать, что CommitReturnPorts и Resolve никогда не пересекаются по потокам (контраргумент: Resolve выполняется в accept-цикле гарда, реаллокатор — из reconcile-прохода).

---

### CONC-4h | P3 | ZapretService.cs:62, 329, 589-597, 693, 720-728

**Цитаты:**
- `ZapretService.cs:62` — `private bool stopRequested, disposed, logsAttached;`
- `ZapretService.cs:589` — `if (!disposed && revision == Interlocked.Read(ref intent) && !stopRequested && !wasCanceled && s.ApplyBestZapret && best?.Passed == true)`
- `ZapretService.cs:725` — `disposed=true; Interlocked.Increment(ref intent); stopRequested=true;`
- `ZapretService.cs:727` — `process.Dispose(); DeleteOwnerRecord(); ReleaseLease(); ActiveStrategy=ActiveScenario="";`

**Условия возникновения.** `disposed`/`stopRequested` — голые bool без volatile; пишутся из UI-потока (Dispose :725 — MainViewModel.cs:1817) и из путей остановки (:693), читаются тестовым циклом (:589, :595). `Dispose` не берёт `gate` и не ждёт идущий тест.

**Окно гонки и кто выигрывает.** Окно — между проверкой `!disposed` (:589) и `StartInternal` (:591)/использованием `process`; выигрывает Dispose. Достижимо на shutdown, когда 10-секундное ожидание Busy (MainWindow.xaml.cs:1170) истекло, а тест Zapret ещё идёт.

**Что сломается.** Тестовый цикл с устаревшим (`false`) прочитанием `disposed` уходит в `StartInternal` → `ObjectDisposedException.ThrowIf(disposed,this)` (:329) — тест падает с ODE после только что успешно пройденных проб (результаты :592-605 теряются). Либо `process.Dispose()` (:727) во время использования process в тесте — гасится guard'ами ProcessHost (:84, :45). Ограниченный сбой одного тестового цикла.

**Как опровергнуть.** Показать, что Dispose всегда предварён дренажом gate (StopForShutdownAsync :1523 вызывает EnsureStoppedAsync, но не ждёт тестовый поток — он не под gate StopAsync… проверка: тест держит `gate` :448, StopAsync тоже его берёт :696, а Dispose — нет).

---

### CONC-4i | P3 | RouterService.cs:366-367, 391-392

**Цитаты:**
- `RouterService.cs:366-367` — `SessionRevision++;resources.SetGeneration(SessionRevision);` / `await gate.WaitAsync(ct);`
- `RouterService.cs:391-392` — `SessionRevision++;resources.SetGeneration(SessionRevision);` / `await gate.WaitAsync(ct); try { await ReconfigureInternal(s, ct, reason: reason); activeSettings=JsonSettings.Clone(s); } finally { gate.Release(); }`

**Условия возникновения.** В `SetVpnAsync` и `ApplyAsync` ревизия инкрементируется и генерация ресурсов двигается **до** взятия `gate` — т.е. до сериализации. Если два мутатора ставятся в очередь, оба bump'нут ревизию раньше, чем первый пройдёт ReconfigureInternal; `SetGeneration` получит ревизию, не соответствующую состоянию под гейтом.

**Окно гонки и кто выигрывает.** Окно — между :366 и :367. Выигрывает второй мутатор (его SetGeneration перепишет первый).

**Что сломается.** Логическая ошибка порядка: `resources.SetGeneration` (отмена in-flight cleanup в NetCatResourceManager) срабатывает на ревизию «вперёд состояния». Читатели ревизии (PhysicalNetworkMonitor.cs:86, CaptureTrafficStamp RouterService.cs:347, MainViewModel.cs:872) могут увидеть ревизию, чей ReconfigureInternal ещё не начался. **Латентно:** все найденные вызовы SetVpnAsync/ApplyAsync/RefreshPhysicalAsync идут из одного сериализованного reconcile-прохода, поэтому в текущем коде окно, вероятно, недостижимо.

**Как опровергнуть.** Найти второго конкурентного вызывающего (UI-команда мимо reconcileGate) — не нашёл; либо тест StaticMutation-покрытия, сериализующий все входы.

---

### CONC-4j | P3 | SubscriptionScheduler.cs:17, 39, 63, 70

**Цитата:** `SubscriptionScheduler.cs:17` — `public int GetFailureCount(Guid id) => failureCounts.GetValueOrDefault(id, 0);`

**Условия возникновения.** `failureCounts` пишется под `gate` в TickAsync (:54, :63, :70), а `GetFailureCount` читает словарь **без** гейта. Единственная найденная конкурентная пара — тик (фон, maintenanceLifetime) и потенциальный UI-вызов.

**Что сломается.** Ничего в текущем коде: у `GetFailureCount` **нет вызывающих** в src (grep: только определение; `RuntimeCoordinator.GetFailureCount` :112 — другой метод, под syncRoot). Латентная гонка: при добавлении UI-вызова — чтение Dictionary во время мутации под gate (логически: устаревший счётчик либо исключение внутренней реализации Dictionary при resize — в .NET это не порча памяти, а неопределённое значение).

**Как опровергнуть.** Удалить метод как мёртвый код либо показать вызывающего вне тикового потока.

---

### CONC-4k | P3 | TorControlSession.cs:108-128; TorService.cs:387

**Цитаты:**
- `TorControlSession.cs:114` — `acquired = gate.Wait(TimeSpan.FromSeconds(3));`
- `TorControlSession.cs:117` — `current?.Dispose();`

**Условия возникновения.** Если `gate.Wait(3s)` не успел (команда держит гейт дольше 3с), `current` (TcpClient) не диспозится, `disposed` остаётся `false`, а `gate.Dispose()` (:127) закрывает семафор — последующие попытки `gate.Wait` бросят ODE (перехват :120).

**Окно гонки и кто выигрывает.** Выигрывает команда-держатель гейта. **Достижимость низкая:** сессия создаётся per-generation внутри воркера и диспозится тем же потоком (`using var control=new TorControlSession(...)` — TorService.cs:387), конкурента за гейт у неё нет.

**Что сломается.** Утекает один TcpClient (до финализации) и состояние «Dispose не завершился» — заметно только при Dispose с чужого потока (тесты/override), не в продакшен-пути.

**Как опровергнуть.** Показать единственного диспозера (тот же поток, что и команды) — находитесь сами: TorService.cs:387.

---

### CONC-4l | P3 | App.xaml.cs:205; MainViewModel.cs:1176-1187; TelegramService.cs:35-36

**Цитата:** `App.xaml.cs:205` — `new("Telegram · WS proxy", vm.TelegramRunning, vm.Idle, () => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None))`

**Условия возникновения.** Fire-and-forget `_ =` на async-методе вне обработчика события: исключение внутри `SetTelegramEnabledAsync` (через `Telegram.StartAsync` — FormatException «Порт Telegram…» :35, IOException «порт занят» :36, ODE из CONC-4b) становится UnobservedTaskException и теряется — ни лога, ни статуса. `CancellationToken.None` — отмена недоступна в принципе.

**Что сломается.** Тогл Telegram в трее может «молча» не сработать: пользователь не увидит ни ошибки порта, ни успеха. Заметно сразу при занятом порте.

**Как опровергнуть.** Показать глобальный обработчик UnobservedTaskException/лог, который всё же печатает это исключение (в найденном wiring — не было; `RunAsync`-путь MainWindow:833-839 ошибки печатает, `_ =`-путь — нет).

---

## Проверено и признано корректным (не входит в находки)

- **VpnHealthMonitorService lifecycle**: `Start`/draining предыдущего цикла (:76), `ReferenceEquals(cts, source)` (:83), volatile `isRunning` (:27) — корректно.
- **HealthUpdated-обработчик** MainViewModel.cs:868-875: чтение `Router.SessionRevision` в фоне + повторная проверка ревизии внутри `projection.Post` — намеренный и правильный паттерн.
- **OpenVpnRetryController** — всё под syncRoot, notify вне лока.
- **OpenVpnGatewayLease** — SetBackend под гейтом, Timer ExpireIdle.
- **VpnEndpointCircuit, LocalSocksAdmission, TcpRelay, TcpListenerRecovery, PortStartup, SocketStartup, ManagedTorGateway, GuardedVpnGateway, GuardedDirectGateway** — гонок жизненного цикла не найдено.
- **SystemTunnelHealth** — ODE от `client.GetAsync` после Dispose (:79) гасится catch-all в MonitorLoopAsync (VpnHealthMonitorService.cs:126-129).
- **ProcessHost.Exited-хендлеры** вызываются вне sync, но с проверкой generation/stopping/disposed на каждый хендлер (ProcessHost.cs:98-112) — Kill/Exit/Dispose-гонка закрыта.
- **RuntimeCoordinator.StopForShutdownAsync** (:1516-1531) корректно дренирует reconcileGate перед EnsureStopped; дыра только в `Dispose() => Cancel()` (:1542) — учтена в CONC-4c/4d.

## Назначено, но не прочитано

- **MainViewModel.cs** — не файл целиком: прочитаны только wiring-фрагменты (240-284, 320-389, 700-710 и 860-904, 1168-1262, 1444-1483, 1793-1847) + grep по файлу.
- **RuntimeCoordinator.cs** — фрагменты (30-50, 104-259, 330-369, 1460-1584) + grep; тело ExecuteReconcilePassAsync целиком не читалось.
- **ProcessHost.cs** — фрагменты (84-128, 243-272) + grep; середина (129-242) читалась ранее частично.
- **OpenVpnDestinationGateway.cs** — только начало (~24 строки); в пакет не входил, использован как контекст для CONC-4c.
- **OpenVpnService.cs, RouterService.cs, ZapretService.cs, TorService.cs** — прочитаны полностью в ранней сессии прогона; в этой сессии перепроверялись цитируемые диапазоны.
- Старые отчёты (NET-2/NET-3/NET-4), README, `configs.txt`, `gateway.json`, `*.ovpn`, `artifacts/` — не читались (правила слепого прогона и секретов).