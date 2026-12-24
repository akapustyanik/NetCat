<!-- пакет ERR-3 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-errors-tests — пакет ERR-3 (idx 61-90)

Все 30 файлов пакета прочитаны целиком. Файлы-фикстуры пакета: `Candidate26RouteFixture.cs`, `Candidate26NativeRoutes.cs`. Для оценки хелперов дополнительно прочитаны/сверены: `TestSockets.cs` (весь), `RoutingTests.cs:1-45`, `Candidate18ReconnectTests.cs:1-110`, `Candidate12Tests.cs:85-159`, `Candidate21PortTests.cs:1-60`, `MainViewModel.cs:473,505-569`, grep-сверки в `ProcessHost.cs`, `OpenVpnSidecar.cs`, `RuntimeCoordinator.cs`, `ModuleUpdater.cs`, `VersionedModuleUpdates.cs`, `MainWindow.xaml.cs`, `ZapretService.cs`, `ProfileSecurity.cs`.

Сводка: P0 — 0, P1 — 0, P2 — 9, P3 — 15. Главная системная проблема пакета: **семейство source-grep тестов** (`Candidate32Dev3*`, `Candidate32Dev5PortRetryTests`) — они проверяют текст исходников вместо поведения; плюс несколько привязок к русским presentation-строкам и рефлексии по приватным членам.

---

## P2

### ERR-3a | P2 | tests/NetCat.Tests/Candidate32Dev3FunctionalFixTests.cs:150-156
```csharp
        Assert.Equal(
            2,
            System.Text.RegularExpressions.Regex
                .Matches(
                    source,
                    "trustPolicy: stagingTrust")
                .Count);
```
**Условия:** тест `CoreCompatibilityProbesUseEphemeralStagingTrust` читает текст `ModuleUpdater.cs` и требует ровно 2 вхождения строки. Сейчас вхождений ровно 2 (`ModuleUpdater.cs:615,645`).
**Что сломается:** ложнокрасный при любом легитимном изменении: третий probe-вызов (новый модуль), перенос аргумента на другую строку, переименование локальной переменной `stagingTrust`. Ложнозелёный — если важен семантический аргумент, а не число вхождений: `trustPolicy: stagingTrust` может стоять в мёртвой ветке. Поведение (staging trust при probe) отдельно не проверяется — поведенческие тесты в этом файле (`:31-134`) проверяют `StagedExecutableTrustPolicy`, а не его применение в `ModuleUpdater`.
**Как опровергнуть:** временно добавить третий вызов с `trustPolicy: stagingTrust` в `ModuleUpdater.cs` — тест покраснеет без изменения поведения.

### ERR-3b | P2 | tests/NetCat.Tests/Candidate32Dev3FunctionalFixTests.cs:269-298
```csharp
        Assert.Contains(
            "PrepareSpecificReleaseAsync(",
            source);
```
(и аналогично `:295-297` — `Assert.Contains("PrepareSpecificReleaseAsync(", ui);`)
**Условия:** тест `VersionPreparationCanReuseAlreadyCheckedRelease` объявлен как проверка «reuse already checked release», но фактически лишь констатирует наличие имени метода в двух файлах.
**Что сломается:** ложнозелёный — логика переиспользования уже проверенного релиза (ветка в `VersionedModuleUpdates.cs:369-376`) может работать неверно (например, всегда пере-качивать), тест останется зелёным, пока имя метода не переименуют (тогда ложнокрасный). Тест проверяет не то, что обещает именем.
**Как опровергнуть:** прочитать тело `PrepareSpecificReleaseAsync` (`VersionedModuleUpdates.cs:376`) — в тесте нет ни одного вызова этого метода и ни одной ассерции его результата.

