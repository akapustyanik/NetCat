<!-- пакет ERR-6 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт ERR-6 (rev-errors-tests, слепой прогон)

**Покрытие:** 30/30 файлов пакета прочитаны целиком. Инфра-контекст подтверждён: `DisableTestParallelization = true` (TestIsolation.cs:7), `App.IsSmoke=true` (TestIsolation.cs:17), `ModuleRoot = env NETCAT_TEST_MODULE_ROOT ?? <root>/bin` (RoutingTests.cs:13-14).

**Сводка по линзам:**
- (а) тавтологии/пустые прогоны: ERR-6a, ERR-6b, ERR-6k, ERR-6m;
- (б) хрупкие: ERR-6c, ERR-6d, ERR-6e, ERR-6r, ERR-6u, ERR-6v;
- (в) проглоченные исключения/ассерты «не тем»: ERR-6f, ERR-6g, ERR-6s;
- (г) дубли/мёртвый код: ERR-6l, ERR-6o, ERR-6p, ERR-6w;
- (д) фикстуры текут: ERR-6h, ERR-6i, ERR-6j.

Позитивом отмечу: секреты в логах закрыты ассертом на токене подписки (SubscriptionAcceptanceTests.cs:118-120 — «Token or query parameters must NOT be present in SafeMessage»), UI-состояния кнопок/отмены покрыты таблично (OpenVpnCancellationTests.cs:74-89), а диагностика в провале завязана на лог координатора (NovemberTunRetryTests.cs:58 — `log.TakeLast(18)` в сообщении).

P0/P1 нет: основной функционал ложным зелёным не защищён; всё ниже — P2/P3.

---

## Находки

**ERR-6a | P2 | tests\NetCat.Tests\PinnedPackageCompatibilityTests.cs:15**
> `        if (!File.Exists(Path.Combine(Previous, "sing-box", "sing-box.exe"))) return;`

Условия: локальный прогон — каталог `artifacts/previous-reviewed-modules` существует только шага CI «Stage previous reviewed package» (.github\workflows\ci.yml:38-53, создание `artifacts/previous-reviewed-modules` на :49-53); на диске его нет (проверено glob-ом: пусто), ни один скрипт его не создаёт (grep по scripts\ пуст).
Что сломается: ложный зелёный — оба теста (`PreviouslyReviewedPinnedPackagesRetainTrustAfterAppUpgrade`, `OldPackageHashesCannotBeMixedWithNewPackageOrTampered` на :25 — тот же `return`) локально проходят с нулём ассертов; регрессия «старый reviewed-пакет теряет доверие после апгрейда приложения» дома не проверяется вовсе, а имя обещает проверку.
Как опровергнуть: на машине без артефакта поставить breakpoint/лог на входе в тест и убедиться, что срабатывает ранний `return`; в CI — что ассерты (:18-19, :41, :48) выполняются.

---

**ERR-6b | P2 | tests\NetCat.Tests\ProcessHostStopAsyncTests.cs:36-37**
> `        Exception? stopError = null;`
> `        try { await host.StopAsync(); } catch (Exception ex) { stopError = ex; }`

Условия: любой тестовый прогон; `stopError` и `sw` (строчка 35) присваиваются, но больше нигде не читаются.
Что сломается: ложный зелёный половины имени — `StopAsyncKillsHungProcessAndReportsTimeoutInsteadOfThrowing`: проверяется только `Assert.IsType<TimeoutException>(observed)` (:41) через ObserverError, а «instead of throwing» не ассертится: если StopAsync снова начнёт бросать (ровно тот регресс, о котором комментарий на :20-21), тест останется зелёным. Мёртвые переменные `stopError`, `sw` — следы недописанного ассерта.
Как опровергнуть: добавить `Assert.Null(stopError)` и прогнать: если StopAsync сейчас бросает, тест покраснеет; если нет — ассерт стоит дёшево.

---

**ERR-6c | P2 | tests\NetCat.Tests\RuntimeTests.cs:47**
> `        using var router = new RouterService(Path.Combine(root, "bin"), RoutingTests.TestArtifacts("runtime-test"));`

