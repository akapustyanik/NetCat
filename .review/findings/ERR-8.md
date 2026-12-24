<!-- пакет ERR-8 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

# ERR-8 — probe-проекты вне sln (отчёт)

**Назначено:** ERR-8 — 6 probe-проектов: `tests\NetCat.ComponentAcceptance`, `NetCat.RealAppAcceptance`, `NetCat.RecoveryProbe`, `NetCat.TrustProbe`, `NetCat.VmAcceptance`, `NetCat.ZapretParity` (Program.cs ×6). LifetimeProbe — у CONC-2b, инфраструктура ERR-8b (TestIsolation, TestSockets, VerificationHarness, VerificationModel) — у ERR-6/7.

**Прочитано целиком:** все 6 Program.cs, все 6 csproj, TrustProbe\README.md; для сверки семантики — `RouterService.cs:790-817` (WaitPortAsync), `NetworkOwner.cs:183-205` (ExitExistingAsync), `ModuleUpdater.Progress.cs:1-40` (InstallPreparedAsync), `ZapretValidation.cs` (весь), `Directory.Build.props`, `RoutingTests.cs:1-40`, скрипты-потребители: `Run-TorRealApp.ps1` (весь), `Run-Candidate25-Autostart.ps1` (весь), `Test-Candidate25Evidence.ps1` (весь), `Run-Candidate24-FullAcceptance.ps1:55-129`, `Run-Candidate25-FullSystemAcceptance.ps1:196-305`. Инфра-контракт ModuleRoot (`NETCAT_TEST_MODULE_ROOT`, RoutingTests.cs:13-14) относится к NetCat.Tests; probe-проекты его **не** используют (см. ERR-8y).

---

## Находки

**ERR-8a | P2 | tests\NetCat.VmAcceptance\Program.cs:647 (поля exclusion-результатов — 539-548)**
```csharp
    return results.Any(x=>x.GetType().GetProperty("Passed")?.GetValue(x) is false)?1:0;
```
Условия: прогон native-секции (вызовы по умолчанию, `Start-Process ... --out`). Результаты `IndependentTransportExclusion` (строки 539-548) имеют поля `Status`/`Confirmed`, но **не** `Passed`; `GetProperty("Passed")` для них → null → `null is false` → false.
Что сломается: NOT_CONFIRMED-исключение (строка 544, `Status=error==null?"CONFIRMED":"NOT_CONFIRMED"`) не влияет на exit code; потребитель `Run-Candidate25-FullSystemAcceptance.ps1:210` (`if ($exitCode -ne 0) { throw "Native runner stage FAILED..." }`) примет провал exclusion-теста за PASS всей стадии. Пустой `results` (ни одного теста не найдено рефлексией) — тоже exit 0.
Как опровергнуть: сломать exclusion (занять порт до netsh-добавления) — `native-results.json` покажет NOT_CONFIRMED, `runner.json` ExitCode=0, скрипт не бросит.

**ERR-8b | P2 | tests\NetCat.RealAppAcceptance\Program.cs:271-272 и 308-309**
```csharp
                outcome = TestOutcome.ConnectedPass;
                return 0;
```
Условия: сценарии `vpn-only-germany` (return на 272) и `off-baseline` (return на 309) — ранний выход из try **до** кода после finally (783-795: `overallSuccess`, Console.WriteLine, `return overallSuccess ? 0 : 1`).
Что сломается: finally (681-781) может понизить outcome до InfrastructureFail (765-768) и записать в result-private.json `Success=false` (773-780), но процесс вернёт жёсткий 0 и консольную сводку не напечатает (stdout-private.txt пуст). Потребитель `Run-TorRealApp.ps1:139` читает только exit code: `if($result.ExitCode -ne 0){throw ...}` — evidence говорит «fail», exit говорит «pass». Сирамотки достижимы: orphan tor/lyrebird (696-706), провал post-exit HTTPS (740-745), сбой восстановления settings (715-735).
Как опровергнуть: на VM11 прогнать vpn-only-germany и сравнить `exit-code.txt` (0) и `result-private.json` (Success/Outcome) при искусственном orphan-процессе или сбое HTTPS после выхода.