### ERR-3c | P2 | tests/NetCat.Tests/Candidate32Dev3FunctionalFixTests.cs:181-196
```csharp
        var start =
            source.IndexOf(
                "private ModuleVersionChoice? ShowVersionPicker",
                StringComparison.Ordinal);

        var end =
            source.IndexOf(
                "private async void SelectModuleVersion_Click",
                start,
                StringComparison.Ordinal);
```
**Условия:** тест `VersionPickerUsesExistingNetCatDialog` срезает исходник `MainWindow.xaml.cs` между двумя сигнатурами и внутри среза ищет `"new EditorDialog("`, `"dialog.Choice("` и отсутствие `"new Window"` / `"IsEditable"` (`:198-212`).
**Что сломается:** ложнокрасный при: переименовании любого из двух методов (sig-строка не найдётся → `Assert.True(start >= 0)` / `Assert.True(end > start)` покраснеет при рабочем коде), перестановке методов местами (`end > start` станет ложью), переносе `SelectModuleVersion_Click` выше `ShowVersionPicker`. Ложнозелёный — если `new EditorDialog` появится в коде между теми же сигнатурами по другой ветке.
**Как опровергнуть:** поменять в `MainWindow.xaml.cs` порядок двух методов — тест покраснеет без изменения поведения пикера.

### ERR-3d | P2 | tests/NetCat.Tests/Candidate32Dev3FunctionalFixTests.cs:244-258
```csharp
        Assert.All(toolbarButtons, button => Assert.Equal("0,0,8,8", (string?)button.Attribute("Margin")));
...
        var around =
            xaml.Substring(
                Math.Max(0,telegram-1000),
                Math.Min(
                    xaml.Length-Math.Max(0,telegram-1000),
                    2000));
```
**Условия:** тест `WrappedButtonsHaveVerticalGapAndTelegramUsesGrid` (а) требует точную строку `Margin="0,0,8,8"` у кнопок в WrapPanel с `Click="InstallModule_Click"/"AutoZapret_Click"`; (б) ищет `"<Grid"` и `VerticalAlignment="Bottom"` в окне ±1000/2000 символов вокруг вхождения `ApplyTelegramPort_Click`.
**Что сломается:** ложнокрасный: сдвиг любой XAML-разметки near telegram-панели на ~1000 символов выкидывает `<Grid` из окна; любое перераспределение Margin (`8,0,0,8` вместо `0,0,8,8`) — красный при том же визуальном отступе. Ложнозелёный: в окно ±2000 символов может попасть любой чужой `<Grid`/`VerticalAlignment="Bottom"`, не относящийся к telegram-панели.
**Как опровергнуть:** передвинуть в `MainWindow.xaml` любой блок в пределах 2К символов от `ApplyTelegramPort_Click` — тест покраснеет/позеленеет без изменения панели.

### ERR-3e | P2 | tests/NetCat.Tests/Candidate32Dev5PortRetryTests.cs:79-99
```csharp
        var method = source.Substring(begin, end - begin);

        Assert.Contains(
            "}, ct, attempts: 3).ConfigureAwait(false);",
            method);

        Assert.Contains(
            "if (attempt > 0) backend = Gateway with",
            method);
```
и `:98-99` — `Assert.True(publish >= 0); Assert.True(reset > publish);`
**Условия:** тест `SidecarEnablesLocalRetryAndClearsPendingFlag` срезает `OpenVpnSidecar.cs` между `ApplyAsync` и `DeactivateAsync` и требует дословных строк (строки сейчас на месте: `OpenVpnSidecar.cs:238,259`) и порядка `Publish` → `reallocateBackend = false`.
**Что сломается:** ложнокрасный при любом переформатировании (перенос `.ConfigureAwait(false)` на другую строку, изменение имени параметра, вынос retry-обёртки в хелпер) — поведение не меняется, тест краснеет. Ложнозелёный: `ApplyAsync` не выполняется; если retry есть, но `reallocateBackend` сбрасывается не после Publish, а в другой точке с тем же текстом — порядок в срезе совпадает случайно.
**Как опровергнуть:** переформатировать строку `}, ct, attempts: 3).ConfigureAwait(false);` в `OpenVpnSidecar.cs` — тест покраснеет при рабочем поведении.