Условия: `NETCAT_TEST_MODULE_ROOT` выставлен (infra-контракт пакета: ModuleRoot = env или `<root>/bin`, RoutingTests.cs:13-14). Hardcoded `"bin"` в RuntimeTests.cs: 47, 68, 76, 87, 98, 106, 117 — семь мест; в ProfileSwitchTests.cs: 24, 55, 76 — три. Все остальные ERR-6-файлы (PortStartupTests.cs:30, OpenVpnIndependentNativeTests.cs:41, ServiceRoutesTests.cs:75, StaleAdapterRouteSwitchTests.cs:50, StateTransactionTests.cs:14, OpenVpnLegacyCryptoTests.cs:14 и др.) используют `RoutingTests.ModuleRoot`.
Что сломается: при заданном env рантайм-тесты и тесты переключения профилей проверяют **другой** бинарник (`<root>/bin`), чем остальная сюита (env-бандл): зелёный прогон может относиться к непиннутому бинарю, а расхождение невидимо — это «тихая» расходимость с infra-контрактом пакета.
Как опровергнуть: grep `Path.Combine(root, "bin")|FindRoot(), "bin"` по tests — сравнить со списком пользователей `RoutingTests.ModuleRoot`; выставить env в другую папку и убедиться, что RuntimeTests её не читает.

---

**ERR-6d | P2 | tests\NetCat.Tests\RoutingTests.cs:176**
> `        Assert.False(snapshot.HasIpv6DefaultRoute);`

Условия: `PhysicalNetworkCaptureDetectsUsableIpv6StatusCorrectly` (:170-177) вызывает живой `PhysicalNetwork.Capture("")` (:172) и ассертит, что у **машины разработчика/CI** нет IPv6-default-route. Аналогичная живая зависимость: `IPAddress.Parse(physical.Address)` в ProfileSwitchTests.cs:50-51, ServiceRoutesTests.cs:20, OpenVpnOffNativeTests.cs:30 — бросит при пустом адресе.
Что сломается: хрупкий прогон — машина с IPv6-дефолтом (или Capture, вернувший snapshot с HasIpv6DefaultRoute=true) краснеет без изменения кода; кроме того `Assert.NotNull(snapshot.Name)` (:173) проходит и для пустой строки — ассерт шире имени («DetectsUsableIpv6StatusCorrectly» покрывает только негативную ветку).
Как опровергнуть: прогнать на машине с IPv6-default-route (или временно подменить вывод Capture) — тест покраснеет при корректном коде production.

---

**ERR-6e | P2 | tests\NetCat.Tests\SubscriptionAliasRegressionTests.cs:243**
> `            var expected = (System.Windows.SystemParameters.WheelScrollLines < 0 ? viewer.ViewportHeight * .85 : System.Windows.SystemParameters.WheelScrollLines * 16) / 5d;`

Условия: тест `ComboBoxWheelMovesAPartOfTheListInsteadOfJumpingToTheEnd` (:212-247): `Task.Delay(100)` (:223), `Task.Delay(350)` (:232), циклы доскролла 30×`Task.Delay(50)` (:233, :242), `Environment.TickCount` как timestamp (:230, :239), системный параметр `WheelScrollLines` и жёстко зашитые «16 px на строку» и допуск ±0.2.
Что сломается: хрупкий прогон — при другом значении WheelScrollLines, DPI-масштабировании или загруженном планировщике (параллелизация выключена, сюита длинная) `viewer.VerticalOffset` не попадает в `expected±.2` без изменения поведения кода; `Assert.InRange(viewer.VerticalOffset, 1, Math.Min(120, ...))` (:234) — магия чисел.
Как опровергнуть: выставить WheelScrollLines ≠ 3 (или запустить под нагрузкой) и прогнать theory-кейсы 30/120/1000.

---

**ERR-6f | P2 | tests\NetCat.Tests\OpenVpnOffNativeTests.cs:194-195**
> `        private async Task Run(){try{while(!ct.IsCancellationRequested){using var c=await listener.AcceptTcpClientAsync(stop.Token);Interlocked.Increment(ref Received);var b=new byte[1];await c.GetStream().ReadExactlyAsync(b,stop.Token);await c.GetStream().WriteAsync(b,stop.Token);}}`
> `        catch(Exception e)when(e is IOException or SocketException or OperationCanceledException or ObjectDisposedException){}}`

