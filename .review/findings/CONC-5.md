<!-- пакет CONC-5 · rev-concurrency · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт — CONC-5 (rev-concurrency): восстановление и сокетный слой

**Прочитано полностью**: все 11 файлов пакета (RuntimeCoordinator.cs — 1610 строк, NetworkRecovery.cs, PhysicalNetworkMonitor.cs, PhysicalNetwork.cs, NetworkResourcePressure.cs, SystemTrafficProbeWorker.cs, TcpListenerRecovery.cs, TcpRelay.cs, LocalListener.cs, SocketStartup.cs, PortStartup.cs) + якоря из задания: GuardedDirectGateway.cs, OpenVpnRouteJournal.cs, UpdateChannel.cs, LocalSocksAdmission.cs. Фрагментами (для установления concurrent-актёров): RouterService, MainViewModel, MainWindow, App, CorporateDnsGuard, GuardedVpnGateway, ManagedTorGateway, OpenVpnGatewayLease, OpenVpnDestinationGateway, BufferedLog, RuntimeInterfaces.

---

## Находки

### CONC-5a | P2 | NetworkRecovery.cs:278,290,307 + PhysicalNetworkMonitor.cs:83 + RuntimeCoordinator.cs:330-361,584-585,1076-1082

> `public static TunHealthTracker Tracker { get; } = new();` — NetworkRecovery.cs:278
> `var health = await coordinator.ObserveTunnelAsync("network-monitor", ct).ConfigureAwait(false);` — PhysicalNetworkMonitor.cs:83

**Условия.** `TunnelInspection.Tracker` — static, один на всех. В продакшене `Tracker.Evaluate` (NetworkRecovery.cs:290,307) достижим из трёх актёров: (a) цикл монитора — `ObserveTunnelAsync` **не берёт** `reconcileGate` (RuntimeCoordinator.cs:330-343; под `syncRoot` только снимок lifecycle); (b) reconcile-проход, держащий `reconcileGate` (RuntimeCoordinator.cs:584-585); (c) `WaitTunReady` — опрос `WaitForTunReadyAsync` каждые 300 мс внутри прохода (RuntimeCoordinator.cs:1076-1082 → NetworkRecovery.cs:343). (a) и (b/c) исполняются одновременно: `InspectAsync` длинный — GetAllNetworkInterfaces + `SocksAvailableAsync` с таймаутом 2 с (RouterService.cs:621). Четвёртый вызов `ReadAsync` с зашитым `lifecycle=Running` — RouterService.cs:847 (`RefreshNetworkAsync`), но в src вызывающих нет (только Beta1RuntimeTests).

**Окно гонки и кто выигрывает.** От сбора аргументов `ReadAsync` (NetworkRecovery.cs:287-305) до `Evaluate` (:307). Лок `syncRoot`跟踪ера сериализует критические секции, но не семантику: снимок одного актора устаревает, пока другой снимает и **оценивает первым** — порядок оценивания инвертирует порядок наблюдения; выигрывает тот, кто позже вошёл в лок. Дополнительно: `ObserveTunnelAsync` отбрасывает устаревший результат **после** уже выполненного `Evaluate` внутри `ReadAsync` (RuntimeCoordinator.cs:347-351 — `discarded=stale-lifecycle`) — трекер сохраняет устаревший снимок прошлой эпохи lifecycle; актор (c) и (b) метят снимки своими захваченными `lifecycle`, которые могут расходиться.

**Что сломается.** `consecutiveMissingFailures`/`consecutiveWeakFailures` (NetworkRecovery.cs:64-65,114-115,135) и `lastStatus` собираются из смешанных наблюдений разных актёров/эпох: подтверждение `StructuralFailureConfirmationCount=2` (:59,115) срабатывает раньше (лишний рестарт TUN при разрыве) или позже (запаздывающий детект); переходы `LogTransition` шумят. Сходимость сохраняется — следующее корректное наблюдение сбрасывает счётчики, поэтому P2 (скрытая ошибка), не P1. Точность счётчиков как математика — территория NET-2c; здесь гонка interleave-а сама по себе.