**ERR-8c | P3 | tests\NetCat.ComponentAcceptance\Program.cs:25-26, 73**
```csharp
    try{await test(folder);results.Add(new{Name=name,Passed=true});}
    catch(Exception e){results.Add(new{Name=name,Passed=false,ErrorClass=e.GetType().Name});}
```
Условия: любой из трёх тестов (fresh-install / health-failure-rollback / tampered-companion-rejected) падает.
Что сломается: `Environment.ExitCode` в файле не выставляется нигде (73 строка — финальная запись result.json; top-level statements → exit 0), поэтому потребитель, сверяющий код выхода, видит PASS при полностью провале; в result.json остаётся только имя класса исключения — message/stack потеряны, диагностика требует повторного прогона. В scripts/ и .github/ вызовов ComponentAcceptance не найдено (grep), проект вне sln — поэтому P3.
Как опровергнуть: grep `ExitCode` по файлу (нет); запуск со специально сломанным пакетом — exit 0 при Passed=false в result.json.

**ERR-8d | P3 | tests\NetCat.ZapretParity\Program.cs:69**
```csharp
if(manualAccepted&&!managedAccepted)Environment.ExitCode=1;
```
Условия: нет интернета/DNS в гостевой VM — все probe-фазы падают, `Evaluate` возвращает Accepted=false (ZapretValidation.cs:19: `if (groups != services.Length) return new(false, ...)`), значит manualAccepted=false и условие ложно.
Что сломается: прогон, не проверивший ни одного успешного probe, завершается exit 0; `ManualWorksNetCatFails=false` (66) смешивает «паритет» и «всё мертво». parity.json честно фиксирует Phases, но код выхода — единственный грубый сигнал, и автоматического читателя у ZapretParity в репозитории нет (grep scripts/.github пуст).
Как опровергнуть: отключить сеть в гостевой VM и запустить — все outcomes failed, exit 0.

**ERR-8e | P3 | tests\NetCat.RecoveryProbe\Program.cs:41-42**
```csharp
    var details = await child.StandardOutput.ReadToEndAsync();
    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25));
```
Условия: child-процесс (копия самого probe как NetCat.exe, строка 29) зависает в `DurableUpdate.Recover` до записи JSON и закрытия stdout.
Что сломается: 25-секундный колпачок стоит на WaitForExitAsync, который достигается **после** ReadToEndAsync; зависший child вешает probe навсегда — guard бесполезен.
Как опровергнуть: заблокировать child до вывода (отладка/искусственный latch) — родитель ждёт бесконечно, хотя 25 с «полагается» ограничить ожидание.

**ERR-8f | P3 | tests\NetCat.RecoveryProbe\Program.cs:20**
```csharp
if (args is not ["run"]) return; // a fixture task can never start real NetCat
```
Условия: вызов без аргументов или с опечаткой в режиме.
Что сломается: тихий exit 0 без всякого вывода — потребитель не отличает «прогон прошёл» от «режим не выбран»; для харнесса с exit-политикой (ср. ERR-8a/8c) это замаскированная неудача.
Как опровергнуть: запустить `NetCat.RecoveryProbe.exe` без аргументов — exit 0, stdout пуст.

**ERR-8g | P3 | tests\NetCat.RecoveryProbe\Program.cs:13 (и tests\NetCat.TrustProbe\Program.cs:88)**
```csharp
    catch (IOException error) { blocked = error.Message.Contains("внешний помощник"); }
```
Условия: переформулировка сообщения в src — якорь «внешний помощник» ↔ `UpdateJournal.cs:114` («Для восстановления запущенного NetCat.exe требуется внешний помощник.»); аналогично TrustProbe:88 `error.Message.Contains("подписанную")` ↔ `PublisherTrust.cs:27`.
Что сломается: правка текста исключения в src молча меняет результат probe (blocked=false → exit 1 в RecoveryProbe; unsignedAppRejected=false → exit 1 в TrustProbe) без падения сборки.
Как опровергнуть: grep «внешний помощник» / «подписанную» по src — ровно по одному владельцу каждого сообщения; переименовать его — probe покраснеет без изменения своей логики.