Условия: `try` охватывает **весь** `while`, а не итерацию: один транзиентный exception (клиент сбросил соединение между read и write; на UDP — классический для Windows отложенный ICMP port-unreachable, всплывающий на ReceiveAsync) убивает фейковый сервер навсегда. Тот же паттерн в `Resolver.Run` (:179-181) и `VpnEndpoint.Run` (:210-211).
Что сломается: хрупкий/непонятный прогон — после смерти Echo все последующие `Request(...)` возвращают false, а после смерти Resolver — `Query` возвращает null; падение возникает в ассертах далеко от причины (:71, :76, :104, :106-107). Вторично: при провалеmid-test ассерта `deadline.Cancel()` (:113) не выполняется, `udpEcho` диспоузится → `udpTask` падает с Unobserved ObjectDisposedException (catch на :28 ловит только OCE/SocketException).
Как опровергнуть: воспроизвести — оборвать TCP-клиент Echo на середине эха и убедиться, что `Received` больше не инкрементируется; либо связать per-attempt try с while.

---

**ERR-6g | P3 | tests\NetCat.Tests\Candidate32UiAuditTests.cs:17**
> `        try { Directory.Delete(root, true); } catch { }`

Условия: общий fixture partial-класса `Candidate32UiAuditTests` (в ERR-6 к нему принадлежат OpenVpnHomeLayoutTests.cs:12, RuleSelectionTests.cs:10, ResourceOwnershipTests.cs:123, ResourceUsageTests.cs:11, SubscriptionAliasRegressionTests.cs:166); каждый тест создаёт `NetCat-C32-UI-<guid>` в %TEMP% (:11-13).
Что сломается: фикстура течёт молча — если любой handle (окно,FileStream,SettingsStore) остаётся открытым, каталог не удаляется, а `catch { }` глотает и сам факт утечки, и причину; накопление в %TEMP% без сигнала.
Как опровергнуть: после полного прогона посчитать каталоги `NetCat-C32-UI-*` в %TEMP% — при утечке их больше нуля.

---

**ERR-6h | P3 | tests\NetCat.Tests\PortStartupTests.cs:61**
> `        Directory.Delete(root,true);`

Условия: очистка вне `finally`: PortStartupTests.cs:61 (после using-блока :56-60), :71 (`if(Directory.Exists(root))...` в конце метода), :86 (в конце); QualityRegressionTests.cs:109 (`RuntimeRollbackRestoresEverySnapshotField` — delete после using-блока :94-108).
Что сломается: при любом провале ассерта внутри теста `NetCat-XrayPort-*`, `NetCat-ProbePort-*`, `NetCat-ManagementPort-*`, `NetCat-Snapshot-*` остаются в %TEMP% — каждая неудачная сессия добавляет мусора (и следующий запуск наследует «грязный» префикс Guid-каталогов).
Как опровергнуть: сделать ассерт внутри `XrayBridgeRetriesWithFreshTcpUdpPort` падающим и проверить наличие каталога после теста.

---

**ERR-6i | P3 | tests\NetCat.Tests\StateTransactionTests.cs:8**
> `    private static string Folder() { var f = RoutingTests.TestArtifacts("state-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(f); return f; }`

Условия: каждый прогон сюиты. Аналогично: StaleAdapterRouteSwitchTests.cs:42-47 (`NewArtifactsRoot` — `stale-adapter-route-<guid>`, не удаляется), ServiceRoutesTests.cs:73 (`service-route-<guid>`), RoutingTests.cs:289/338-345 (`validation`, `TestArtifacts` создаёт каталоги,cleanup нигде), RuntimeTests.cs:47,65,82,106,117.
Что сломается: `artifacts/test-logs` растёт на один каталог на тест без ограничения — накопление мусора между запусками, диагностика в артефактах тонет; ни один тест эти каталоги не удаляет (в отличие от %TEMP%-каталогов, которые удаляются).
Как опровергнуть: посчитать подкаталоги `artifacts/test-logs` до и после двух прогонов — рост на ~число тестов с Guid-суффиксами.

---

**ERR-6j | P3 | tests\NetCat.Tests\OpenVpnOffNativeTests.cs:152**
> `    private static string lastError = "";`