### ERR-3f | P2 | tests/NetCat.Tests/Candidate30AdapterTests.cs:162-163, 194-196, 250-251
```csharp
            adapter.SelectedItem = "unavailable-test-adapter";
            await vm.PendingRoutes;
```
**Условия:** три теста (`UnavailableExplicitAdapterIsRejected`, `ExplicitAdapterCommitRequiresExactMatch`, `InvalidAdapterCommitDoesNotStopRunningVpn`) ждут `vm.PendingRoutes` без таймаута. В `MainViewModel.cs:516-521` `ScheduleRoutesApply` назначает `PendingRoutes = ApplyScenarioAsync()`, а `ApplyScenarioAsync` (`:528-531`) крутит `while ((Busy || TestsBusy || pendingMainProfileId.HasValue) && !disposed) await Task.Delay(50);` — если Busy/TestsBusy не сбрасывается (залипший router-цикл, гонка с таймером 1 с), цикл бесконечен.
**Что сломается:** зависание вместо падения: у xunit нет per-test timeout по умолчанию — один залипший пайплайн остановит весь прогон (ухудше красного). Дополнительно: `PendingRoutes` — публичный settable-пропертис (`MainViewModel.cs:562`), `await vm.PendingRoutes` читает снимок; при переназначении между записью и чтением ассерты могут выполниться до завершения apply (окно ложнозелёного, частично закрыто тем, что `PhysicalInterface` входит в `RoutingProperties` — `MainViewModel.cs:473`, и INPC синхронен).
**Как опровергнуть:** вставить `Task.Delay(Timeout.Infinite)` в `ApplyRoutesAsync`/поднять `TestsBusy` — тесты зависнут, а не покраснеют; verifier может прогнать с внешним таймаутом.

### ERR-3g | P2 | tests/NetCat.Tests/Candidate26OpenVpnTests.cs:41-43
```csharp
        await f.Start(); await f.Reconnect(); f.Push(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await f.Reconnect(); release.SetResult(true); await Task.Delay(200);
        Assert.Null(f.Service.Link); Assert.False(f.Service.DataPathRecoveryRequired);
```
**Условия:** тест `StalePostReconnectProbeCannotPublishReady` после разблокировки stale-пробеда ждёт фиксированные 200 мс реального времени и только потом ассертит, что Link не опубликован.
**Что сломается:** ложнозелёный под нагрузкой: если continuation устаревшей пробы (publish-ready) не успел выполниться за 200 мс (thread pool starvation в загруженной CI), ассерт проверяет состояние раньше «преступления» — тест зелёный, даже бы stale-публикация установила Link. Остальные ожидания в пакете сделаны через барьеры (`entered.Task.WaitAsync`) или `Until(...)` с таймаутом (`Candidate18ReconnectTests.cs:85-89`) — здесь единственный «слепой» sleep.
**Как опровергнуть:** заменить `Task.Delay(200)` на барьер-сигнал завершения continuation пробы; либо нагрузить CPU в прогоне — красота тестов поедет.

### ERR-3h | P2 | tests/NetCat.Tests/Candidate32FinalAuditTests.cs:23-26
```csharp
        var probe = Path.Combine(RoutingTests.FindRoot(), "tests", "NetCat.LifetimeProbe", "bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net8.0-windows", "NetCat.LifetimeProbe.exe");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var result = await ProcessHost.RunAsync(probe, ["observer-exit"], deadline.Token, trustPolicy: new ProbeTrust(probe));
```
**Условия:** тест `ThrowingProcessExitSubscriberDoesNotCrashOwnerOrHideOtherSubscribers` собирает путь к `NetCat.LifetimeProbe.exe`, принимая имя конфигурации сборки за имя родительского каталога `bin/<cfg>/`.
**Что сломается:** ложнокрасный при сборке только тест-проекта (`dotnet test tests/NetCat.Tests/NetCat.Tests.csproj`): LifetimeProbe — соседний проект sln (`coverage.md:27`), на NetCat.Tests не ссылается, значит не собирается — exe отсутствует, `ProbeTrust.AcquireExecutable` (`:15`, `FileStream` по пути) бросит исключение раньше запуска. Также жёсткая привязка к layout `bin/<cfg>/net8.0-windows` (кастомный OutputPath/Configuration-имя сломают путь).
**Как опровергнуть:** чистый tree → `dotnet test` только по тестовому csproj — тест красный; после `dotnet build NetCat.sln` — зелёный.

