<!-- пакет NET-2 · rev-network · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-network · пакет NET-2 (маршруты / DNS / физсеть)

Прочитано целиком: 12 файлов пакета + якоря `LocalListener.cs`, `SystemTunnelHealth.cs`; дополнительно — `TcpListenerRecovery.cs`, `PortStartup.cs`, `TunDiagnosticPolicy.cs`, `VpnHealthMonitorService.cs`, фрагменты `RuntimeCoordinator.cs`. Смещения всех P/Invoke-таблиц сверены ранее (см. «Проверено, находок нет»).

## Находки

---

**NET-2a | P2 | src/NetCat.Network/CorporateDnsGuard.cs:79, 180-196, 206-210 (+ TcpListenerRecovery.cs:18-28)**

**Условия.** Конструктор запускает четыре цикла fire-and-forget и больше их никто не перезапускает:

```csharp
        _ = UdpLoop(direct); _ = UdpLoop(vpn); _ = TcpLoop(direct); _ = TcpLoop(vpn);
```
(CorporateDnsGuard.cs:79)

Внутренний retry-фильтр `UdpLoop` перечисляет конкретные ошибки, внешнее catch глотает всё остальное и **молча завершает петлю** (лога в классе нет вообще):

```csharp
                catch (SocketException e) when (e.SocketErrorCode is
                    SocketError.NoBufferSpaceAvailable or SocketError.ConnectionReset or
                    SocketError.ConnectionRefused or SocketError.NetworkReset or
                    SocketError.NetworkDown or SocketError.Interrupted or SocketError.TryAgain or SocketError.TimedOut)
```
(CorporateDnsGuard.cs:180-183)

```csharp
        catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { }
```
(CorporateDnsGuard.cs:196; то же для `TcpLoop` — :209)

Сценарий: под тем же давлением ресурсов, ради которого написаны `PortStartup`/`SocketResourceExhaustedException`, `ReceiveAsync` возвращает ошибку вне списка (например, `QuotaExceeded`, `HostUnreachable`, `NetworkUnreachable`, `MessageSizeRequired`) — либо любой тип исключения вне `{SocketException, OperationCanceledException, ObjectDisposedException}`. Отдельно: фильтры асимметричны — `TcpListenerRecovery` содержит `ConnectionAborted`, а `UdpLoop` нет:

```csharp
            catch (SocketException e) when (e.SocketErrorCode is
                SocketError.NoBufferSpaceAvailable or SocketError.ConnectionAborted or
                SocketError.ConnectionReset or SocketError.NetworkReset or
                SocketError.NetworkDown or SocketError.Interrupted or SocketError.TryAgain or SocketError.TimedOut)
```
(TcpListenerRecovery.cs:18-21)

**Что сломается.** Умерший `UdpLoop`/`TcpLoop` оставляет порт забинденным, но глухим: запросы sing-box к `DirectPort`/`VpnPort` копятся в буфере и отбрасываются, клиент ждёт таймаут вместо быстрого REFUSED (`Resolve`, :139-164). До пересоздания шлюзов (RouterService.cs:202, сброс :918) корпоративный DNS-путь молчит, а причина не видна ни в одном логе.

**Как опровергнуть.** Конструктор позволяет внедрить `receiveUdp`/`acceptTcp` (:61-65): тест с `receiveUdp`, бросающим `SocketException(HostUnreachable)`, покажет выход петли после первого приёма и отсутствие ответов на последующие запросы; тот же тест с `ConnectionReset` (он в фильтре) — петлю живую.

---

**NET-2b | P2 | src/NetCat.Network/PhysicalNetwork.cs:78, 87-91, 184 (+ RuntimeCoordinator.cs:559-562, RuntimePlanner.cs:43-52)**

**Условия.** Whitelist типов адаптеров — только Ethernet/Wi-Fi:

```csharp
        if (type is not (NetworkInterfaceType.Ethernet or Wireless80211)) return false;
```
(PhysicalNetwork.cs:78, в `IsEligibleUplink`)

