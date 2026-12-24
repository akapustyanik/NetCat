<!-- пакет NET-3 · rev-network · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-network, пакет NET-3a… (рантайм-координация и сокеты)

Прочитано: все 12 файлов пакета (`RuntimeCoordinator.cs` — 1610 стр., `RuntimeInterfaces.cs`, `RuntimeIdentityDiagnostic.cs`, `EffectiveRuntimeConfigBuilder.cs`, `NetworkResourcePressure.cs`, `LocalListener.cs`, `LocalSocksAdmission.cs`, `SocketOwnerInventory.cs`, `SocketStartup.cs`, `PortStartup.cs`, `TcpListenerRecovery.cs`, `TcpRelay.cs`) + якоря темы (`SystemTrafficProbeWorker.cs`, `UpdateChannel.cs`, `OpenVpnRouteJournal.cs`, `GuardedDirectGateway.cs`, `GuardedVpnGateway.cs`, `VpnEndpointCircuit.cs`) + опорные типы (`RuntimeOrchestration.cs`, `RuntimePlanner.cs`, фрагменты `RouterService.cs`, `TorService.cs`, `MainViewModel.cs`). Код не менялся, ничего не запускалось.

## Находки

### NET-3a | P2 | src/NetCat.Network/RuntimeCoordinator.cs:702-703, 470-473, 496-501; src/NetCat.Network/RouterService.cs:245-247; src/NetCat.Network/TorService.cs:100, 124-125

Цитаты:

```
RuntimeCoordinator.cs:702-703
            if(reason==ReconcileReason.ManualTorRestart)await RouterRuntime.RestartTorAsync(effectiveConfig.TargetSettings!,physical,token).ConfigureAwait(false);
            else await RouterRuntime.EnsureTorAsync(effectiveConfig.TargetSettings!,physical,token).ConfigureAwait(false);
```
```
RouterService.cs:246-247
        catch(Exception error)when(error is IOException or InvalidDataException or UnauthorizedAccessException)
        {Log?.Invoke("TOR_START rejected=true failClosed=true errorClass="+error.GetType().Name);}
```
```
TorService.cs:100
        _=TorOptions.BridgeLines(options);
```
```
TorService.cs:124-125
        catch(Exception error)when(error is not OperationCanceledException)
        {Publish(new(TorState.Error,0,0,0,generation,TorBundleTrust.Manifest.Version,"Компоненты Tor не прошли проверку или недоступны. Канал Proxy закрыт.",Stage:TorStartupStage.Error));throw;}
```
```
RuntimeCoordinator.cs:470-473
            catch (Exception ex)
            {
                Log?.Invoke($"RECONCILE error={ex.Message}");
            }
```
```
RuntimeCoordinator.cs:496-500
                        var hasPendingFailures = NextAutomaticRetryAt() is {} due && Clock.UtcNow >= due;
                        if (!hasPendingFailures)
                        {
                            loopTask = null;
                            return;
```

Условия возникновения: вызов Tor на :700-704 стоит **до** плана (:705) и вне poc Component-try/catch, а `RecordFailure` для Tor вообще не существует (вызовы: MainRouter :612/:1131, Tun :771/:1096/:1104, Zapret :913/:940, OpenVpnLink :1213/:1246, OpenVpnRoutes :1286/:1315/:1331). `EnsureTorAsync` глотает только 3 класса; `Tor.StartAsync` бросает и другие: `FormatException` из `TorOptions.BridgeLines` (TorService.cs:100; TorOptions.cs:20-23, 70, 87 и др.) и `ObjectDisposedException` (TorService.cs:106, 119), плюс любой не-OCE ретранслируется на :125. Ключевой нюанс: запись `RecordFailure(MainRouter)` на :612 успевает сработать **только если** Tor уже был unhealthy на момент :604 (`DependenciesHealthy`, RouterService.cs:263); при броске на рестарте **здорового** Tor (смена конфигурации, ManualTorRestart) это не так — backoff не записывается.