**ERR-8h | P3 | tests\NetCat.TrustProbe\Program.cs:37 (аналогично 53-54, 60-61, 70-71; вывод — 91)**
```csharp
        try { using var lease = core ? ModuleIntegrity.Acquire(module, folder) : ReviewedRuntimeTrust.Acquire(module, folder); forgedAccepted = true; }
```
Условия: внутри `foreach` по четырём модулям (18-75) случается исключение **не** InvalidDataException (UnauthorizedAccessException от SetAccessControl, IOException от файловой системы).
Что сломается: catch узкий — чужое исключение летит наружу, `Console.WriteLine(...Results = results...)` (91) не достигается, finally (94) удаляет root: evidence по уже пройденным модулям теряется целиком, остаётся только stack в stderr.
Как опровергнуть: сделать read-only ACL на одном из файлов — прогон умирает без JSON.

**ERR-8i | P3 | tests\NetCat.RealAppAcceptance\Program.cs:658-669**
```csharp
                    results.Add(new { Stage = "Real UI Tor OFF", Toggled = true, FinalToggleState = tp.Current.ToggleState.ToString() });
```
Условия: blocked-ветка (bootstrap != 100). Цикл 664-668 polls ToggleState.Off без достижимого исхода, а поле `Toggled` захардкожено true.
Что сломается: evidence-поле врёт именем: при таймауте поллинга (состояние On) в result-private.json будет `Toggled=true`; правда только в `FinalToggleState`. Плюс вся ветка 658 (`if (toggle.TryGetCurrentPattern(...))`) при отсутствии паттерна молча пропускается — асимметрия с connected-ветвью, где отсутствие паттерна бросает (528-529: `"Actual Tor toggle is not accessible."`).
Как опровергнуть: имитировать тугл, не уходящий в Off, — `Toggled=true` при `FinalToggleState=On`.

**ERR-8j | P3 | tests\NetCat.VmAcceptance\Program.cs:478 (ср. 505)**
```csharp
    bool revisionAdvanced = afterRevision >= beforeRevision;
```
Условия: `--test-continuity`; SessionRevision не увеличился (ApplyAsync не тронул ревизию).
Что сломается: условие `>=` удовлетворяется и без прогресса, тогда как evidence-поле называется `SessionRevisionIncremented = (afterRevision > beforeRevision)` (505) и входит в `pass` (483) через `revisionAdvanced`: ассерт weaker имени — «не тем» способом. Тест может дать CONFIRMED PASS при инкременте=false в том же JSON.
Как опровергнуть: прочитать 478 и 505 рядом — `>=` против `>`; сломать инкремент ревизии — pass всё равно true.

**ERR-8k | P3 | tests\NetCat.VmAcceptance\Program.cs:599 (и 634-646)**
```csharp
if (realOvpn != null)
```
Условия: на Desktop ни одного пользователя нет `*.ovpn` (586-598) → секция импорта openvpn не пишет **ни одного** evidence-файла (нет ветки else, нет маркера «skipped»). Аналогично 634-646: `PhysicalNetwork.Capture()` бросает → `Status="BLOCKED..."`, `FullApplicationAcceptanceVerified=false`, но exit code (647) этого не видит.
Что сломается: стадия «молча исчезает» при отсутствии входного артефакта — ранние return/skip без сигнала; читатель evidence не отличает «импорт прошёл» от «импорта не было».
Как опровергнуть: запустить default-режим на VM без Desktop\openvpn — `openvpn-import-results.json` отсутствует, exit 0.

