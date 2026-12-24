<!-- пакет ERR-1 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# Пакет ERR-1 — rev-errors-tests (среза 1–30, качество тестов)

**Сверка списка:** 30 файлов в `.review/findings/packets-err.txt:2` совпадают с разделом ERR-1 в `.review/coverage.md:92`. Прочитаны все 30, плюс контекст: `TestIsolation.cs`, `TestSockets.cs`, `Candidate32UiAuditTests.cs` (фрагмент,fixture partial-класса), `VpnHealthMonitorService.cs:130-259`, grep по `RoutingTests.cs`, `RuntimeCoordinator.cs`, `ApplicationUpdateResumeStore.cs`, `MainViewModel.cs`, `TorService.cs`.

Инфраструктурный контекст, общий для всех находок: параллелизация отключена на уровне сборки (`TestIsolation.cs:7`), `App.IsSmoke=true` через ModuleInitializer (`TestIsolation.cs:17`); native-тесты зависят от `RoutingTests.ModuleRoot` = env `NETCAT_TEST_MODULE_ROOT` или `<root>/bin` (`RoutingTests.cs:13-14`), а артефакты пишутся в `<root>/artifacts/test-logs` (`RoutingTests.cs:338-340`).

---

## Ложный зелёный (P2)

**ERR-1a | P2 | tests\NetCat.Tests\Beta1Tests.cs:711-718**
Цитата (ст.714): `bool isReady = !string.IsNullOrWhiteSpace(invalid.Name) &&`
Условия: `StartupRestoreWaitsForUsableNetwork` вычисляет готовность сети inline-логикой прямо в тесте; ни один production-метод не вызывается (срав.: `PhysicalNetwork.IsUsablePhysicalBinding` дёргается в соседнем `HealthyTunWithoutPhysicalBindingDoesNotReportNetworkRecovered`, Beta1Tests.cs:1106).
Что сломается: ложный зелёный — правка `IsUsablePhysicalBinding` (например, допустить `0.0.0.0` или loopback) не уронит этот тест: он проверяет собственную арифметику теста.
Как опровергнуть: изменить `IsUsablePhysicalBinding` в src на `true` всегда — тест продолжит проходить.

**ERR-1b | P2 | tests\NetCat.Tests\Candidate11Tests.cs:307-322**
Цитата (ст.321): `Assert.True(Math.Abs((otherStartTime - meta.ProcessStartTime).TotalSeconds) > 30);`
Условия: `PidReuseCannotSatisfyOwnerMatch` строит две метки времени и сравнивает их между собой; production-логика владельца (`ZapretService.IsProcessOwned`, которую дёргает аналогичный тест Candidate12Tests.cs:440) здесь не вызывается.
Что сломается: ложный зелёный — баг в `IsProcessOwned` (принятие переиспользованного PID) не заметен: имя теста обещает «PID reuse cannot satisfy owner match», а проверяется только «минута ≠ час».
Как опровергнуть: убрать из теста весь `meta`/`otherStartTime` и оставить `Assert.True(true)` — падений не появится.

**ERR-1c | P2 | tests\NetCat.Tests\Candidate14Tests.cs:130-137**
Цитата (ст.135): `Assert.NotEqual(oldBinding.Address, newBinding.Address);`
Условия: `PhysicalSwitchUsesFreshGatewayAndAddress` сравнивает два вручную собранных `NetworkSnapshot`-литерала; production не вызывается (соседний `PhysicalSwitchUsesFreshInterfaceIndex`, Candidate14Tests.cs:127, вызывает `PhysicalNetwork.HasPhysicalChanged`).
Что сломается: ложный зелёный — сломанная детекция смены шлюза/адреса не уронит тест: `NotEqual("192.168.1.20","10.0.0.20")` истинно всегда.
Как опровергнуть: подменить в тесте `HasPhysicalChanged(oldBinding,newBinding,false)` на первый аргумент — ассерт не изменится.

**ERR-1d | P2 | tests\NetCat.Tests\Beta1Tests.cs:795-811**
Цитата (ст.803-806): `var networkAvailable = false;` / `if (!networkAvailable)` / `{` / `// Temporary failure must not clear desired state`
Условия: в `TemporaryStartupNetworkFailureDoesNotClearDesiredState` ветвление `if` имеет пустое тело с комментарием; фактическая проверка — roundtrip `SaveDesiredState`/`LoadDesiredState`, который уже покрыт `DesiredRuntimeStateSurvivesShutdownCleanup` (Beta1Tests.cs:664-686).
Что сломается: ложный зелёный + дубль: сценарий «сеть недоступна при старте» не моделируется вовсе (никакого «failure» в тесте нет), а падение roundtrip-логики поймает только дубль.
Как опровергнуть: удалить `if (!networkAvailable) { ... }` — тест останется идентично зелёным.

