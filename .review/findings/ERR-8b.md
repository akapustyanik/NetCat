<!-- пакет ERR-8b · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# ERR-8b — инфраструктура тестов (rev-errors-tests, слепой прогон)

**Назначение пакета.** По `coverage.md:100` ERR-8b = TestIsolation.cs, TestSockets.cs, VerificationHarness.cs, VerificationModel.cs; файла `VerificationHarness.cs` нет — ближайший `VerificationHarnessTests.cs` (прочитан целиком). По пакету добавлены RoutingTests.cs (носитель `FindRoot/ModuleRoot/TestArtifacts`) и ядро partial-фикстуры Candidate32UiAuditTests. Прочитаны целиком: TestIsolation.cs, TestSockets.cs, VerificationModel.cs, VerificationHarnessTests.cs, RoutingTests.cs, Candidate32UiAuditTests.cs, Candidate18NativeCollection.cs, xunit.runner.json, NetCat.Tests.csproj, GlobalTorUiTests.cs (partial), ApplicationMaintenanceTests.cs (partial, 1–89).

**Расхождение с контекстом оркестратора (сверено по коду).** «Пять `..`» нашлось ровно в одном месте — `Candidate10Tests.cs:1148`; остальные FindRoot идут вверх по祖先-каталогам до `NetCat.sln` (см. ERR-8b-b, ERR-8b-d). «Env-override игнорируется» — не подтвердилось: `NETCAT_TEST_MODULE_ROOT` читается и работает (`RoutingTests.cs:13-14`, выставляется в `scripts\verification\Run-NovemberVmTargeted.ps1:58`), но валидации пути не имеет (ERR-8b-d).

---

## Находки

### ERR-8b-a | P2 | TestSockets.cs:71-91, 113-118, 174-187 — «last resort»-блоки недостижимы на главном пути отказа

```csharp
            catch (SocketException) when (i < 49)
            {
                if (i == 10) DrainEphemeralExclusion();
            }
        }
        for (int i = 0; i < 10; i++)
```
и в `ConnectSafeAsync`:
```csharp
            catch (SocketException ex) when ((ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse or SocketError.ConnectionReset or SocketError.ConnectionRefused) && attempt < 49)
```
```csharp
            catch
            {
                tcp.Dispose();
                throw;
            }
        }
        var fallback = new TcpClient();
```

**Условия.** 50-я итерация (`i==49`/`attempt==49`): фильтр `when (i < 49)` ложен → исключение уходит наружу, минуя fallback-блок. В `CreateSafeListener` (строки 76–91) второй цикл и `last.Start()` недостижимы **всегда**: итерация заканчивается только `return` или throw. В `ConnectSafeAsync` fallback (185–187) достижим лишь через `continue` по ошибке bind (фильтр на 165 без условия attempt), но не по ошибке connect. В `CreateSafeUdpClient` fallback (115–118) достижим только через 50×`continue` по owner-check, а при SocketException на i==49 `client` не dispose-ится (тело catch с фильтром не выполняется).

**Что сломается.** ~40 файлов вызовов TestSockets (Beta1RuntimeTests, Candidate17–21, OpenVpnOffNative и др.) при истощении ephemeral-портов получают сырой `SocketException` вместо обещанного graceful-fallback; в UDP-клиенте加上 утечка сокета на последнем шаге. Хелпер молча врёт о своём поведении.

**Как опровергнуть.** Занять 50+ портов подряд (или coverage-отчёт): строки 76–91 не выполняются ни разу; при принудительном исчерпании `CreateSafeListener` бросает, а не возвращает fallback.

---

### ERR-8b-b | P2 | Candidate10Tests.cs:1148-1150 — root пятью `..` + вакуумный assert

```csharp
        var netcatRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var startupCoordPath = Path.Combine(netcatRoot, "src", "NetCat.Network", "StartupCoordinator.cs");
        Assert.False(File.Exists(startupCoordPath), "StartupCoordinator.cs must not exist on disk.");
```

