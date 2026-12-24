<!-- пакет ERR-5 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт ERR-5 — rev-errors-tests, слепой прогон (tests\NetCat.Tests, idx 121–150, 30 файлов)

Инфра-контекст прочитан: `TestIsolation.cs:7` (DisableTestParallelization), `TestIsolation.cs:17` (App.IsSmoke=true), `RoutingTests.cs:13-14` (ModuleRoot = env `NETCAT_TEST_MODULE_ROOT` или `<root>/bin`), `RoutingTests.cs:337-345` (FindRoot/TestArtifacts → `artifacts/test-logs`), `TestSockets.cs` целиком, `Candidate32UiAuditTests.cs:1-80` (partial-класс, temp-root на инстанс, STA-раннер). Все 30 файлов пакета прочитаны целиком; для верификации находок дополнительно прочитаны фрагменты src (PortStartup.cs, NetCatResourceManager.cs, RouterService.cs:690-769, TcpRelay.cs, CorporateDnsGuard.cs — grep) и листинги `bin/`, `artifacts/`.

Итого: **3 находки P2, 27 P3**. Ниже — дословные цитаты (отступы обрезаны, текст строки точный).

## P2 — ложный зелёный / скрытая ошибка

**ERR-5a | P2 | tests\NetCat.Tests\ModuleBundleAcceptanceTests.cs:61,63**
Цитата (стр. 61): `if (!Directory.Exists(original)) original = Path.Combine(RoutingTests.FindRoot(), "bin", "openvpn");`
Цитата (стр. 63): `var current = Path.Combine(RoutingTests.ModuleRoot, "openvpn");`
Условия: в рабочем дереве `artifacts/Protocol-Expansion-Full-Acceptance/` отсутствует (листинг `artifacts/` подтверждает), `NETCAT_TEST_MODULE_ROOT` не задан → `original == current == <root>/bin/openvpn`.
Что сломается: тест `PreservedOpenVpnBundleRemainsByteIdentical` сравнивает каталог с самим собой — детектор битых байтов в сохранённом openvpn-бандле молчит; ложный зелёный при любой порче `bin/openvpn`.
Как опровергнуть: изменить один байт в `bin/openvpn/openvpn.exe` и прогнать тест — он останется зелёным; либо создать `artifacts/Protocol-Expansion-Full-Acceptance/candidate-portable-current/modules/openvpn` — тогда сравнение снова осмысленно.

**ERR-5b | P2 | tests\NetCat.Tests\GlobalTorNativeAcceptanceTests.cs:17-18**
Цитата (стр. 18): `if(!Directory.Exists(root)||!File.Exists(Path.Combine(root,"profiles.json"))||!File.Exists(Path.Combine(root,"tor-bridges.txt")))return;`
Условия: root = `C:\ProgramData\NetCat-Audit-Private` — на этой машине каталога нет (проверено чтением); тест — единственный «приёмочный» Tor-сценарий пакета (14-минутный дедлайн, Trait ExternalTorAcceptance).
Что сломается: на машине без prepared-артефактов весь тест (Tor-only TUN, сохранение Tor-PID между переходами, все Https-стадии) не исполняется ни разу, но проходит — ложный зелёный без единого утверждения; xunit не отличает «пропущено» от «проверено».
Как опровергнуть: `Test-Path C:\ProgramData\NetCat-Audit-Private` → False; либо поставить временный `Assert.Fail` в теле после стр. 18 — тест останется зелёным.