**ERR-1e | P2 | tests\NetCat.Tests\Candidate11Tests.cs:120-135**
Цитата (ст.131-132): `var conv = new RuntimeConvergenceState(true, true, [], null, ConvergencePhase.Converged);` / `typeof(MainViewModel).GetMethod("NotifyState")?.Invoke(vm, null);`
Условия: `NetworkReturnClearsStuckRebuildingUiState` создаёт `conv`, который никогда не используется (в state-machine ничего не записывается), и вызывает `NotifyState` через `GetMethod(...)?.Invoke` — при переименовании метода `?.` молча превращает вызов в no-op. Ассерт `Assert.DoesNotContain("перестраиваю маршруты", vm.VpnStatus)` (ст.134) проверяет статус *свежего* VM.
Что сломается: ложный зелёный — имя обещает «clears stuck rebuilding UI state», но залипшее состояние никогда не создаётся: регрессия в очистке transition-статуса не уронит тест; переименование `NotifyState` тоже.
Как опровергнуть: удалить ст.131-132 целиком — тест продолжит проходить.

**ERR-1f | P2 | tests\NetCat.Tests\Candidate11Tests.cs:749-756**
Цитата (ст.755): `Assert.NotNull(vm.HealthMonitor);`
Условия: `ClosingWindowDoesNotStopVpnHealthMonitor` не закрывает никакого окна — создаёт `MainViewModel` и проверяет, что у него есть `HealthMonitor` (get-only свойство, MainViewModel.cs:772, всегда non-null после конструктора).
Что сломается: ложный зелёный — обещание «закрытие окна не останавливает health-монитор» не проверяется: баг «окно закрыто → монитор остановлен» пройдёт.
Как опровергнуть: заменить тело теста на `Assert.NotNull(new MainViewModel(store, new AppSettings()).HealthMonitor)` — эквивалент.

**ERR-1g | P2 | tests\NetCat.Tests\Candidate10Tests.cs:800-805**
Цитата (ст.803-804): `var wm = new WindowManager();` / `Assert.Null(wm.CurrentWindow);`
Условия: `HiddenAutostartDoesNotConstructMainWindow` — у свежего `WindowManager` `CurrentWindow` null по определению (создаётся только в `GetOrCreateMainWindow`, см. Candidate10Tests.cs:943-945); autostart/скрытый запуск в тесте не участвуют.
Что сломается: ложный зелёный — имя обещает поведение App при скрытом автозапуске, а проверяется инвариант пустого объекта.
Как опровергнуть: заменить на `Assert.Null(new WindowManager().CurrentWindow)` — тест не изменится.

**ERR-1h | P2 | tests\NetCat.Tests\BuiltinTorServiceTests.cs:13-17**
Цитата (ст.15-16): `try { await RunLiveAsync(new(){Enabled=true},"builtin-tor-live",timeoutSeconds:25); }` / `catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException or TorBootstrapUnavailableException) { }`
Условия: `OfficialBundledServiceBootstrapsAndTransfersHttpsWithoutAnyExternalTor` глотает и таймаут (25 с), и `TorBootstrapUnavailableException` (выбрасывается при `TorState.Error`, BuiltinTorServiceTests.cs:44).
Что сломается: ложный зелёный: тор не забутстрапился за 25 с (холодный кэш, медленная сеть, битый мост) — приёмочный тест «ExternalTorAcceptance» всё равно зелёный; ошибка не доходит ни до лога, ни до отчёта.
Как опровергнуть:-feed'нуть `TorService` в состояние Error (или урезать timeoutSeconds до 1) — тест останется пройденным.