**ERR-8l | P3 | tests\NetCat.RealAppAcceptance\Program.cs:808-813 (дубли между probe-проектами)**
```csharp
    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
```
Условия: общие хелперы копипастятся: свободный порт ×3 (RealAppAcceptance:808-813 свой; ZapretParity:18 `OpenVpnService.FreePort()` ↔ OpenVpnService.cs:572; VmAcceptance:517 `OpenVpnService.FreeTcpUdpPort()` ↔ :594); hash-хелпер ×3 (RecoveryProbe:33 `Hash(path)`, VmAcceptance:369 `HashFile(path)`, ZapretParity:25 `Hash(text)`); elevation-guard ×2 (RecoveryProbe:21-22, TrustProbe:14-15 — одинаковая проверка WindowsPrincipal с разными сообщениями); якорь machine name ×4 (RealAppAcceptance:40 `"WIN-7I3AC7OTADD"`, VmAcceptance:37 `"WIN-FMC6ISGUK3D"`, Run-TorRealApp.ps1:32,40); regex run-name ×2 (RealAppAcceptance:47 ↔ Run-TorRealApp.ps1:3); циклы «ждать процесс» ×6 (RealAppAcceptance:235-242, 538-563, 586-595, 600-605; ZapretParity:45,50).
Что сломается: правка политики (например, таймаута ожидания TUN) требует синхронной правки 2-6 мест; расхождение версий хелперов уже видно (FreePort с TOCTOU-окном против FreeTcpUdpPort).
Как опровергнуть: grep `FreePort|FreeTcpUdpPort|SHA256.HashData|IsInRole(WindowsBuiltInRole` по tests\NetCat.*\Program.cs.

**ERR-8m | P3 | tests\NetCat.RealAppAcceptance\Program.cs:1019-1039 (мёртвый код)**
```csharp
    private static void ClickElement(AutomationElement element)
```
Условия: статический анализ вызовов — `ClickElement` определён, но не вызывается ни в одном месте файла (клик-точки: 533 и 548 вызывают `SingleClickToggle`; 554 — `BringToForeground`).
Что сломается: мёртвый код с двумя P/Invoke-ветами (keybd_event + mouse_event) и собственными `catch { }` (1029, 1038) — поддерживает видимость живого API, которого нет. Сюда же мёртвое условие `!OperatingSystem.IsWindows()` (RealAppAcceptance:40, VmAcceptance:37) при TFM `net8.0-windows` (Directory.Build.props:3).
Как опровергнуть: grep `ClickElement(` по файлу — одно определение, ноль вызовов.

**ERR-8n | P3 | tests\NetCat.RealAppAcceptance\Program.cs:216**
```csharp
            results.Add(new { Stage = "Direct baseline", Https = await HttpsAsync(null, ct), PhysicalInterface = PhysicalNetwork.Capture().Index });
```
Условия: baseline-фаза до запуска приложения.
Что сломается: код ответа не сравнивается с 204 — единственное место, где результат HttpsAsync не ассертится (ср. проверки `!= 204` на 149, 246, 305, 327, 395, 613). Captive-портал с 200/302 (AllowAutoRedirect=false, 890) тихо попадёт в evidence как «baseline».
Как опровергнуть: подменить ответ gstatic на 200 — baseline-запись пройдёт без ошибки.

**ERR-8o | P3 | tests\NetCat.RealAppAcceptance\Program.cs:229-231**
```csharp
                await Task.Delay(2000, ct);
                int torCount = Process.GetProcessesByName("tor").Length;
                if (torCount > 0) throw new IOException($"Tor process running ({torCount}) during VPN-only scenario.");
```
Условия: vpn-only сценарий; фиксированные 2 секунды перед подсчётом tor-процессов.
Что сломается: гонка на false-pass — если tor в vpn-only-сценарии поднимется позже 2 с (медленный старт рантайма), ассерт `torCount > 0` его не увидит и тест зелёный при формально нарушенном условии «0 Tor child processes».
Как опровергнуть: добавить в рантайм-старт задержку >2 с до spawn tor — проверка пропустит.