Условия: `IntentionalOffAllowsTrafficAndReenableProtectsPendingGenerationWithoutMainRestart` — Theory с двумя InlineData (Rules/Global, :16-17); xunit создаёт новый экземпляр класса на тест, но `static` переживает оба; `lastError` пишется в `Udp()` (:135, :142, :146) и читается в сообщениях :72, :105, не сбрасываясь на старте теста.
Что сломается: диагностика — провал второго теор-кейса может показать `lastError` от первого (устаревшее сообщение «reply[1]=…»), уводя от реальной причины; глобальное мутабельное состояние в тестовом классе (линза «фикстуры текут»).
Как опровергнуть: прочитать `lastError` в начале теста — сброса нет; смоделировать провал второго кейса и сравнить сообщение.

---

**ERR-6k | P3 | tests\NetCat.Tests\OpenVpnOffNativeTests.cs:230**
> `                            if(destinationPort==53 || destinationPort > 0) {`

Условия: всегда (код в `VpnEndpoint.Serve`).
Что сломается: мёртвая ветка — `destinationPort==53 || destinationPort > 0` эквивалентно `destinationPort > 0` (53 > 0); первая дизъюнкция ничего не меняет, но читается как «отдельная обработка DNS». Тавтология в ассерт-логике фейкового сервера: при `destinationPort==0` ответ не приклеивается — возможно, имелось в виду `>= 0` или отдельная ветка.
Как опровергнуть: прочитать условие вслух; подставить destinationPort=53 и 7 — поведение идентично.

---

**ERR-6l | P3 | tests\NetCat.Tests\RoutingTests.cs:301**
> `        var root = FindRoot(); var zapret = Path.Combine(RoutingTests.ModuleRoot, "zapret"); var file = Path.Combine(zapret, "general (ALT).bat");`

Условия: всегда (`FlowsealStrategiesAreRestrictedToScenarioWithoutExecutingBatch`, :299-307).
Что сломается: мёртвый код — `root` присваивается и не используется (все пути идут от `ModuleRoot`); шум, маскирующий возможную копи-пасту из теста, где `root` нужен.
Как опровергнуть: grep `root` внутри метода :299-307 — других вхождений нет.

---

**ERR-6m | P3 | tests\NetCat.Tests\OpenVpnHomeLayoutTests.cs:39-40**
> `            var output = Environment.GetEnvironmentVariable("NETCAT_TRAY_RENDER_DIR")??Path.Combine(RoutingTests.FindRoot(),"artifacts","global-tor-ui");`
> `            if (output != null)`

Условия: всегда (`HomeHasFourEqualCardsAndIndependentTorAndOpenVpnSwitches`).
Что сломается: мёртвое условие — `??` справа от `GetEnvironmentVariable` гарантирует не-null, `if (output != null)` истинно всегда; фактически тест **всегда** рендерит и пишет 4 PNG в `artifacts/global-tor-ui` (побочный эффект в юнит-тесте, cleanup нет), а ветка «не писать артефакт» недостижима.
Как опровергнуть: прочитать :39 — результат `??` не может быть null; проверить, что PNG перетираются каждым прогоном.

---

**ERR-6n | P3 | tests\NetCat.Tests\StaleAdapterRouteSwitchTests.cs:178**
> `        Assert.Contains("не найден", vm.Status, StringComparison.OrdinalIgnoreCase);`

Условия: любое переформулирование русских статусов/кнопок/summary в production. Семейство: StaleAdapterRouteSwitchTests.cs:102, :112, :217 (`"не найден"`); OpenVpnCancellationTests.cs:21, :69 (`"Отменить подключение"`), :75-79 (InlineData-лейблы кнопок); QualityRegressionTests.cs:123 (`"Voice UDP: автоматически не проверяется"`); SubscriptionAcceptanceTests.cs:41-42, :98-103, :135, :152, :236, :249, :262 (`"повтор через 15 мин"` и пр.); ResourceOwnershipTests.cs:131 (`"Очистить временные ресурсы"`); RuntimeTests.cs:109 (`"port="+port+"&"` — формат Link).
Что сломается: хрупкий прогон — текст становится неявным API: смена формулировки в VM/Summary красит «регрессию» без изменения поведения; обратно — смена поведения без смены текста проходит.
Как опровергнуть: изменить одну русскую строку в MainViewModel/ZapretProbes.Summary — соответствующие тесты краснеют.

---

