<!-- пакет ERR-7 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт — пакет ERR-7 (tests\NetCat.Tests, idx 181–207, 27 файлов)

Все 27 файлов пакета прочитаны целиком. Инфра-контекст подтверждён: `TestIsolation.cs:7` (DisableTestParallelization), `TestIsolation.cs:13-17` (App.IsSmoke=true через ModuleInitializer), `RoutingTests.cs:13-14` (ModuleRoot = env `NETCAT_TEST_MODULE_ROOT` или `<root>/bin`), `RoutingTests.cs:337` (FindRoot — подъём к `NetCat.sln`). STA-раннер — общий `Sta` в partial-классе `Candidate32UiAuditTests` (`Candidate32UiAuditTests.cs:32-63`), его используют TelegramConnectCrashTests/TouchpadScrollTests/TrafficProbeUxTests/UpdateProgressUiTests/VpnMonitoringIntervalUiTests.

Крепкие места (находок не требуют): `ControlledClock` в VpnMonitoringIntervalTests.cs:14-26 (детерминированные каналы вместо реального времени), `Platform`-фикстура WinDivertCleanupTests.cs:8-17, JSON-билдеры VerificationHarnessTests.cs:18-41, UpdateDownloadProgressTests.cs (все тесты на фейковых часах/потоках), TorAutoBootstrapTests.cs:341-360 (чистые статические вызовы).

## P2

**ERR-7a | P2 | tests\NetCat.Tests\TorBridgeDiscoveryTests.cs:18-21**
```
        catch (TorBridgeDiscoveryException)
        {
            return;
        }
```
Условия: Moat API недостижим (DNS/TCP/TLS/дедлайн — FetchAsync оборачивает их в TorBridgeDiscoveryException, `TorBridgeDiscovery.cs:31,46,58,61,63`). Возникает: тест `OfficialMoatApiCanBeReachedUsingOnlyTheCapturedPhysicalInterface` (строки 8-23) при любом таком сбое делает `return` — «CanBeReached» проходит, ничего не достигнув. Что сломается: ложный зелёный — регрессия в FetchAsync (всегда бросает typed-исключение) невидна; асимметрия: другие исходы (IOException «не подтверждены физический интерфейс» `TorBridgeDiscovery.cs:21`, «служба не предоставила мосты» `:70`, SocketResourceExhaustedException `:42`) не ловятся и роняют тест. Опровергнуть: заставить FetchAsync всегда бросать TorBridgeDiscoveryException — тест останется зелёным.

**ERR-7b | P2 | tests\NetCat.Tests\TorAcceptanceDiagnosticsTests.cs:46-52**
```
        var wrongUiIp = "198.51.100.99";
        Assert.False(string.Equals(wrongUiIp, verifiedIp, StringComparison.OrdinalIgnoreCase));

        // Mismatched Country must be rejected
        var wrongUiCountry = "France";
        Assert.False(wrongUiCountry.Contains(verifiedCountryIso, StringComparison.OrdinalIgnoreCase));
```
Условия: всегда. Тест `V3_05_UiExitAssertion_RejectsMismatchedIpOrCountry` (39-60) не вызывает ни одного производственного метода — все ассерты сравнивают локальные литералы между собой (строки 47, 51, 52, 57, 58, 59); производственный аналог — `TorService.cs:892` (`string.Equals(withExit.ExitIp, identity.Address, StringComparison.OrdinalIgnoreCase)`) и `MainViewModel.cs:921-933` (TorExitCurrent/TorExitProofText) — не исполняется. Что сломается: ложный зелёный — любая правка сравнения IP/страны в production не красит тест; имя обещает «UiExitAssertion», которого в src нет (grep «UiExitAssertion» пуст). Опровергнуть: поменять OrdinalIgnoreCase на Ordinal в `TorService.cs:892` — тест не изменится.