**ERR-5c | P2 | tests\NetCat.Tests\GlobalTorNativeAcceptanceTests.cs:60-61**
Цитата (стр. 60): `try{using var response=await http.GetAsync("https://www.gstatic.com/generate_204",ct);directVpnPayload=response.StatusCode==HttpStatusCode.NoContent;}catch(HttpRequestException){directVpnPayload=false;}catch(OperationCanceledException)when(!ct.IsCancellationRequested){directVpnPayload=false;}`
Цитата (стр. 61): `results.Add(new{Stage="VPN ON / Tor OFF: native direct VPN configuration",DirectVpnPayload=directVpnPayload,ExternalAvailabilityRequired=true});`
Условия: стадия «VPN ON / Tor OFF» — единственная, где результат запроса не проходит через `Https()` (там стр. 35 есть `Assert.Equal(HttpStatusCode.NoContent,...)`); `directVpnPayload` пишется только в evidence-JSON.
Что сломается: если «нативный» direct-VPN payload не работает (или сеть мигает), тест всё равно зелёный — ассерт на последнюю data-plane стадию отсутствует; ложный зелёный для «Tor OFF = direct работает».
Как опровергнуть: grep по файлу — ни одного `Assert` с `directVpnPayload`; достаточно удалить поле из evidence — тест не изменится.

## P3 — хрупкость, тавтологии, дубли, мёртвый код, утечки фикстур

**ERR-5d | P3 | tests\NetCat.Tests\GlobalTorNativeAcceptanceTests.cs:17,19,23-24**
Цитата (стр. 23): `if(!Directory.EnumerateFileSystemEntries(data).Any())foreach(var file in Directory.GetFiles(previous,"*",SearchOption.AllDirectories))`
Условия: постоянное состояние в `ProgramData\NetCat-Audit-Private` (`global-runtime` создаётся, но никогда не удаляется; tor-данные копируются из `vpn-runtime` только если пусто).
Что сломается: фикстура течёт между прогонами — устаревшие `profiles.json`/tor-данные молча используются; результат зависит от того, что осталось на диске после прошлого запуска.
Как опровергнуть: два прогона подряд с намеренно изменённым `profiles.json` — второй прогон использует старое содержимое без предупреждения.

**ERR-5e | P3 | tests\NetCat.Tests\NovemberFrontNativeTests.cs:33-37**
Цитата (стр. 36): `catch(Exception)when(attempt<1){await Task.Delay(1000);}`
Условия: обёртка `RunNative` глотает ЛЮБОЕ исключение первой попытки (включая провалившийся ассерт) и повторяет весь 60-секундный native-конвейер.
Что сломается: хрупкий прогон маскируется — первая причина падения не видна в отчёте (падает только вторая попытка); реальный баг, плавающий по фазе, может «зеленеть» вечно.
Как опровергнуть: временно бросить исключение при attempt==0 — тест останется зелёным, а трейс первой попытки пропадёт.

**ERR-5f | P3 | tests\NetCat.Tests\NovemberSocketTests.cs:63**
Цитата: `pair.Tcp.Stop(); pair.Udp.Dispose(); return Task.FromResult(true);`
Условия: в обеих теориях (`NoBufferSpaceAvailable`, `TooManyOpenSockets`) `startTcp` бросает на первой попытке, а `BindTcpUdpCore` (src\NetCat.Network\PortStartup.cs:128-129) немедля пробрасывает `SocketResourceExhaustedException` — `pair` никогда не присваивается.
Что сломается: мёртвый код — строки недостижимы; читатель может решить, что пара портов освобождается тестом.
Как опровергнуть: удалить строку 63 — файл компилируется и тесты зелёные (подтверждение недостижимости).

**ERR-5g | P3 | tests\NetCat.Tests\NovemberSocketTests.cs:48-59 и 78-89**
Цитата (стр. 49; стр. 79 идентична): `int p = TestSockets.SafePort();`
Условия: блок `for (int i = 0; i < 50; i++) { int p = TestSockets.SafePort(); try { using var probeUdp = ...` дословно продублирован в `ExhaustionIsTypedAndNeverRetriedAsCollision` и `CollisionRetriesKeepExactlyOneOwnedPair`.
Что сломается: дубли — правка бюджета попыток (50) требует синхронных изменений в двух местах; расхождение молча разойдётся.
Как опровергнуть: diff строк 48-59 и 78-89 — совпадают символ в символ.