**ERR-6o | P3 | tests\NetCat.Tests\StaleAdapterRouteSwitchTests.cs:33-39**
> `    private static Task RunStaAsync(Func<Task> action)`
> `    {`
> `        var current = System.Windows.Application.Current?.Dispatcher;`
> `        var target = current is { HasShutdownStarted: false, HasShutdownFinished: false }`
> `            ? current`
> `            : fallbackDispatcher.Value.GetAwaiter().GetResult();`
> `        return target.InvokeAsync(action).Task.Unwrap();`
> `    }`

Условия: всегда — дубль `Candidate32UiAuditTests.Sta.Run` (Candidate32UiAuditTests.cs:57-62, логика «current or fallback» слово в слово) плюс собственный `fallbackDispatcher`-поток (:15-31), независимый от статического STA-потока `Sta` (:32-55).
Что сломается: два常驻ных STA-диспетчера в одной сюите; расхождение поведения незаметно (например, `Application` с Theme.xaml создаётся только в `Sta` (:41-46), а `RunStaAsync` может уйти на `Application.Current` или на «голый» fallback-поток — в зависимости от порядка тестов); дубль нужно править дважды.
Как опровергнуть: сравнить RunStaAsync и Sta.Run бок о бок; логировать, какой диспетчер используется в разных тестах.

---

**ERR-6p | P3 | tests\NetCat.Tests\PortStartupTests.cs:10-23**
> `    private static TcpListener SafeListener()`
> `    {`
> `        for (int i = 0; i < 30; i++)`
> `        {`
> `            try`
> `            {`
> `                int p = TestSockets.SafePort();`
> `                var l = new TcpListener(IPAddress.Loopback, p);`
> `                l.Start();`
> `                return l;`
> `            }`
> `            catch (SocketException) when (i < 29) { }`
> `        }`
> `        throw new InvalidOperationException("Failed to bind SafeListener");`
> `    }`

Условия: всегда — три реализации «занять свободный порт»: здесь (30 попыток, **без** `ExclusiveAddressUse`), ServiceRoutesTests.cs:21-35 (`StartTcp`, 30 попыток, без Exclusive; `StartUdp` :36-51 — с ReuseAddress) и инфраструктурная `TestSockets.CreateSafeListener` (TestSockets.cs:59-92, 50 попыток, `ExclusiveAddressUse = true`, DrainEphemeralExclusion на 10-й итерации).
Что сломается: дубли с расходящейся семантикой — фикс «портов» в TestSockets не доходит до локальных копий (у них другой бюджет и нет ExclusiveAddressUse/Drain); ошибки bind в разных тестах диагностируются по-разному (InvalidOperationException с разными текстами).
Как опровергнуть: сравнить три цикла bind построчно; заменить локальные на TestSockets.CreateSafeListener и прогнать.

---

**ERR-6q | P3 | tests\NetCat.Tests\OpenVpnRetryTests.cs:99**
> `        f.Coordinator.Log=line=>{if(line.StartsWith("PLAN [") && line.Contains("StartOpenVpn")){var c=f.Coordinator.OpenVpnRetryController;var k=f.Coordinator.GetOpenVpnRetryKey(f.Desired.Current,f.Settings,f.Physical.Current);c.RecordAttemptStarted(k,f.Clock.UtcNow);c.RecordFailure(k,OpenVpnFailureClass.DeterministicLocalFatal,"fatal",f.Clock.UtcNow);}};await f.Pass();Assert.Equal(0,f.OpenVpn.Starts);}`

Условия: поведение теста驱动ится текстом лога координатора: тот же приём в OpenVpnCancellationTests.cs:39 (`if(line.StartsWith("PLAN [") && line.Contains("StartOpenVpn"))f.Off();`).
Что сломается: скрытая связь с форматом лога — при смене префикса/структуры PLAN-строки триггер молча перестаёт срабатывать; в обоих тестах это, к счастью, даёт красный прогон (Starts станет 1), но причина провала («лог не тот») неочевидна из сообщения; само по себе — тест, проверяющий контракт строки лога, а не только поведения.
Как опровергнуть: поменять `"PLAN ["` на `"PLAN["` в RuntimeCoordinator — оба теста краснеют.

---

**ERR-6r | P3 | tests\NetCat.Tests\RuntimeTests.cs:122**
> `        await router.SetVpnAsync(new AppSettings(),false).WaitAsync(TimeSpan.FromSeconds(1));`