**Условия.** Пять `..` верны только для стандартной глубины `tests\NetCat.Tests\bin\<Config>\net8.0-windows\`. При сборке с `-o` вне репозитория (таковой использован в review-сборке — `coverage.md:113`: `dotnet build ... -o %TEMP%\opencode\netcat-review-build`) или при изменении layout глубины root вычисляется в произвольный каталог.

**Что сломается.** Assert проверяет **отсутствие** файла: при неверном root файл «не найден» → тест проходит вакуумно и не ловит нарушение никогда. Соседние тесты того же прогона в этом сценарии падают с `DirectoryNotFoundException` (FindRoot) — две семантики root в одной сборке.

**Как опровергнуть.** Прогнать тест с `-o` в каталог вне репозитория и создать там `<out>\src\NetCat.Network\StartupCoordinator.cs` — assert не упадёт, хотя «нарушение на диске» есть.

---

### ERR-8b-c | P2 | Candidate32UiAuditTests.cs:34-62 — STA-раннер: исключение после SetResult глотается, мёртвый диспетчер вешает сюиту

```csharp
                    dispatcher.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher);
                    System.Windows.Threading.Dispatcher.Run();
                }
                catch (Exception error) { dispatcher.TrySetException(error); }
```
```csharp
            var target = current is { HasShutdownStarted: false, HasShutdownFinished: false } ? current : dispatcher.Task.GetAwaiter().GetResult();
            return target.InvokeAsync(action).Task.Unwrap();
```

**Условия.** `SetResult` выполняется **до** `Dispatcher.Run()`. Если `Run()` позже падает (необработанное dispatcher-исключение — например, из 1-секундного таймера MainWindow, `MainWindow.xaml.cs:46`), `TrySetException` уже бесполезен (TCS завершён) → исключение исчезает; поток умирает, но `dispatcher.Task` отдаёт мёртвый диспетчер, и каждый последующий `InvokeAsync` становится незавершаемой задачей. У xunit v2 (`NetCat.Tests.csproj`: xunit 2.9.3) таймаутов нет, параллелизация выключена — один зависший тест останавливает все ~60 UI-тестов partial-класса и всё, что после него.

**Что сломается.** Зависание вместо падения: диагностика «suite не заканчивается» без указания причины; исходная ошибка STA-потока не попадает ни в лог, ни в отчёт.

**Как опровергнуть.** Подставить в диспетчер операцию, бросающую вне `InvokeAsync` (или таймер с throw) — наблюдаемо: последующие `Sta.Run`-тесты не завершаются; либо завернуть `Run` в `WaitAsync(5s)` и увидеть Timeout вместо исключения.

---

### ERR-8b-d | P3 | RoutingTests.cs:337, 13-14; Candidate32ReleaseUiTests.cs:25-26; Candidate25Tests.cs:15; VerificationHarnessTests.cs:88 — шесть реализаций root с расходящейся диагностикой

```csharp
    public static string FindRoot() { var d = new DirectoryInfo(AppContext.BaseDirectory); while (d != null && !File.Exists(Path.Combine(d.FullName, "NetCat.sln"))) d = d.Parent; return d?.FullName ?? throw new DirectoryNotFoundException(); }
```
```csharp
        throw new System.IO.DirectoryNotFoundException(
            "Repository root not found.");
```
```csharp
    private static string FindRoot() => RoutingTests.FindRoot();