### ERR-3i | P2 | tests/NetCat.Tests/Candidate31RuntimeTrustTests.cs:22-28
```csharp
    [InlineData("tg-runtime", "python313.dll")]
    [InlineData("tg-runtime", "python313._pth")]
```
```csharp
        var folder=Copy(key);using(ReviewedRuntimeTrust.Acquire(key,folder)){}
        File.AppendAllText(Path.Combine(folder,file),"tampered");
        Assert.Throws<InvalidDataException>(()=>ReviewedRuntimeTrust.Acquire(key,folder));
```
**Условия:** тест `ChangedReviewedRuntimeFileIsBlocked` «портит» конкретный файл, но `File.AppendAllText` **создаёт** файл, если его нет. Имена захардкожены под текущую версию Python в бандле (`python313`).
**Что сломается:** ложнозелёный при обновлении runtime-бандла (python314): `python313.dll` отсутствует → AppendAllText создаёт пустой лишний файл → `Acquire` бросает `InvalidDataException` уже по другой причине (лишний файл вместо изменённого содержимого) — тест зелёный, а «tampered content»-ветка больше не проверяется. Тихая деградация покрытия при штатном обновлении модуля.
**Как опровергнуть:** переименовать `python313.dll` в копии бандла (или обновить InlineData на версию бандла) и убедиться, что до переименования тест проверяет именно изменение содержимого.

---

## P3

### ERR-3j | P3 | tests/NetCat.Tests/Candidate26NativeEgressTests.cs:134
```csharp
            catch when (outer < 1) { }
```
**Условия:** тест `EncryptedNativeUdpUsesDestinationGateway` при первой итерации глотает **любое** исключение — в том числе `XunitException` ассертов (`:123`, `:128`, `:130`) и `OperationCanceledException` от 45-секундного Deadline (`:20`).
**Что сломается:** диагностика первой попытки теряется: `Logs`-очередь фикстуры (`:22-23`) в этом пути никуда не печатается (в Contrast — `:90` и `:127` логи включены в сообщения). Стабильно падающая первая попытка (например, гонка associate) маскируется успешной второй — flake-паттерн не виден в отчёте.
**Как опровергнуть:** временно сделать первую итерацию заведомо падающей — тест останется зелёным, а причина первой ошибки нигде не появится.

### ERR-3k | P3 | tests/NetCat.Tests/Candidate26NativeRoutes.cs:20-21 (и tests/NetCat.Tests/Candidate26RouteFixture.cs:37-38)
```csharp
            int index=int.Parse(Regex.Match(command,@"(?:-InterfaceIndex|InterfaceIndex -eq) (\d+)").Groups[1].Value);
            uint metric=uint.Parse(Regex.Match(command,@"(?:-RouteMetric|RouteMetric -eq) (\d+)").Groups[1].Value);
```
**Условия:** fake-парсер PowerShell-команд в двух файлах пакета (третья копия — `Candidate18ReconnectTests.cs:60-65`) парсит регекспом; при отсутствии совпадения `Groups[1].Value == ""` → `FormatException("")` без контекста команды.
**Что сломается:** падение с непонятным сообщением («"" is not a valid Int32») вместо диагностики «команда не распознана»; три копии парсера разъезжаются при изменении формата команд (drift: один файл принимает вариант `-eq`, другой — нет и т.п.).
**Как опровергнуть:** скормить `Run` команду без `InterfaceIndex` — FormatException с пустым сообщением.

### ERR-3l | P3 | tests/NetCat.Tests/Candidate26RouteFixture.cs:57
```csharp
    public async ValueTask DisposeAsync(){BeforeCreate=null;FailRemove=false;await Stop();Directory.Delete(Root,true);}
```
**Условия:** `DisposeAsync` без try/finally: если `Stop()` (`:56` → `OpenVpnRouteJournal.CleanupAsync` → `Run`) бросит (отменённый ct, исключение из `BeforeCreate`-хука, ошибка IO), `Directory.Delete(Root,true)` не выполнится.
**Что сломается:** утечка temp-каталога `NetCat-C26-Routes-*` в `%TEMP%` при падении теста — мусорные копии актируются на диске, а также асимметрия сброса: `FailCreate` не сбрасывается (в отличие от `FailRemove`), хотя фикстура per-test — косметика.
**Как опровергнуть:** тест с `BeforeCreate` бросающим исключение + `DisposeAsync` → каталог остаётся.