**ERR-1i | P2 | tests\NetCat.Tests\BuiltinTorVpnAcceptanceTests.cs:23-26**
Цитата (ст.26): `if(!Directory.Exists(root)||!File.Exists(Path.Combine(root,"profiles.json"))||!File.Exists(Path.Combine(root,"tor-bridges.txt")))return;`
Условия: все три приёмочных теста класса (`BothPrivateVpnServersCarryPayload...`, `ActiveTunRecoversAfterTorCrash...`, `OneHundredProfileSwitches...`, ст.14-22) через `RunScenario` молча выходят при отсутствии приватных файлов в `%ProgramData%\NetCat-Audit-Private`; аналогичный silent skip в `OfficialMoatObfs4Bootstraps...` (BuiltinTorServiceTests.cs:23-24: `if(!File.Exists(path))return Task.CompletedTask;`).
Что сломается: ложный зелёный на чистой машине/CI: приёмка «ничего не проверена» неотличима от «приёмка прошла»; сверху — хрупкая связка с содержимым чужого каталога (`Assert.Equal(2,cases.Length)`, ст.28) и дедлайнами 14-40 минут (ст.39).
Как опровергнуть: переименовать `NetCat-Audit-Private` — три Fact остаются пройденными, не выполнив ни одного TCP-байта.

**ERR-1j | P2 | tests\NetCat.Tests\BuiltinTorLifecycleTests.cs:28-35**
Цитата (ст.35): `Assert.Equal(tor.Executable, fileName ?? tor.Executable);`
Условия: цикл ст.29-34 20 раз пробует прочитать `process.MainModule?.FileName`, глотая исключения (`catch { }`, ст.32); если за 20 попыток не удалось — `fileName == null` и fallback делает ассерт тождественно истинным.
Что сломается: ложный зелёный: проверка «образ процесса = ожидаемый tor.exe» молча отключается именно тогда, когда чтение образа最难 (access denied сразу после старта) — т.е. в подозрительном сценарии.
Как опровергнуть: подставить в тест `fileName` вместо `process.MainModule?.FileName` и сделать его null — ассерт `Equal(tor.Executable, null)` упадёт; текущая форма — нет.

---

## Хрупкость, текстовые ассерты, мёртвый код (P3)

**ERR-1k | P3 | tests\NetCat.Tests\Candidate10Tests.cs:807-868**
Цитата (ст.834-836): `var restoreGuard =` / `source.IndexOf(` / `"if (!IsSmoke && (settings.RestoreConnectionsOnStartup || updateResume != null))",`
Условия: `HiddenAutostartStartsRuntimeReconcile` читает `App.xaml.cs` как текст и ищет четыре точные подстроки (включая пробелы и переносы), затем сравнивает их индексы для проверки порядка.
Что сломается: хрупкий прогон: любой реформат App.xaml.cs (перенос строки, лишний пробел, вынос условия в метод) роняет тест без изменения поведения; порядок строк в файле — не то же самое, что порядок выполнения.
Как опровергнуть: перенести строку `if (!IsSmoke && ...)` в два каскада в App.xaml.cs — тест упадёт, поведение не изменилось.

**ERR-1l | P3 | tests\NetCat.Tests\Candidate14Tests.cs:159-187; Candidate15Tests.cs:207-222; Candidate12Tests.cs:489-497; Beta1Tests.cs:282-291**
Цитаты: Candidate14Tests.cs:163 `Assert.Contains("EnsureMainRouterForPhysicalBinding", source);`; Candidate14Tests.cs:177 `=> Assert.Contains("TextWrapping=\"Wrap\"", File.ReadAllText(Path.Combine(RoutingTests.FindRoot(), "src/NetCat.UI/MainWindow.xaml")));`; Candidate15Tests.cs:211 `Assert.Equal(props.Descendants("CandidateName").Single().Value, BuildIdentity.Candidate);`; Candidate12Tests.cs:494-495 `foreach (var call in new[] { "Router.ApplyAsync(", ... })` / `Assert.DoesNotContain(call, vm);`; Beta1Tests.cs:286 `Assert.DoesNotContain("docs/*.md", buildTestScript);`
Условия: семья ~12 тестов, проверяющих исходный текст (.cs/.xaml/.props) вместо поведения; `Single()` на `CandidateName` (Candidate15Tests.cs:211) жёстко привязан к Directory.Build.props, который по coverage.md:4 имеет незакоммиченные правки.
Что сломается: хрупкий прогон: переименование XAML-атрибута, перестановка tabs, реформат props — падение без регрессии; наоборот, `DoesNotContain("applyRuntime", vm)` (Candidate12Tests.cs:494) пропустит комментарий с этим словом и совнёт `applyRuntimeFoo`.
Как опровергнуть: переименовать `HealthDetails`→`Health` в MainWindow.xaml — поведенческих тестов не заденет, а `MainWindowMarkupBindsHealthDetails` (Candidate14Tests.cs:184) упадёт.