```
```csharp
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null && !Directory.Exists(Path.Combine(root.FullName,"scripts","verification")))root=root.Parent;
```

**Условия.** Один и тот же «найти корень репозитория» продублирован: RoutingTests.cs:337 (пустое `DirectoryNotFoundException`), три посимвольно одинаковые копии с сообщением «Repository root not found.» (Candidate32ReleaseUiTests.cs:7-27, Candidate32Dev3FunctionalFixTests.cs:8-29, Candidate32RollbackAutoRestartTests.cs:7-28, Candidate32ShellRecoveryTests.cs:7-28 — итого четыре), делегат (Candidate25Tests.cs:15) и шестой вариант — walk по каталогу `scripts/verification` (VerificationHarnessTests.cs:88). Плюс `ModuleRoot` (RoutingTests.cs:13-14) принимает env-путь без проверки существования.

**Что сломается.** Любое изменение layout (переименование sln, перенос) требует правки 4+ копий иначе одновременно; при одинаковом условии — разные сообщения об ошибке; при неверном `NETCAT_TEST_MODULE_ROOT` — непонятные падения глубоко в нативных тестах (`BuiltinTorLifecycleTests.cs:14`). ~120 обращений `RoutingTests.FindRoot/ModuleRoot/TestArtifacts` по тестам.

**Как опровергнуть.** grep-подсчёт реализаций; запустить один тест-копию с переименованным sln — упадёт только копия.

---

### ERR-8b-e | P3 | LifetimeTests.cs:42; Candidate32FinalAuditTests.cs:23-24; FinalCodeAuditTests.cs:27-28 vs Candidate19PreflightTests.cs:17 — две семантики пути к LifetimeProbe

```csharp
    private static string Probe => Path.Combine(RoutingTests.FindRoot(),"tests","NetCat.LifetimeProbe","bin",new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,"net8.0-windows","NetCat.LifetimeProbe.exe");
```
```csharp
            var probe=Path.Combine(RoutingTests.FindRoot(),"tests","NetCat.LifetimeProbe","bin","Release","net8.0-windows","NetCat.LifetimeProbe.exe");