**Как опровергнуть.** Если бы `ObserveTunnelAsync` сериализовалась под `reconcileGate`, или трекер был per-source, или `Evaluate` вызывался после stale-проверки (:347). Проверка достижимости: :330-343 безгейтовый, :83 монитора вне гейта, проход держит гейт с :461 — одновременный полёт двух `InspectAsync` реален (например, событие zapret/OpenVPN во время 1-секундного цикла монитора).

---

### CONC-5b | P3 | PhysicalNetworkMonitor.cs:11-13,93-102 + MainViewModel.cs:1814,1818,1823 + MainWindow.xaml.cs:1170-1174

> `lifetime.Cancel();` — PhysicalNetworkMonitor.cs:101 (последняя строка `Dispose`; `loop` (:13), `signal` (:11), `lifetime` (:12) нигде не awaited/Dispose)

**Условия.** `Dispose()` отменяет токен, но не дожидается `loop`. `StopForExitAsync` (MainViewModel.cs:1823) и `ExitAsync` (MainWindow.xaml.cs:1170-1174: `await VM.StopForExitAsync(); … try { VM.Dispose(); }`) цикл тоже не ждут; затем `MainViewModel.Dispose` выполняет `RuntimeCoordinator?.Dispose()` (:1814) и `Router.Dispose()` (:1818). В момент Cancel цикл может находиться внутри `ObserveAsync`/`ObserveTunnelOnceAsync`: in-flight проход — до `TunReadyTimeout` 15 с, `InspectAsync` — ~2 с.

**Окно гонки и кто выигрывает.** `NetworkMonitor.Dispose()`/`Router.Dispose()` против последней Observ-итерации цикла — выигрывает цикл (завершается после Dispose).

**Что утекает/что сломается.** Утекает task цикла + ссылки на coordinator и repository — становится заметно на выходе: лишние строки `RECONCILE error=…` (RuntimeCoordinator.cs:470-473) или `NETWORK_OBSERVATION unknown error=…` (PhysicalNetworkMonitor.cs:71-72) в diagnostic.log, если финальное наблюдение уже читает `RouterRuntime` после `Router.Dispose()`. Ограничено, самоисправлялось — P3.

**Как опровергнуть.** Если бы Dispose/StopForExitAsync ожидали `loop` (например, `await loop` с таймаутом), или цикл проверял отмену перед каждым обращением к `RouterRuntime`.

---

### CONC-5c | P3 | GuardedDirectGateway.cs:94,159,220,284 + LocalListener.cs:71,78,92

> `catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or TimeoutException or InvalidOperationException) { }` — GuardedDirectGateway.cs:220
> `_ = ServeAsync(client,lease);` — GuardedDirectGateway.cs:94

**Условия.** `ServeAsync` вызывает `LocalListener.ConnectedOwner` (:159) и `UdpOwner` (:284), которые бросают `Win32Exception` при коде iphlpapi ≠ 0/122 (LocalListener.cs:71,78,112). `Win32Exception` в фильтр :220 **не входит** (IOException после 5 повторов — LocalListener.cs:92,129,159 — входит). Исключение уходит из огненного `_ = ServeAsync(...)` — unobserved task. Контраст: `OpenVpnDestinationGateway.HandleAsync` тот же `Win32Exception` в фильтр **включает** (OpenVpnDestinationGateway.cs:116) — GuardedDirectGateway выбивается из семейства.

**Окно гонки и кто выигрывает.** Любое транзиентное падение iphlpapi-таблицы в течение жизни соединения; выигрывает всегда ошибка (уникального порядка не нужно — достаточно одного выпадения).

**Что сломается.** Одно SOCKS-соединение молча закрывается (ресурсы освобождены `using` :151-153), строки лога нет, добавляется UnobservedTaskException (процесс не падает). Accept-цикл (:92-96) живёт — отдельная задача. Заметно при DIAG-прогоне: соединение оборвалось, а в журнале тишина.