**ERR-1m | P3 | tests\NetCat.Tests\Candidate10Tests.cs:1137-1151; Candidate11Tests.cs:821-855**
Цитаты: Candidate10Tests.cs:1140-1141 `var type = Type.GetType("NetCat.Network.StartupCoordinator, NetCat.Network");` / `Assert.Null(type);`; Candidate10Tests.cs:1150 `Assert.False(File.Exists(startupCoordPath), "StartupCoordinator.cs must not exist on disk.");`; Candidate11Tests.cs:825-826 `var profileSwitchMethod = methods.FirstOrDefault(m => m.Name == "ApplySelectedProfileAsync");` / `Assert.Null(profileSwitchMethod);`
Условия: четыре reflection-теста «метода нет» (Candidate11Tests.cs:821,829,842,850) + два теста на отсутствие `StartupCoordinator` (Candidate10Tests.cs:1137 и 1144), которые дублируют друг друга: оба проверяют одно и то же отсутствие класса, причём второй — ещё и по пути на диске.
Что сломается: ложный зелёный при переименовании: тест ищет конкретное имя метода; переименовал `ApplySelectedProfileAsync` во что угодно — «архитектурный» инвариант по-прежнему зелёный, хотя мутатор мог вернуться под другим именем. Дубль 1137/1144 — один из двух можно считать мёртвым.
Как опровергнуть: добавить в MainViewModel метод `ApplySelectedProfileNowAsync` — ни один из тестов не упадёт.

**ERR-1n | P3 | tests\NetCat.Tests\Candidate10Tests.cs:1144-1151**
Цитата (ст.1148): `var netcatRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));`
Условия: корень репозитория вычисляется пятью `..` от `AppContext.BaseDirectory` — верен только для стандартного `bin/Debug/net8.0-windows` под репозиторием; при сборке в произвольный `-o` (оркестратор собирал в `%TEMP%\opencode\netcat-review-build`, coverage.md:113) путь уходит мимо дерева.
Что сломается: ложный зелёный: `File.Exists(startupCoordPath)` при неверном корне всегда false — тест «StartupCoordinator.cs must not exist» проходит вакуумно, даже если файл существует.
Как опровергнуть: собрать тесты в каталог вне репозитория и вернуть `src/NetCat.Network/StartupCoordinator.cs` — тест не упадёт.

**ERR-1o | P3 | tests\NetCat.Tests\Candidate11Tests.cs:192-201, 203-216, 857-865, 137-151; Candidate10Tests.cs:471-481, 1293-1311; Beta1Tests.cs:777-793**
Цитаты: Candidate11Tests.cs:199-200 `Assert.True(gen3 > gen2);` / `Assert.True(gen2 > gen1);` (NetworkFlapCoalescesBurstEvents — коалесценция не проверяется, только монотонность счётчика); Candidate11Tests.cs:863-864 `long rev = signals.Revision;` / `signals.Signal();` (NetworkMonitorOnlyUpdatesObservationAndRequestsReconcile — reconcile не проверяется); Candidate11Tests.cs:215 `Assert.NotNull(vm.RuntimeCoordinator.CurrentConvergenceState);` (HiddenAutostartNetworkFlapRecoversWithoutMainWindow — единственная проверка «recovers»); Candidate11Tests.cs:150 `Assert.NotEqual("Подключения NetCat восстановлены", vm.VpnStatus);` (FullRecoveryMessageRequiresDesiredSatisfied — NotEqual проходит при любом VpnStatus, включая null после no-op `prop?.SetValue`, ст.147); Candidate10Tests.cs:1309-1310 `Assert.True(snap.DownloadMbps > 0);` (HiddenWindowDoesNotAffectSampling — окна в тесте нет вообще); Candidate10Tests.cs:478-480 `Assert.True(nextRetry > clock.UtcNow);` / `clock.Advance(backoff);` / `Assert.True(clock.UtcNow >= nextRetry);` (RetryUsesFakeClockAndNoRealSleep — проверяет арифметику самого FakeClock); Beta1Tests.cs:787 `machine.BeginRebuilding(machine.Generation);` (StartupRestoreDoesNotRunOnResume — resume-специфики в теле нет).
Условия: имена тестов обещают больше, чем проверяют ассерты; все перечисленные проходят при любом поведении production под своими именами.
Что сломается: ложный зелёный/нечитаемое падение: регрессия в coalescing/reconcile/hidden-window не уронит соответствующий тест; отладка по имени невозможна.
Как опровергнуть: для каждого — заменить тело на `Assert.True(true)`; ни один не «потеряет» падающий сценарий (кроме уже учтённых).

