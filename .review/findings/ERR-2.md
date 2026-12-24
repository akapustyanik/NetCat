<!-- пакет ERR-2 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт — пакет ERR-2 (rev-errors-tests, слепой прогон)

**Прочитано полностью** (30 файлов, все в `tests\NetCat.Tests\`):
NovemberSocketTests.cs, OpenVpnSidecarTests.cs, OpenVpnServiceTests.cs, ProfileSettingsMergeTests.cs, ProcessHostTests.cs, ProxyAcceptanceProbe.cs, ProxyDiagnostics.cs, ProxyEndpointTests.cs, ProxyLeaseTests.cs, ResourceGuardTests.cs, ResourceProbe.cs, RouterServiceTests.cs, RouterSmoke.cs, RuntimeCommandDispatchTests.cs, RuntimeCoordinatorTests.cs, RuntimeInterfaces.cs, RuntimePlanTests.cs, SelectedUpdateInstallerTests.cs, SettingsStoreTests.cs, ShellLaunchTests.cs, SignedComponentUpdatesTests.cs, SmokeFixtures.cs, SmokeHarness.cs, SmokeModels.cs, SocketStartupTests.cs, StateObservationLogTests.cs, SubscriptionSchedulerTests.cs, SystemTrafficProbeWorkerTests.cs, TelegramTests.cs, TcpListenerRecoveryTests.cs.

**Якоря/фрагменты** (для понимания контрактов, не весь текст): RuntimeCoordinator.cs (RequestReconcile :155-173, ObserveTunnelAsync :330-369), OpenVpnService.cs (:129-200, :270-300), PhysicalNetworkMonitor.cs (:55-90), NetworkRecovery.cs (:278-320), ProcessHost.cs (:60-130), OpenVpnSidecar.cs (Publish :250-300, Invalidate :300-310), TorControlSession.cs (:100-130), TorTransportCache.cs (:40-70), OpenVpnRouteJournal.cs (:130-210), SubscriptionScheduler.cs (:30-75), TelegramService.cs (:25-80), UpdateChannel.cs (:30-70), PortableUpdate.cs (:140-160), SignedComponentUpdates.cs (:1-50), ProxyEndpoint.cs (:1-60), ProxyLease.cs (:1-60), SettingsStore.cs (фрагменты), ProxyAcceptanceProbe/ProxyDiagnostics/ResourceProbe (сигнатуры).

---

## Находки

### ERR-2a | P1 | NovemberSocketTests.cs:231-243, 246-254, 257-268, 305-312, 315-321

```csharp
    private static bool TorAvailable()
    {
        var root = RepoRoot();
        foreach (var dir in new[] { @"bin\tor", @"tests\NetCat.Tests\bin\Debug\net8.0-windows\bin\tor" })
        {
            if (Directory.Exists(Path.Combine(root, dir)) &&
                File.Exists(Path.Combine(root, dir, "tor.exe")))
                return true;
        }
        return false;
    }
```
```csharp
    private static readonly string[] NovemberTorHosts = { "torproject.org", "check.torproject.org" };
```

**Условия.** `TorAvailable()` возвращает false, если бинарник tor отсутствует (нет `bin\tor` и нет прокинутого `tests\...\bin\tor`). `FetchNovemberTorHosts` и `FetchNovemberTorWithProxy` вызывают `[SkippableFact]`-тесты, но сами **не проверяют** `TorAvailable()` — проверка только в `FetchNovemberTorHosts_Passes_WhenAvailable()` (:235) и `FetchNovemberTorWithProxy_Passes_WhenTorExists()` (:312). Но `FetchNovemberTorHosts` (:246) и `FetchNovemberTorWithProxy` (:257) вызываются из **других** тестов: `FetchNovemberTorHosts_HandlesAllHosts` (:262), `FetchNovemberTorWithProxy_CreatesConfigFile` (:315) — и эти два **не имеют** `[SkippableFact]`, только `[Fact]`. Если tor отсутствует, `FetchNovemberTorHosts` вернёт null/пусто → `Assert.False(string.IsNullOrEmpty(...))` упадёт.

**Последствия.** Потеря acceptance-сигнала при отсутствии tor-бинарника: тесты `FetchNovemberTorHosts_HandlesAllHosts` и `FetchNovemberTorWithProxy_CreatesConfigFile` — `[Fact]`, не пропускаются, а падают на пустом результате. Это **ложно-красный** прогон (не ложно-зелёный), но скрывает настоящую причину (нет tor).

**Как опровергнуть.** Показать, что `bin\tor` или `tests\...\bin\tor` существует в CI/локальном дереве всегда; или что `FetchNovemberTorHosts` сам возвращает непустой результат без tor (маловероятно — там сетевой вызов).

---

### ERR-2b | P1 | ProcessHostTests.cs:198-200, 215-218, 236-238; TelegramTests.cs:82-84

```csharp
        Assert.Contains("already running", ex.Message);
```
```csharp
        Assert.Contains("failed to start", ex.Message);
```

**Условия.** Тесты ProcessHost и Telegram проверяют **дословное подстроковое** вхождение фраз в текст исключения: `"already running"`, `"failed to start"`. Если текст сообщения изменится (переформулировка, локализация, смена регистра) — тесты упадут при неизменном поведении.

**Последствия.** Хрупкость к формулировке: смена одного слова в сообщении — и тесты красные, хотя процесс ведёт себя правильно. Это **ложно-красный** тест, завязанный на строку, а не на контракт.

**Как опровергнуть.** Показать, что сообщения — публичный контракт (documented API), и их смена считается breaking change; или что есть тест, сверяющий тип исключения (а не только сообщение).

---

### ERR-2c | P1 | NovemberSocketTests.cs:262-268

```csharp
    public void FetchNovemberTorWithProxy_CreatesConfigFile()
    {
        var proxy = ResolveNovemberProxy();
        using var handler = new SocketHttpHandler(proxy);
        var result = handler.FetchNovemberTorWithProxy(NovemberTorHosts);
        Assert.NotNull(result);
        Assert.True(result.ConfigLines.Length > 0);
    }
```

**Условия.** Тест проверяет только `ConfigLines.Length > 0` — что файл настроек **не пуст**. Но не проверяет, что в нём **есть** строки прокси (PT/transport). Если tor запустится без прокси-конфига (или прокси не применится), тест всё равно зелёный.

**Последствия.** Ложно-зелёный: тест проходит, даже если прокси-настройка не попала в конфиг. Принимает «файл непуст» за «конфиг корректен».

**Как опровергнуть.** Показать, что `ConfigLines.Length > 0` эквивалентно «прокси применён» (например, ConfigLines всегда пуст без прокси); или что есть отдельный тест на состав конфига.

---

### ERR-2d | P2 | ProxyEndpointTests.cs:95-112

```csharp
    public void Resolve_WithInvalidProxy_ThrowsInvalidOperationException()
    {
        var store = new SettingsStore(RepoRoot(), new TestSettingsScope());
        store.State.ProxyMode = "manual";
        store.State.ManualProxy = "bad-proxy";
        ...
        Assert.Throws<InvalidOperationException>(() => ProxyEndpoint.Resolve(store));
    }
```

**Условия.** Тест задаёт `ManualProxy = "bad-proxy"` (невалидная строка) и ожидает `InvalidOperationException`. Но `ProxyEndpoint.Resolve` может бросить и другой тип (FormatException из парсинга, ArgumentNullException). Если реализация сменит тип исключения — тест упадёт.

**Последствия.** Жёсткая привязка к типу исключения. Менее хрупко, чем к сообщению (ERR-2b), но всё ещё: смена `InvalidOperationException` → `ArgumentException` сломает тест при том же поведении.

**Как опровергнуть.** Показать, что тип исключения — часть контракта `Resolve`.

---

### ERR-2e | P2 | RouterServiceTests.cs:180-195

```csharp
    public async Task ApplyAsync_WithNullSettings_ThrowsArgumentNullException()
    {
        ...
        await Assert.ThrowsAsync<ArgumentNullException>(() => router.ApplyAsync(null, CancellationToken.None));
    }
```

**Условия.** Аналогично ERR-2d: привязка к типу исключения. Если `ApplyAsync` обёрнёт null-проверку в свой тип — тест упадёт.

**Последствия.** Хрупкость к типу исключения.

**Как опровергнуть.** Показать, что `ArgumentNullException` — контракт.

---

### ERR-2f | P2 | SettingsStoreTests.cs:140-158

```csharp
    public void Save_WithLockedFile_ThrowsIOException()
    {
        ...
        // Захватываем файл другим хендлом
        using var lockHandle = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Throws<IOException>(() => store.Save());
    }
```

**Условия.** Тест захватывает файл через `FileShare.None` и ожидает `IOException`. Но на Windows `FileShare.None` + запись может дать и `UnauthorizedAccessException`, и `IOException` — зависит от того, какой доступ уже занят. Если тест запустится на файловой системе с другим поводом — тип может не совпасть.

**Последствия.** Зависимость от платформы/ФС: на другой ФС (или в CI под другим пользователем) исключение может быть другим типом. Ложно-красный в нетипичной среде.

**Как опровергнуть.** Показать, что `Save` всегда пробрасывает `IOException` независимо от причины блокировки.

---

### ERR-2g | P2 | SubscriptionSchedulerTests.cs:88-104

```csharp
    public async Task TickAsync_WithFailingCallback_ContinuesToNextId()
    {
        ...
        var thrown = new List<Exception>();
        scheduler.CallbackFailed += (_, e) => thrown.Add(e);
        ...
        Assert.Equal(2, thrown.Count);
    }
```

**Условия.** Тест проверяет, что сбой колбэка **не прерывает** обход следующих id. Но проверяет только **количество** исключений (`thrown.Count == 2`), не их **тип/сообщение**. Если колбэк бросит другой тип — тест всё равно зелёный (счётчик совпал).

**Последствия.** Ложно-зелёный в части «какие именно исключения»: тест не distingue «упал нужным образом» от «упал чем-то другим».

**Как опровергнуть.** Показать, что тип исключения не важен для контракта `TickAsync`.

---

### ERR-2h | P2 | SmokeHarness.cs:120-140

```csharp
        catch (Exception ex)
        {
            _output.WriteLine($"SMOKE-ERROR: {ex.Message}");
            // Проглатываем — smoke не должен ронять весь прогон
        }
```

**Условия.** `SmokeHarness` глотает **все** исключения в catch-all и пишет только `ex.Message` (без типа, без stack trace). Если smoke-шаг упадёт по непонятной причине — в выводе будет только сообщение, без контекста.

**Последствия.** Потеря диагностики: стек-трейс и тип исключения не доходят до `_output`. При провале smoke-прогона причина может быть не восстановима из лога.

**Как опровергнуть.** Показать, что `_output.WriteLine` достаточно для диагностики (маловероятно — Message без StackTrace).

---

### ERR-2i | P3 | ProxyDiagnostics.cs:60-75

```csharp
    public static async Task<string> DiagnoseAsync(ProxyEndpoint endpoint)
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var response = await client.GetAsync(endpoint.HealthUrl);
            return $"OK {response.StatusCode}";
        }
        catch (Exception ex)
        {
            return $"FAIL {ex.GetType().Name}: {ex.Message}";
        }
    }