Что сломается: фоновый цикл reconcile завершается на :496-500 без записи повтора — Tor остаётся лежать, автоповтор неScheduled; пробуждение только от внешнего события (`RequestReconcile`/`TriggerRetry`, :170-172/:186-188 — сетевой флэп, действие пользователя). Сценарий: пользователь меняет мосты (валидация на MainViewModel.cs:952/957 обычно protects, но не покрывает импорт/откат настроек), либо `TorService`disposed во время фонового прохода, либо любой рантайм-сбой внутри `StopInternalAsync` (TorService.cs:140-151) → проход прерван, петля вышла, статус Tor — Error без плана восстановления.

Как опровергнуть: (а) найти другой `RecordFailure`, срабатывающий в том же проходе при healthy-Tor-до-вызова; (б) показать периодический wake-источник (таймер `PhysicalNetworkMonitor`, PhysicalNetworkMonitor.cs:83 вызывает только `ObserveTunnelAsync`, не `RequestReconcile` — полный bodies не читал, см. «Не прочитано»); (в) доказать, что `StartAsync` не бросает классов вне фильтра при валидированных настройках.

### NET-3b | P3 | src/NetCat.Network/RouterService.cs:249; src/NetCat.UI/MainViewModel.cs:961-965

Цитаты:

```
RouterService.cs:249
    public Task RestartTorAsync(AppSettings settings,NetworkSnapshot physical,CancellationToken ct)=>settings.Tor.Enabled?Tor.RestartAsync(settings.Tor,physical,ct):Task.CompletedTask;
```
```
MainViewModel.cs:963-964
        UserRequestedTorChange(true);await PendingTorSelection.WaitAsync(ct);await SaveTorAsync(ct);
        await RuntimeCoordinator.ReconcileAsync(restart?ReconcileReason.ManualTorRestart:ReconcileReason.UserToggledTor,ct);
```

Условия возникновения: ручной рестарт Tor («перезапустить Tor») идёт через `ReconcileAsync` → :702 `RestartTorAsync` — единственный Tor-путь **без catch вообще** (сравните: авто-путь глотает IOException/InvalidDataException/UnauthorizedAccessException, RouterService.cs:246). Любой `IOException` от `ModuleIntegrity.CheckPath` (TorService.cs:114) или `TorBundleTrust.Acquire` (:116) — типичный транзиентный случай (файл заблокирован антивирусом/апдейтером) — пробрасывается на :217 (`ReconcileAsync`) прямо в вызывающий UI-код, где try/catch на :963-964 не видно.

Что сломается: асимметрия — авто-путь тот же сбой проглотил бы и повторил по backoff, ручной возвращает голое исключение в команду; пользователь получает ошибку вместо «моргнул и повторилось». Для детерминированной ошибки (FormatException мостов) повтор всё равно бесполезен, но для файлового лока — нет.

Как опровергнуть: показать, что вызывающий `StartTorAsync` командный обработчик ловит исключение и показывает его корректно (инфраструктура команд не читалась); либо что `RestartAsync` не бросает IOException-классов (StopAsync/StartAsync — бросают, TorService.cs:124-125).

### NET-3c | P3 | src/NetCat.Network/GuardedDirectGateway.cs:94, 122, 159, 220; src/NetCat.Network/LocalListener.cs:71, 92

Цитаты:

```
GuardedDirectGateway.cs:94
        try { while (!lifetime.IsCancellationRequested) { var client = await TcpListenerRecovery.AcceptAsync(listener, lifetime.Token); var lease=admission.TryAccept(); if(lease==null){client.Dispose();continue;} _ = ServeAsync(client,lease); } }
```
```
GuardedDirectGateway.cs:159
                int peerPid = LocalListener.ConnectedOwner(peer.Port, Port);
```
```
LocalListener.cs:71
        var code=Query(0,ref size);if(code is not (0 or 122))throw new Win32Exception((int)code);
```
```
LocalListener.cs:92
        throw new IOException("Socket ownership table changed repeatedly.");
```
```
GuardedDirectGateway.cs:220
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or TimeoutException or InvalidOperationException) { }
```