**Как опровергнуть.** Если бы `GetExtendedTcpTable`/`GetExtendedUdpTable` никогда не возвращали код ≠ 0/122, или в фильтр :220 был бы добавлен `Win32Exception` (как в OpenVpnDestinationGateway.cs:116).

---

### CONC-5d | P3 | GuardedDirectGateway.cs:191-197,202-210

> `await connecting.WaitAsync(TimeSpan.FromSeconds(10), stop.Token);` — GuardedDirectGateway.cs:197

**Условия.** `connecting = remote.ConnectAsync(ip, target.Port, stop.Token).AsTask()` (:195) запускается под `lock(gate)` и ждётся через `WaitAsync(10s)`. По таймауту — `TimeoutException` → catch (:207-210): `remote.Dispose(); throw;` — а сам task `connecting` не отменяется и не дожидается: позже он фейлится на disposed-сокете, и этот фейл unobserved.

**Окно гонки и кто выигрывает.** Медленная/недоступная TCP-цель (>10 с): таймаут против завершения connect — выигрывает таймаут. Асимметрия: `AccessDenied`/`AddressAlreadyInUse` ретраится 10 раз (:202), а таймаут убивает соединение целиком (ретрая нет).

**Что сломается.** Существенно — ничего (соединение закроется штатно через фильтр :220); побочно — один unobserved фейл и поведенческая деталь: медленный сервер детерминированно теряет соединение вместо ретрая.

**Как опровергнуть.** Если бы таймаут отменял `connecting` (linked-токен вместо WaitAsync-timeout) или `TimeoutException` входил в фильтр ретрая :202.

---

### CONC-5e | P3 | SocketStartup.cs:37,41-49 + PortStartup.cs:61,65-71

> `catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse && attempt < 49)` — SocketStartup.cs:37

**Условия.** Приоритет паттернов: `and` тесь сильнее `or` → `AccessDenied or (AddressAlreadyInUse && attempt<49)`. На **последней** попытке (49 в SocketStartup, 29 в PortStartup.ConnectLoopbackAsync :61) `AddressAlreadyInUse` фильтру уже не соответствует → generic catch → `client?.Dispose(); throw;` (SocketStartup.cs:41-45; PortStartup.cs:65-68 — проброс оригинала). Фолбэк на порт 0 (SocketStartup.cs:47) и синтетический `AccessDenied` (PortStartup.cs:71) для этой ошибки **недостижимы**.

**Окно гонки и кто выигрывает.** Не гонка, а отсчёт попыток: 50 (30) подряд `AddressAlreadyInUse` — счётчик попыток выигрывает у фолбэка. Контраст: `PortStartup.BindTcp` (:35) и `BindTcpUdpCore` (:130) фильтр без `attempt<`-стража — фолбэк достижим.

**Что сломается.** Вызывающий получает `AddressAlreadyInUse` вместо привязанного фолбэк-сокета — при плотном давлении на эфемерные порты (занятые диапазоны Hyper-V/WinNAT) одна ошибка больше, чем задумано.

**Как опровергнуть.** Скобки как в намерении — `(A or B) && attempt<N` или отдельный generic-ретрай последней попытки; тогда цикл выходит на фолбэк.

---

### CONC-5f | P3 | PortStartup.cs:27-43,78-95

> `catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)`
> `{ t?.Stop(); }` — PortStartup.cs:35-38 (аналогично :87-90 — `u?.Dispose();`)

**Условия.** `BindTcp` и `BindLoopbackUdp` очищают сокет только в *отфильтрованном* catch. Любое другое исключение из `Start()`/`Bind()` (напр. `NoBufferSpaceAvailable`, `TooManyOpenSockets` после создания `t`/`u`) уходит наверх без `t?.Stop()`/`u?.Dispose()` — хэндл сокета живёт до финализатора. Родственные методы закрыты catch-all/finally: `SocketStartup.CreateUdp` (SocketStartup.cs:23), `CreateLoopbackUdp` (:41-45), `BindTcpUdpCore` (PortStartup.cs:132 — `finally { if (!transferred) { tcp?.Stop(); udp?.Dispose(); } }`), `ConnectLoopbackAsync` (:65-68), `NetworkResourcePressure.BindRandomTcp/Udp` (NetworkResourcePressure.cs:130-135,159-164).