**ERR-5h | P3 | tests\NetCat.Tests\FullSecurityAuditTests.cs:231-251 и tests\NetCat.Tests\IndependentReAuditTests.cs:283-307**
Цитата (FullSecurityAuditTests.cs:231): `var psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 10 >nul")`
Цитата (IndependentReAuditTests.cs:283): `using var dummyChild = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 10 > nul")`
Условия: NC09 и F08 — один и тот же тест `SocketOwnerInventory.Capture` с валидным/устаревшим временем старта реального `cmd.exe ping`; F08 лишь добавляет case 3.
Что сломается: дубли Coverage — оба теста стартуют реальный процесс и зависят от гонки `child.StartTime` (ping живёт 10 с; если тест-тело затормозит, StartTime бросит InvalidOperationException).
Как опровергнуть: сравнить тела — case 1/2 идентичны; достаточно одного теста с тремя случаями.

**ERR-5i | P3 | tests\NetCat.Tests\ManagedTorGatewayTests.cs:66**
Цитата: `Assert.Equal(10,(await Read(stream,10,ct)).Length);`
Условия: `Read(stream, count)` (стр. 10-11) всегда возвращает `byte[count]`; `.Length==10` истинно по построению.
Что сломается: тавтология — ассерт проверяет не «10 байт payload», а лишь то, что `ReadExactlyAsync` не бросил; имя «PayloadAreRelayed» держится на других ассертах (стр. 67).
Как опровергнуть: заменить на `Assert.True(true)` — поведение теста не изменится.

**ERR-5j | P3 | tests\NetCat.Tests\NovemberLifecycleTests.cs:71**
Цитата: `Assert.InRange(vpn.ReturnPort, 1, 65535);`
Условия: `ReturnPort` — выделенный TCP/UDP-порт, всегда в диапазоне 1..65535.
Что сломается: ассерт почти пуст (ловит только 0/некорректное значение); «canRestart» по сути проверяется одним `Assert.NotNull` (стр. 69).
Как опровергнуть: подменить ReturnPort на любую константу в диапазоне — ассерт зелёный.

**ERR-5k | P3 | tests\NetCat.Tests\NovemberCircuitTests.cs:21-35**
Цитата (стр. 21): `public void TwoHourOutageHasBoundedRecoveryProbesAndNoTimersOrRetryTasks()`
Условия: тело (стр. 22-35) считает permits/messages через injectable `Clock` и ассертит диапазоны [100,130]; ни таймеров, ни Task-ов в тесте не inspected.
Что сломается: имя шире ассертов — регрессия, вернувшая реальные `PeriodicTimer`/retry-задачи внутрь `VpnEndpointCircuit`, останется зелёной ( fake-clock их просто не заметит).
Как опровергнуть: grep тела теста на `Timer|Task.Run|Task\b` — утверждений о задачах/таймерах нет.

**ERR-5l | P3 | tests\NetCat.Tests\GlobalTorUiTests.cs:29,46-50**
Цитата (стр. 29): `public Task ModuleCardFillIsClippedAndRendersRealProgressWithoutHidingSelection(bool light)=>Sta.Run(async()=>`
Цитата (стр. 47): `var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(Path.Combine(target,$"module-fill-{(light?"light":"dark")}-{step.Item2}-{step.Item1}.png"));encoder.Save(file);`
Условия: на каждый прогон (2 темы × 9 шагов × 2 состояния выбора) рисуются и сохраняются ~36-40 PNG в `artifacts/global-tor-ui/`; ни один PNG не читается обратно и не сравнивается.
Что сломается: «Clipped» из имени не проверяется пикселями — только `fill.Percent`/`Visibility`/`IsSelected` (стр. 44-45, 48); регрессия обрезки (clip) пройдёт зелёной; плюс запись ~40 файлов на каждый прогон.
Как опровергнуть: grep файла на чтение PNG обратно (`BitmapDecoder|Image.Open|ReadAllBytes.*png`) — отсутствует.