**ERR-1p | P3 | tests\NetCat.Tests\Candidate17Tests.cs:140**
Цитата: `var executable = Path.Combine(RoutingTests.FindRoot(), "bin", "sing-box", "sing-box.exe");`
Условия: native-тесты жёстко прописывают `<root>/bin`, игнорируя env-override `NETCAT_TEST_MODULE_ROOT`, который honoriрует `RoutingTests.ModuleRoot` (RoutingTests.cs:13-14) и который используют соседние native-тесты (Candidate18NativeTests.cs:40 — `new RouterService(RoutingTests.ModuleRoot, Root)`; Build06Tests.cs:66; Beta1RuntimeTests.cs:124).
Что сломается: хрупкий прогон/расхождение: при overridden ModuleRoot один и тот же бинарник в разных тестах берётся из разных мест — версии могут разъехаться, и `MainSingBoxPidStableAcrossOpenVpnOnOff` проверит не тот бинарник, что вся остальная приёмка.
Как опровергнуть: выставить `NETCAT_TEST_MODULE_ROOT` в другой каталог — Candidate18 поедет на нём, Candidate17:140/208/232 — на `<root>/bin`.

**ERR-1q | P3 | tests\NetCat.Tests\AutoSwitchConfirmationTests.cs:47-56**
Цитата (ст.50-53): `var results = new Queue<bool>([true, false, true, false]);` / `monitor.TestProfileFunc = (_, _, _) => Task.FromResult(new DelayResult(results.Dequeue(), 20));` / `await monitor.ProbeOnceAsync(); await monitor.ProbeOnceAsync(); await monitor.ProbeOnceAsync();` / `Assert.Empty(results);`
Условия: заглушка департит ровно один элемент на каждый вызов теста кандидата; число вызовов зависит от политики `FailoverPolicy.ShouldRecover` и цикла подтверждений `VpnHealthMonitorService.TriggerFailoverAsync` (VpnHealthMonitorService.cs:220-242: до 2 подтверждений на кандидата, срабатывание на 2-й и 3-й пробе).
Что сломается: хрупкий прогон «не тем» способом: сдвиг policy (например, cooldown после срабатывания) изменит число департитов → падение с `InvalidOperationException: Queue was empty` внутри заглушки вместо внятного ассерта; либо `Assert.Empty` упадёт с вводящим в заблуждение сообщением.
Как опровергнуть: поменять `FailureThreshold` в Fixture (Candidate12Tests.cs:115) на 1 — паттерн вызовов сменится, тест упадёт не-понятной ошибкой или по ассерту.

**ERR-1r | P3 | tests\NetCat.Tests\Candidate18ReconnectTests.cs:133-135; Candidate18DnsTests.cs:87-88; Candidate12Tests.cs:445-454**
Цитаты: Candidate18ReconnectTests.cs:135 `await Task.Delay(100); Assert.Null(f.Service.Link);` (негативный ассерт после фиксированных 100 мс — проходит, если push ещё не обработан, а не из-за fail-closed); Candidate18DnsTests.cs:88 `var off = await Query(350, 1); Assert.True(off == null || (off[3] & 15) != 0 || off[7] == 0, "OFF returned stale positive DNS answer");` (`off == null` — таймаут тоже «зелёный»: отсутствие ответа ничего не доказывает о stale-answer); Candidate12Tests.cs:452-453 `if (ready) await service.WaitForZapretReadyAsync(TimeSpan.FromSeconds(3), CancellationToken.None);` / `else await Assert.ThrowsAsync<TimeoutException>(() => service.WaitForZapretReadyAsync(TimeSpan.FromMilliseconds(700), CancellationToken.None));` (реальный powershell.exe + окно 700 мс на старте процесса).
Условия: негативные/тайминговые ассерты на живых процессах и сокетах.
Что сломается: хрупкий прогон: под нагрузкой (CI, антивирус) 100 мс/700 мс могут не поспеть — то ложный фейл, то (в случае DNS) ложный зелёный при совсем молчащем DNS.
Как опровергнуть: запустить под cpu-load — `RealReadinessWaitRequiresCaptureMarker(ready:false)` и `ReconnectTransitionFailsClosedUntilNewLinkIsVerified` становятся наиболее вероятными фейлами.