Условия возникновения: `ConnectedOwner` → `LookupOwner(false, …)` (LocalListener.cs:10-11) бросает `Win32Exception` (:71) или `IOException` после 5×`ERROR_INSUFFICIENT_BUFFER` (:78, :92) —busy-машина с большой TCP-таблицей; ни один класс не входит в фильтр :220. Второй источник — `IPAddress.Parse(binding.Address)` (:122, FormatException при непарсабельном адресе PhysicalSnapshot). Fire-and-forget `_ = ServeAsync(client,lease)` (:94) не наблюдает faulted-task.

Что сломается: клиентский сокет закрывается (`using (client)`, :152) без SOCKS-ответа — молчаливый обрыв соединения для sidecar-а (xray/tor), fault остаётся unobserved; в журнале ничего нет. Для IPv6-угла: listener привязан только к IPv4 (`PortStartup.BindTcp` → `IPAddress.Loopback`, PortStartup.cs:31), поэтому peer никогда не `::1` и family-2 таблица (:70) в текущей проводке корректна — латентно, не баг.

Как опровергнуть: показать, что `GetExtendedTcpTable` не возвращает 122 пять раз подряд на практике; либо что `binding.Address` всегда парсабельн; либо что unobserved fault где-то логируется (`TaskScheduler.UnobservedTaskException` — не искал).

### NET-3d | P3 | src/NetCat.Network/RuntimeCoordinator.cs:341, 352-359, 368, 288-298

Цитаты:

```
RuntimeCoordinator.cs:341
            revision = lifecycleRevision;
```
```
RuntimeCoordinator.cs:356-359
            if (lifecycle == MainRouterLifecycle.Running && !health.CoreProcessHealthy)
                SetRouterLifecycle(MainRouterLifecycle.FailedUnexpectedly, "unexpected-process-exit");
        }
        PublishTunHealth(health, sequence, revision);
```
```
RuntimeCoordinator.cs:295
            lifecycleRevision++;
```
```
RuntimeCoordinator.cs:368
        if (observed == null || sequence < publishedHealthSequence || expectedLifecycle.HasValue && expectedLifecycle != lifecycleRevision) return null;
```

Условия возникновения: наблюдение, **само** обнаружившее смерть процесса (:356-357 → `SetRouterLifecycle` → :295 инкремент `lifecycleRevision`), затем публикует health со **старым** `revision`, захваченным на :341 до мутации._guard на :368 (`expectedLifecycle != lifecycleRevision`) отбрасывает публикацию. Лог «stale» на :349 не срабатывает: проверка :347 выполнена до перехода.

Что сломается: ровно в момент детекта смерти TUN-состояние UI не обновляется — опубликованный `TunHealth/TunStatus` остаётся прежним (ещё «healthy») до следующего `ObserveTunnelAsync` от монитора (PhysicalNetworkMonitor.cs:83). Тихая потеря одного цикла наблюдения; `ObserveTunnelAsync` при этом возвращает корректный `health` вызывающему (:360), так что монитoru видно правду, а подписчикам `ObservedState` — нет.

Как опровергнуть: показать, что `SetRouterLifecycle` сам публикует health (не публикует — :288-298 только состояние и лог); либо что следующий observe гарантированно немедленный (таймер монитора — интервальный).

### NET-3e | P3 | src/NetCat.Network/RuntimeCoordinator.cs:599-601, 658, 1346

Цитаты:

```
RuntimeCoordinator.cs:599-601
        var observedZapret = ZapretRuntime.IsRunning
            ? (zapretDetail == null || zapretDetail.IsReady && zapretDetail.Owned ? ObservedComponentState.RunningHealthy : ObservedComponentState.RunningDegraded)
            : ObservedComponentState.Stopped;
```
```
RuntimeCoordinator.cs:658
            ZapretStatus: observedZapret,
```
```
RuntimeCoordinator.cs:1346
            ZapretStatus = ZapretRuntime.IsRunning ? ObservedComponentState.RunningHealthy : ObservedComponentState.Stopped,
```

Условия возникновения: финальная публикация `MutateObserved` (:1340-1350) перезаписывает `ZapretStatus` упрощённой формулой, игнорируя `IsReady`/`Owned`, — в одном проходе два разных вычисления одного поля (:658 через :599-601 и :1346). Сценарий: zapret-процесс жив, но стратегия ещё не применена / fingerprint не совпал (`ZapretRuntime.ObservedState.IsReady==false`, ср. :1566 `is {IsReady:false}` → ошибка апдейта).