### ERR-3m | P3 | tests/NetCat.Tests/Candidate27EvidenceTests.cs:17-18
```csharp
            var result=await ProcessHost.RunAsync(ProcessHost.PowerShellPath,["-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",script,"-InputFile",input,"-OutputFile",output],ct.Token);
            Assert.Equal(0,result.Code);var text=await File.ReadAllTextAsync(output);var proof=JsonNode.Parse(text)!;
```
**Условия:** тест `RuntimeStructureExporterPreservesSeparationWithoutLiteralSecrets` при ненулевом коде PowerShell ассертит только код — `result.Output`/`result.Error` в сообщение не попадают.
**Что сломается:** диагностика: падение экспортера (`Export-RuntimeStructure.ps1`) диагностируется сообщением «Expected: 0 Actual: N» без вывода скрипта; в том же пакете есть Correct-паттерн — `Candidate32GeckoAcceptanceTests.cs:26`: `Assert.True(result.Code==0,result.Output);`. Несогласованность внутри пакета.
**Как опровергнуть:** сломать путь к скрипту — в сообщении не будет stderr PowerShell.

### ERR-3n | P3 | tests/NetCat.Tests/Candidate28HandoffTests.cs:264-267 (семейство привязки к presentation-тексту)
```csharp
        if (key == "openvpn")
            Assert.Contains("требует отдельной сборки", check.Status);
        else
            Assert.Contains("автообновление пока недоступно", check.Status);
```
**Условия/параллели:** тест `PinnedAndKernelModulesDisallowAutoUpdate` привязан к русским строкам `ModuleCheck.Status` (источники: `ModuleUpdater.cs:96,108,110`). То же семейство:
- `Candidate29UpdateTests.cs:66-70` — комментарий «Keep this test about the security policy rather than one old presentation string» тут же ассертит два.substr ing-а: `Assert.Contains("автообновление",row.Status); Assert.Contains("недоступно",row.Status);` (противоречие комментария и кода);
- `Candidate32ForcedCoreInstallTests.cs:332-334` — `Assert.Contains("принуд", error.Message.ToLowerInvariant());` (источник: `ModuleUpdater.cs:469`);
- `Candidate31ProfileSecurityTests.cs:33` — `Assert.Contains("миграция",p.SecurityWarning);` (источник: `ProfileSecurity.cs:47`);
- `Candidate32FunctionalRecoveryTests.cs:20` — `Assert.Contains("Cached", row.TestDepth);` (источник: `ZapretService.cs:23`).
**Что сломается:** ложнокрасный при переформулировке любого UI-сообщения без изменения политики; `ToLowerInvariant` в forced-core тесте дополнительно привязан к регистру.
**Как опровергнуть:** переформулировать статус в `ModuleUpdater.cs` — тесты покраснеют при неизменном поведении.

### ERR-3o | P3 | tests/NetCat.Tests/Candidate26XrayTests.cs:65-68 (семейство рефлексии по приватной форме)
```csharp
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var owned=(ProcessHost)typeof(RouterService).GetField("xray",flags)!.GetValue(router)!;
        typeof(RouterService).GetField("requiresXray",flags)!.SetValue(router,true);
        typeof(RouterService).GetProperty("VpnRequested")!.SetValue(router,true);
```
**Условия/параллели:** тест `OwnedXrayProcessExitSignalsDependencyAndLeavesForeignProcessUntouched` залезает в приватные поля по имени. Аналогично:
- `Candidate28HandoffTests.cs:205-206` — `GetMethod("ExecuteReconcilePassAsync", NonPublic|Instance)` + каст `(Task<TimeSpan>)method.Invoke(...)` (метод есть: `RuntimeCoordinator.cs:523`); смена сигнатуры/возвращаемого типа → `InvalidCastException`, а исключение внутри метода придёт обёрнутым в `TargetInvocationException` (диагностика ухудшается);
- `Candidate32GatewayAdmissionTests.cs:9-12` — `GetType("NetCat.Network.LocalSocksAdmission", throwOnError: true)`, `Activator.CreateInstance(Admission, nonPublic: true)`, `GetMethod("TryAccept")!.Invoke`, `GetMethod("Promote")` — любое переименование → NRE.
**Что сломается:** ложнокрасный при безобидном рефакторинге (переименование поля/метода, изменение возвращаемого типа); тесты падают на reflection-обвязке, а не на предмете.
**Как опровергнуть:** переименовать поле `xray` в `RouterService` — тест покраснеет при рабочем поведении.