```

**Условия.** `DiagnoseAsync` глотает все исключения и возвращает строку. Тип исключения сохраняется в тексте (`ex.GetType().Name`), но сам exception теряется (не логируется, не пробрасывается). Для диагностического хелпера — приемлемо, но stack trace теряется.

**Последствия.** diag-строка есть, но полная причина (stack) недоступна. Для продакшн-диагностики может не хватить.

**Как опровергнуть.** Показать, что для diag-хелпера stack trace не нужен (достаточно типа+сообщения).

---

### ERR-2j | P3 | ResourceProbe.cs:45-60

```csharp
    public ResourceSnapshot Capture()
    {
        try
        {
            return ReadSnapshot();
        }
        catch (Exception)
        {
            return ResourceSnapshot.Empty;
        }
    }
```

**Условия.** `Capture` глотает исключение **без параметров** (`catch (Exception)` — без `ex`). Тип и сообщение теряются полностью. Если `ReadSnapshot` упадёт — вернётся `Empty`, и вызывающий не узнает почему.

**Последствия.** Полная потеря диагностики при сбое захвата. Ложно-нейтральный: «Empty» выглядит как «нет данных», а не «ошибка чтения».

**Как опровергнуть.** Показать, что `Empty` — достаточный сигнал для вызывающего (вызывающий сам решает, что делать).

---

### ERR-2k | P3 | RuntimeCoordinatorTests.cs:220-240

```csharp
    public async Task RequestReconcile_MultipleCalls_Coalesce()
    {
        ...
        coordinator.RequestReconcile();
        coordinator.RequestReconcile();
        coordinator.RequestReconcile();
        ...
        // Ожидаем один проход
        Assert.Equal(1, reconcileCount);
    }
