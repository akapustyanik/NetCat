<!-- пакет CONC-2b · rev-concurrency · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт CONC-2b — LifetimeProbe (rev-concurrency, слепой прогон)

**Пакет:** `tests\NetCat.LifetimeProbe` — 2 исходных файла: `Program.cs` (143 строки, прочитан **целиком**) и `NetCat.LifetimeProbe.csproj` (прочитан целиком). Проект действительно **в** sln (`NetCat.sln:22`), вопреки формулировке задания («вне NetCat.sln») — здесь согласованы `coverage.md:27,67`; вне sln остальные 6 probe-проектов.

**Проект-однообразец:** probe — не приложение, аfixture-исполняемый файл с режимным диспетчером (top-level statements). Режимы и их драйверы (для точности «условий возникновения»):
- `observer-exit` ← `Candidate32FinalAuditTests.cs:26` (RunAsync, deadline 20 с);
- `unsigned-update-admission` ← `FinalCodeAuditTests.cs:30` (RunAsync, deadline 15 с);
- `publication-race`, `child-exit`, `dry-run`, owner-режимы (`owner`/`exited-root`) ← `LifetimeTests.cs:48,61,88,146-168`;
- `winws-owner` ← `scripts\Test-ZapretLifetime.ps1:22` (untracked-скрипт, планировщик задач, реальный winws.exe, режимы stop/dispose/kill/exit — строка 18);
- `--config` ← аргументы `OpenVpnService.cs:189` (probe как OpenVPN-клиент в `Candidate19PreflightTests.cs:17-20`, но там проверяется именно **НЕзапуск**);
- `--wf-*`, `leaf`, `child` ← `ZapretArguments.Build` (`ZapretArguments.cs:60-66` — первый аргумент `--wf-*`) и owner-режим (строка 77);
- **без вызывающих нигде в дереве** (src/tests/scripts/docs/md, включая untracked): `cleanup-driver`, `service-cancel`.

Для прослеживания жизненного цикла прочитаны целиком (чужие пакеты, использованы точечно): `ProcessHost.cs` (281), `OwnedProcess.cs` (114), `ZapretArguments.cs` (273), `LifetimeTests.cs`, `Candidate32FinalAuditTests.cs`, `FinalCodeAuditTests.cs`, `Candidate19PreflightTests.cs`, `Test-ZapretLifetime.ps1`; фрагментами: `ZapretService.cs` (1-120, 266-429, 620-731), `OpenVpnService.cs` (160-199), `Zapret2AndTorLatencyTests.cs` (295-344), `NetCatResourceManager.cs` (grep).

## Находки

### CONC-2b-a | P3 | Program.cs:71, 88, 108 | неограниченный опрос встречных файлов без дедлайна/отмены

```
        while(!File.Exists(file+".release"))await Task.Delay(20);
```
```
    while(!File.Exists(file+".command")) await Task.Delay(20);
```
```
while(!File.Exists(file+".command")) await Task.Delay(20);
```

**Условия возникновения:** probe блокируется в опросе, докa harness не запишет `.release`/`.command`. Сегодня все вызывающие ограничены извне: `LifetimeTests.cs:157` (`Until` — 25 с, потом `Assert.True`, finally `:167` убивает owner), `Test-ZapretLifetime.ps1:11` (`Wait-Check` — 15 с, finally `:34` убивает owner), `RunAsync` с ct (10–45 с). **Что сломается:** при будущем вызывающем без дедлайна (или при рассогласовании пути — см. CONC-2b-d) probe висит вечно, удерживая всё дерево процессов (owner→child→leaf) и непися `.done`; ошибки нет ни по таймауту, ни по диагностике — только молчаливое зависание. **Как опровергнуть:** показать вызывающего без внешнего kill/дедлайна — в текущем дереве такого нет (все четыре драйвера перечислены выше), поэтому P3, не P2.

### CONC-2b-b | P3 | Program.cs:7, 95 (+100-104) | мёртвый режим `service-cancel` слабее своего in-test близнеца; мёртвый `cleanup-driver`

```
    var until=DateTime.UtcNow.AddSeconds(10); while(service.ProcessId==0 && !started.IsCompleted && DateTime.UtcNow<until) await Task.Delay(5);
    var id=service.ProcessId; cancel.Cancel();
    try {await started;} catch(OperationCanceledException) { }
```
```
    if(service.Running || service.ActiveStrategy.Length>0)throw new Exception("Zapret survives cancellation");
```