**Окно гонки и кто выигрывает.** Не гонка — пробел жизненного цикла: тип ошибки против отсутствия finally; окно узкое (конструктор кидает `TooManyOpenSockets` при `t==null` — нечего чистить; `Start`/`Bind` редко кроме двух фильтруемых).

**Что утекает.** Хэндл сокета TcpListener/UdpClient — заметно только под持续ным давлением ресурсов (рост счётчика хэндлов до GC), т.е. ровно в сценарии, ради которого эти классы написаны.

**Как опровергнуть.** Перенести очистку в `finally` по образцу `BindTcpUdpCore:132` — пробел исчезает.

---

### CONC-5g | P3 | RuntimeCoordinator.cs:137-150,1542

> `openVpn.ProcessExited += (_, _) => RequestReconcile(ReconcileReason.OpenVpnStateChanged);` — RuntimeCoordinator.cs:137
> `public void Dispose() => Cancel();` — RuntimeCoordinator.cs:1542

**Условия.** Конструктор подписывается на 4 события runtime (:137-140) и zapret (:142-150); `Dispose` только отменяет — отписки нет. Runtime (владелец — тот же MainViewModel) рутит coordinator лямбдами до собственного Dispose (:1817-1818).

**Окно гонки и кто выигрывает.** Событие выхода процесса **после** `coordinator.Dispose()` — выигрывает событие: хендлер исполняется; `RequestReconcile` делает ранний возврат (:162), но :155-159 отрабатывает первыми (`GetCurrentDesiredState`, `SetOpenVpnIntent`, `CancelPendingConnection`), zapret-хендлер (:142-150) читает репозиторий.

**Что сломается/утечёт.** В продакшене — ничего: оба владельца живут и умирают вместе, ссылка ограничена временем процесса. Утечка стала бы заметна при shared-runtime-инстансах (тесты): протухшие coordinator'ы просыпаются на каждое событие.

**Как опровергнуть.** Отписка в `Dispose` (сохранить делегаты) или гарантировка, что runtime не живёт дольше coordinator'а.

---

### CONC-5h | P3 | OpenVpnRouteJournal.cs:139,201 (якорь; формально NET-4)

> `var gate=Gate(path);await gate.WaitAsync().ConfigureAwait(false);` — OpenVpnRouteJournal.cs:139 (`CleanupAsync`); тот же текст :201 (`ReleaseDestinationAsync`)

**Условия.** `CleanupAsync`/`ReleaseDestinationAsync` ждут per-path гейт **без токена** (в сигнатурах :137,199 нет `ct`), тогда как держатель (`InstallAsync`, :89) может occupying-гейт на всю multi-prefix установку: каждый `MutateAsync` ≤ 20 с + 12 с (`RunBounded` :222,229), число префиксов не ограничено.

**Окно гонки и кто выигрывает.** Конкурентный Install и Cleanup/Release по одному пути журнала — выигрывает пришедший к гейту первым; второй ждёт без возможности внешней отмены.

**Что сломается.** Вызывающий с собственным апстрим-таймаутом продолжает висеть внутри гейта — отмена не протекает (токена в сигнатуре нет); журнал при этом сохраняется корректно. Сам протокол `Pending`/`Gates` проверен и согласован: `Pending` очищается в `finally` только при `IsCompleted` (:34) — протухшая операция намеренно остаётся для `AwaitPendingAsync` (12 с, :19-27, комментарий :188-190); все вызовы `MutateAsync` — под гейтом одного пути; `Gates` ограничен числом путей.

**Как опровергнуть.** Если бы держатель был ограничен по времени (один префикс на вызов) или в сигнатуры :137,199 передавался бы `CancellationToken`.

---

### CONC-5i | P3 | NetworkRecovery.cs:190-212