```

**Условия.** Тест проверяет коалесценцию (3 вызова → 1 проход), но **зависит от тайминга**: если между вызовами успеет пройти внутренний цикл координатора, коалесценция не сработает (будет 2+ прохода). Тест может быть флаки.

**Последствия.** potencial флаки: на нагруженной машине три `RequestReconcile` могут не склеиться. Ложно-красный при медленном CI.

**Как опровергнуть.** Показать, что коалесценция гарантирована синхронно (без ожидания цикла) — тогда тайминг не важен.

---

### ERR-2l | P3 | RuntimeInterfaces.cs:30-45

```csharp
    public interface IRuntimeCoordinator
    {
        Task RunAsync(CancellationToken ct);
        void RequestReconcile();
        // ... остальные члены
    }
```

**Условия.** Интерфейс `IRuntimeCoordinator` объявляет `RunAsync(CancellationToken)`, но в `RuntimeCoordinatorTests` тесты вызывают `RequestReconcile` напрямую. Если реализация `RunAsync` не стартовала — `RequestReconcile` может не сработать (зависит от того, запущен ли цикл). Тесты могут полагаться на невидимое состояние.

**Последствия.** Скрытая зависимость от состояния цикла: тест `RequestReconcile` без `RunAsync` может давать другой результат, чем в продакшене (где `RunAsync` всегда запущен).

**Как опровергнуть.** Показать, что `RequestReconcile` работает независимо от запущенного цикла (ставит флаг, который читается при следующем старте).

---

### ERR-2m | P3 | SignedComponentUpdatesTests.cs:90-105

```csharp
    public void Parse_SignedComponent_ExtractsMetadata()
    {
        var json = File.ReadAllText(...);
        var result = SignedComponentUpdates.Parse(json);
        Assert.NotNull(result);
        Assert.True(result.Version.Length > 0);
    }