```csharp
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or Wireless80211 &&
                        !IsVirtualAdapter(n.Name, n.Description))
            .ToArray();
```
(PhysicalNetwork.cs:87-91, в `Adapters()`)

Сценарий: единственный аплинок — WWAN/LTE-модем (`NetworkInterfaceType.Wwanpp`), адаптер Up, IPv4 и default-маршрут есть. `Capture` получает пустой список кандидатов и:

```csharp
        if (adapter == null) throw new InvalidOperationException("Нет доступного физического IPv4-маршрута по умолчанию.");
```
(PhysicalNetwork.cs:184)

Координатор гасит результат: `catch (InvalidOperationException) { physical = null; }` (RuntimeCoordinator.cs:560) и

```csharp
        physicalNetworkAvailability = physicalUsable ? PhysicalNetworkAvailability.Ready : PhysicalNetworkAvailability.Unavailable;
```
(RuntimeCoordinator.cs:562)

**Что сломается.** Планировщик для любого желаемого компонента останавливает остальное и возвращается к ожиданию:

```csharp
        if (anyDesired && !observed.PhysicalUsable)
```
(RuntimePlanner.cs:43)

```csharp
            actions.Add(new PlanAction(PlanActionType.WaitForPhysicalNetwork, "Ожидание физической сети"));
```
(RuntimePlanner.cs:51)

У пользователя с LTE-аплинком (и без Wi-Fi/Ethernet) туннель, zapret и OpenVPN не поднимаются, хотя интернет работает; явный выбор адаптера в `settings.PhysicalInterface` не спасает — сопоставление с preferred идёт по уже отфильтрованным `candidates` (PhysicalNetwork.cs:156-166). Усугубляется требованием DNS: адаптер без IPv4 DNS тоже роняет съёмку (:187).

**Как опровергнуть.** Машина/ВМ с WWAN-адаптером Up и default-маршрутом: `Adapters()` его не вернёт, `Capture` бросит исключение на :184. Если у всех целевых пользователей есть Ethernet/Wi-Fi — находка не проявляется (тогда это ограничение класса пользователей, а не дефект).

---

**NET-2c | P3 | src/NetCat.Network/NetworkRecovery.cs:278, 280-281, 64-65, 114-115 (+ RouterService.cs:847-848)**

**Условия.** Один статический трекер на всех наблюдателей:

```csharp
    public static TunHealthTracker Tracker { get; } = new();
```
(NetworkRecovery.cs:278)

Трёхаргументный `ReadAsync` запинан на `Running`:

```csharp
    public static Task<RouterHealth> ReadAsync(bool running, int port, bool tun, CancellationToken ct) =>
        ReadAsync(running, port, tun, MainRouterLifecycle.Running, ct);
```
(NetworkRecovery.cs:280-281)

И он mutates'ит общую машину состояний — счётчики подтверждения :64-65, порог `StructuralFailureConfirmationCount` (:59, :115):

```csharp
    private int consecutiveWeakFailures = 0;
    private int consecutiveMissingFailures = 0;
```
(NetworkRecovery.cs:64-65)

```csharp
                consecutiveMissingFailures++;
                if (consecutiveMissingFailures >= StructuralFailureConfirmationCount)
```
(NetworkRecovery.cs:114-115)

Вызов в `RouterService.RefreshNetworkAsync` нужен только для строки лога `NETWORK_REBUILD ... TUN={health}` (:847-848):

```csharp
            var health = await TunnelInspection.ReadAsync(Running, ListenPort, TunActive, ct);
```
(RouterService.cs:847)

Сценарий: любой вызывающий `RefreshNetworkAsync` (в проде сейчас нет — grep по репозиторию даёт только тесты Beta1RuntimeTests.cs:100,106; Candidate9Tests.cs:296-316 фиксирует, что MainViewModel больше не зовёт) или будущий вызывающий во время старта роутера получает оценку с lifecycle=Running, тогда как монитор в этот момент наблюдение пропускает (PhysicalNetworkMonitor.cs:80-82).