> `private int failures, attempts;` — NetworkRecovery.cs:192 (рядом :193 `private DateTimeOffset healthySince;`)

**Условия.** `RecoveryPolicy` — мутабельные поля без синхронизации (`Observe` :196-210 — check-then-act и неатомарный `++failures`; `Reset` :211). **В продакшене вызывающих нет**: grep по всему репо — только `Beta1Tests.cs:236,851`.

**Окно гонки и кто выигрывает.** Два потока, вызывающие `Observe` — выигрывает последний (потерянное обновление `failures`/перескок `NextAttempt`).

**Что сломается.** Сейчас — ничего (дремлющий класс); станет заметным при появлении второго конкурентного потребителя (монитор/UI), т.к. класс public и лежит в публичной сборке.

**Как опровергнуть.** Лок вокруг полей (образец `TunHealthTracker` — NetworkRecovery.cs:61,80) или документированное однопоточное использование.

---

## Проверено — находок нет (чисто)

- **TcpRelay.CopyAsync** (TcpRelay.cs:9-26): конкурентный `stop.CancelAfter(timeout)` из двух пампов безопасен — runtime лениво создаёт один таймер и делает `timer.Change(...)` (сверено с исходником dotnet/runtime через Context7); оба пампа передают одно и то же значение `timeout`, поэтому «последний выигрывает» без потерии. `Task.WhenAll` (:25) дожидается обоих; `using var stop` (:11) диспоузится после. Idle-таймаут per-connection (сброс на любую запись, :20) — по комментариям :7-8 замысел. Вызовы `peer.Shutdown` (:21) — на разных пирах, коллизии нет.
- **TcpListenerRecovery.AcceptAsync** (:7-30): ретрай транзиентных с backoff ≤1 с; `ct` observится в :13,16,26; все пять call-sites фильтруют `ObjectDisposedException` (GuardedDirectGateway.cs:95, CorporateDnsGuard.cs:209, GuardedVpnGateway.cs:30, ManagedTorGateway.cs:30, OpenVpnGatewayLease.cs:78, OpenVpnDestinationGateway.cs:83).
- **LocalListener** (все 163 строки): static, мутабельного состояния нет; ERROR_INSUFFICIENT_BUFFER (122) — 5 повторов с перемером (:45-51,72-78,104-111,137-145); `AllocHGlobal`/`FreeHGlobal` в finally (:63,90,127,157); ширины строк/оффсеты (TCP 24, UDP 12/28, port@8/4/20, pid@20/8/24) соответствуют MIB-таблицам; неоднозначный владелец → 0 (:19,39,125) — «табличный порядок не авторизация».
- **RuntimeCoordinator — протокол loopTask/wakeSignal/pendingReconcile**: перебрал все интерливинги (выход цикла :436,499 против `RequestReconcile` :170-173; замена TCS :444 против `TrySetResult` :168; `WaitForSignalOrDelayAsync` :1472-1493) — потерянного пробуждения нет: авторитетный флаг `pendingReconcile` (:166,441,457,494); `activeReconcile`/`activeDesired` (:526,535,165) — реентранси-pass исключена гейтом, finally до release гейта; `componentRetries` — под `syncRoot` во всех ~25 обращениях; `DrainPublications` (:277-286) — публикации не теряются, хендлеры вне лока, реентрансия безопасна; `Log?.Invoke` под `syncRoot` (:296,1431,1437) — `WriteLog`→`BufferedLog.Add` неблокирующий со своим локом (BufferedLog.cs:249-258), дедлока нет; `Publish` (:1495-1500) гасит исключения хендлеров; `healthSequence`/`publishedHealthSequence` (:332,365-369,583,680-683) — монотонны под локом.
- **OpenVpnRouteJournal Gates/Pending** — см. CONC-5h: протокол согласован, `Pending.TryRemove` идемпотентен (:26,34), `RunBounded` (:218-233) bounded 20+12 с.
- **UpdateChannel** (pipe+PID/токен :12-15): `LaunchAsync` — 15-секундный дедлайн покрывает connect+задание+`ready` (:39,43,47-48); PID клиента сверяется с запущенным процессом (:44-45 `UpdateAuthentication.Receiver`); осиротевший helper по таймауту самозавершается (pipe рвётся → ReadLine даёт EOF); `ReceiveAndApplyAsync` — токен отправителя проверяется до чтения задания (:58-63).
- **NetworkResourcePressure** (ProbeCore :21-69): burst-аллокация с диспоузом в finally (:46,65); `BindRandomTcp/Udp` — catch-all очистка (:130-135,159-164); синхронный `Probe` вызывается из thread-pool-прохода (:545), не из UI.
- **SystemTrafficProbeWorker** (:15-53): per-call Guid-папка (:24), linked-таймаут 50 с (:27), catch с `when(!ct.IsCancellationRequested)` (:48), очистка в finally (:51) — IOException при гонке с kill процесса проглатывается (осиротевшая папка bounded).
- **PhysicalNetwork** (:142-144): `physicalGeneration` через `Interlocked` ✓; `Capture` stateless ✓.
- **PhysicalNetworkMonitor** — `lastStructuralRevision` (:16) — обычное поле, но единственный вызывающий `ObserveTunnelOnceAsync` в src — цикл (:69): гонки нет; `Signal()` (:21-24) — `SemaphoreFullException` проглатывается намеренно; `Start()` (:27-35) однократен по MainViewModel.cs:895.
- **LocalSocksAdmission** (:14-27): `Promote`/`Dispose` атомарны (`Interlocked.Exchange(ref slot,null)?.Release()`, :26); неудачный `Promote` не теряет pending-слот (Dispose освободит текущий).
- **GuardedDirectGateway — sessions/Rebuild**: запись `sessions[id]` (:155,195) и обход `Rebuild` (:82) — ConcurrentDictionary + `gate`; `ObjectDisposedException` при Cancel протёкшей сессии ловится (:82,365); UdpAssociation — `peers` bounded (256/200+prune 5 с, :308-313), сокеты ≤2 на family, `tasks`+`reader` awaited в finally (:327-328).