```

**Условия.** Три места выводят имя конфигурации из `BaseDirectory.Parent.Name` (Debug/Release), четвёртое hardcode-ит «Release». На свежем Debug-прогоне (`dotnet test` без `-c Release`) `bin\Release` не существует; при `-o` вне bin выводится мусорное имя («opencode»).

**Что сломается.** Тесты-пробы падают loudly (или — при устаревшем `bin\Release` — молча выполняют **старую** сборку probe-бинарника, расходясь с текущим кодом); расхождение масок means часть сюиты ходит в один probe, часть в другой.

**Как опровергнуть.** Удалить `tests\NetCat.LifetimeProbe\bin\Release` и прогнать Candidate19PreflightTests в Debug — `ProcessHost.RunAsync` не найдёт exe.

---

### ERR-8b-f | P3 | TestSockets.cs:37-57, 10-35 — SafePort щупает не тот эндпоинт; drain только у одного соседа; silent give-up

```csharp
            int p = RandomNumberGenerator.GetInt32(49152, 65536);
            try
            {
                using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
```
```csharp
        using var l = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
```

**Условия.** `SafePort()` без параметра адреса всегда щупает `IPAddress.Loopback` (UDP+TCP), хотя `CreateSafeListener(bind)`/`CreateSafeUdpClient(address)` биндятся на `IPAddress.Any` / `127.0.0.3` (вызовы: Candidate17Tests.cs:151, Candidate26NativeEgressTests.cs:63) — коллизии wildcard-vs-specific и «занято только на другом адресе» не пробируются. Fallback SafePort (54–56) гарантирует лишь TCP-порт, тогда как основной путь — пару UDP+TCP. `DrainEphemeralExclusion` вызывается только из `CreateSafeListener` при `i == 10` (строка 73), в UDP/TCP-соседях — никогда; после 50 неудач молча выходит без сигнала.

**Что сломается.** Редкие гонки bind при исчерпании портов (Hyper-V exclusions) лечатся вслепую; у разных хелперов разная устойчивость — один и тот же отказ даёт то fallback, то exception в зависимости от того, какой хелпер позвал.

**Как опровергнуть.** Забронировать порт на 127.0.0.3 и попросить `CreateSafeUdpClient(127.0.0.3)` — SafePort его не видит; сравнить частоту retry-failures трёх хелперов под нагрузкой.

---

### ERR-8b-g | P3 | RoutingTests.cs:338-345 — TestArtifacts создаёт родителя, но не лист; GUID-каталоги не чистятся

```csharp
        var dir = Path.Combine(FindRoot(), "artifacts", "test-logs");
        Directory.CreateDirectory(dir);
        var result=subPaths.Length == 0 ? dir : Path.Combine([dir, ..subPaths]);
        if(subPaths.Length>0)Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        return result;
```

**Условия.** При `subPaths.Length==0` возвращается созданный каталог; при одном аргументе-каталоге (`TestArtifacts("beta1-evidence")`, Beta1RuntimeTests.cs:110) создаётся только `test-logs`, а сам лист — нет: вызывающий обязан сам делать `Directory.CreateDirectory` (Beta1RuntimeTests.cs:110, Build06Tests.cs:63, Build10Tests.cs:16, Build05Tests.cs:24). Имена с GUID (`AutomaticApplicationUpdateTests.cs:15`, `Build05Tests.cs:24`, `ConnectionLatencyTests.cs:53`) никогда не удаляются: единственное упоминание `test-logs` во всём дереве — строка 340; каталог под `/artifacts/` (.gitignore:7), т.е. копится локально молча.

**Что сломается.** Хелпер с двумя несовместимыми семантиками (лист-файл vs лист-каталог); бесконечный рост `artifacts/test-logs`; новый тест, забывший CreateDirectory, падает с FileNotFound в неочевидном месте.

**Как опровергнуть.** `TestArtifacts("x").Exists == false` после вызова; подсчёт каталогов test-logs после двух полных прогонов.

---

### ERR-8b-h | P3 | TestIsolation.cs:7,17; xunit.runner.json:3-4; Candidate18NativeCollection.cs:7; TrayInteractionTests.cs:14 — параллелизация выключена в четырёх местах, плюс рефлексия с `!`

```csharp
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
```
```json
  "parallelizeTestCollections": false,
  "maxParallelThreads": 1
```
```csharp
[CollectionDefinition("Candidate18 native resources", DisableParallelization = true)]
```
```csharp
        typeof(App).GetProperty(nameof(App.IsSmoke))!.SetValue(null, true);
```

**Условия.** Четыре независимых механизма задают одно и то же (атрибут xunit, runner-json, два CollectionDefinition). Ссылка на `App.IsSmoke` через reflection с `!` — при переименовании свойства ModuleInitializer бросает NullReferenceException, роняя весь assembly-прогон без объяснения.

**Что сломается.** Сейчас — безопасно (все четыре согласованы); риск — рассинхронизация: кто-то удалит json/атрибут, не заметив дублей, и «изоляция» исчезнет молча; NRE в initializer — громкий, но нечитаемый отказ.

**Как опровергнуть.** Удалить по одному источнику и прогнать: поведение не меняется ни один раз — каждый механизм избыточен; переименовать IsSmoke → падение всех тестов с NRE.

---

### ERR-8b-i | P3 | TestIsolation.cs:16-17 + MainViewModel.cs:528,890-895 + MainWindow.xaml.cs:49 — IsSmoke=true глобален: UI-тесты исполняют другую конфигурацию

```csharp
        // Unit fixtures must never start application monitors against the developer's VPN.
        typeof(App).GetProperty(nameof(App.IsSmoke))!.SetValue(null, true);
```
```csharp
            await Task.Delay(App.IsSmoke ? 20 : 150);
```
```csharp
        if (!App.IsSmoke)
        {
            maintenance.Start();
            HealthMonitor.Start();
            TrafficMonitor.StartSampling();
            NetworkMonitor.Start();
```

**Условия.** ModuleInitializer ставит `App.IsSmoke=true` один раз на assembly; private set — вернуть false по-тестово нельзя. Под IsSmoke MainViewModel не стартует maintenance/health/traffic/network/subscriptions, дебаунс ApplyScenarioAsync — 20 мс вместо 150, MainWindow.Loaded — пустой.

**Что сломается.** ~60 UI-тестов проверяют smoke-конфигурацию: тайминговые утверждения, откалиброванные под 20 мс, в проде (150 мс) могут вести себя иначе; ветки `!IsSmoke` продукта в UI-тестах не исполняются никогда. Инфраструктура честно комментирует намерение, но следствие (другая программа) не видно из тестов.

**Как опровергнуть.** grep `IsSmoke` в src — 30 мест; ни один тест не переключает флаг; сравнить поведение ApplyScenarioAsync при 20/150 мс на гонках.

---

### ERR-8b-j | P3 | Candidate32UiAuditTests.cs:9-18 — Dispose глотает ошибку удаления; один класс на 24 файла с non-UI тестами

```csharp
public sealed partial class Candidate32UiAuditTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "NetCat-C32-UI-" + Guid.NewGuid().ToString("N"));

    public Candidate32UiAuditTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch { }
    }