**Что сломается.** Скрытая погрешность: счётчик подтверждения инкрементится на вызов, а не на эпоху наблюдения — лишний вызывающий (даже чисто логировочный) может подтвердить `StructuralFailure` одним топологическим наблюдением и рассогласовать порог для монитора; оценка с чужим lifecycle во время Starting/Stopping не подавляется `ExpectedStatus` (NetworkRecovery.cs:224-229). В текущем проде латентно (единственный непрерывный прод-кормилец — монитор, 1 раз/сек, PhysicalNetworkMonitor.cs:69,83).

**Как опровергнуть.** Тест: параллельно с циклом монитора дёрнуть `RefreshNetworkAsync` (или 3-аргументный `ReadAsync` при lifecycle=Starting) и проверить, что `consecutiveMissingFailures` растёт от двух наблюдателей об одном и том же промахе.

---

**NET-2d | P3 | src/NetCat.Network/RouterService.cs:835-843, 865-868, 800-805**

**Условия.** `BlockUnavailableNetworkAsync` вызывается ровно тогда, когда `CaptureBinding` бросил `InvalidOperationException` (адаптер переименован/отключён/без IPv4/без DNS), и использует **старое** имя адаптера:

```csharp
                if (ActivePhysical != null) await BlockUnavailableNetworkAsync(ct);
```
(RouterService.cs:841)

```csharp
            ["outbounds"] = new JsonArray(new JsonObject { ["type"] = "direct", ["tag"] = "unavailable", ["bind_interface"] = ActivePhysical!.Name }),
            ["route"] = new JsonObject { ["rules"] = new JsonArray(new JsonObject { ["action"] = "reject" }), ["final"] = "unavailable", ["default_interface"] = ActivePhysical.Name }
```
(RouterService.cs:865-866)

Далее конфиг проходит `ValidateAsync` (`sing-box check`, :868), ядро стартует, и `WaitPortAsync` на падении процесса:

```csharp
                throw new IOException("Ядро завершилось до запуска: " + output);
```
(RouterService.cs:805)

Сценарий: Wi-Fi-адаптер отключён/переименован, роутер ещё работает на старом `ActivePhysical`. Любое исключение внутри `BlockUnavailableNetworkAsync` (в т.ч. `WaitReleasedAsync` — 6 с на освобождение старого TUN, :870 + NetworkRecovery.cs:312-313) уходит наверх, потому что catch в `RefreshNetworkAsync` обёртывает только `CaptureBinding` (:835-837).

**Что сломается.** Строки :842-843 пропускаются:

```csharp
                ActivePhysical = null;
                Log?.Invoke(RecoveryStatus); Changed?.Invoke(); return false;
```
(RouterService.cs:842-843)

Вызывающий получает исключение вместо `false`, `ActivePhysical` остаётся устаревшим, `Changed` не стреляет; следующий refresh повторяет тот же провал — намерение «preserve interception with a rejecting router» (:839-840) не выполняется именно тогда, когда интерфейс исчез. Замечание честности: сам `RefreshNetworkAsync` в проде сейчас без вызывающих (см. NET-2c), поэтому дефект латентен; поведение `sing-box check`/startup на неизвестном `bind_interface` я не проверял — исключение-убежище верно независимо от него.

**Как опровергнуть.** Тест по образцу Beta1RuntimeTests.cs:90-106: `CaptureBinding` бросает `InvalidOperationException` при `ActivePhysical != null`, ядро blocked-конфига падает →assert, что исключение уходит наружу и `ActivePhysical` не обнулился.

---

## Проверено, находок нет (снимки кандидатов)