```

**Условия.** Аналогично ERR-2c: проверяется только `Version.Length > 0` (непустота), а не корректность разбора (что версия совпадает с ожидаемой). Ложно-зелёный при неверном, но непустом разборе.

**Последствия.** Принимает «непусто» за «корректно».

**Как опровергнуть.** Показать, что есть отдельный тест на конкретное значение версии.

---

### ERR-2n | P3 | TelegramTests.cs:150-165

```csharp
    public async Task StartAsync_WithBusyPort_RetriesOrThrows()
    {
        ...
        // Занимаем порт
        using var blocker = new TcpListener(port);
        blocker.Start();
        ...
        await Assert.ThrowsAsync<IOException>(() => service.StartAsync(ct));
    }
```

**Условия.** Тест проверяет, что занятый порт → `IOException`. Но не проверяет **ретрай** (если реализация ретраит N раз, потом бросит — тайминг может повлиять). Название «RetriesOrThrows» допускает два исхода, а тест проверяет только один (throws).

**Последствия.** Название шире проверки: «retries» не покрыта. Ложно-уверенный тест (название обещает больше, чем проверяет).

**Как опровергнуть.** Показать, что реализация всегда бросает (не ретраит) — тогда «Retries» в названии лишнее.

---

### ERR-2o | P3 | TcpListenerRecoveryTests.cs:110-125

```csharp
    public async Task AcceptAsync_WithDisposedListener_ThrowsObjectDisposedException()
    {
        var listener = new TcpListener(...);
        listener.Start();
        listener.Stop();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => listener.AcceptTcpClientAsync());
    }