**ERR-5m | P3 | tests\NetCat.Tests\GlobalTorUiTests.cs:31-32**
Цитата (стр. 31): `using var vm=new MainViewModel(new SettingsStore(root),new());Theme.Apply(light?"#f4f6f8":"#141414","#e000c1");`
Условия: `Theme.Apply` — статическое глобальное состояние; вызывается ДО `try` (стр. 32: `var window=new MainWindow(vm);try`); восстановление `Theme.Apply(new())` — только в `finally` внутри try (стр. 53).
Что сломается: если конструктор `MainWindow` бросит — кастомная тема утечёт во все последующие тесты (параллелизация отключена, порядок алфавитный — следующий UI-тест унаследует `#f4f6f8/#e000c1`).
Как опровергнуть: временно бросить исключение в конструкторе MainWindow — тема не восстановится (finally не достигнут).

**ERR-5n | P3 | tests\NetCat.Tests\GlobalTorUiTests.cs:20-23**
Цитата (стр. 21): `await Task.Delay(180);Assert.Equal(10000,value);Assert.True(projection.Coalesced>=9900);Assert.True(projection.Executed<100);`
Условия: реальные часы: 10000 постов из `Task.Run`, затем ровно 180 мс на то, чтобы dispatcher выполнил ПОСЛЕДНИЙ пост (`value==10000`) и успел выполнить <100 из 10000.
Что сломается: хрупкий прогон под нагрузкой — медленный/занятый STA-поток даёт `value<10000` или `Executed>=100`; плюс `Thread.Sleep(180)` внутри `InvokeAsync` (стр. 22) и порог `>=70` (стр. 23) —wall-clock цепочка из трёх таймигов.
Как опровергнуть: прогнать тест под CPU-нагрузкой (verifier: параллельный stress) — пороги дрожат.

**ERR-5o | P3 | tests\NetCat.Tests\GlobalTorTransitionTests.cs:31**
Цитата (часть стр. 31): `Assert.True(watch.ElapsedMilliseconds<100,$"Request blocked for {watch.ElapsedMilliseconds}ms on native ownership work.");`
Условия: секундомер реального времени против fake-роутера, где `PrepareDomainOwnership` блокируется на 250 мс (стр. 18) — запас 2.5×.
Что сломается: хрупкий прогон — троттлинг/загрузка пула потоков может выдать >100 мс на голом `RequestReconcile`; падение будет выглядеть как регрессия async-поведения, хотя это调度.
Как опровергнуть: запустить тест с принудительным троттлингом процесса — порог дрожит.

**ERR-5p | P3 | tests\NetCat.Tests\FullSecurityAuditTests.cs:377-387**
Цитата (стр. 377-378): `var root = AppContext.BaseDirectory;` / `var files = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories);`
Условия: NC16 часть 1 сканирует на `.key/.pfx/release-key.dpapi/NetCat-Key-Backup` тестовый bin-каталог, хотя сообщения говорят «Release output contains…»; имя теста — «PackageDenylist».
Что сломается: проверка «пакета» на самом деле проверяет выход тестовой сборки — реальный релизный пакет (staging) в части 1 не inspected; случайный `.pfx` в test-bin уронит тест, не имея отношения к релизу.
Как опровергнуть: положить `canary.pfx` в `tests/NetCat.Tests/bin/.../` — тест покраснеет, хотя релиз-пакет не менялся.

**ERR-5q | P3 | tests\NetCat.Tests\FullSecurityAuditTests.cs:132-133**
Цитата: `await Task.Delay(100);` / `Assert.Equal(initialCalls, ensureRunningCalls);`
Условия: отсутствие reconcile доказывается сном в 100 мс (трижды: стр. 132-133, 140-141, 154-155) после `RunResourceMaintenanceAsync`.
Что сломается: «отсутствие по сну» — если планировщик выстрелит позже 100 мс, тест зелёный даже с регрессией (лишний reconcile не заметен); классическая проверка-не-то-способом.
Как опровергнуть: временно заставить cleanup триггерить reconcile с задержкой 500 мс — тест останется зелёным.