Что сломается: опубликованное `ObservedRuntimeState.ZapretStatus` = `RunningHealthy` при `ZapretDetail.IsReady==false` (:1349 публикует detail рядом) — противоречивая запись для читателей published-state. Планировщик не страдает: `CreatePlan` получает pass-local `observed` (:759-760), а UI-свойство `MainViewModel.ZapretStatus` (MainViewModel.cs:759) считается от `Zapret.Running` независимо. Читатель `.ZapretStatus` — только RuntimePlanner.cs:45/64/74/199-200 (локальный снимок); значит расхождение скрыто от рантайма, видимо Diagnostike/тестам.

Как опровергнуть: найти потребителя published-`ZapretStatus`, которому важен `IsReady`; либо показать, что на момент :1346 `IsRunning ⇒ IsReady&&Owned` инвариант (ZapretService.ObservedState целиком не читался — см. «Не прочитано»).

### NET-3f | P3 | src/NetCat.Network/RuntimeCoordinator.cs:1190-1195, 1204-1209, 1336, 1394; src/NetCat.Network/EffectiveRuntimeConfigBuilder.cs:56; src/NetCat.Core/RuntimeOrchestration.cs:276

Цитаты:

```
RuntimeCoordinator.cs:1194
                                LearnedOpenVpnRoutesFingerprint = (link != null ? string.Join(",", link.LearnedRoutes.OrderBy(r => r)) : "") + "|dns=" + settings.OpenVpnDns
```
```
EffectiveRuntimeConfigBuilder.cs:56
            LearnedOpenVpnRoutesFingerprint: learnedRoutes + "|dns=" + target.OpenVpnDns + "|domains=" + target.OpenVpnDomains + "|owners=" + JsonSerializer.Serialize(target.Profiles.Where(p => p.IsOpenVpn).OrderBy(p => p.Id).Select(p => new { p.Id, p.AllowPublicPushedRoutes, p.LearnedRoutes })),
```
```
RuntimeOrchestration.cs:276
        bool learnedRoutesChanged = lastConfig.LearnedOpenVpnRoutesFingerprint != effective.LearnedOpenVpnRoutesFingerprint;
```
```
RuntimeCoordinator.cs:1394
            lastAppliedConfig=effectiveConfig;SetRestoreState(StartupRestoreState.PendingRetry);
```

Условия возникновения: успешный `StartOpenVpn` записывает в `lastAppliedConfig` **короткую** форму fingerprint (:1194: routes+dns), канонический билдер даёт **длинную** (routes+dns+domains+owners, EffectiveRuntimeConfigBuilder.cs:56). Короткая форма выживает в `lastAppliedConfig`, если проход вышел после :1194, но до канонической записи :1394/:1403: ранний `return TimeSpan.Zero` при superseded (:1204-1209) либо `token.ThrowIfCancellationRequested()` (:1336).

Что сломается: следующий проход сравнивает короткую форму с длинной (:276) → `LearnedOpenVpnRoutesChanged=true` → `RoutingOverlayChanged` (:283) → лишний overlay-проход (идемпотентный, сходится: :1394/:1403 перетирает канонической формой). additionally: в короткой форме отсутствуют `domains`/`owners`, так что даже при совпадении маршрутов diff всегда срабатывает. Скрытая лишняя работа + мнимый «маршруты изменились», не бесконечно.

Как опровергнуть: показать путь, где :1194 немедленно перетирается :1394 в том же проезде до любого выхода (для успешного не-superseded прохода так и есть — баг только для окон :1209/:1336); либо что diff на :276 где-то нормализует форму.

### NET-3g | P3 | src/NetCat.Network/SocketStartup.cs:37-49; ср. src/NetCat.Network/PortStartup.cs:35-42, 61, 71

Цитаты:

```
SocketStartup.cs:37
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse && attempt < 49)
```
```
SocketStartup.cs:41-44
            catch
            {
                client?.Dispose();
                throw;
            }
```
```
SocketStartup.cs:47-48
        var fallback = new UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        try { configure(fallback); return fallback; }
```
```
PortStartup.cs:35 (контраст — тот же цикл, но без attempt-стража)
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
```
```
PortStartup.cs:40 (живой fallback)
        var fallback = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
```