```

**Условия.** На каждый тест (~60 в 24 partial-файлах) создаётся temp-каталог; если любой хендл (SettingsStore/pump MainViewModel) удерживает файл, `Directory.Delete` бросает — `catch { }` проглатывает. Class-имя «UiAudit» при этом содержит и не-UI тесты (TelegramConnectCrashTests.cs:12, ResourceOwnershipTests.cs:123, VpnMonitoringIntervalUiTests.cs:9).

**Что сломается.** Молчаливая аккумуляция `NetCat-C32-UI-*` в %TEMP% при каждой запаркованной ручке; диагностика падений усложняется: 24 файла = один xunit-класс, имя класса не помогает локализовать источник теста.

**Как опровергнуть.** Подсчитать `%TEMP%\NetCat-C32-UI-*` после прогона; заблокировать файл в root во время Dispose — каталог останется.

---

### ERR-8b-k | P3 | Candidate32UiAuditTests.cs:131-142, 200; GlobalTorUiTests.cs:21-23, 38-50 — реальный тайминг как условие прохода

```csharp
                for(
                    var attempt = 0;
                    attempt < 80 &&
```
```csharp
                for (var attempt = 0; attempt < 120 && (vm.Busy || !vm.Logs.Any(x => x.Contains("action=stop-all result=", StringComparison.Ordinal))); attempt++) await Task.Delay(25);
```
```csharp
        await Task.Delay(180);Assert.Equal(10000,value);Assert.True(projection.Coalesced>=9900);Assert.True(projection.Executed<100);
```

**Условия.** Жёсткие потолкиpolling 2 с / 3 с, после которых идут бескомпромиссные assert (`Assert.False(vm.Busy)`, `Assert.Equal("Готово", vm.Status)`); GlobalTorUiTests — чистое реальное время (Delay 180, `Thread.Sleep(180)` в диспетчере, пороги 9900/100/70 мс) и запись 36 PNG в `artifacts/global-tor-ui` каждый прогон (строки 38–50).

**Что сломается.** На загруженной машине/CI: коалесценс-пороги и 2–3-секундные окна дают плавающие падения, не связанные с кодом; артефакты PNG копятся (artifacts не чистится). Хрупкие — verifier будет обходить.

**Как опровергнуть.** Прогнать под параллельной нагрузкой (или со стресс-CPU): `Executed<100` / `MaximumLatencyMilliseconds>=70` — первые кандидаты на flake.

---

### ERR-8b-l | P3 | VerificationModel.cs:279-288 (+ NetCat.VmAcceptance\Program.cs:23, 29) — Validate: `catch { return false; }`

```csharp
        catch { return false; }
```
```csharp
    } catch { Console.WriteLine("InvalidEvidenceRequest"); return 2; }