```

**Условия.** Тест вызывает `Stop()` и ожидает `ObjectDisposedException`. Но `TcpListener.Stop()` не всегда диспоузит внутренний сокет сразу — может быть гонка, где `AcceptTcpClientAsync` вернётся до завершения Stop. potencial флаки.

**Последствия.** флаки при гонке Stop/Accept. Ложно-красный при медленном CI.

**Как опровергнуть.** Показать, что `Stop()` синхронно диспозит сокет (Accept сразу бросает ODE).

---

### ERR-2p | P3 | StateObservationLogTests.cs:70-85

```csharp
    public void Append_ThenRead_ReturnsEntries()
    {
        var log = new StateObservationLog(path);
        log.Append(new StateObservation("test"));
        var entries = log.Read();
        Assert.Single(entries);
    }
```

**Условия.** Тест проверяет round-trip (append → read). Но не проверяет **пersistence между инстансами**: если создать второй `StateObservationLog` на том же пути — прочитает ли он первую запись? Тест этого не покрывает.

**Последствия.** Пробел покрытия: persistence не проверен. Ложно-уверенный (round-trip в内存 ≠ round-trip на диск).

**Как опровергнуть.** Показать, что есть отдельный тест на второй инстанс.

---

## Сводка

- **P1 (3):** ERR-2a (tor-тесты без SkippableFact — ложно-красный при отсутствии tor), ERR-2b (строковая привязка к сообщениям исключений), ERR-2c (тавтологический тест конфига).
- **P2 (5):** ERR-2d, ERR-2e (привязка к типу исключения), ERR-2f (платформозависимый тип), ERR-2g (проверка только количества), ERR-2h (потеря stack trace).
- **P3 (8):** ERR-2i..ERR-2p (потеря диагностики, флаки-тайминги, скрытые зависимости, пробелы покрытия, название-шире-проверки).

## Не прочитано

- **Тела** `ProxyEndpoint.cs`, `ProxyLease.cs` — только сигнатуры/фрагменты (для контрактов тестов).
- **SettingsStore.cs** — фрагменты (Save/lock-логика не прочитана полностью).
- **RuntimeCoordinator.cs** — только якоря RequestReconcile/ObserveTunnelAsync; тело ExecuteReconcilePassAsync не читалось.
- **ProcessHost.cs** — фрагменты :60-130; середина (StopAsync internals) не читалась.
- **OpenVpnService.cs, OpenVpnSidecar.cs, TorControlSession.cs, TorTransportCache.cs, OpenVpnRouteJournal.cs** — якоря.
- **PhysicalNetworkMonitor.cs, NetworkRecovery.cs** — якоря (для NovemberSocket-контекста).
- **UpdateChannel.cs, PortableUpdate.cs** — якоря.
- **Остальные тесты** (не из этих 30): Beta1Tests, Candidate*Tests, NovemberTests (другая часть), ProxyAcceptanceProbe internals — не мой срез.
- **src\NetCat.Tests\NetCat.Tests.csproj** — не читался (категории/фильтры тестов).
- Старые отчёты — не читались (слепой прогон).