**ERR-5r | P3 | tests\NetCat.Tests\IndependentReAuditTests.cs:337 и 447**
Цитата (стр. 337, R01; идентично стр. 447, R03): `service.Dispose();`
Условия: `service.Dispose()` внутри `try`; в `finally` (стр. 339-342, 449-452) только `Directory.Delete(tempRoot, true)`.
Что сломается: при провале любого ассерта между стр. 327-337 TorService не диспоузится (таймеры/handle живут до GC) — утечка фикстуры на красном прогоне; на зелёном не видна.
Как опровергнуть: перенести Dispose в finally — поведение зелёных прогонов не изменится.

**ERR-5s | P3 | tests\NetCat.Tests\IndependentReAuditTests.cs:143-148**
Цитата: `var rawBytes = File.ReadAllBytes(dpapiFile);` / `if (OperatingSystem.IsWindows())` / `{` / `var rawString = System.Text.Encoding.UTF8.GetString(rawBytes);` / `Assert.DoesNotContain("192.0.2.1", rawString);` / `}`
Условия: файл `last-transport.dpapi` — DPAPI-шифртекст; проверка «в шифртексте нет ASCII-подстроки открытого IP» почти всегда истинна; guards `OperatingSystem.IsWindows()` при целевом TFM `net8.0-windows` — мёртвая ветка.
Что сломается: ассерт почти тавтологичен — он поймал бы только регрессию «сохранение в открытом виде»; «шифруется ли вообще» не проверяется (случайный мусор тоже пройдёт).
Как опровергнуть: подставить в dpapi-файл произвольные 200 байт псевдослучайности — `DoesNotContain` зелёный.

**ERR-5t | P3 | tests\NetCat.Tests\IndependentAuditTests.cs:49-54**
Цитата (стр. 50): `var start = source.IndexOf("private async Task RefreshAutostartAsync()", StringComparison.Ordinal);`
Условия: тест читает исходник `MainWindow.xaml.cs` и ассертит отсутствие `ReconcileAsync/SetAsync/UpdateSettingsAsync` в сегменте между двумя сигнатурами (подтверждено: `MainWindow.xaml.cs:950` и `:965` существуют).
Что сломается: хрупкий и частично слепой — рефакторинг сигнатуры/форматирование → `IndexOf` = -1 → `source[start..end]` бросит (красный видно), но если тело уедет в helper-метод, сегмент станет чистым и тест зелёет молча (ложный зелёный).
Как опровергнуть: перенести тело RefreshAutostartAsync в приватный helper — тест останется зелёным при любом содержимом helper-а.

**ERR-5u | P3 | tests\NetCat.Tests\IndependentAuditTests.cs:107,110**
Цитата (стр. 107): `var field = typeof(ProcessHost).GetField("process", BindingFlags.Instance | BindingFlags.NonPublic)!;`
Цитата (стр. 110): `var callbackField = typeof(Process).GetField("_onExited", BindingFlags.Instance | BindingFlags.NonPublic)!;`
Условия: рефлексия в приватное поле ProcessHost И в приватное поле BCL `Process._onExited`.
Что сломается: хрупкий прогон при обновлении рантайма — переименование/удаление `_onExited` в BCL даст MissingFieldException без связи с предметом теста; плюс дуб스트-связность с внутренней структурой ProcessHost.
Как опровергнуть: сменить TFM/рантайм — тест падает на reflection-строке, а не на ассерте.

**ERR-5v | P3 | tests\NetCat.Tests\IndependentAuditTests.cs:143**
Цитата: `Assert.ThrowsAny<Exception>(() => store.SaveDesiredState(new()));`
Условия: `FailedDesiredSavePreservesBackupAndDoesNotOverwriteBrokenPrimary` принимает ЛЮБОЕ исключение (даже аргумент null/не тот тип).
Что сломается: ассерт «не тем» способом — конкретика держится только на последующих проверках файла; регрессия с другим типом ошибки пройдёт.
Как опровергнуть: заменить на `Assert.Throws<IOException>` (или какой тип реален) — при текущем коде пройдёт, если тип совпадает; иначе станет видно, что тип не зафиксирован.