```

**Условия.** Любая поломка evidence (missing field, не-JSON, исключение Evaluate) превращается в `false` без причины; VmAcceptance печатает «EvidenceInvalid»/«InvalidEvidenceRequest» — битый ввод неотличим от legitimately неконсистентного.

**Что сломается.** Отладка acceptance-evidence в VM: скрипт получает false, но не знает, какое поле сломано; ошибка «репортится не тем способом» (boolean вместо диагностики).

**Как опровергнуть.** Подать evidence с отсутствующим полем — `Validate` вернёт false, стек-трейс исключения потерян; временно заменить catch на лог и сравнить.

---

### ERR-8b-m | P3 | VerificationModel.cs:37-42 vs 34-35 — мёртвый `Tun()` с расходящейся регистрозависимостью

```csharp
    public static JsonObject Tun(string text, bool present) => new()
    {
        ["TunPresent"] = present,
        ["TunDataPathHealthy"] = Regex.IsMatch(text.Split('\n').LastOrDefault(x => x.Contains("TUN_OBSERVE")) ?? "", @"\blocalDataPath=True\b", RegexOptions.IgnoreCase),
```
```csharp
        return line != null && Regex.IsMatch(line, @"\bruntimeLifecycle=Running\b") && Regex.IsMatch(line, @"\bfinalStatus=Healthy\b");
```

**Условия.** Вызовов `VerificationModel.Tun(...)` во всём дереве не найдено (grep по repo и VmAcceptance) — метод мёртв; внутри одного evidence-объекта `TunDataPathHealthy` ищется IgnoreCase, а `TunAuthoritativeHealthy` (через AuthoritativeTun) — case-sensitive.

**Что сломается.** Дублирующая семантика «последняя строка TUN_OBSERVE» в двух местах с разным регистром: если метод оживёт, одно и то же наблюдение может дать contradictory поля; мёртвый код в «shared by the VM collector» модели вводит в заблуждение.

**Как опровергнуть.** grep `Tun(` — ни одного вызова; подать `"tun_observe localdatapath=True"` — IgnoreCase поймает, AuthoritativeTun — нет.

---

### ERR-8b-n | P3 | RoutingTests.cs:169-177 — утверждение о живой сети внутри unit-класса

```csharp
        var snapshot = PhysicalNetwork.Capture("");
        Assert.NotNull(snapshot.Name);
        Assert.True(snapshot.Index > 0);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.Address));
        Assert.False(snapshot.HasIpv6DefaultRoute);
```

**Условия.** `PhysicalNetwork.Capture("")` читает реальную систему: нужен активный адаптер с индексом > 0, ненулевым IPv4-адресом и **отсутствующим** IPv6 default route.

**Что сломается.** На машине с IPv6-рабочей сетью, отвалившимся адаптером или в VM без выходного интерфейса тест падает, не касаясь проверяемой логики `EvaluateUsableIpv6` (соседний тест 178–199 — детерминированный). Хрупкий, verifier обходить.

**Как опровергнуть.** Сеть с IPv6 default route (или `ipconfig` без активного адаптера) — `Assert.False(snapshot.HasIpv6DefaultRoute)` падает.

---

### ERR-8b-o | P3 | VerificationHarnessTests.cs:86-97 — реальный powershell.exe, PATH и 15 секунд

```csharp
        var info=new System.Diagnostics.ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