Условия: `SlowBackgroundProbeDoesNotHoldConnectionControls` (:113-125) — реальный `RouterService` на живом бине, загруженная машина (параллелизация выключена, 207 файлов).
Что сломается: хрупкий прогон — бюджет 1 с в реальном времени: если остановка VPN затянется на ≥1 с, `WaitAsync` бросит TaskCanceledException и тест покраснеет не по теме (изоляция probe от connection controls), а по таймингу.
Как опровергнуть: замерить длительность `SetVpnAsync(stop)` под нагрузкой (или временно увеличить бюджет до 5 с — провал исчезнет).

---

**ERR-6s | P3 | tests\NetCat.Tests\ServiceRoutesTests.cs:129**
> `            foreach(var server in servers.Append(dnsTask)) try{await server;}catch(Exception e)when(e is OperationCanceledException or SocketException or ObjectDisposedException){}`

Условия: `finally` теста `RealRequestsRespectZapretAndTelegramRoutes`; dnsTask (:54-60) парсит DNS без проверки границ (`int end=12;while(q[end]!=0)...` — :56); фильтр finally ловит только OCE/SocketException/ObjectDisposedException.
Что сломается: если dnsTask упал с другим исключением (IndexOutOfRange на кривом/коротком запросе, NullRef), `await server` в finally бросит его **поверх** результата основного ассерта — в trx будет неверная причина провала; тот же риск у `servers`.
Как опровергнуть: подсунуть dns-серверу короткий буфер (<12 байт) и посмотреть, какая exception уходит в отчёт.

---

**ERR-6t | P3 | tests\NetCat.Tests\ProxyHttpClientPoolTests.cs:28-33**
> `            var type = typeof(ModuleUpdater).Assembly.GetType("NetCat.Updater.ProxyHttpClientPool", throwOnError: true)!;`
> `            instance = Activator.CreateInstance(type, new Func<int>(() => Port), new Func<int, HttpClient>(_ =>`
> `            {`
> `                var handler = new Handler(); Handlers.Add(handler); return new(handler);`
> `            }))!;`
> `            acquire = type.GetMethod("Acquire")!;`

Условия: всегда — доступ к internal-типу через строковую рефлексию (вместо InternalsVisibleTo); `GetMethod("Acquire")!` при переименовании даёт NRE на `acquire.Invoke`, а не внятный «method not found».
Что сломается: сопровождаемость — рефакторинг internal API ломает тесты с плохой диагностикой (NRE/MissingMethodException без имени члена); сигнатура конструктора (`Func<int>`, `Func<int,HttpClient>`) зашита строками.
Как опровергнуть: переименовать `Acquire` в черновике — увидеть характер падения.

---

**ERR-6u | P3 | tests\NetCat.Tests\OpenVpnOffNativeTests.cs:121-123**
> `        for (int attempt = 0; attempt < 150; attempt++)`
> `        {`
> `            using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(3));`

Условия: `Udp()` (:116-151) вызывается дважды (:72, :105); каждый attempt — собственный 3-секундный CTS, тестовый `deadline` (75 с, :26) в Udp **не передаётся**.
Что сломается: хрупкий прогон по времени — худший случай ≈150×3.1 с ≈ 465 с на один вызов (при медленных reset-ах sing-box), т.е. два вызова могут превысить объявленный 75-секундный дедлайн в разы; комментарий на :118-120 признаёт, что бюджет уже aumentовался («full10 flaked at 60»).
Как опровергнуть: слинковать `deadline.Token` с per-attempt CTS и прогнать под нагрузкой — суммарное время Udp не превысит 75 с.

---

**ERR-6v | P3 | tests\NetCat.Tests\ResourceUsageTests.cs:60-61**
> `            Assert.True(cachedBytes < 64 * 1024, $"Cached sampler allocated {cachedBytes} bytes.");`
> `            Assert.True(fullBytes > 100 * cachedBytes, $"Full settings: {fullBytes}; cached: {cachedBytes}.");`

Условия: `ResourceAuditTrafficTicksDoNotDecodeAllProfilesAndObserveCommittedChanges` — ассерты в абсолютных байтах аллокаций (`GC.GetAllocatedBytesForCurrentThread`) при 1000 профилях.
Что сломается: хрупкий прогон — бюджет 64 КБ и отношение 100× зависят от рантайма/JIT/GC-режима (server GC, другой TFM, инлайн-решения); аллокационный профиль может сдвинуться без изменения поведения — ложный красный «perfection-guard» теста; обратная сторона — пороги-магия без замера.
Как опровергнуть: прогнать с `NETCAT_RESOURCE_METRICS` (:58-59) и посмотреть запас cachedBytes до 64 КБ на разных рантаймах.