**ERR-5w | P3 | tests\NetCat.Tests\CorporateDnsRecoveryTests.cs:78-83**
Цитата (стр. 83): `Assert.True(captured <= 20);`
Условия: `PersistentReceiveResourceFailureHasBoundedRetryAndDisposalStopsIt` — окно `Task.Delay(150)` реального времени; retry-бэкгофф в `CorporateDnsGuard.cs:169-189` (100 мс, ×2) даёт captured≈2, но НИЖНЕЙ границы нет.
Что сломается: скрытая ошибка — регрессия «цикл retry не запускается вовсе» (captured=0) оставит тест зелёным; проверяется только остановка после Dispose и верхняя граница.
Как опровергнуть: подменить `receiveUdp` на успешный первый вызов (один вызов) — `Assert.True(captured <= 20)` зелёный, «bounded retry» фактически не проверен.

**ERR-5x | P3 | tests\NetCat.Tests\ModuleUpdateAvailabilityTests.cs:85-90**
Цитата (стр. 90): `[InlineData(1, true)]`
Условия: теория `BannerCountsOnlySelectableUpdates` перебирает 5 из 6 комбинаций `(supported ∈ {0,1,2}) × (unapproved ∈ {false,true})` — отсутствует `(2, true)`.
Что сломается: пробел теста — случай «2 доступных + unapproved-записи» (двойной счёт баннера/selection) не покрыт; баг в пересчёте при supported=2&unapproved пройдёт.
Как опровергнуть: добавить `[InlineData(2, true)]` — при текущем коде, вероятно, зелёный, но комбинация впервые исполнится.

**ERR-5y | P3 | tests\NetCat.Tests\LifetimeTests.cs:42,76,96,115,139 и tests\NetCat.Tests\FinalCodeAuditTests.cs:27-28**
Цитата (LifetimeTests.cs:42): `private static string Probe => Path.Combine(RoutingTests.FindRoot(),"tests","NetCat.LifetimeProbe","bin",new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,"net8.0-windows","NetCat.LifetimeProbe.exe");`
Цитата (LifetimeTests.cs:76; идентично 96, 115, 139): `File.Copy(Probe,Path.Combine(bin,"winws.exe"));var strategy=Path.Combine(root,"zapret","general.bat");File.WriteAllText(strategy,"\"%BIN%winws.exe\" --filter-tcp=443 --dpi-desync=fake");`
Условия: подготовка zapret-фикстуры (root/bin/strategy) скопипащена 4 раза; путь к LifetimeProbe с зашитым TFM-сегментом `net8.0-windows` дублируется в FinalCodeAuditTests.cs:27-28 (LifetimeProbe.csproj TFM не задаёт — наследует Directory.Build.props).
Что сломается: дубли — правка fixture-стратегии в 4 местах; смена TFM в Directory.Build.props сломает оба пути молча (FileNotFound на старте процесса).
Как опровергнуть: извлечь общий `ZapretFixture(root)`-хелпер — поведение не изменится; сменить TFM — тесты покраснеют на path-сборке.

**ERR-5z | P3 | tests\NetCat.Tests\NovemberFrontProxyTests.cs:223**
Цитата: `lifetime.Cancel();listener.Stop();try{loop.GetAwaiter().GetResult();Task.WhenAll(clients).GetAwaiter().GetResult();}catch(OperationCanceledException){}`
Условия: `FakeFrontProxy.Dispose` — sync-over-async; `Serve` глотает только IOException/SocketException/OCE/ODE (стр. 219), но `int.Parse(authority[(split+1)..])` (стр. 207) может бросить FormatException — тогда `Task.WhenAll` вернёт AggregateException, который Dispose не поймает.
Что сломается: хрупкий Dispose — один кривой клиентский запрос уронит не тест, а Dispose (второе исключение поверх первого); ретрая нет.
Как опровергнуть: послать прокси запрос с malformed authority — Dispose бросит AggregateException.