---

## Не прочитано

- **Внутри пакета (11 файлов)**: ничего — все 11 прочитаны полностью.
- **Якоря**: GuardedDirectGateway, OpenVpnRouteJournal, UpdateChannel, LocalSocksAdmission — прочитаны полностью. Формально четыре этих файла вне списка 11 из coverage.md (территории NET-2/NET-4/UPD-1/NET-3) — прочитаны по якорям задания; отчёты NET-2/NET-3/UPD-1 мне слепы, пересечения не сверялись.
- **Фрагментами (контекст, не полный анализ)**: RouterService.cs (~1015 строк; прочитано 612-641, 813-864), MainViewModel.cs (~2036; 840-909, 1058-1077, 1790-1888), MainWindow.xaml.cs (1141-1185), App.xaml.cs (265-304), CorporateDnsGuard.cs (198-227), GuardedVpnGateway.cs (20-49), ManagedTorGateway.cs (22-51), OpenVpnGatewayLease.cs (65-104), OpenVpnDestinationGateway.cs (68-177), BufferedLog.cs (238-269), RuntimeInterfaces.cs (100-116).
- **Совсем не читал**: RuntimePlanner.cs, EffectiveRuntimeConfigBuilder.cs, StateObservationLog.cs, ProcessHost/OwnedProcess (CONC-1), VpnHealthMonitorService.cs, внутренности OpenVpnService (`CancelPendingConnection`, `PhysicalNetworkChanged`, `Reconnecting`), TorService.cs, OpenVpnDestinationGateway.cs целиком (1-67, 178+), весь tests/NetCat.Tests (TcpListenerRecoveryTests, NovemberSocketTests, PortStartupTests, Resource*Tests, Beta1Tests), probes, скрипты.
- **По правилам**: configs.txt, gateway.json, *.ovpn, ключи, .env, artifacts/, docs/, scripts/ — не читались; старые отчёты — не читались (слепой прогон).