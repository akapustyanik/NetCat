<!-- пакет ERR-4 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт ERR-4 (rev-errors-tests, срез #4: idx 91–120)

Прочитаны все 30 файлов среза целиком. Сквозные проверки — по production-коду (ZapretService, MainViewModel, MainWindow.xaml.cs, App.xaml.cs, SettingsStore, LocalListener, RouterService, PublisherCertificateTrust), по инфраструктуре тестов (TestIsolation.cs, TestSockets.cs, Candidate18NativeCollection.cs, xunit.runner.json) и по кросс-срезным хелперам (Candidate12Tests.cs, OpenVpnRetryTests.cs:7-58, TrafficProbeUxTests.cs, Candidate26RouteFixture.cs, Candidate26NativeRoutes.cs).

## Согласованность фикстур (запрошено оркестратором)

- **`Candidate32UiAuditTests`** (partial, 24 файла по всему каталогу; в моём срезе — `Candidate32UiAuditTests.cs`, `Candidate32TrafficTruthTests.cs:39`, `CodeRecheckRegressionTests.cs:32`): конструктор (`Candidate32UiAuditTests.cs:13`), `Dispose` (`:15-18`), поле `root` (`:11`) и вложенный `Sta` (`:32-63`) объявлены **ровно по одному разу** — grep `public Candidate32UiAuditTests\(` даёт 1 совпадение, второй `Dispose` в классе отсутствует. Файлы-партиалы в срезе используют `root`/`Sta.Run` без переобъявлений — **конфликта нет**. Единственный дефект фикстуры — `Dispose` с `catch { }` (см. ERR-4p).
- **`Candidate32TrafficAndDisplayTests`** (partial, 3 файла: `Candidate32TrafficAndDisplayTests.cs:15`, `Candidate32TrafficTruthTests.cs:7`, `TrafficProbeUxTests.cs:26`): IDisposable нет, `TrafficFixture` создаётся per-test — согласованно.
- **`Candidate9Tests`** Fake*-рантаймы и `CreateCoordinator` — `internal`, используются Beta1Tests, Candidate10Tests, `Candidate12Tests.Fixture` (Candidate12Tests.cs:101,107), `OpenVpnBehaviorFixture` (OpenVpnRetryTests.cs:39-40) — кросс-срезные потребители есть, дублирует их Candidate8Tests (ERR-4o).
- **`Candidate26RouteFixture.cs` / `Candidate26NativeRoutes.cs`** — фактически **не в моём срезе** (packets-err.txt: idx 63, 65 → ERR-3); файлы среза на них ссылаются только из Candidate17–21, 26*. Прочитаны по запросу оркестратора, находок по ним не даю (чужая линза).

## Находки P2

**ERR-4a | P2 | tests\NetCat.Tests\Candidate8Tests.cs:242-251**
```csharp
        void OnExistingSignal()
        {
            logs.Add("SHOW_AND_FOCUS");
        }

        OnExistingSignal();

        Assert.Single(logs);
        Assert.Equal("SHOW_AND_FOCUS", logs[0]);
        Assert.Equal(0, restoreCount);
```
Условия: всегда. Тест `SecondLaunchOnlyShowsExistingInstance` (имя об IPC второго запуска — `NetworkOwner` SHOW/EXIT) не вызывает **ни одной строки production**: `OnExistingSignal` — локальная функция, `restoreCount` никогда не мутируется, `Assert.Equal(0, restoreCount)` истинен по построению. Сломается: ложный зелёный — регрессия второго запуска не ловится никогда. Опроверить: grep тела теста на типы production — ни одного; сломав `NetworkOwner.ShowExistingAsync`, тест останется зелёным.

**ERR-4b | P2 | tests\NetCat.Tests\Candidate8Tests.cs:555-561** (и :570-576)
```csharp
        var inspector = new FakeTunnelInspector
        {
            // First 2 inspections return structural failure, 3rd returns ready
            StructuralFailureSequence = new Queue<bool>([true, true, false])
        };

        var result = await inspector.WaitForTunReadyAsync(() => true, () => 1080, true, TimeSpan.FromSeconds(5), CancellationToken.None);
```
Условия: всегда. Тесты `TransientTunNotReadyDoesNotTriggerRecovery` / `TunTimeoutDoesTriggerRecovery` вызывают метод **фейка** (`FakeTunnelInspector.WaitForTunReadyAsync` с собственным циклом опроса — Candidate8Tests.cs:165-180), RuntimeCoordinator не создаётся. Сломается: ложный зелёный — проверяется логика очереди внутри фейка, а не поведение координатора («trigger recovery» в именах не подтверждается). Опроверить: удалить `WaitForTunReadyAsync` из вызовов production-координатора — оба теста останутся зелёными.

**ERR-4c | P2 | tests\NetCat.Tests\Candidate8Tests.cs:706-710**
```csharp
        bool acceptedWithout = isPrivate || profileWithoutOptIn.AllowPublicPushedRoutes;
        bool acceptedWith = isPrivate || profileWithOptIn.AllowPublicPushedRoutes;

        Assert.False(acceptedWithout);
        Assert.True(acceptedWith);
```
Условия: всегда. Тест `PublicPushedRouteRequiresExplicitOptIn` вычисляетCombining-правило `isPrivate || optIn` **у себя в теле**: из production вызываются только `TryGetContiguousCidr`, `GetCanonicalNetwork`, `IsPrefixContainedInAllowedRanges` (:697-700), а сама комбинация с opt-in — локальная копия. Сломается: ложный зелёный при изменении production-правила приёма маршрута. Опроверить: найти в src аналог `AllowPublicPushedRoutes`-комбинации и изменить его — тест не покраснеет.

**ERR-4d | P2 | tests\NetCat.Tests\Candidate8Tests.cs:734-736**
```csharp
        // When starting with a non-existent binary or failing verification, it throws IOException
        await Assert.ThrowsAnyAsync<Exception>(() => openVpn.StartAsync(profile, "1.1.1.1", CancellationToken.None));
        Assert.False(openVpn.Running);
```
Условия: `OpenVpnService("dummy-openvpn.exe", ...)` — бинарника нет (:720), так что исключение прилетает **до** проверки маршрутов, ради которых сделан `CaptureRouteTableOverride = () => Array.Empty<RouteRow>()` (:723). Сломается: скрытая ошибка — `ThrowsAnyAsync<Exception>` принимает любое исключение (включая NRE/FileNotFound не о том); комментарий сам признаёт двусмысленность («non-existent binary **or** failing verification»). Имя обещает «PushedRouteVerificationFailureFailsOpenVpnFinalization». Опроверить: заменить `ThrowsAnyAsync<Exception>` на `ThrowsAsync<IOException>` — если упадёт, ассерт был «не тем» способом.

**ERR-4e | P2 | tests\NetCat.Tests\Candidate32RecoveryTests.cs:139-152**
```csharp
        StrategyResult? best = null;
        var evaluated = new List<StrategyResult>();
        foreach (var c in new[] { candidate1, candidate2 })
        {
            evaluated.Add(c);
            c.Passed = validation.Accepted;
            if (c.Passed)
            {
                best = c;
                break;
            }
        }

        Assert.Single(evaluated);
```
Условия: всегда. Тест `AcceptedZapretStrategyEndsScanEarly` зеркалит production-цикл в своём теле: ранний выход — собственный `break` теста, а не `ZapretService.cs:540` (`if (candidate.Passed && stopAfterFirstAccepted) break;`), который тест не выполняет. `Assert.False(candidate2.Passed)` (:155) проверяет дефолтное значение до `break`. Сломается: ложный зелёный — уберите в production `stopAfterFirstAccepted`-branch — тест останется зелёным. Опроверить: grep теста на `ZapretService` — вызывается только `ZapretStrategyValidation.Evaluate` (:133), сам цикл — копия.

**ERR-4f | P2 | tests\NetCat.Tests\Candidate32RecoveryTests.cs:205-214**
```csharp
            // Should trigger controlled cancellation and wait without throwing "Дождитесь завершения теста"
            try
            {
                await vm.InstallPreparedModuleAsync(release, CancellationToken.None);
            }
            catch (Exception ex)
            {
                // It may fail on missing prepared payload, but must NOT fail on "Дождитесь завершения теста"
                Assert.DoesNotContain("Дождитесь завершения теста", ex.Message);
            }
```
Условия: `InstallPreparedModuleAsync` бросает **любое** исключение (prepared-payload намеренно нет). Сломается: скрытая ошибка — catch-all принимает NRE, FileNotFound и т.п.; из «queued-or-cancels» остаётся только отсутствие одного сообщения и `Assert.False(vm.TestsBusy)` (:216). Опроверить: подставить в catch `Assert.IsType<InvalidOperationException>` или логировать `ex.GetType()` — станет видно, какие типы проходят молча.

**ERR-4g | P2 | tests\NetCat.Tests\Candidate9Tests.cs:302-303** (и :315-316)
```csharp
        // Assert that MonitorNetworkAsync does NOT call Router.RefreshNetworkAsync
        Assert.DoesNotContain("Router.RefreshNetworkAsync(settings, false, \"network change\"", vmCs);
```
Условия: всегда. Тесты `NetworkMonitorNeverCallsRouterDirectly` / `TunWatchdogNeverCallsRouterDirectly` — текстовые: негативный ассерт завязан на **точный пробельный вид** строки вызова в MainViewModel.cs. Сломается: хрупкий прогон в обе стороны — перенос строки/аргумент внутри вызова делает `DoesNotContain` истинным (ложный зелёный при живом вызове), переформатирование строки краснит без изменения поведения. Опроверить: переписать вызов в MainViewModel.cs в одну строку иначе — тест переключится без семантического изменения.

**ERR-4h | P2 | tests\NetCat.Tests\Candidate32ReleaseUiTests.cs:110-113** (и :51-53)
```csharp
        Assert.True(restore >= 0);
        Assert.True(reconcile > restore);
        Assert.True(autostart > reconcile);
        Assert.True(hidden > autostart);
```
Условия: всегда. Оба теста файла — grep по исходникам: `NetCatUpdateRowExposesGitHubRepositoryLink` проверяет наличие подстрок в MainWindow.xaml/.cs (:51-73, все анкоры сейчас существуют: MainWindow.xaml:151-160, MainWindow.xaml.cs:635-659), `HiddenAutostartRequestsReconcileBeforePresentation` — **порядок вхождений** в текст App.xaml.cs (:159<:161<:179<:253). Сломается: хрупкий прогон/ложный зелёный — поведение (открытие ссылки, reconcile до презентации) ни разу не исполняется; перестановка строк в App.xaml.cs краснит тест при корректной логике. Опроверить: переместить `RequestReconcile(ReconcileReason.Startup)` выше условия restore — тест покраснеет без смены поведения.

**ERR-4i | P2 | tests\NetCat.Tests\Candidate32RollbackAutoRestartTests.cs:112-115**
```csharp
        Assert.True(
            block.Split(
                "Updater.Rollback(",
                StringSplitOptions.None).Length >= 3);
```
Условия: всегда. `FailedRollbackCanSwapOriginalVersionBack` **считает вхождения текстового токена** в срезе исходника (:98-110), а не исполняет rollback. Сломается: ложный зелёный (токен дублируется по другой причине) и ложный красный (рефакторинг условия `Updater.Rollback(` → `Rollback(`). Опроверить: добавить комментарий с текстом `Updater.Rollback(` в блок — `Length` вырастет без изменения кода.

**ERR-4j | P2 | tests\NetCat.Tests\Candidate32RollbackAutoRestartTests.cs:186-196**
```csharp
        Assert.Contains(
            "telegramWasRunning",
            source);

        Assert.Contains(
            "Telegram.StopAsync()",
            source);

        Assert.Contains(
            "Telegram.StartAsync(",
            source);
```
Условия: `source` — **весь** MainViewModel.cs (~2036 строк), не блок rollback. Токены `telegramWasRunning`/`Telegram.StopAsync()` встречаются и в пути установки (MainViewModel.cs:1223, 1227), и в rollback-пути (:1311+). Сломается: ложный зелёный — `TelegramRollbackPreservesRunningIntent` проходит, даже если rollback полностью потеряет сохранение running intent (достаточно инсталляционного пути). Опроверить: удалить `telegramWasRunning` только из `RollbackModuleAsync` (:1311-1444) — тест останется зелёным.

**ERR-4k | P2 | tests\NetCat.Tests\Candidate32ShellRecoveryTests.cs:209-217** (дубль :45-67)
```csharp
        // UAC-enabled elevated machines must retain the hardened
        // unelevated handoff paths.
        Assert.Contains(
            "CreateProcessWithTokenW",
            source);

        Assert.Contains(
            "OpenViaDesktopCom",
            source);
```
Условия: всегда. Все 5 тестов файла — текстовые grep по ExplorerDesktopShell.cs/MainWindow.xaml(.cs); ни один не исполняет shell-handoff. `CreateProcessWithTokenW`/`OpenViaDesktopCom` проверяются **дважды** (:45-47, :61-63 и :211-217). Сломается: ложный зелёный (мёртвый `OpenViaDesktopCom` проходит), ложный красный при переименовании приватного метода. Опроверить: сделать `OpenViaDesktopCom` недостижимым — тесты зелёные.

**ERR-4l | P2 | tests\NetCat.Tests\Candidate32UpdaterRecoveryTests.cs:248-250**
```csharp
        Assert.Contains(
            "ex.NativeErrorCode is 6 or 87 or 1168",
            source);
```
Условия: всегда. `HelperRecoveryReleasesLockBeforeRestart` — текстовый тест :214-255: проверяет порядок `IndexOf` трёх строк и **литерал выражения** `6 or 87 or 1168`. Сломается: ложный красный при выносе кодов ошибок в именованные константы; ложный зелёный — порядок «lock released before restart» текстовый, не исполненный. Опроверить: переписать условие через константы — тест покраснеет без смены поведения.

## Находки P3

**ERR-4m | P3 | tests\NetCat.Tests\ConnectionLatencyTests.cs:64-65**
```csharp
        listener.Stop();
        try { await serving; } catch { }
```
Условия: assert-ы внутри `Task.Run`-сервера (:39 `Assert.Equal(3, command[3]);`, :41 hostname, :45 `GET /probe`) падают в faulted-task. Сломается: диагностируемость — исключение глотается, падение видно только через косвенный ассерт результата (:66-68); сообщение «Expected success=…» не укажет на реальный сбой сокета-сервера. Опроверить: подменить hostname в probe —败 сбудется «не тем» сообщением.

**ERR-4n | P3 | tests\NetCat.Tests\Candidate32ReleaseUiTests.cs:7-27** (копии: Candidate32RollbackAutoRestartTests.cs:7-28, Candidate32ShellRecoveryTests.cs:7-28, инлайн Candidate32TrafficAndDisplayTests.cs:74-76; канон — RoutingTests.cs:337)
```csharp
    private static string FindRoot()
```
Условия: `FindRoot` продублирован 4 полными телами в срезе + инлайн-вариант + канонический `RoutingTests.FindRoot()` (контракт delegate-копии виден в Candidate25Tests.cs:15 `private static string FindRoot() => RoutingTests.FindRoot();`). Сломается: расхождение сообщений об ошибке (`DirectoryNotFoundException("Repository root not found.")` vs `?? throw new DirectoryNotFoundException()` в RoutingTests.cs:337) и 5 мест правки при изменении логики. Опроверить: grep `FindRoot()` — 6 объявлений.

**ERR-4o | P3 | tests\NetCat.Tests\Candidate8Tests.cs:26-212 vs Candidate9Tests.cs:28-210**
```csharp
        public bool IsUsable(NetworkSnapshot? snapshot) => Usable && PhysicalNetwork.IsUsablePhysicalBinding(snapshot);
```
(в Candidate9Tests.cs:154: `public bool IsUsable(NetworkSnapshot? snapshot) => Usable && snapshot != null;`)
Условия: одинаковые имена фейков (`FakeDesiredProvider`, `FakeRouterRuntime`, `FakeZapretRuntime`, `FakeOpenVpnRuntime`, `FakePhysicalProvider`, `FakeTunnelInspector`, `CreateCoordinator`) при **расходящейся семантике**: `IsUsable` (выше), `FakeTunnelInspector` (Candidate8:149-181 — очередь+поллинг, Candidate9:159-176 — мгновенный). Кросс-срезные потребители (Candidate12Tests.Fixture, OpenVpnBehaviorFixture, Beta1Tests) используют версию Candidate9. Сломается: правка одной копии не доезжает до другой; читатель принимает их за эквивалент. Опроверить: diff блоков 26-212 обоих файлов.

**ERR-4p | P3 | tests\NetCat.Tests\Candidate32UiAuditTests.cs:15-18**
```csharp
    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch { }
    }
```
Условия: в срезе сосуществуют 4 стратегии уборки: `catch { }` (UiAuditTests.cs:17, Candidate8Tests.cs:22-23, Candidate9Tests.cs:24-25, CleanupStopAndTorExitRegressionTests.cs:21), без catch (`Candidate32UpdaterInstallTrustTests.cs:29-30`, `Candidate32UpstreamRuntimeTrustTests.cs:18-19`, `Candidate32VersionSelectionTests.cs:32-33`), delete вне finally (`ComponentInstallJournalRecoverAllTests.cs:36` — при упавшем assert каталог утекает), `vm.Dispose()` не в finally (Candidate9Tests.cs:240). Сломается: при заблокированном.temp-файле — либо молчаливая утечка (catch{}), либо IOException из Dispose как «ошибка теста»; при красном assert — утечка каталога/VM. Опроверить: grep `Directory.Delete(root` — 4 варианта обёртки.

**ERR-4q | P3 | tests\NetCat.Tests\Candidate32UpdaterRecoveryTests.cs:13-14**
```csharp
        var root = RoutingTests.TestArtifacts(
            "c32-cleanup-" + Guid.NewGuid().ToString("N"));
```
Условия: `TestArtifacts` (RoutingTests.cs:338-345) создаёт каталоги в `artifacts/test-logs` и **никогда не удаляет**; с GUID-суффиксом каждый прогон добавляет новые: :13, :115, :158 и ConnectionLatencyTests.cs:53. Сломается: накопление на диске между прогнами (artifacts/ не чистится тестами). Опроверить: list `artifacts\test-logs` после двух прогонов.

**ERR-4r | P3 | tests\NetCat.Tests\Candidate32RecoveryTests.cs:28**
```csharp
            var gate = (SemaphoreSlim)typeof(ZapretService).GetField("gate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(zapret)!;
```
Условия: рефлексия по приватным членам в срезе — `gate` (Candidate32RecoveryTests.cs:28), `ExecuteReconcilePassAsync`/`loopTask` (Candidate32RetryOwnershipTests.cs:27-28, :72), `ClassifyTarget` (Candidate32TrafficAndDisplayTests.cs:65-66), `PublishSettingsCore` (Candidate32TrafficTruthTests.cs:65), `VerifiedWorker` (Candidate32TrafficTruthTests.cs:170-172), `ContainsAndReleaseCertificates` (CertificateResourceTests.cs:22-23), `snapshot` (CleanupStopAndTorExitRegressionTests.cs:171). Сломается: при переименовании — `NullReferenceException` на `!` без указания, что именно переименовали; падение непонятно. Опроверить: переименовать любое из полей — red будет NRE.

**ERR-4s | P3 | tests\NetCat.Tests\Candidate32RecoveryTests.cs:279**
```csharp
        Assert.Equal("Обновление найдено, но ещё не одобрено издателем NetCat", check.Status);
```
Условия: точные русские строки в ассертах — также Candidate32RecoveryTests.cs:71,108,213,285,296-298; Candidate32UiAuditTests.cs:158-160 (`"Готово"`); CleanupStopAndTorExitRegressionTests.cs:73,225-227; Candidate9Tests.cs (через MainWindow.xaml.cs:1031 `VM.Status == "Готово"`). Сломается: ложный красный при переформулировке любой подписи в production. Опроверить: поменять текст статуса в production — тесты покраснеют без смены поведения.

**ERR-4t | P3 | tests\NetCat.Tests\Candidate8Tests.cs:226-227**
```csharp
        for (int i = 0; i < 40 && coordinator.CurrentRestoreState != StartupRestoreState.Completed; i++)
            await Task.Delay(25);
```
Условия: реальное время в поллинге — также Candidate32UiAuditTests.cs:131-142 (80×25 мс), :179 (20×25), :200 (120×25), Candidate32RetryOwnershipTests.cs:82-86 (3 с), Candidate32TrafficAndDisplayTests.cs:155 (`await Task.Delay(150);`), ConnectionLatencyTests.cs:67 (`Assert.InRange(result.Milliseconds, 90, 3999);`). Сломается: флаки-прогон на загруженной машине (бюджет 1–3 с); у `WaitUntil` при таймауте — тусклый `TaskCanceledException` без имени предиката. Опроверить: прогон под нагрузкой / CPU-throttle.

**ERR-4u | P3 | tests\NetCat.Tests\Candidate32NaiveAcceptanceTests.cs:58**
```csharp
            Assert.DoesNotContain("naive.example.com",System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder,"settings.dpapi"))));
```
Условия: `settings.dpapi` — файл, **целиком** зашифрованный DPAPI (SettingsStore.cs:48-51 `ProtectedData.Unprotect(File.ReadAllBytes(file), ...)`), поэтому в байтах нет никогда никакого плейнтекста. То же в Candidate32UnifiedSubscriptionTests.cs:140. Сломается: ложный зелёный — ассерт проходит при любом содержимом, включая «секрет вообще не сохранён»; ловит только регрессию «файл стал плейнтекстом». Опроверить: убрать OutboundJson из settings — ассерт仍 зелёный.

**ERR-4v | P3 | tests\NetCat.Tests\Candidate32UdpOwnershipTests.cs:53-55**
```csharp
            catch (SocketException) when (i < 29) { }
        }
        using var u = udp ?? new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
```
Условия: цикл `for (i=0..29)` либо `break` с установленным `udp` (:50-51), либо на i=29 исключение уходит наружу (фильтр `when (i < 29)` лжёт). Сломается: мёртвый код — фолбэк `udp ?? new UdpClient(...)` недостижим; при исчерпании 30 попыток тест падает сырым SocketException вместо внятного сообщения. Опроверить: coverage/чтение — ветка `??` неисполнима.

**ERR-4w | P3 | tests\NetCat.Tests\Candidate32UiAuditTests.cs:205**
```csharp
                Assert.Contains(vm.Logs, x => x.Contains("action=stop-all result=", StringComparison.Ordinal));
```
Условия: имя теста `JournalRetryAndStopClicksHaveExactlyOneTerminalResult` (:190) обещает «ровно один терминальный результат», но ассерт — `Contains` по префиксу. Сломается: ложный зелёный при двойном клике/повторе (две строки `result=` пройдут); для retry проверяется только `result=` без ok/failed (:203). Опроверить: кликнуть StopAll дважды — тест仍 зелёный.

**ERR-4x | P3 | tests\NetCat.Tests\Candidate32NaiveAcceptanceTests.cs:29**
```csharp
            var check=await ProcessHost.RunAsync(Path.Combine(RoutingTests.ModuleRoot,"sing-box","sing-box.exe"),["check","-c",file],stop.Token);
```
Условия: живая система — бинарники `bin/` (или `NETCAT_TEST_MODULE_ROOT`, RoutingTests.cs:13-14): NaiveAcceptanceTests.cs:29, TuicAcceptanceTests.cs:34, TrojanGrpcUdpTests.cs:69, CleanupStopAndTorExitRegressionTests.cs:57,89,206, ConnectionLatencyTests.cs:53, Candidate9Tests.cs:711-715; плюс реальный capture (`PhysicalNetwork.Capture("")` — ConnectionLatencyTests.cs:26) и реальный зонд портов (`NetworkResourcePressure.Probe(4)` — CleanupStopAndTorExitRegressionTests.cs:36). Сломается: хрупкий прогон на машине без `bin\modules\*` — ProcessHost бросит на несуществующем exe без пояснения «модули не развёрнуты». Опроверить: переименовать `bin\sing-box` — красный с FileNotFound.

**ERR-4y | P3 | tests\NetCat.Tests\Candidate32RetryOwnershipTests.cs:82-86**
```csharp
    private static async Task WaitUntil(Func<bool> predicate)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!predicate()) await Task.Delay(10, deadline.Token);
    }
```
Условия: 3-секундный дедлайн; при превышении — `Task.Delay` бросает `TaskCanceledException`. Сломается: диагностируемость — в падении не видно, какой из предикатов (:71, :73, :77) не наступил. Опроверить: добавить `throw new TimeoutException($"predicate not met: ...")` — сообщение станет информативным.

**ERR-4z | P3 | tests\NetCat.Tests\Candidate32UpstreamRuntimeTrustTests.cs:6**
```csharp
[Collection("Candidate18 native resources")]
```
Условия: коллекция («Native process launch fixtures», Candidate18NativeCollection.cs:5-7) добавлена к 4 классам, которые не запускают процессы (UpstreamRuntimeTrust, UserApprovedCoreTrust:6, VersionSelection:10, UpdaterInstallTrust:10) — только temp-файлы; параллелизация и так выключена на уровне assembly (TestIsolation.cs:7) и runner-конфига (xunit.runner.json:3-4). Сломается: ничего не ломается — мнимая семантика группировки (trust-тесты сериализуются с нативными без нужды) и тройное дублирование запрета параллелизации. Опроверить: убрать атрибут — порядок выполнения не изменится.

## Сводка

| Приоритет | Кол-во | Темы |
|---|---|---|
| P2 | 12 | тавтологии/проверка мока вместо поведения (ERR-4a,b,c,e), ассерты «не тем» способом (ERR-4d,f), текстовые grep-тесты вместо исполнения (ERR-4g,h,i,j,k,l) |
| P3 | 14 | дубли (ERR-4n,o), гигиена фикстур/уборка (ERR-4p,q), рефлексия и русские строки (ERR-4r,s), тайминги (ERR-4t,y), Vacuous-ассерты и мёртвый код (ERR-4u,v,w), живая система (ERR-4x), коллекции (ERR-4z) |

P0/P1 нет: ложный зелёный в срезе ограничен тест-локальными копиями production-логики и текстовыми ассертами; поведенческие ядра (Candidate12Tests.Fixture, OpenVpnBehaviorFixture, TrafficFixture, UpstreamRuntimeTrust/UserApprovedCoreTrust/VersionSelection, Candidate32UnifiedSubscriptionTests, Candidate32UdpOwnershipTests, Candidate32TransportBypassTests, Candidate32VmessImportTests, Candidate32UpstreamRuntimeTrustTests) — настоящие, детерминированные (TestClock, инъекции handler'ов, fake gate), без общих мутабельных фикстур.

## Не прочитано

- **Назначено, но не прочитано**: RoutingTests.cs — строки 81–329 (середина; прочитаны 1–80 и 330–346); OpenVpnRetryTests.cs — строки 71+ (прочитаны 1–70: хелпер-фикстура); Candidate12Tests.cs — прочитан целиком (648 строк, чужой срез ERR-1, нужен для фикстуры).
- **Production — только фрагменты/сигнатуры по grep**: MainViewModel.cs (~2036; прочитано 1090–1111, 1269–1308), ZapretService.cs (420–494 + grep), MainWindow.xaml.cs (751–800, 975–1059), MainWindow.xaml (только grep-анкоры), App.xaml.cs (только grep), SettingsStore.cs (1–120), LocalListener.cs (1–135), RouterService.cs (1–60 + grep), JournalActionFeedback.cs, ProfileTrafficProbe.cs, PublisherCertificateTrust.cs, SystemTrafficProbeWorker.cs, ModuleUpdater.cs — по сигнатурам из grep.
- **Чужие срезы, прочитанные для проверки фикстур**: TrafficProbeUxTests.cs (ERR-7, целиком), Candidate26RouteFixture.cs и Candidate26NativeRoutes.cs (ERR-3, целиком — в файлах среза не используются).
- **По правилу не читались**: `configs.txt`, `gateway.json`, `*.ovpn`, ключи, `.env`, `artifacts/`, `docs/`, старые отчёты; бинарники `bin/` — только листинг имён.