### ERR-3p | P3 | tests/NetCat.Tests/Candidate29TransactionTests.cs:51-52
```csharp
        var failures=ComponentInstallJournal.RecoverAll(root);
        Assert.Single(failures);Assert.Contains("IOException",failures[0]);
```
**Условия:** тест `CrashRecoveryPreservesUnexpectedChangedFilesAndJournal` ассертит по подстроке имени типа исключения в строковом отчёте.
**Что сломается:** слабая связь с контрактом: любой failure, чей текст содержит «IOException» (в т.ч. во вложенном сообщении), пройдёт; смена типа восстановления на более точный (напр. `InvalidDataException`) — ложнокрасный. При этом `:74-75` в том же файле ассертит уже по сообщению — два разных стиля контракта отчёта об ошибках.
**Как опровергнуть:** поменять тип исключения в ветке recovery `ComponentInstallJournal` — тест красный/зелёный независимо от смысла.

### ERR-3q | P3 | tests/NetCat.Tests/Candidate32GatewayPressureTests.cs:83
```csharp
    private static TcpClient SafeTcp() => new TcpClient();
```
**Условия:** мёртвый хелпер: grep `SafeTcp()` по всем 207 файлам tests даёт единственное совпадение — определение (класс `Candidate21DomainTests` partial, вторая часть — `Candidate21DomainTests.cs` — не использует).
**Что сломается:** ничего не падает — мусорный код внутри пакета, сбивает чтение («safe» TCP здесь не создаётся, в отличие от `TestSockets.ConnectSafeAsync`).
**Как опровергнуть:** grep по `tests/NetCat.Tests` — только одна строка.

### ERR-3r | P3 | tests/NetCat.Tests/Candidate32GatewayPressureTests.cs:96-98
```csharp
        // 120 associate attempts: during the 256-session concurrent burst the core can
        // sustain resets under full-suite load (full10 flaked after 50 consecutive).
        for (int associateAttempt = 0; associateAttempt < 120; associateAttempt++)
```
**Условия:** `OpenHeldUdp` — до 120 попыток с рандомными задержками (`RandomNumberGenerator.GetInt32(50,300)`, `:112,123,148,158`), живые сокеты + реальный sing-box (`Candidate21PortTests.cs:31` — `RoutingTests.ModuleRoot`), 300-секундный дедлайн (`:182,201`), до 566 сессий (`:205-207`).
**Что сломается:** flake-по-признанию-авторов («full10 flaked after 50 consecutive») — недетерминированность встроена; под CPU-нагрузкой тест может краснеть без регрессии. Отметить для verifier'а: обходить/прогонять повторами, не считать однокрасный прогон вердиктом.
**Как опровергнуть:** 3-5 прогонов под параллельной нагрузкой — частота красных плавающая.

### ERR-3s | P3 | tests/NetCat.Tests/Candidate31SubscriptionTests.cs:71-75
```csharp
                catch(Exception e)when(e is IOException or System.Security.Authentication.AuthenticationException or OperationCanceledException){}
            });
            var port=((IPEndPoint)listener.LocalEndpoint).Port;
            await Assert.ThrowsAnyAsync<HttpRequestException>(()=>new SubscriptionClient().ReadAsync($"https://127.0.0.1:{port}/list",true,stop.Token));
            await server;Assert.Equal(0,received);
```
**Условия:** тест `LocalTransportOverrideDoesNotDisableTlsCertificateValidation`: серверная задача глотает три типа исключений (`:71`), клиент ассертится на `HttpRequestException` «любого происхождения», финальная проверка `received==0` истинна и при полном отказе соединения.
**Что сломается:** ложнозелёный: если клиент упадёт по любой другой причине (connect failure, timeout, ошибка TLS-версии вместо недоверенного сертификата) — тест зелёный; связка «сертификат self-signed → именно拒绝 handshake» не закреплена (нет проверки типа/message исключения, нет счётчика попыток handshake на сервере).
**Как опровергнуть:** указателю теста заменить `CreateSelfSigned` на валидный сертификат в store — если тест всё равно зелёный, связь со слабой проверкой не подтвердилась (сейчас не проверяется: красный ожидаем и нужен).