**ERR-7c | P2 | tests\NetCat.Tests\TorAutoBootstrapTests.cs:279-282**
```
            lock (seenHosts)
            {
                Assert.Contains("www.phpmyadmin.net", seenHosts);
            }
```
Условия: всегда. Тест `TorPtHostResolverEnforcesAllowlistAndPublicIpv4Only` (245-289): имя обещает «EnforcesAllowlist **и** PublicIpv4Only», но единственный ассерт — что phpmyadmin *среди* запрошенных хостов; что не-allowlist хосты НЕ запрашивались и что loopback/127.0.0.1 (возвращается фейковым lookup'ом, строка 261) отвергается — не проверяется. additionally строка 250 `var logs = new List<string>();` и 264 `tor.Log = line => { lock (logs) logs.Add(line); };` — `logs` ни разу не читается (мёртвый код). Что сломается: ложный зелёный на половину имени; регрессия «resolver开始 querying all hosts» не видна. Опровергнуть: расширить PhysicalDnsLookup так, чтобы loopback проходил в тор — ассерт не дрогнет.

**ERR-7d | P2 | tests\NetCat.Tests\TrayRecoveryTests.cs:305-315**
```
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("pack://application:,,,/NetCat;component/Theme.xaml") });
                ready.SetResult(app.Dispatcher);
                Dispatcher.Run();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Task.GetAwaiter().GetResult().Invoke(action);
```
Условия: `Application.Current == null` (первый UI-тест пакета до появления Sta-приложения) И загрузка Theme.xaml/bindинга бросает на STA-потоке до `SetResult`. Если `Run()` позже падает — `TrySetException` уже бесполезен (TCS завершён) → исключение исчезает. Ср. `TrayInteractionTests.cs:161-169`, где тот же код обёрнут в `try/catch` с `ready.TrySetException` — `ready` никогда не completes, `GetResult()` (315) блокирует навсегда. Что сломается: висящий прогон вместо падения (xunit-таймаута на тест нет). Опровергнуть: сломать pack-URI Theme.xaml — TrayInteractionTests даст исключение, TrayRecoveryTests зависнет.

**ERR-7e | P2 | tests\NetCat.Tests\TcpListenerRecoveryTests.cs:90-92**
```
        await Task.Delay(450); Assert.InRange(Volatile.Read(ref calls), 4, 12);
        guard.Dispose(); await Task.Delay(100); var after = Volatile.Read(ref calls);
        await Task.Delay(300); Assert.Equal(after, Volatile.Read(ref calls));
```
Условия: реальное время под нагрузкой. Production-бэкофф 100/200/400 мс (`TcpListenerRecovery.cs:10,26-27`), у `CorporateDnsGuard` два accept-цикла (direct+vpn, `CorporateDnsGuard.cs:16,208`) — ожидаемое число вызовов к 450 мс ≈ 3 на цикл = 6, нижняя граница 4 требует, чтобы задержки не растянулись больше чем на ~50% (таймеры CI, 15.6 мс тики). Что сломается: хрупкий прогон — ложный отказ на загруженной машине; верхняя граница 12 недостижима при этом бэкоффе (проверяется фактически только низ). Опровергнуть: прогнать тест под CPU-нагрузкой/в CI и замерить `calls` к моменту ассерта.

## P3

**ERR-7f | P3 | tests\NetCat.Tests\ZapretStrategyTests.cs:27**
```
        foreach (var batch in Directory.GetFiles(root, "general*.bat"))
```
Условия: в `ModuleRoot/zapret` нет файлов под маской (каталог существует, но переименован/не fetched). Все ассерты (30-61) внутри цикла,guard'а `Assert.NotEmpty` нет (ср. TorAutoBootstrapTests.cs:23-25). Сейчас 21 файл совпадает — латентно. Что сломается: ложный зелёный с нулём ассертов. Опровергнуть: указать NETCAT_TEST_MODULE_ROOT на каталог с пустым zapret/.

**ERR-7g | P3 | tests\NetCat.Tests\TorOnlyUdpNativeTests.cs:63-66**
```
            catch (Exception) when (retry < 2)
            {
                await Task.Delay(200);
            }
```
Условия: любое исключение любой из первых двух попыток, включая провал xunit-ассертов (`XunitException` наследуется от Exception) — например `Assert.Equal(0, reply[1])` (53) или ассерт доставки UDP (59). Что сломается: первая настоящая неудача глотается и маскируется повтором; зелёный, если прошла ≥1 из 3 попыток, без следа, какая упала. Опровергнуть: детерминированно ломать первую попытку — тест позеленеет, никто не узнает.

**ERR-7h | P3 | tests\NetCat.Tests\TrayRecoveryTests.cs:231-235**
```
        while (root != null && !File.Exists(Path.Combine(root.FullName, "NetCat.sln"))) root = root.Parent;
        var source = File.ReadAllText(Path.Combine(root!.FullName, "src", "NetCat.UI", "App.xaml.cs"));
        Assert.DoesNotContain("vm.State.MinimizeToTray = false", source);
        Assert.Contains("availabilityChanged:", source);
        Assert.Contains("Presentation?.EndSession(finalState)", source);
```
Условия: всегда. Тест `AppDoesNotModifyMinimizeToTrayDuringTrayFailure` проверяет текст исходника, а не поведение: реформат (`MinimizeToTray  = false`, переименование переменной) проходит мимо DoesNotContain; имя «AppDoesNotModify…» обещает рантайм-гарантию. additionally строки 230-231 — ручной дубль `RoutingTests.FindRoot` (`RoutingTests.cs:337`). Что сломается: ложный зелёный при рефакторинге App.xaml.cs. Опровергнуть: переставить пробелы в `vm.State.MinimizeToTray = false` в App.xaml.cs — ассерт не дрогнет.

**ERR-7i | P3 | tests\NetCat.Tests\TorPayloadVerificationTests.cs:57-59**
```
            var field = typeof(TorService).GetField("snapshot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            field?.SetValue(service, new TorSnapshot(TorState.Ready, 100, currentPid, port, 1, "1.0", "Ready",
                ControlReady: true, SocksReady: true, CircuitEstablished: true));
```
Условия: переименование поля `snapshot` (exists: `TorService.cs:36`) → `field == null` → инъекция тихо пропускается; тесты 1, 2, 4 ассертят `Assert.False(...)` и позеленеют вакуумно (тест 3 с `Assert.True` спасает от полного молчания). additionally строка 23 `var service = new TorService("tor.exe", tempRoot)` — без `using` (TorService IDisposable; в других файлах пакета — `using var`, ср. Zapret2AndTorLatencyTests.cs:386). Что сломается: скрытая деградация injector-паттерна + неиспользуемый сервис. Опровергнуть: переименовать поле — тесты 1/2/4 останутся зелёными.

**ERR-7j | P3 | tests\NetCat.Tests\UpdateProgressUiTests.cs:48-52**
```
            var output=Path.Combine(RoutingTests.FindRoot(),"artifacts","update-progress-ui.png");
            var content=(FrameworkElement)window.Content;
            var image=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(content);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            using(var file=File.Create(output))encoder.Save(file);
```
Условия: чистый клон/CI — `/artifacts/` в .gitignore (`.gitignore:7`), каталога нет → `File.Create` бросает DirectoryNotFoundException. Ср.: TouchpadScrollTests.cs:115 пишет PNG только под env `NETCAT_SCALE_RENDER_DIR`, OpenVpnHomeLayoutTests.cs:39 — с fallback. Что сломается: хрупкий прогон (падает инфраструктура, а не поведение). Опровергнуть: удалить artifacts/ и прогнать тест.

**ERR-7k | P3 | tests\NetCat.Tests\VerificationHarnessTests.cs:90-96**
```
        var info=new System.Diagnostics.ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
```
```
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await child.WaitForExitAsync(timeout.Token);
        Assert.True(child.ExitCode==0,(await output)+(await error));
```
Условия: реальный powershell.exe + реальный `VerificationCollectors.Tests.ps1` (строка 91) + 15-сек дедлайн; поиск root-подъёмом к `scripts/verification` (88). Что сломается: хрупкий прогон на медленной машине (таймаут → OperationCanceledException без диагностики, дочерний процесс не убивается); зависимость от существования ps1. Опровергнуть: замедлить машину/убрать ps1 — тест краснеет не по поведению.

**ERR-7l | P3 | tests\NetCat.Tests\Zapret2AndTorLatencyTests.cs:312-314**
```
            "bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,
            "net8.0-windows");
```
Условия: путь к бинам LifetimeProbe выводится из имени конфигурационной папки *тестового* проекта (Debug/Release) и применяется к пути *другого* проекта. Если LifetimeProbe собран в другой конфигурации (ср. жёсткий "Release" в Candidate19PreflightTests.cs:17) или не собран — `Directory.GetFiles(probeDir)` (315) бросает DirectoryNotFoundException. Что сломается: хрупкий прогон, зависящий от раскладки сборки двух проектов. Опровергнуть: собрать LifetimeProbe в Release, тесты запускать из Debug.

**ERR-7m | P3 | дубли между файлами пакета**
- `OnUi` + `SendMessage`: TrayInteractionTests.cs:153-176 и 178-179 ≈ TrayRecoveryTests.cs:300-318 и 320 (расхождение уже есть: catch только в первом — ERR-7d).
- Тardown через рефлексию в `exiting`/`timer`: TrayInteractionTests.cs:144-146 ≈ TrayRecoveryTests.cs:280-282 (дословно одинаковые три строки).
- Фейк-обработчик `Func<HttpRequestMessage,HttpResponseMessage> → HttpResponseMessage`: TorPayloadVerificationTests.cs:10-14 ≈ Zapret2AndTorLatencyTests.cs:43-47.
- Обёртка `private static UdpClient CreateSafeUdp() => TestSockets.CreateSafeUdpClient();`: TcpListenerRecoveryTests.cs:34 = TorOnlyUdpNativeTests.cs:12.
- «Дефолтный интервал 15»: VpnMonitoringIntervalTests.cs:38 и TouchpadScrollTests.cs:321 (два места кодируют одну константу).
- Подъём к корню: TrayRecoveryTests.cs:230-231 дублирует RoutingTests.cs:337; VerificationHarnessTests.cs:88 — третий якорь (`scripts/verification`).
Что сломается: расхождение копий (OnUi уже разъехалась: одна с catch, другая без). Опровергнуть: grep — цитаты совпадают.

**ERR-7n | P3 | удаление temp-каталогов: несогласованный паттерн**
Без catch/retry: TelegramConnectCrashTests.cs:138 `finally { if(Directory.Exists(root))Directory.Delete(root,true); }`, TelegramUpdateRuntimeTests.cs:112, UpdateRecoveryTests.cs:128, ZapretFingerprintLuaTests.cs:45, TrayInteractionTests.cs:149, TrayRecoveryTests.cs:224 и 285, WinDivertCleanupTests.cs:79, TorAcceptanceDiagnosticsTests.cs:99 и 123. С catch (и даже сбросом атрибутов): TorComponentInstallTests.cs:76-87, Zapret2AndTorLatencyTests.cs:23-29, TorPayloadVerificationTests.cs:36, Candidate32UiAuditTests.cs:15-18. Условия: Windows-лок/антивирус сразу после остановки процесса/записи. Что сломается: хрупкий прогон — тест зелёный, а Dispose/Delete красит. Опровергнуть: прогнать с включённым антивирусным сканом или повторить Delete в цикле.

**ERR-7o | P3 | tests\NetCat.Tests\TestSockets.cs:25-33**
```
            catch (SocketException)
            {
                ok = false;
            }
```
(строка 33: `if (ok) break;`) Условия: все 50 попыток `DrainEphemeralExclusion` (10-35) не удаются (исчерпание эфемерного диапазона). Возникает: метод выходит молча, без сигнала; вызывающие (TorOnlyUdpNativeTests.cs:19, TestSockets.cs:73) полагаются, что диапазон.drained. Что сломается: скрытая инфраструктурная неудача — дальше всё спасают 50 случайных портов в SafePort (37-57), но диагностики нет. Опровергнуть: Instrument — логировать/asserт при исчерпании 50 попыток.

**ERR-7p | P3 | tests\NetCat.Tests\TouchpadScrollTests.cs:48 и 248**
```
            if (SystemParameters.ClientAreaAnimation) Assert.Equal(0, viewer.VerticalOffset);
```
```
            Assert.True(delays.Max() < 750, $"Input dispatch took {delays.Max():F1} ms while scrolling and receiving log batches.");
```
Условия: строка 48 — на машине с выключенной анимацией первый ассерт молча пропускается (тест проверяет меньше, чем заявляет имя «PrecisionDeltasAccumulate…»); строка 248 — порог реального времени 750 мс на dispatch под нагрузкой; строки 218-220 — ассерты к рабочей области реального монитора (`IncreasingScaleKeepsWindowInsideCurrentMonitorWorkArea`). Что сломается: хрупкий прогон + условная проверка. Опровергнуть: сменить параметры мыши/анимации и загрузить машину.

**ERR-7q | P3 | tests\NetCat.Tests\VerificationModel.cs:13 и 245**
```
    public const string ReleaseHash = "2671DB7C363C9ACBD3FCC9F6E1C992C2F92E8509063133DBFBC9EB8682A8D5B3";
```
```
        Check("CandidateIdentity", "Candidate25", Read<string>(input, "CandidateIdentity"), Read<string>(input, "CandidateIdentity") == "Candidate25");
```
Условия: новая сборка релиза с другим хэшем / смена Candidate (产品 уже Candidate32 — см. Coverage HEAD). Возникает: stage "Manual" отвергает новый кандидат, `Validate` (279-288) отвергает evidence со SchemaVersion/Candidate ≠ "25.1"/"Candidate25" (277, 283). Что сломается: хрупкая связь с версией релиза (возможно, намеренная schema-версионность). Опровергнуть: поменять ReleaseHash на фактический хэш релиза — Manual-тесты покраснеют.

**ERR-7r | P3 | tests\NetCat.Tests\TorAutoBootstrapTests.cs:191-193**
```
        using var waitSecond = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waitSecond.CancelAfter(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await echo.ReceiveAsync(waitSecond.Token));
```
Условия: чужая UDP-датаграмма (0x99, отправка 190) задерживается дольше 250 мс (нагрузка) и приходит во время ожидания легитимной; затем 195-196 ожидают 0x22, а получают 0x99. Что сломается: хрупкий прогон (негативное окно 250 мс без буфера). Опровергнуть: прогнать под нагрузкой; или увеличить окно до 2×250 мс.

**ERR-7s | P3 | tests\NetCat.Tests\TelegramUpdateRuntimeTests.cs:19-20 и 110-113**
```
            var source=Path.Combine(RoutingTests.ModuleRoot,key);
            foreach(var file in Directory.GetFiles(source,"*",SearchOption.AllDirectories))
```
```
    public void Dispose()
    {
        if(Directory.Exists(root))Directory.Delete(root,true);
    }
```
Условия: конструктор каждого из 6 тестов копирует весь `tg-runtime`+`tg-ws-proxy` из bin (python-runtime на каждый тест); отсутствие каталогов в ModuleRoot → DirectoryNotFoundException в конструкторе (все тесты класса краснеют по инфраструктуре); Dispose без catch (см. ERR-7n). Что сломается: медленный и хрупкий прогон. Опровергнуть: замерить время класса; убрать tg-runtime из bin.

**ERR-7t | P3 | tests\NetCat.Tests\TrayRecoveryTests.cs:185-186**
```
        var show = Task.Run(() => NetworkOwner.ShowExistingAsync(pipe));
        while (!show.IsCompleted) Pump(TimeSpan.FromMilliseconds(20));
```
Условия: pipe-рейлингзвук `ShowExistingAsync` зависает (серверный `owner.Listen` не отвечает). Возникает: `Pump` крутится без дедлайна/отмены — бесконечный цикл вместо таймаута. Что сломается: висящий прогон (аналог ERR-7d, другой механизм). Опровергнуть: сломать callback listen — тест зависнет, а не упадёт по таймауту.

**ERR-7u | P3 | tests\NetCat.Tests\UpdateRecoveryTests.cs:85-86**
```
        var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"cmd.exe")) {UseShellExecute=false,CreateNoWindow=true,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden,Arguments=$"/d /c mklink /J \"{link}\" \"{outside}\""};
        using var process=System.Diagnostics.Process.Start(start)!;await process.WaitForExitAsync();Assert.Equal(0,process.ExitCode);
```
Условия: mklink /J не удался (длинный путь, политики) — stderr не перенаправлен, в ассерт уходит только ExitCode; `WaitForExitAsync` без таймаута. Что сломается: плохая диагностика падения + потенциальный висок. Опровергнуть: сделать ссылу заведомо невалидной — сообщение будет «0 != 1» без текста.

**ERR-7v | P3 | tests\NetCat.Tests\VpnMonitoringIntervalTests.cs:78 и 192-193**
```
            Assert.Equal(autoSwitch ? 4 : 9, timeout);
```
```
            await Task.Delay(100);
            Assert.Equal(1, calls); Assert.False(clock.Waits.Reader.TryPeek(out _));
```
Условия: строка 78 жёстко дублирует производственный auto-switch-таймаут (4) и TestTimeoutSeconds из InlineData-контекста — смена константы в production красит тест (возможно, намеренная связка); строки 192-193 — негативныйwindow `Task.Delay(100)` (доказательство отсутствия второго цикла в 100 мс; сам ассерт `TryPeek` — детерминированный). Что сломается: хрупкая связка с константами + окно реального времени. Опровергнуть: поменять production-таймаут 4→5 — тест покраснеет.

**ERR-7w | P3 | tests\NetCat.Tests\WinDivertCleanupTests.cs:18-19**
```
    private static string Modules => Path.Combine(Path.GetTempPath(), "NetCat-Cleanup", "modules");
    private static string Driver => Path.Combine(Modules, "zapret", "bin", "WinDivert64.sys");
```
Условия: путь статический, общий для всех тестов класса (не per-Guid, в отличие от остальных файлов пакета). Сейчас безопасно: `Platform` — фикстура, `Cleanup` ничего не пишет. Что сломается: если Cleanup/EnsureSupportedLibrary начнёт создавать файлы — тесты начнут течь друг в друга без ведома. Опровергнуть: grep на File.Create/Directory.CreateDirectory в WinDivertDriverCleanup — сейчас нет.

**ERR-7x | P3 | tests\NetCat.Tests\TorAutoBootstrapTests.cs:149**
```
        Assert.True(echoPort > 0);
```
Условия: `echoPort` — из `((IPEndPoint)echo.LocalEndpoint).Port` (129), всегда > 0. Что сломается: тавтологический ассерт-наполнитель в тесте `GuardedDirectGatewayRejectsUnauthorizedClientPidEvenWithValidCredentials` — ничего не проверяет. Опровергнуть: тривиально.

**ERR-7y | P3 | tests\NetCat.Tests\TrayInteractionTests.cs:42**
```
        Assert.True(window.IsActive);
```
Условия: `IsActive` зависит от foreground-фокуса реального окна (RDP, другое приложение с focus-lock, лок激活). Что сломается: хрупкий прогон — активация могла пройти, а фокус не передан. Опровергнуть: прогнать под RDP/с параллельным окном.

**ERR-7z | P3 | tests\NetCat.Tests\VerificationModel.cs:35 и 40**
```
        return line != null && Regex.IsMatch(line, @"\bruntimeLifecycle=Running\b") && Regex.IsMatch(line, @"\bfinalStatus=Healthy\b");
```
```
        ["TunDataPathHealthy"] = Regex.IsMatch(text.Split('\n').LastOrDefault(x => x.Contains("TUN_OBSERVE")) ?? "", @"\blocalDataPath=True\b", RegexOptions.IgnoreCase),
```
Условия: `AuthoritativeTun` регистрозависима, `Tun` — IgnoreCase; один и тот же лог с другим регистром даёт согласованные/рассогласованные вердикты двух полей одной evidence. Что сломается: скрытая несогласованность модели (P3). Опровергнуть: прогнать Evaluate на тексте `tun_observe runtimeLifecycle=RUNNING` — расхождение видно.

**ERR-7aa | P3 | связь с русским текстом/индексами вкладок**
- TrafficProbeUxTests.cs:54 `Assert.Contains(passes ? "сайты 2/2" : "сайты 1/2", result.Summary);`
- TrafficProbeUxTests.cs:116-117 `Assert.DoesNotContain("Проверить трафик текущего TUN", buttons);` / `Assert.DoesNotContain("Применить маршруты", buttons);` (+122-126 «Трафик выбранного», «Применить правила»; индексы вкладок 0/1/2/4/5 — 113, 119, 124, 157, 178-180).
- TrayInteractionTests.cs:94 `Assert.Equal("Открыть NetCat", open.Header);` (+ `menu.Items[0]` — 93).
- Zapret2AndTorLatencyTests.cs:367 `Assert.Equal("Запущен: general (ALT).bat · обход не подтверждён", vm.ZapretStatus);` (+350, 354, 359, 370).
- UpdateDownloadProgressTests.cs:69 `Assert.Contains("МБ/с",row.DownloadSpeed);`
Условия: любое переформулирование метки/формата summary/порядка вкладок. Что сломается: хрупкий прогон (текстовая перестановка красит тесты поведения, которые не меняли). Опровергнуть: сменить одну метку в XAML/резюме — тесты покраснеют.

**ERR-7bb | P3 | рефлексия в приватные поля как основной механизм**
- TelegramConnectCrashTests.cs:55 `var process=(ProcessHost)typeof(NetCat.Network.TelegramService).GetField("process",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(vm.Telegram)!;` (+72, 79-81, 91-92 — OpenTelegram_Click/TelegramLink_Click/ProxyConnection/connection).
- TrayInteractionTests.cs:67-68 `var loop = typeof(RuntimeCoordinator).GetField("loopTask", BindingFlags.Instance | BindingFlags.NonPublic)!;` / `Assert.Null(loop.GetValue(coordinator));`.
- TrayRecoveryTests.cs:288-289 (`source`), VpnMonitoringIntervalTests.cs:33 (`loopTask`), TorPayloadVerificationTests.cs:57 (`snapshot`).
Условия: переименование приватного поля/метода → `GetField(...)!` даёт null → NRE (падение видно, но сообщение — «Value does not exist» без имени теста-контекста). Что сломается: хрупкость к рефакторингу имён; часть тестов проверяет结构设计 через приватные поля, а не поведение. Опровергнуть: переименовать `process`/`loopTask` — тесты упадут NRE.

**ERR-7cc | P3 | tests\NetCat.Tests\VpnMonitoringIntervalUiTests.cs:52-55**
```
        var before = DateTime.Now;
        await Maintenance(vm).TickAsync();
        var after = DateTime.Now;
        Assert.InRange(Maintenance(vm).NextProfileTest, before.AddSeconds(seconds), after.AddSeconds(seconds));
```
Условия: wall-clock `DateTime.Now` вокруг асинхронного TickAsync; перевод системных часов/переход летнее-зимнее между before/after, либо расписание внутри scheduler'а на другом часах (monotonic/UTC) — окно не совпадёт. Что сломается: хрупкий прогон (редко, но возможно). Опровергнуть: сдвинуть системные часы на тесте или подменить IClock (в sibling-тестах VpnMonitoringIntervalTests.cs ControlledClock есть — здесь нет).

**ERR-7ad | P3 | tests\NetCat.Tests\UpdateProgressUiTests.cs:60**
```
        finally {window.CloseTestWindow();Theme.Apply(new());}
```
Условия: `Theme.Apply(new())` сбрасывает глобальную тему к дефолту, а не к предыдущему состоянию; тесты, читающие ресурсы без своей установки темы (TouchpadScrollTests.cs:155, 277 `Application.Current!.FindResource("CardList")`; UpdateProgressUiTests.cs:44 `UpdateFillBrush`), зависят от накопленного порядка выполнения. Параллелизация отключена (TestIsolation.cs:7), поэтому порядок фиксирован — риск latent. Что сломается: хрупкость глобального состояния (линза «д»). Опровергнуть: включить parallelization или переставить порядок — CardList-ассерты могут не найти ресурс.

## Сводка

- P2: 5 (ERR-7a…7e), P3: 24 (ERR-7f…7ad). P0/P1 нет — в тестовом пакете нет потерянных данных/захвата; худшие сценарии — ложный зелёный (a/c) и висящий прогон (d-асимметрия, pump-цикл).
- Главные ложные-зелёные: ERR-7a (catch→return), ERR-7b (тавтология без production-вызова), ERR-7c (имя шире ассертов + мёртвый `logs`), ERR-7f (вакуумный цикл), ERR-7g (глотание ассертов ретраями).
- Главные хрупкие прогоны: ERR-7e (450 мс окно), ERR-7p (750 мс + условный ассерт), ERR-7k/7l/7s (реальные процессы, раскладка bin/сборки), ERR-7d/7t (висяк без таймаута).

## Не прочитано

- Файлы пакета ERR-7 — прочитаны все 27 полностью.
- Из чужих пакетов прочиты точечно для контекста: Candidate26EgressTests.cs (1-60), Candidate32TrafficAndDisplayTests.cs (205-284, только TrafficFixture), Candidate32UiAuditTests.cs (1-100), Candidate12Tests.cs (только строка 98 `class Fixture`), ModuleUpdateAvailabilityTests.cs (только grep Supported/Unapproved), RoutingTests.cs (1-60 + grep 288-340), Candidate18NativeCollection.cs (полностью, 8 строк).
- Из src: TorService.cs (~954 строк) — только grep (`snapshot`:36, `IsAuthorizedTorClientPid`:939, 890-894); CorporateDnsGuard.cs (1-60 + grep 208); OpenVpnDestinationGateway.cs (только grep 76); MainWindow.xaml.cs (только grep CloseTestWindow:1178); MainViewModel.cs (только grep 918-933); WinDivertDriverCleanup.cs, RuntimePlanner.cs, OpenVpnRetryController.cs — не читались (использовались через VerificationModel/MainBudget и MAP).
- Остальные 180 тест-файлов (пакеты ERR-1…ERR-6, ERR-8…ERR-11), probe-проекты, scripts/, docs/, artifacts/, configs.txt — не читались (по назначению пакета).
- `tests/NetCat.Tests/VerificationCollectors.Tests.ps1` — существует (ссылка VerificationHarnessTests.cs:91), но не читался (Pester-обвязка, вне среза ERR-7).