- **Смещения MIB-таблиц**: `MIB_IPFORWARD_ROW2` (rowSize=104, поля на 8/12/16/40/44/48/84/88/100 — DefaultRoutes.cs:16-26, RouteTable.cs, согласуется с внутренним источником scripts/verification/Invoke-RouteExperiment.ps1:27-46); v1 `MIB_IPFORWARDROW` 56 байт (DefaultRoutes.cs:44-53: dest@0, mask@4, type@20, ifIndex@16, metric@36); TCP/UDP owner-таблицы в LocalListener.cs (24/56/12/28) — верно.
- **SystemTunnelHealth.cs:70** — `172.29.255.1` совпадает с адресом TUN из единого источника (SingBoxConfig.cs:253-254: `172.29.255.1/30`); `CheckAsync` пересоздаёт HttpClient при смене `HealthSourcePort` (:64-66), поэтому пул отмерших keep-alive-соединений после пересборки TUN не отравляет проверку.
- **GuardedDirectGateway.cs:202** — разбор `is AccessDenied or AddressAlreadyInUse && attempt < 9`: `&&` вне is-выражения, семантика эквивалентна явно скобочной форме в SystemTunnelHealth.cs:38; :213 недостижима (attempt 9 всегда уходит в catch-all с исходным исключением); очистка `sessions` — finally :221.
- **BindSocket** GuardedDirectGateway.cs:124,130 — `IP_UNICAST_IF` в network byte order, `IPV6_UNICAST_IF` в host order — по докам MS; сверено websearch.
- **RuntimePlanner.cs:40** (Empty-план при Unknown) — в проде недостижим: availability выставляется на RuntimeCoordinator.cs:562 до `CreatePlan` (:759) в том же проходе; защитная ветка.
- **CorporateDomainGuard** — lock-free чтение volatile-снимка (:16, :131), линейризующая точка `DispatchAutomatic` (:146-153) согласована с ре-проверкой ревизии в CorporateDnsGuard.Resolve (:149, :156-158).
- **PhysicalNetworkMonitor** — коалесцирующие семафоры + 60-сек поллинг (:11, :21-24, :53, :61-67); структурный сигнал не чаще одного на session revision (:86-88).
- **TcpListenerRecovery.cs:10-28** — ограниченный backoff 100 мс → 1 с, без спина; **GuardedVpnGateway.cs:71-76** — открытый circuit отдаёт SOCKS REP=1 (отказ, а не зависание) — намеренно.
- **DefaultRoutes.Metrics** :34-45 — зондирующий вызов, до 3 попыток, проверка count против ёмкости; `HasIpv6DefaultRoute` — ёмкость не сверяется, но v2-таблица выделяется API целиком.

## Не прочитано (назначено/касательно темы, но не разобрано)

1. **RuntimeCoordinator.cs** — только фрагменты (:20-254, :295-384, :505-634, :745-846, :1062-1091). Не прочитано ≈ :385-505, :635-744, :847-1061, :1092-1600 (исполнение действий плана, `OpenVpnRetryController`, детализация `RequestReconcile`/gate, остаток `PublishTunHealth`).
2. **OpenVpnService.cs** — только :565-602 (`FreePort`/`FreeTcpUdpPort`).
3. **Тесты** — целиком только Beta1Tests.cs:580-624; Beta1RuntimeTests/Candidate9/Candidate17/Candidate21 — grep-строки.
4. **MainViewModel.cs** — только grep-строки (:33, :641-651, :864, :1812).
5. **Старые отчёты о багах** — намеренно не читались (SEC-5.md виден одной grep-строкой).
6. **Секреты** — configs.txt, gateway.json, *.ovpn, .env — не читались (ссылку подписки не воспроизвожу).
7. Файлы вне пакета NET-2 (Subscription*, FrontProxy*, Tor*, Zapret*, OpenVpnRouteJournal/DestinationGateway, ProfileTrafficProbe, TorConnectionDiagnostics) — не читались; предположительно другая тема.
8. Потокобезопасность shared static `IdnMapping` (CorporateDomainGuard.cs:12) при конкурентных `Canonicalize` под двумя разными локами — не проверена (websearch упёрся в лимит запросов; кандидат отброшен как слабый).