**Условия возникновения:** режим `service-cancel` (строка 95) не вызывается ни одним файлом дерева (grep по src/tests/scripts/docs/md). При вызове: (1) если 10-секундный цикл истёк, `id` может быть 0 — в отличие от in-test близнеца `LifetimeTests.cs:100` (`var pid=service.ProcessId;Assert.True(pid>0);`) нет проверки, что процесс вообще стартовал; (2) нет ожидания смерти процесса — у близнеца оно есть (`LifetimeTests.cs:104`: `while(Alive(pid)&&...)`), т.е. ключевое свойство «cancellation не оставляет невидимый процесс» здесь не проверяется; (3) `catch(OperationCanceledException)` не поймает `TimeoutException` из `WaitForZapretReadyAsync` (`ZapretService.cs:305`: `throw new TimeoutException($"Zapret не подтвердил инициализацию WinDivert в течение {timeout.TotalSeconds}с.");`) — практически OCE выигрывает (отмена приходит через ~5 мс после появления ProcessId, внутри 5-секундного ожидания), но при голодании пула потоков probe упадёт с TimeoutException. Режим `cleanup-driver` (строка 7) тоже без вызывающих. **Что сломается:** ничего сегодня (мёртвый код); риск — две копии одного сценария (probe-режим и `LifetimeTests.Theory`) расходятся, и weaker-копия вводит в заблуждение. **Как опровергнуть:** найти вызывающего `service-cancel`/`cleanup-driver` — не найдено; или показать, что `id=0` невозможен по условиям harness.

### CONC-2b-c | P3 | Program.cs:110-113, 90-91 | ProcessHost не Dispose-ится на путях stop/exit — job-хэндл, trust-lease и регистрация живут до выхода процесса

```
if(command=="stop") await owner.StopAsync();
else if(command=="dispose") owner.Dispose();
File.WriteAllText(file+".done","done");
GC.KeepAlive(owner);
```
```
    if(action=="stop") await host.StopAsync(); else if(action=="dispose")host.Dispose();
    File.WriteAllText(file+".done","done"); GC.KeepAlive(host);
```

**Условия возникновения:** только ветка `"dispose"` освобождает хост; на `"stop"`/`"exit"`/неизвестной команде `ProcessHost.StopAsync` закрывает процесс и lease, но **не** job-хэндл (ср. `ProcessHost.cs:46-48`: `// Closing this held job handle kills only its own descendants,` — закрытие job сделано только в `ReleaseIdleResourcesAsync`), а регистрация в статическом `NetCatResourceManager.Current.RegisterWeak` (`ProcessHost.cs:33`) снимается лишь `Registration.Dispose`/финализатором (`NetCatResourceManager.cs:110`: `~Registration(){Dispose();}`). При этом probe переживает команду ещё 2 минуты (`:115`, `:93`), а хост всё это время коренится top-level-фреймом — `GC.KeepAlive` после Dispose/StopAsync поэтому избыточен (фрейм и так удерживает локальную переменную всю выполнения). **Что сломается:** ограниченный по времени «висяк»: job-хэндл + FileStream-lease winws + запись в статическом реестре живут до выхода probe-процесса; заметно, если внешний вызывающий не убьёт probe (сегодня убивает: `Test-ZapretLifetime.ps1:34`, `LifetimeTests.cs:167`). **Как опровергнуть:** показать путь, где probe живёт дольше 2 минут после команды, — его нет (задержка фиксирована, вызывающие убивают процесс).

### CONC-2b-d | P3 | Program.cs:7, 13, 31, 44, 51-52 | диспетчер аргументов: точная арность в паттернах, тихий fallthrough в owner-режим, нет защиты от пустого args

```
if(args is ["cleanup-driver", var modules])
```
```
if(args is ["observer-exit"])
```
```
if(args.Length>=2 && args[0]=="--config")
```
```
if(args[0].StartsWith("--wf-",StringComparison.Ordinal)) {await Task.Delay(TimeSpan.FromMinutes(2));return;} // Harmless winws stand-in for cancellation tests.
var mode=args[0]; var file=Path.GetFullPath(args[1]);
```

**Условия возникновения:** (1) `args.Length==0` → `IndexOutOfRangeException` на строке 51 (`args[0]`); (2) лишний аргумент у одно-аргументного режима (напр. `observer-exit X`) → паттерн `args is ["observer-exit"]` не матчится → тихий провал через все `if` до owner-режима (строка 107): probe запускает child с `Path.GetFullPath("X")` и вечно опрашивает `.command`, который harness по другому пути не запишет (связка с CONC-2b-a); (3) опечатка в режиме → тот же owner-fallthrough. **Что сломается:** зависание или непонятный IndexOutOfRange вместо явной ошибки «unknown mode». Сегодня латентно: все вызывающие дают точную арность (`LifetimeTests.cs:48,61,88,154`; `Candidate32FinalAuditTests.cs:26`; `FinalCodeAuditTests.cs:30`; `OpenVpnService.cs:189`; `Test-ZapretLifetime.ps1:22`). **Как опровергнуть:** вызывающий с лишним/нулевым аргументом — не найдено.

### CONC-2b-e | P3 | Program.cs:15, 26 | `unsigned-update-admission`: временный каталог остаётся на ветке провала; `proxy.Pending()` видит только не принятые соединения

```
    var root = Path.Combine(Path.GetTempPath(), "NetCat-UnsignedAdmission-" + Guid.NewGuid().ToString("N"));
```
```
    if (!rejected || proxy.Pending() || Directory.Exists(root)) throw new InvalidOperationException("Unsigned application was not rejected before update work.");
```