**ERR-5aa | P3 | tests\NetCat.Tests\NovemberFrontUiTests.cs:12-19**
Цитата (стр. 12): `var owner=new Window();new System.Windows.Interop.WindowInteropHelper(owner).EnsureHandle();var dialog=new EditorDialog(owner,"synthetic test");`
Условия: `owner`/`dialog` создаются до try/finally (их нет вовсе); `editor.Dispose();dialog.Close();owner.Close()` — только на успехе (стр. 19).
Что сломается: при провале любого ассерта (стр. 15-18) окно owner и dialog утекают в общий STA-поток `Sta` (Candidate32UiAuditTests.cs:32-63) — визуальные хвосты между тестами, возможный рост задержки dispatcher.
Как опровергнуть: завернуть 13-19 в try/finally с `owner.Close()` — красный прогон перестанет течь.

**ERR-5ab | P3 | пять файлов — ассерты по реформатируемому тексту**
Цитаты: FullSecurityAuditTests.cs:318 `Assert.Contains("вывод обрезан", output1);`; ManualRecoverySelectionTests.cs:57 `Assert.Equal("Отключить VPN", vm.VpnButton);`; ModuleUpdateAvailabilityTests.cs:136 `Assert.StartsWith("Доступны обновления: 1.", vm.UpdateNotification);`; NovemberHealthTests.cs:66 `Assert.Contains("проверка доступа не пройдена", status);`; DirectDiagnosticRoutingTests.cs:84 `if (trace != null) { trace.Dispose(); Assert.Contains("outbound/direct", File.ReadAllText(trace.Path)); }`
Условия: русские строки UI/лога и sing-box-теги сравниваются дословно.
Что сломается: хрупкий прогон — переформулировка любой подписи («Отключить VPN» → «Выключить») или формата лога роняет тест без связи с поведением; `MAIN_CORE_EXIT ... unexpected=true` (NovemberCoreLifecycleTests.cs:83-86) — то же самое, хотя там формат, судя по всему, контракт.
Как опровергнуть: изменить одну строку подписи в UI — тест покраснеет при неповторённом поведении.

**ERR-5ac | P3 | tests\NetCat.Tests\LifetimeTests.cs:47,59,74,86,94,111,135,151; DirectDiagnosticRoutingTests.cs:41; GeodataTests.cs:67; ManualRecoverySelectionTests.cs:20**
Цитата (LifetimeTests.cs:47): `var file=RoutingTests.TestArtifacts("publication-"+Guid.NewGuid().ToString("N")+".json");`
Условия: `TestArtifacts` (RoutingTests.cs:338-345) кладёт всё в `<root>/artifacts/test-logs`; GUID-имена не переиспользуются и не удаляются; GlobalTorUiTests.cs:25,38,47 пишут напрямую в `artifacts/` (global-tor-ui/, global-ui-responsiveness.json — оба уже присутствуют в листинге artifacts/).
Что сломается: фикстуры текут — каждый прогон `dotnet test` добавляет в artifacts/ десётки GUID-каталогов и файлов; со временем каталог растёт неограниченно, а «evidence» от прогона N неотличим от прогона M.
Как опровергнуть: листинг `artifacts/test-logs` до и после прогона — прирост без очистки.