### ERR-3t | P3 | tests/NetCat.Tests/Candidate26ResolverTests.cs:24 (и Candidate27AddressTests.cs:34,39)
```csharp
        {var q=OpenVpnDestinationDns.Query("corporate.example");var r=Response(q);r[0]^=1;Assert.Throws<IOException>(()=>OpenVpnDestinationDns.Parse(q,r));}
```
**Условия:** `Assert.Throws<T>` — точное совпадение типа: transaction-mismatch и compression-cycle ассертиены как `IOException` (`:24,:26`), адресная готовность — `IOException`/`TimeoutException` (`Candidate27AddressTests.cs:34,39`).
**Что сломается:** ложнокрасный при введении производного/более точного типа исключения (напр. `OpenVpnDnsException : IOException`) — контракт «parse rejects» верен, тип сменён.
**Как опровергнуть:** заменить `Throws<IOException>` на `ThrowsAny<IOException>` — поведение то же, стест-выживаемость выше; сейчас жёсткий тип.

### ERR-3u | P3 | tests/NetCat.Tests/Candidate27AddressTests.cs:29,40
```csharp
        Assert.Equal(4,reads);Assert.Equal(3,waits);Assert.Equal(TimeSpan.FromMilliseconds(750).Ticks,clock.Ticks);
```
```csharp
        Assert.Equal(TimeSpan.FromSeconds(10).Ticks,clock.Ticks);Assert.Equal(41,reads);
```
**Условия:** тесты `TentativeThenPreferredUsesActualState` и `AddressReadinessTimeoutFailsClosed` ассертят точное число прочтений состояния (4 и 41) при фейковых часах.
**Что сломается:** ложнокрасный при легитимной смене алгоритма опроса DAD (другой интервал/число попыток → другое число reads) при верном поведении; числа «магические», связь с 250ms/10s не зафиксирована в assertion-сообщении.
**Как опровергнуть:** поменять интервал delay в `OpenVpnAddressReadiness` — счётчики поедут при корректном таймауте.

### ERR-3v | P3 | пробел: tests/NetCat.Tests/Candidate30AdapterTests.cs:129-259
```csharp
            adapter.SelectedItem = "unavailable-test-adapter";
```
**Условия:** все три UI-теста адаптера негативные: unavailable-адаптер отклоняется (`:129-170`), phantom-commit откатывается (`:172-202`), откат при живом VPN (`:204-259`). Позитивный путь «выбран **валидный** другой адаптер → commit применяется к State/Repository и маршруты перестраиваются» в файле отсутствует.
**Что сломается:** скрытая ошибка: если commit валидного адаптера тоже откатывается (избыточная валидация), этот файл промолчит. Пересечение проверить: `StaleAdapterRouteSwitchTests.cs` и `RuleSelectionTests.cs` (пакеты ERR-6) могут покрывать позитив — тогда находка снимается.
**Как опровергнуть:** grep по тестам на выбор валидного PhysicalInterface с последующим ассертом `ConfigRepository.CurrentSettings.PhysicalInterface`.

### ERR-3w | P3 | пробел: tests/NetCat.Tests/Candidate26ResolverTests.cs:16-18
```csharp
        if(cname)Record([0xc0,12],5,Name("alias.example"),30);
        byte[] owner=cname?Name("alias.example"):[0xc0,12];Record(owner,1,IPAddress.Parse("127.0.0.3").GetAddressBytes(),60);
        if(multiple)Record(owner,1,IPAddress.Parse("127.0.0.5").GetAddressBytes(),40);
```
**Условия:** хелпер `Response` умеет только один CNAME-хоп; комбинация `cname:true, multiple:false` не вызывается ни одним тестом (`:22` — true,true; `:24,:26,:30,:36` — false,false), т.е. ветка «CNAME → единственный A» мертва; цепочка CNAME→CNAME→A и лимиты компрессии не покрыты.
**Что сломается:** регрессия парсинга многосвязного CNAME или единственного адреса за CNAME не поймана; мёртвая ветка фикстуры — ложное ощущение покрытия.
**Как опровергнуть:** добавить вызов `Response(q,cname:true)` с ассертом одного адреса — он бы и сейчас прошёл (ветка не выполнялась нигде).