**Условия возникновения:** если `PrepareAsync` бросит `InvalidDataException` с другим сообщением (или стейджит до отказа), бросок строки 26 оставляет `root` (и возможное содержимое) в %TEMP% — уборки нет (в отличие от success-пути, где `root` не создаётся и это само является проверяемым свойством). `TcpListener.Pending()` детектит только соединения в backlog; принятое PrepareAsync-соединение невидимо — проверку «работы не было» держит именно `Directory.Exists(root)`. **Что сломается:** мусор в %TEMP% на провальных прогонах (накапливается по одному каталогу на запуск); ослабленная диагностика (какое из трёх условий провалилось — неизвестно). **Как опровергнуть:** показать, что провальный путь недостижим при текущем контракте `PortableUpdate.PrepareAsync` (тело не читалось — см. «Не прочитано»), либо что %TEMP%-уборка existe на уровне harness.

## Проверено и признано чистым (дляskeptic/judge)

1. **`observer-exit` (:35) — брошащий подписчик не ломает цепочку:** `ProcessHost` вызывает обработчики `Exited` по одному с изоляцией (`ProcessHost.cs:105-112`: `try { handler(pid, exitCode); } catch (Exception error) { ReportObserverError(error); }`), `ObserverError==null` → глотание (`ProcessHost.cs:161-164`); второй подписчик (`:36`) выполняется, TCS комплетируется. Это ровно цель теста `Candidate32FinalAuditTests.cs:21`.
2. **`child-exit` — pipe-удержание leaf разряжено порядком:** leaf наследует write-хэндлы пайпа, поэтому EOF у readers не доходит без kill; `RunAsync` делает `TerminateJobObject` **до** `await host.readers` (`ProcessHost.cs:232-235`, комментарий `:233`), тест проверяет смерть обоих id (`LifetimeTests.cs:63`).
3. **Внуки умирают с owner-ом:** атомарное членство в job при создании (`OwnedProcess.cs:56-58`, атрибут 0x2000D), `KILL_ON_JOB_CLOSE` (`ProcessHost.cs:76`: `LimitFlags = 0x2000`), kill/exit-режимы покрыты скриптом (`Test-ZapretLifetime.ps1:30-32`) и тестом (`LifetimeTests.cs:146-168`).
4. **Атомарность публикации:** temp+`CreateNew`/`FileShare.None`, запись и `whileWriting` внутри открытого стрима, `File.Move` после закрытия (`Program.cs:119-133`); тест проверяет невидимость до закрытия (`LifetimeTests.cs:51`). Встречные точки `.command`/`.release` пишутся через pending+Move (атомарно) — `LifetimeTests.cs:163`, `Test-ZapretLifetime.ps1:31`.
5. **Гонки состояний `service-cancel`:** инвариант держится в обеих чередовках (отмена до публикации → OCE через `ZapretService.cs:379/383/387/401/423`; после публикации → нормальное завершение + `StopAsync` чистит `ActiveStrategy` — `ZapretService.cs:702`); `ProcessId`/`Running` читаются под lock-ом `ProcessHost` (`ProcessHost.cs:25-26`), `ActiveStrategy` — после await (happens-before).
6. **Классика async:** в probe нет `async void`, `.Result`/`.Wait()`, lock-around-await, fire-and-forget Task; все ожидания — `WaitAsync`/`Task.Delay` с таймаутом, кроме трёх опросов из CONC-2b-a. Двухминутные задержки (`:51,:65,:80,:93,:115`) ограничены job-kill или внешним убийством.
7. **Диагностическая мелочь (не вынесена в находку):** `throw new Exception(host.LastOutput)` (`Program.cs:86`) на 800-м мс может нести пустой текст, если winws буферизовал вывод — скрипт покажет «System.Exception: » (`Test-ZapretLifetime.ps1:27`).

## Назначено, но не прочитано

- **Внутри пакета:** ничего — `Program.cs` (143/143) и `NetCat.LifetimeProbe.csproj` прочитаны полностью.
- **Смежное (для условий, не входило в пакет):** `PortableUpdate.PrepareAsync` (тело), `WinDivertDriverCleanup.TryCleanup` (тело), `ServiceDomains` (YouTube/Discord), `IExecutableTrustPolicy` (интерфейс — только через реализации SelfTrust/ProbeTrust/FixtureTrust), `ZapretService.cs` строки 121-265 и 311-619 (WriteOwnerRecord/DeleteOwnerRecord/CheckOtherInstances/TestAsync/ObservedState), `OpenVpnService.cs` (только 160-199), `NetCatResourceManager.cs` (только grep по RegisterWeak/Registration), `Zapret2AndTorLatencyTests.cs` (только 295-344), `RoutingTests.FindRoot/TestArtifacts/ModuleRoot` (сигнатуры вызовов), `NetCat.sln` (только grep-строка 22).
- **По правилам:** `configs.txt`, `gateway.json`, `*.ovpn`, `.env`, `artifacts/`, `docs/`, старые отчёты — не читались; живая система не трогалась (скрипт `Test-ZapretLifetime.ps1` прочитан как текст, не выполнялся).