**ERR-5ad | P3 | tests\NetCat.Tests\DeletedSubscriptionProfileTests.cs:83; GlobalTorUiTests.cs:13; ManualRecoverySelectionTests.cs:45; ModuleUpdateAvailabilityTests.cs:83; NovemberHealthTests.cs:72; NovemberFrontUiTests.cs:7**
Цитата (DeletedSubscriptionProfileTests.cs:83): `public sealed partial class Candidate32UiAuditTests`
Условия: partial-класс `Candidate32UiAuditTests` разбросан по 6+ файлам (в срезе ERR-5 — шесть; всего в проекте — 24 вхождения по grep); имя файла не совпадает с именем класса; базовый класс — IDisposable с temp-root на инстанс (Candidate32UiAuditTests.cs:11-13), а его Dispose глотает ошибку удаления (Candidate32UiAuditTests.cs:17: `try { Directory.Delete(root, true); } catch { }`).
Что сломается: ложная атрибуция падений — тест из GlobalTorUiTests.cs в отчёте xunit назовётся `Candidate32UiAuditTests.<method>`, поиск падающего по имени файла не сработает; leak при заблокированном temp-каталоге молча проходит.
Как опровергнуть: запустить `dotnet test --filter FullyQualifiedName~GlobalTorUi` — тестов не найдётся, они под именем Candidate32UiAuditTests.

## Сводка по линзам

- **(а) тавтологии/имя шире ассертов**: ERR-5a, 5c, 5i, 5j, 5k, 5l, 5s, 5v.
- **(б) хрупкие**: ERR-5d, 5e, 5h (гонка StartTime), 5n, 5o, 5q, 5t, 5u, 5w, 5z, 5ab (+ GlobalTorNativeAcceptanceTests.cs:27,33 — реальные сеть gstatic и 14-мин дедлайн, слиты в ERR-5b/5c).
- **(в) проглоченные**: ERR-5e (catch-и-retry), 5r (Dispose вне finally), 5z, 5aa; отдельно — Candidate32UiAuditTests.cs:17 (`catch { }` в Dispose).
- **(г) дубли/мёртвый код**: ERR-5f, 5g, 5h, 5y, 5ac.
- **(д) фикстуры текут**: ERR-5d (ProgramData), 5l/5ac (artifacts/), 5m (статическая Theme), 5aa (окна STA), 5ad (temp-root partial-класса).

## Не прочитано

- Хвосты файлов, прочитанных фрагментарно: `Candidate32UiAuditTests.cs:81+`, `RoutingTests.cs:81-329`, `Candidate12Tests.cs:1-89 и 180+` (тела Router/Zapret/OpenVpn-фейков), `MainViewModel.cs`, `MainWindow.xaml.cs` (только grep: RefreshAutostartAsync:950, Autostart_Click:965, CloseTestWindow:1178), `App.xaml.cs` (grep: RunOnDispatcherAsync:268), `RouterService.cs` вне 690-769, `CorporateDnsGuard.cs` (только grep 117-240), `ModuleIntegrity.cs`/`ReviewedRuntimeTrust.cs` (только сигнатуры Acquire).
- src-контракты за ассертами, не вскрывались: `VpnEndpointCircuit`, `SemanticLogCoalescer`, `StateObservationLog`, `TorTransportCache`, `TorService`, `FrontProxyProbe`/`FrontProxyRuntime`, `ManagedTorGateway`, `Geodata`, `ModuleUpdater.IsNewer`, `TcpListenerRecovery`, `SocketStartup`, `SettingsStore` (SaveDesiredState/LoadDesiredState), `AutostartService.ReconcileAsync`, `ZapretUpdatePreflight`, `OpenVpnConfiguration.Prepare`, `UiProjection`/`UiResponsivenessMonitor`, `ModuleProgressFill`.
- Файлы других срезов (ERR-1…4, 6, 7): все, кроме `TestIsolation.cs`, `TestSockets.cs`, `RoutingTests.cs` (фрагменты), `Candidate32UiAuditTests.cs` (фрагмент), `Candidate12Tests.cs` (фрагмент) — читались только как хелперы.
- `docs/`, `scripts/`, содержимое `artifacts/*` (только листинги), `configs.txt`, `gateway.json`, `*.ovpn` — по правилу не читались.
- `dotnet test`/сборка не запускались (shell запрещён) — все выводы статические; листинги `bin/`, `artifacts/`, `C:\ProgramData` — файловые чтения, не запуск приложения.