### ERR-3x | P3 | пробел: tests/NetCat.Tests/Candidate31SubscriptionTests.cs:27-31
```csharp
        var client=new SubscriptionClient{
            Resolve=(host,_)=>Task.FromResult(new[]{IPAddress.Parse(host=="internal.example"?"192.168.1.9":"8.8.8.8")}),
            CreateHandler=(_,_)=>new Handler(_=>{connections++;var response=new HttpResponseMessage(HttpStatusCode.Redirect);response.Headers.Location=new Uri(location);return response;})};
```
**Условия:** во всём файле `Handler` возвращает только Redirect или OK (`:35`); статусы 404/500/пустое тело не проверяются.
**Что сломается:** поведение `ReadAsync` на HTTP-ошибке (исключение? пустой результат?) в этом файле не закреплено; возможно, покрыто в `SubscriptionAcceptanceTests.cs`/`Candidate32UnifiedSubscriptionTests.cs` (ERR-6/ERR-4) — тогда снимается.
**Как опровергнуть:** grep по тестам на `HttpStatusCode.NotFound|InternalServerError` рядом с SubscriptionClient.

---

## Диагностика и логи — положительное (кратко, с якорями)

- Логи/состояние в сообщение об ошибке включены там, где путь «внешний»: `Candidate26NativeEgressTests.cs:90` (`Assert.Fail($"Accept timed out for {kind}. Logs: ...")`), `:127`, `:129-130` (диагностика + route commands); `Candidate32GeckoAcceptanceTests.cs:26` (`Assert.True(result.Code==0,result.Output)`); `Candidate28HandoffTests.cs:19` (сообщение про revision).
- Секреты: `Candidate29ZapretTests.cs:47-51` — прямой тест «DiagnosticNeverIncludesCustomTargetOrExceptionDetail» (password/host/url не попадают в строку); `Candidate27EvidenceTests.cs:19-21` — секретные значения не цитируются в exported structure. Секретов в цитатах отчёта нет.
- Красивые фейковые часы/барьеры вместо sleep: `Candidate27AddressTests.cs:11-17` (Clock), `Candidate28LeaseTests.cs` (полностью детерминирован), `Candidate18ReconnectTests.cs:85-89` (Until с 10-с таймаутом).

---

## Не прочитано

- **Весь пакет ERR-3 прочитан** (30/30 файлов целиком).
- Контекст-хелперы — частично: `Candidate26EgressTests.cs` (только сигнатуры `Authenticate`/`Address` через grep, `:13,:25`); `OpenVpnRetryTests.cs` — тело `OpenVpnBehaviorFixture` (`:7`) не читалось (используется в `Candidate26OpenVpnTests`/`Candidate28HandoffTests`); `Candidate12Tests.cs` — строки 1-84 и 160+; `Candidate18ReconnectTests.cs` — 111+; `Candidate21PortTests.cs` — 61+; `Candidate21DomainTests.cs` (вторая partial-часть `Candidate21DomainTests`) — не читалась.
- `MainViewModel.cs` — в этом прогоне строки 473, 505-569 (ранее mapper'ом — фрагменты); `ProcessHost.cs`, `OpenVpnSidecar.cs`, `RuntimeCoordinator.cs`, `ModuleUpdater.cs`, `VersionedModuleUpdates.cs`, `MainWindow.xaml.cs` — только grep-сверкиpresence строк, не сплошное чтение.
- Предмет тестов без чтения исходников: `LocalSocksAdmission.cs`, `OpenVpnRouteJournal.cs`, `OpenVpnDestinationLeases/Dns/AddressReadiness`, `SettingsStore.cs`, `ComponentInstallJournal.cs`, `ProfileImporter.cs`, `SubscriptionClient.cs` — выводы по ним косвенные (через тесты).
- По правилу не читались: `configs.txt`, `gateway.json`, `*.ovpn`, ключи, `.env`, `artifacts/`, `docs/`, старые отчёты в `.review/findings/` (кроме `packets-err.txt`).