**ERR-1s | P3 | tests\NetCat.Tests\Beta1RuntimeTests.cs:71-77**
Цитата (ст.74): `try { port = TestSockets.SafePort(); server = new TcpListener(IPAddress.Parse(physical.Address), port); server.Start(); break; }`
Условия: 30 попыток bind; если все упали, `server` остаётся `null!` и цикл выходит без break-гарантии.
Что сломается: падает «не тем» способом: вместо внятного «port exhausted» — `NullReferenceException` на ст.80 (`server.AcceptTcpClientAsync`) или позже; диагностика затруднена. Аналогичный паттерн с `resolver` (ст.159-164) и `udp` (ст.198-203) в том же файле.
Как опровергнуть: занять все ephemeral-порты перед тестом — получим NRE вместо SocketException-контекста.

**ERR-1t | P3 | tests\NetCat.Tests\Candidate14Tests.cs:78; BuiltinTorFoundationTests.cs:20; Build10Tests.cs:16; AppearanceAutosaveTests.cs:56; Candidate18NativeTests.cs:90**
Цитаты: Candidate14Tests.cs:78 `private static Candidate12Tests.Fixture RuntimeFixture() => new(new SettingsStore(Path.Combine(Path.GetTempPath(), "NetCat-health-"+Guid.NewGuid().ToString("N"))));` (каталог `NetCat-health-*` никто не удаляет: `Candidate12Tests.Fixture.Dispose` удаляет только Coordinator, Candidate12Tests.cs:128); BuiltinTorFoundationTests.cs:20 `var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Config-"+Guid.NewGuid().ToString("N"));` (класс без IDisposable, каталог течёт); Build10Tests.cs:16 `private static string Folder() { var f = RoutingTests.TestArtifacts("audit-test-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(f); return f; }` (накопление в `artifacts/test-logs` — туда же WriteAllLines证据 в Beta1RuntimeTests.cs:108-109,147-148); AppearanceAutosaveTests.cs:56 `public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }` и Candidate18NativeTests.cs:90 `public void Dispose() { Router.Dispose(); Echo.Stop(); Timeout.Dispose(); Directory.Delete(Root, true); }` — Delete без защиты от locked-файла, тогда как Beta1Tests.cs:27-32 делает retry-цикл с `Thread.Sleep(50)`.
Условия: %TEMP% и artifacts accumulating; Dispose-удаление без retry на Windows (антивирус/отложенное удаление).
Что сломается: хрупкий прогон: locked temp-файл роняет уже пройденный тест через исключение в Dispose (xunit считает это падением); мусорные каталоги копятся между прогонами.
Как опровергнуть: открыть файл из root в Process Explorer до Dispose — `Directory.Delete` бросит IOException, тест помечается failed.

**ERR-1u | P3 | tests\NetCat.Tests\Candidate10Tests.cs:878-913; Candidate32UiAuditTests.cs:32-63; AppearanceLayoutTests.cs:18-23**
Цитата (Candidate10Tests.cs:890-898): `try` / `{` / `var theme = new ResourceDictionary` / `{` / `Source = new Uri("pack://application:,,,/NetCat;component/Theme.xaml", UriKind.Absolute)` / `};` / `Application.Current?.Resources.MergedDictionaries.Add(theme);` / `}` / `catch { }`
Условия: в проекте два независимых STA-бутстрапа с process-wide `Application` (`Sta` в Candidate32UiAuditTests.cs:32-63 и `StaRunner` в Candidate10Tests.cs:878-913); Application создаёт тот, кто раньше; `StaRunner` глотает ошибку загрузки Theme.xaml (`catch { }`, ст.898), тогда как `Sta` — нет. `AppearanceLayoutTests.cs:20` зависит от того, какой из двух бутстрапов победил: `panel.Children.Add(new Button { Content = label, Style = (Style)Application.Current!.FindResource(typeof(Button)) });` — без Theme.xaml `FindResource` бросит исключение.
Что сломается: скрытая связка порядка: если первым стартует StaRunner и загрузка темы в нём молча падает, WPF-тесты среза валятся невнятной ошибкой ресурсов, не связанной с их предметом.
Как опровергнуть: эмулировать падение загрузки темы в StaRunner (например, переименовать pack URI) — AppearanceLayoutTests упадут, Candidate10Tests — нет.