---

**ERR-6w | P3 | tests\NetCat.Tests\ServiceRoutesTests.cs:132**
> `    private static async Task Serve(TcpListener listener,bool socks,string label,CancellationToken ct)`

Условия: всегда — в пакете четыре Varianta фейкового SOCKS/HTTP-сервера с разной семантикой обработки исключений: здесь (per-connection try, :139-160, swallow :159), `ProfileSwitchTests.Serve` (:106-118, one-shot с ассертами внутри), `OpenVpnOffNativeTests.Echo/Resolver/VpnEndpoint` (catch снаружи while — ERR-6f), one-shot serving-task в RuntimeTests (:25-45).
Что сломается: дубль — правка «защиты от reset» в одной копии не доезжает до остальных (урок ERR-6f зафиксирован именно в копии, где catch снаружи цикла); объём кода тестов раздут четырьмя почти одинаковыми протокольными циклами.
Как опровергнуть: сопоставить четыре сервера по locations `try/catch` относительно `while`/`accept`.

---

## Не прочитано

- **Внутри пакета ERR-6:** прочитано всё — 30/30 файлов целиком.
- **Инфраструктура, прочитана частично** (остальное — файлы других пакетов): `Candidate32UiAuditTests.cs` (строки 1-159 из ~: хвост — файл ERR-4), `Candidate12Tests.cs` (1-150; хвост `TestClock.Advance` и тесты класса — ERR-1), `Candidate9Tests.cs` (28-162; `FakeTunnelInspector` обрезан — ERR-1), `ci.yml` (30-68), `MainWindow.xaml.cs` (1170-1194, только `CloseTestWindow`), `MainViewModel.cs` (1690-1719, только `AssertCommittedInvariant`), `RouterService.cs` (13-42, только конструктор), `OpenVpnDestinationLeases.cs` (1-60), `Repositories.cs` (только grep: Timer/IDisposable не найдены).
- **src-файлы, не читались (другие пакеты, но цитировались в находках как контекст):** тела `RuntimeCoordinator`, `ProcessHost`, `OpenVpnService`, `ZapretService`, `SubscriptionMerge`, `SettingsTransaction`, `PortStartup`, `RoutingTraceCapture`, `SystemTunnelHealth`, `TrafficMonitorService`, `OpenVpnDestinationGateway`, `ProfileDisplayNames`, `GeodataCache`, `IconDirectory`, `ColorMath`, `FailoverPolicy`, `NetworkOwner`, `ConnectionLatency`, `SystemPhysicalNetworkProvider`, `OpenVpnConfiguration`, `OpenVpnCryptoScope`, `OpenVpnGenerationMonitor`/`FailureClassifier`, `PhysicalNetwork.Capture`/`EvaluateUsableIpv6`, `RuntimePlanner`, `EffectiveRuntimeConfigBuilder`, `SingBoxConfig`, `ZapretArguments`, `CorporateDomainGuard`, `OpenVpnSidecar`, `OpenVpnDestinationDns`, `OpenVpnRouteJournal`, `TelegramService`.
- **Непроверенные микро-гипотезы (остались в подвешенном состоянии):** создаёт ли `RouterService.EnsureRunningAsync` runtime-каталог до броска в `OpenVpnIndependentRouterTests.cs:149-151` (если да — утечка %TEMP%-каталога; конструктор каталог не создаёт, RouterService.cs:13-29 проверен); пишет ли `OpenVpnDestinationLeases` journal-файл без `AcquireAsync` (судя по :64/:79 — нет, поэтому находка про temp-*.json в ResourceUsageTests.cs:142,154 **снята** как неподтверждённая).
- **По правилам не читались:** `artifacts/` (только glob-существование `previous-reviewed-modules` — пусто), `configs.txt`, `gateway.json`, `*.ovpn`, `docs/`, корневые *.md, старые отчёты в `.review/findings/` (кроме выданного `packets-err.txt`), остальные скрипты (grep только по `previous-reviewed-modules`), `.github/` (кроме ci.yml:30-68).