**ERR-8p | P3 | tests\NetCat.RealAppAcceptance\Program.cs:833-834**
```csharp
                if (Parent(process) != owner.Id || !string.Equals(process.MainModule!.FileName, Path.Combine(Path.GetDirectoryName(exe)!, "modules", "tor", "tor.exe"), StringComparison.OrdinalIgnoreCase) || process.StartTime < owner.StartTime)
                    throw new IOException("Tor process ownership did not match actual EXE.");
```
Условия: сценарий auto-warm — Session 1 завершается `s1App.Kill()`/ExitExistingAsync (169-171) с единственным `Task.Delay(1000)` (172); Session 2 вызывает WaitForOwnedTorAsync (313), который перебирает **все** `run-*` каталоги (824), включая старый от Session 1.
Что сломается: если старый tor ещё жив (job-object-убийство асинхронно), `Parent(oldTor) != owner.Id` или `StartTime < owner.StartTime` → немедленный throw без ретрая (в отличие от control-соединения, где есть цикл восстановления 869-875). Race auto-warm-сценария: редкий ложный FunctionalFail.
Как опровергнуть: ускорить/замедлить остановку Session 1 — повторные прогоны auto-warm иногда падают на «ownership did not match».

**ERR-8q | P3 | tests\NetCat.RealAppAcceptance\Program.cs:713**
```csharp
                    catch { try { Directory.Delete(settingsRoot, true); } catch { } }
```
Условия: `Directory.Move(settingsRoot, tested-settings)` (712) упал (занятая ручка, lock).
Что сломается: вложенное глотание — вместо сохранения tested-settings каталог молча **удаляется** целиком (новые настройки прогона теряются), ошибка Move никуда не пишется (restore-error.txt покрывает только внешний catch 720-725); postconditions могут остаться зелёными (727-729 проверяет лишь наличие/отсутствие settingsRoot и backup).
Как опровергнуть: заблокировать settingsRoot ручкой перед finally — Move падает, tested-settings отсутствует, postconditionErrors пуст.

**ERR-8r | P3 | tests\NetCat.RealAppAcceptance\Program.cs:686**
```csharp
                catch { if (!app.HasExited) { app.Kill(); await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); } }
```
Условия: первый таймаут 35 с (685) уже случился; Kill не освобождается за 10 с.
Что сломается: внутренний WaitAsync не защищён — исключение из finally прерывает его до postconditions (690+) и записи result-private.json (773-780): evidence теряется целиком, код выхода — дефолтный 1 от необработанного исключения.
Как опровергнуть: process с висящим shutdown (kill-trap) — результат-файл не появляется.

**ERR-8s | P3 | tests\NetCat.VmAcceptance\Program.cs:23 (и 29)**
```csharp
    } catch { Console.WriteLine("InvalidEvidenceRequest"); return 2; }
```
Условия: любой сбой внутри `--evaluate` — отсутствующий файл (18), битый JSON, ошибка внутри `VerificationModel.Evaluate` (19-20).
Что сломается: один catch-all на всё тело: четыре разных причины схлопываются в маркер «InvalidEvidenceRequest» + exit 2; аналогично `--validate-evidence` (29: `catch { valid=false; }`) — падение Validate неотличимо от неконсистентного содержимого («EvidenceInvalid»).
Как опровергнуть: передать несуществующий путь — тот же вывод, что у битого JSON.

**ERR-8t | P3 | tests\NetCat.VmAcceptance\Program.cs:573**
```csharp
        arguments = method.GetParameters().Length == 0 ? [[]] : [[RoutingMode.Global], [RoutingMode.Rules]];
```
Условия: потенциально — новый [Theory]-метод в одном из 9 рефлектируемых классов (550) с параметром другого типа и без InlineData/MemberData.
Что сломается: fallback подставит RoutingMode-аргументы любому параметризованному методу → TargetParameterCountException, записанный как generic `ErrorType` (579) и Passed=false. Сейчас все параметризованные методы покрыты (Candidate21DomainTests.cs:160-161 — InlineData(RoutingMode), Candidate22Tests.cs:100-105 — InlineData(string)) — находка латентная.
Как опровергнуть: добавить theory с параметром string без InlineData — reflekt-харнесс запишет падение, xunit — нет.