**ERR-1v | P3 | tests\NetCat.Tests\Candidate32UiAuditTests.cs:9 (контекст); AppearanceAutosaveTests.cs:59; AppearanceLayoutTests.cs:11; ApplicationMaintenanceTests.cs:7; AutomaticApplicationUpdateTests.cs:81; ApplicationUpdateHandoffTests.cs:210**
Цитата (Candidate32UiAuditTests.cs:9): `public sealed partial class Candidate32UiAuditTests : IDisposable`
Условия: partial-класс поделён между 25 файлами (grep по `partial class Candidate32UiAuditTests`); в мой срез попадают 5 из них; фикстура (`root`, конструктор с `Directory.CreateDirectory`, `Dispose`, вложенный `Sta`) живёт в файле среза ERR-4.
Что сломается: читаемость ревью и риск рассинхрона: правка фикстуры в одном slice-файле ломает тесты в семи других срезах; ревьюер одного среза видит только часть класса (я — 120 строк из Candidate32UiAuditTests.cs).
Как опровергнуть: grep подтверждает 25 файлов-владельцев partial-класса.

**ERR-1w | P3 | tests\NetCat.Tests\Candidate18FailureTests.cs:114-118**
Цитата (ст.117): `await Assert.ThrowsAnyAsync<Exception>(() => OpenVpnRouteJournal.InstallAsync(path, new("fixture", 42, "10.1.0.2", "10.1.0.1", "10.1.0.53", ["10.1.0.0/16"]), () => [], (_, _) => { calls++; return Task.FromResult((0, "")); }, CancellationToken.None));`
Условия: `RouteJournalWriteFailureHappensBeforeWindowsMutation` принимает *любое* исключение (Trigger: kolizия `journal.next`-каталога), включая баговный NRE/InvalidDataException не по сути.
Что сломается: ложный зелёный: тест «журнал падает до мутации Windows» зелёный при любом типе ошибки; единственная discriminating-часть — `Assert.Equal(0, calls)` (ст.118).
Как опровергнуть: заменить условие на выброс `NotSupportedException` внутри InstallAsync — тест не упадёт.

**ERR-1x | P3 | tests\NetCat.Tests\Candidate18NativeCollection.cs:7-8; TestIsolation.cs:7; Build05Tests.cs:59; Beta1Tests.cs:84, 599**
Цитаты: Candidate18NativeCollection.cs:7 `[CollectionDefinition("Candidate18 native resources", DisableParallelization = true)]` при assembly-level `TestIsolation.cs:7` `[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]` (collection-определение избыточно); Build05Tests.cs:59 `var root=RoutingTests.FindRoot();var handler=new HangingHandler();using var service=new FakeZapret(RoutingTests.ModuleRoot,...` (локальная переменная `root` в методе ст.57-65 не используется — мёртвый код); Beta1Tests.cs:84 и :599 `if (!OperatingSystem.IsWindows()) return;` — мёртвая защита: проект таргетирует `net8.0-windows` (MAP.md:5), ветка недостижима, а «пропуск» при не-Windows выглядел бы как зелёный skip.
Условия: мёртвые/дублирующие конструкции.
Что сломается: ничего не падает — шум: мёртвая ветка `IsWindows` создаёт иллюзию skip-поведения, Unused-переменная `root` — иллюзию зависимости от FindRoot.
Как опровергнуть: grep по `root` в теле `ZapretCanCancelPendingHttpWithoutWaitingForTestTimeout` — использований нет.

---

## Хрупкие live-тесты (отдельно для verifier; P3)