```
```csharp
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await child.WaitForExitAsync(timeout.Token);
```

**Условия.** Тест запускает `VerificationCollectors.Tests.ps1` через powershell из PATH; по таймауту `WaitForExitAsync` бросает `OperationCanceledException` (не человекочитаемое сообщение); собственный root-walk по `scripts/verification` (строка 88 — шестая реализация root, см. ERR-8b-d).

**Что сломается.** На медленной машине/холодном старте powershell 15 с может не хватить → падение с cancellation вместо диагностики; зависимость от PATH и живого диска. Хрупкий, verifier обходить.

**Как опровергнуть.** `Where.exe powershell` отсутствует в PATH → Win32Exception; искуственный stall ребёнка > 15 с → OperationCanceledException.

---

## Сводка

| ID | Приоритет | Файл(ы) | Линза |
|---|---|---|---|
| ERR-8b-a | P2 | TestSockets.cs | (г)+(в) мёртвый fallback |
| ERR-8b-b | P2 | Candidate10Tests.cs | (а) вакуумный pass |
| ERR-8b-c | P2 | Candidate32UiAuditTests.cs (Sta) | (г)+(д) hang/глотание |
| ERR-8b-d | P3 | RoutingTests.cs + 5 копий | (в) дубли root |
| ERR-8b-e | P3 | LifetimeTests.cs и 3 др. | (в) расхождение probe-пути |
| ERR-8b-f | P3 | TestSockets.cs | (в) семантика SafePort/drain |
| ERR-8b-g | P3 | RoutingTests.cs:338-345 | (б)+(в) artifacts |
| ERR-8b-h | P3 | TestIsolation.cs + 3 конфиг-места | (а) избыточность |
| ERR-8b-i | P3 | TestIsolation.cs + MainViewModel.cs | (а) IsSmoke-конфигурация |
| ERR-8b-j | P3 | Candidate32UiAuditTests.cs | (г)+(б) temp-UTEчка |
| ERR-8b-k | P3 | Candidate32UiAuditTests.cs, GlobalTorUiTests.cs | (д) реальное время |
| ERR-8b-l | P3 | VerificationModel.cs | (г) catch→false |
| ERR-8b-m | P3 | VerificationModel.cs | (в) мёртвый дубль |
| ERR-8b-n | P3 | RoutingTests.cs | (д) живая система |
| ERR-8b-o | P3 | VerificationHarnessTests.cs | (д) powershell/таймаут |

P0/P1 нет: пакет — инфраструктура, всё найденное либо редкое по триггеру (a, c), либо диагностиabilidad/поддержка (остальное).

---

## Назначено, но не прочитано

- **21 из 23 partial-файлов Candidate32UiAuditTests** — только grep/сигнатуры: AppearanceAutosaveTests.cs, AppearanceLayoutTests.cs, ApplicationUpdateHandoffTests.cs, AutomaticApplicationUpdateTests.cs, Candidate32TrafficTruthTests.cs, CodeRecheckRegressionTests.cs, DeletedSubscriptionProfileTests.cs, NovemberFrontUiTests.cs, NovemberHealthTests.cs, ManualRecoverySelectionTests.cs, ModuleUpdateAvailabilityTests.cs, OpenVpnHomeLayoutTests.cs, ResourceOwnershipTests.cs, ResourceUsageTests.cs, RuleSelectionTests.cs, TelegramConnectCrashTests.cs, SubscriptionAliasRegressionTests.cs, TrafficProbeUxTests.cs, UpdateProgressUiTests.cs, TouchpadScrollTests.cs, VpnMonitoringIntervalUiTests.cs (проверены лишь на отсутствие мутабельной статики).
- **Частично**: Candidate10Tests.cs (1138–1162), Candidate32ReleaseUiTests.cs (1–40), Candidate32Dev3FunctionalFixTests.cs (1–30), Candidate32RollbackAutoRestartTests.cs (1–35), Candidate32ShellRecoveryTests.cs (1–35), Candidate32FinalAuditTests.cs (18–37), FinalCodeAuditTests.cs (22–39), LifetimeTests.cs (38–52), Candidate19PreflightTests.cs / Candidate25Tests.cs (grep), TrayInteractionTests.cs (1–40), NetCat.VmAcceptance\Program.cs (1–60), MainViewModel.cs / MainWindow.xaml.cs / App.xaml.cs (фрагменты по IsSmoke), LocalListener.cs (1–60), RuntimePlanner.cs (1–30).
- **VerificationCollectors.Tests.ps1** — существует, не читался (зона ERR-11).
- `VerificationHarness.cs` из coverage.md:100 — файла нет в дереве (взят VerificationHarnessTests.cs).
- Старые отчёты `.review/findings/*.md` — не читались по правилу (одно совпадение grep в CONC-6.md:191 зацепилось случайно).
- Пакеты ERR-8 (probe-проекты) и остальное src — вне此 пакета, не трогались.