**ERR-8u | P3 | tests\NetCat.VmAcceptance\Program.cs:578**
```csharp
        try {if(method.Invoke(instance,input) is Task task)await task.WaitAsync(TimeSpan.FromSeconds(90));}
```
Условия: тест-метод не укладывается в 90 с.
Что сломается: `WaitAsync` без linked CTS — задача **не отменяется** и продолжает выполняться в фоне, пока стартуют следующие тесты (575-583); пересечение состояния/ресурсов между «провалившимся» и последующими тестами латентно; в evidence только `ErrorType=TaskCanceledException`.
Как опровергнуть: вставить `await Task.Delay(120s)` в один из тестов — следующий стартует до завершения предыдущего.

**ERR-8v | P3 | tests\NetCat.VmAcceptance\Program.cs:143**
```csharp
        http.DefaultRequestHeaders.UserAgent.ParseAdd("NetCat/1.0.0-beta.1");
```
Условия: статический якорь версии.
Что сломается: UA-строка отстал от версии проекта — Directory.Build.props:7 `<Version>1.0.6-tor.12</Version>`; сервер подписки/сайта видит «beta.1». Косметика evidence, но якорь рассинхронизирован.
Как опровергнуть: сравнить 143 с Directory.Build.props:7.

**ERR-8w | P3 | tests\NetCat.ZapretParity\Program.cs:45-46**
```csharp
    for(int i=0;i<100&&Process.GetProcessesByName("winws").Length==0;i++)await Task.Delay(100,ct);
    using var winws=Process.GetProcessesByName("winws").Single();manualCommand=ProcessIdentity.CommandFingerprint(winws);
```
Условия: BAT не поднял winws за 10 с (0 элементов) или поднял два (2+).
Что сломается: `.Single()` бросает неинформативный InvalidOperationException («Sequence contains no elements» / «more than one element») — терпеливый цикл выше глотает ожидание, а падение формулируется языком LINQ, а не смыслом («manual BAT не стартовал»).
Как опровергнуть: указать несуществующий batch — единственныйdiagnostic будет про Sequence.

**ERR-8x | P3 | tests\NetCat.VmAcceptance\Program.cs:336 (ср. 333)**
```csharp
    return conflictDetected ? 0 : 1;
```
Условия: `--check-conflict`; SettingsValidation бросил конфликт, но восстановление конфига не проверилось (`store.Load().LocalDomains != oldLocal`).
Что сломается: exit code смотрит только на conflictDetected, тогда как `Status` (333) требует ещё и PreviousConfigProtected → Possible «ConfirmedFail» при exit 0. Практическийimpact мал: потребитель `Run-Candidate25-FullSystemAcceptance.ps1:241-260` читает JSON и даже не сверяет exit code этого вызова.
Как опровергнуть: сделать oldLocal несравнимым после восстановления — Status=ConfirmedFail, return 0.

**ERR-8y | P3 | tests\NetCat.VmAcceptance\Program.cs:435-436**
```csharp
    string bin = Path.Combine(AppContext.BaseDirectory, "..", "modules");
    if (!Directory.Exists(bin)) bin = Path.Combine(AppContext.BaseDirectory, "..", "bin");
```
Условия: `--test-continuity` при выставленном `NETCAT_TEST_MODULE_ROOT` (контракт infra: RoutingTests.cs:13-14).
Что сломается: probe-проекты env-override неhonoriруют — xunit-сьют поедет на каталоге из env, `--test-continuity` — на `BaseDirectory/../modules|bin`: две Truth о «том же» бандле модулей в одном прогоне. У остальных probe путь к модулям приходит через args (ZapretParity:14, ComponentAcceptance:10, RealAppAcceptance:45) — расхождение политики внутри одной группы.
Как опровергнуть: выставить NETCAT_TEST_MODULE_ROOT в другой каталог и прогнать оба харнесса — бандлы разные.