**ERR-1y | P3 | сводный список живых зависимостей среза**
Условия: эти тесты нельзя прогонять детерминированно без обхода (сеть/диски/реестр/реальные бинарники/тайминги):
- Реальные процессы и порт-биндинг: Beta1RuntimeTests.cs:66-110 (sing-box + `PhysicalNetwork.Capture()`, дедлайн 30 с), :111-125, :127-153, :154-225 (sing-box check/run, UDP-резолверы); Beta1Tests.cs:81-106 (настоящий Task Scheduler через schtasks), :596-618 (живая таблица маршрутов, `routes.Take(2)`); Build06Tests.cs:56-68 (xray `-test`), Build08Tests.cs:50-67 (sing-box check), Build10Tests.cs:106-138 (loopback-сокеты, окно 20-3999 мс);
- Tor: BuiltinTorFoundationTests.cs:38-65 (tor.exe + control-port, 20 с), BuiltinTorLifecycleTests.cs:10-48 (крах tor, 25 с), BuiltinTorServiceTests.cs:27-56 (bootstrap + `https://www.gstatic.com/generate_204`, до 480 с), BuiltinTorVpnAcceptanceTests.cs:14-128 (ProgramData-фикстуры, 14-40 мин);
- Candidate17Tests.cs:135-188, :205-227, :229-279 (sing-box/xray/sidecar, reflection в приватные поля `core`/`xray`/`backend`, `Task.Delay(250)` — ст.167);
- Candidate18DnsTests.cs:45-99, Candidate18NativeTests.cs:92-289 (реальные ядра, 60-с фикс-дедлайн, reflection `GetField("openVpnSidecar")` — ст.28);
- WPF/STA: Candidate10Tests.cs:915-986 (окна/трей), все тесты в `Sta.Run` из пяти partial-файлов среза (окна MainWindow на shared STA-потоке);
- PowerShell-процессы: Candidate12Tests.cs:445-454, :606-617.
Что сломается: хрупкий прогон — фейлы от среды (нет `bin/sing-box.exe`, нет сети для gstatic, занятые порты, schtasks-политики), а не от регрессии.
Как опровергнуть: verifier обходит их прогоном с `NETCAT_TEST_MODULE_ROOT` и без сети; ожидаемые кандидаты на flake — BuiltinTor* (внешняя сеть) и Candidate12Tests powershell-timing (ERR-1r).

---

## Проверено и НЕ явилось находкой

- `ApplicationUpdateHandoffTests.cs:24` (`Assert.DoesNotContain("TelegramEnabled", Encoding.UTF8.GetString(File.ReadAllBytes(file)))`) — проверка осмысленна: билет пишется через `ProtectedData.Protect` (ApplicationUpdateResumeStore.cs:39), т.е. ассерт ловит регрессию «тикет записан plaintext».
- `Candidate18ReconnectTests.cs:28-53` — фикстура с PowerShell-транскриптом и точной границей route-table: образцовая изоляция (реальный процесс при контролируемом выводе), исключений не глотает.
- `Candidate16Tests.cs`, `AppearanceTests.cs` (seeded `Random(92741)`, ст.18) — детерминированы, находок нет.
- Гонки между классами исключены assembly-level последовательностью (TestIsolation.cs:7); глобальное состояние (`App.IsSmoke`, `PhysicalNetwork.PhysicalGeneration`, `GeodataCache.Shared`) в ассертах этого среза используется только на монотонность.

---

## Не прочитано

- **Срез ERR-1: прочитано 30/30** — недочётов нет.
- **Контекст, фрагментами ( belonged к другим срезам, читал выборочно под находки):** `Candidate32UiAuditTests.cs` — строки 1-120 (файл длиннее, усё ERR-4); `RoutingTests.cs` — только grep-определения `FindRoot`/`ModuleRoot`/`TestArtifacts` (ст.13-14, 337-340); `VpnHealthMonitorService.cs` — строки 130-259 + grep (для анализа очереди в ERR-1q); `RuntimeCoordinator.cs`, `MainViewModel.cs`, `TorService.cs`, `ApplicationUpdateResumeStore.cs` — точечные grep (сеттеры/видимость).
- **Хелперы других срезов, на которые ссылается срез, но которые я не читал:** `Candidate9Tests.cs` (Fake*-рантаймы, `CreateCoordinator`), `Candidate26RouteFixture.cs` / `Candidate26NativeRoutes.cs` (используются Candidate17Tests.cs:141 и Candidate18NativeTests.cs:48), `NovemberFrontProxyTests.cs` (используется BuiltinTorPolicyTests.cs:34), `ModuleUpdateAvailabilityTests.cs` (используется ApplicationUpdateHandoffTests.cs:173). Не читал — потому что относятся к ERR-3/4/5/6 и нужны только как сигнатуры.
- По правилам: старые отчёты, `configs.txt`, `artifacts/`, README/docs — не читались.