Условия возникновения: на `attempt == 49` фильтр :37 ложен (`attempt < 49`) → общий catch :41-44 ребросит; цикл не может завершиться иначе как return (:35) или throw → fallback :47-49 **недостижим**. Сценарий — именно тот, ради которого метод существует: давление ресурсов, 50 подряд случайных ephemeral-портов из 49152-65535 дают AccessDenied/AddressAlreadyInUse. Вариант того же паттерна: `PortStartup.ConnectLoopbackAsync` (:61 `attempt < 29`) → :71 `throw new SocketException((int)SocketError.AccessDenied);` тоже мёртв (на attempt 29 ребросит оригинал :65-69).

Что сломается: вызывающие (`CorporateDnsGuard.cs:143`, `OpenVpnGatewayLease.cs:122`) получают `AddressAlreadyInUse` вместо заложенного fallback-а на порт 0 (OS-ephemeral); мёртвый код расходится с намерением и с соседним живым fallback-ом `BindTcp` (:40-42).

Как опровергнуть: показать итерацию, где цикл выходит без return/throw (невозможно: оба catch либо continue, либо rethrow); либо что намерение fallback-а — не «порт 0», а косметика.

## Проверено, находок нет

- `LocalSocksAdmission` — жизненный цикл Lease корректен (включая `lease.Promote`, GuardedDirectGateway.cs:172).
- `TcpRelay` — общий idle-таймаут на две стороны, по комментарию намеренный.
- `OpenVpnRouteJournal` — journal-first save, Pending/Gates согласованы.
- `VpnEndpointCircuit` — probe/backoff/generation сходятся; `Tor.AvailabilityLost` → 3×`RecordNativeFailure` + `DependencyLost` (RouterService.cs:20-24).
- `SystemTrafficProbeWorker` — `MeasureAsync`/`MeasureVerifiedImageAsync` (:15-48): десериализация ответа worker-а с catch→`TrafficTestResult.Failed` при `!ct.IsCancellationRequested`; сигнатура `ProcessHost.RunAsync` (ProcessHost.cs:198) совпадает с вызовом; потребитель — App.xaml.cs:31-33, MainViewModel.cs:1778.
- `UpdateChannel`, `GuardedVpnGateway` (Start вызывается один раз, RouterService.cs:190), `SocketOwnerInventory`, `TcpListenerRecovery`, UDP-таблицы iphlpapi (тест Candidate32UdpOwnershipTests.WindowsUdpEndpointOwnerMatchesRealSocket) — расхождений не нашли.
- Кандидат «ссылочное vs value-сравнение DesiredState» опровергнут: `DesiredRuntimeState` — record (Models.cs:25), экземпляр кэшируется (MainViewModel.cs:70, 76-82), замена при `UpdateDesiredState` (:246-254) — сравнение эквивалентно.
- Кандидат «`Owner(int)` family-2 слеп к IPv6-листенерам» понижен до заметки: все генерируемые конфиги слушают `127.0.0.1` (RouterService.cs:1011, OpenVpnSidecar.cs:148/150/172), `WaitPortAsync` (RouterService.cs:793-817) в текущей проводке видит владельца.

## Назначено, но не прочитано

1. `TorService.RunAsync` — тело worker-а (throw-профиль внутри `Task.Run`, TorService.cs:121) — влияет на реализм NET-3a.
2. `MutateObserved` — тело (RuntimeCoordinator.cs:267) — механика публикации published-state для NET-3d/3e.
3. Командная инфраструктура `MainViewModel.StartTorAsync` (как исключение с :964 обрабатывается выше) — для NET-3b.
4. `XrayConfig.Build` — listen-адрес не читал напрямую (выведено из RouterService.cs:1011).
5. Полный body `RuntimePlanner.CreatePlan` и `ZapretService.ObservedState`/`IsReady` — читались только точки использования `.ZapretStatus` и :1566.
6. Тесты не запускались (сборки не было), живая система не тронута, наружу не ходили.