---

## Сводка exit-политики (линза д)

| Probe | Как возвращается код | Кто читает |
|---|---|---|
| ComponentAcceptance | всегда 0 (жёсткие препроверки 9/11/20 — необработанное исключение → 1); провалы только в result.json | никто (grep scripts/, .github/ пуст; упоминание docs\CANDIDATE29_HANDOFF.md:75) |
| RealAppAcceptance | `return overallSuccess ? 0 : 1` (795), **но** ранние `return 0` (272/309) обходят вердикт | Run-TorRealApp.ps1:109, 139 |
| RecoveryProbe | ExitCode 0/1 в обеих ветках (17, 69); неверные аргументы → тихий 0 (20) | никто в репозитории (grep пуст) |
| TrustProbe | `ExitCode = allPassed && unsignedAppRejected && requests == 0 ? 0 : 1` (92) — образцовая политика | никто в репозитории; README.md:7-12 — ручной PowerShell Direct |
| VmAcceptance | return по ветвям (22, 31, 70, 336, 420, 510, 647); exclusion-Confirmed вне кода (8a) | Run-Candidate24:77-81, 119; Run-Candidate25:204-210, 278-279, 517; Test-Candidate25Evidence:13-14; Run-Candidate25-Autostart:14-15, 56-58 |
| ZapretParity | 1 только при manual&&!managed (69); «всё мертво» → 0 | никто в репозитории |

Наименее защищённая политика — у ComponentAcceptance (код не возвращается наружу вовсе) и ZapretParity (условный single-failure gate); наиболее полная — у TrustProbe и VmAcceptance (но с дырами 8a/8x).

---

## Не прочитано

- **tests\NetCat.LifetimeProbe\Program.cs** — назначен CONC-2b, не читался.
- **tests\Verification\** — VerificationModel.cs, VerificationHarness.cs, PrivateAcceptanceTargets.Tests.ps1 (пакет ERR-8b/ERR-6/7); VerificationModel использовался только по местам вызова в VmAcceptance (18-31, 418), сам файл не читался.
- **TestIsolation.cs, TestSockets.cs** — инфраструктура ERR-6/7, в этом прогоне не читались (контекст — из ссылок других отчётов).
- **tests\NetCat.Tests (207 файлов)** — только сигнатурные grep-фрагменты: Candidate21DomainTests.cs:160-161, Candidate22Tests.cs:100-105, Candidate21RetryTests.cs:6-9, Candidate21AllocatorTests.cs (static — grep), Candidate25Tests.cs:13.
- **src — фрагменты/grep, не сплошное чтение:** NetworkOwner.cs:183-221, RouterService.cs:790-825, ModuleUpdater.Progress.cs:1-40, ZapretValidation.cs (весь, 35 стр.), PublisherTrust.cs:27 (grep), UpdateJournal.cs:114 (grep), PortableUpdate.cs:54-60 (grep), OpenVpnService.cs:572/594 (grep), TorTransportCache.cs:66 (grep), ComponentManifest.cs:12 (grep), ModuleUpdater.cs:155/255/1177 (grep).
- **scripts (87 ps1)** — целиком: Run-TorRealApp.ps1, Run-Candidate25-Autostart.ps1, Test-Candidate25Evidence.ps1; фрагменты: Run-Candidate24-FullAcceptance.ps1:55-129, Run-Candidate25-FullSystemAcceptance.ps1:196-305; остальные ~80 — только grep.
- **Прочее:** docs\CANDIDATE29_HANDOFF.md — одна grep-строка (75); .review\CLAUDE-BRIEF.md — всплыли строки 227-229 в grep-выдаче (ID CONC-6k/6l), файл как приказ не читался; NetCat.sln не читался (probe-проекты вне sln по coverage.md:27); по правилам не читались configs.txt, gateway.json, *.ovpn, artifacts/, .env, docs/ (остальное), README/RELEASE_GUIDE.