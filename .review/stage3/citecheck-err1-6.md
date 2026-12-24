<!-- stage3 · skeptic ERR-1..6 · 2026-12-11 · completed · дословно из отчёта субагента (ses_d99f6b073ffehrxLADG6XyJ7rY) -->

# Cite-check + skeptic-вердикт · ERR-1…ERR-6 · HEAD b435190f

Формат строки: `ID | P | cite | verdict | evidence (file:строки) | note`. Артефакты транскрипции (иероглифы/кириллица в цитатах) в cite FIX не засчитывались. Вердикты FALSE — только с file:строки-доказательством.

## ERR-1 (25 находок; P2: 1a–1j, P3: 1k–1y)

- **ERR-1a | P2 | OK | TRUE | tests\NetCat.Tests\Beta1Tests.cs:711-718** | цитата дословна, claim воспроизводим.
- **ERR-1b | P2 | OK | TRUE | tests\NetCat.Tests\Candidate11Tests.cs:307-322** | dito.
- **ERR-1c | P2 | OK | TRUE | tests\NetCat.Tests\Candidate14Tests.cs:130-137** | dito.
- **ERR-1d | P2 | OK | TRUE | tests\NetCat.Tests\Beta1Tests.cs:795-811** | dito.
- **ERR-1e | P2 | OK | TRUE | tests\NetCat.Tests\Candidate11Tests.cs:120-135** | dito.
- **ERR-1f | P2 | OK | TRUE | tests\NetCat.Tests\Candidate11Tests.cs:749-756; src\NetCat.UI\MainViewModel.cs:772,856** | HealthMonitor get-only, присваивается один раз :856.
- **ERR-1g | P2 | OK | TRUE | tests\NetCat.Tests\Candidate10Tests.cs:800-805** | dito.
- **ERR-1h | P2 | OK | TRUE | tests\NetCat.Tests\BuiltinTorServiceTests.cs:13-17,44** | dito.
- **ERR-1i | P2 | OK | TRUE | tests\NetCat.Tests\BuiltinTorVpnAcceptanceTests.cs:23-28,39** | dito.
- **ERR-1j | P2 | OK | TRUE | tests\NetCat.Tests\BuiltinTorLifecycleTests.cs:28-35** | dito.
- **ERR-1k | P3 | OK | TRUE | tests\NetCat.Tests\Candidate10Tests.cs:807-868** | dito.
- **ERR-1l | P3 | OK | TRUE | Candidate14Tests.cs:159-187; Candidate15Tests.cs:207-213; Candidate12Tests.cs:489-497; Beta1Tests.cs:282-291** | в отчёте Candidate15Tests «207-222» — сверено 207-213 (в пределах терпимого).
- **ERR-1m | P3 | OK | TRUE | Candidate10Tests.cs:1137-1151; Candidate11Tests.cs:821-865** | dito.
- **ERR-1n | P3 | OK | TRUE | Candidate10Tests.cs:1144-1151** | dito.
- **ERR-1o | P3 | OK | TRUE | Candidate11Tests.cs:192-201,203-216,857-865,137-151; Candidate10Tests.cs:471-481,1293-1311; Beta1Tests.cs:777-793** | dito.
- **ERR-1p | P3 | OK | TRUE | Candidate17Tests.cs:140** | dito.
- **ERR-1q | P3 | OK | TRUE | AutoSwitchConfirmationTests.cs:46-56** | dito.
- **ERR-1r | P3 | OK | TRUE | Candidate18ReconnectTests.cs:133-135; Candidate18DnsTests.cs:87-88; Candidate12Tests.cs:445-454** | dito.
- **ERR-1s | P3 | OK | TRUE | Beta1RuntimeTests.cs:71-77 (полный контекст 66-219)** | dito.
- **ERR-1t | P3 | OK | TRUE | Candidate14Tests.cs:78; BuiltinTorFoundationTests.cs:20; Build10Tests.cs:16; AppearanceAutosaveTests.cs:56; Candidate18NativeTests.cs:90** | dito.
- **ERR-1u | P3 | OK | TRUE | Candidate10Tests.cs:878-913; Candidate32UiAuditTests.cs:32-63; AppearanceLayoutTests.cs:16-37** | dito.
- **ERR-1v | P3 | FIX→25 файлов на 24 | TRUE | grep `partial class Candidate32UiAuditTests` = 24 вхождения; Candidate32UiAuditTests.cs:9** | substance держится (частичный класс, фикстура в файле другого среза), число файлов — 24, не 25.
- **ERR-1w | P3 | OK | TRUE | Candidate18FailureTests.cs:114-118** | dito.
- **ERR-1x | P3 | OK | TRUE | Candidate18NativeCollection.cs:7; TestIsolation.cs:7; Build05Tests.cs:57-65; Beta1Tests.cs:84,599** | мёртвая `IsWindows`-ветка при net8.0-windows подтверждена.
- **ERR-1y | P3 | OK | TRUE | сводный: Beta1RuntimeTests.cs:66-219; Candidate12Tests.cs:445-454; Candidate18DnsTests.cs:84-92; Candidate17Tests.cs:140; BuiltinTorFoundationTests.cs:20** | сводный список живых зависимостей; позиции выборочно сверены, substance согласуется с находками выше.

**ERR-1: 25 TRUE, 1 cite FIX (1v).**

## ERR-2 (16 находок; P1: 2a–2c, P2: 2d–2h, P3: 2i–2p)

Системный факт пакета: ~28 из 30 цитируемых файлов **не существуют** в репозитории (glob/grep подтвердили).

- **ERR-2a | P1 | FIX→цитата отсутствует | FALSE | tests\NetCat.Tests\NovemberSocketTests.cs:1-117 (весь файл)** | файл есть, но 117 строк; цитируемые :231-243/:246-254/:257-268/:305-321 (`TorAvailable`, `FetchNovemberTorHosts`, `SkippableFact`) отсутствуют.
- **ERR-2b | P1 | FIX→файлов нет | FALSE | ProcessHostTests.cs, TelegramTests.cs — не существуют; «already running» только в LifetimeProbe\Program.cs:61 и MainViewModel.cs:1096** | claim о дубле не воспроизводится в репозитории.
- **ERR-2c | P1 | FIX→цитата отсутствует | FALSE | NovemberSocketTests.cs:1-117** | тот же файл; тавтологичность «ложно-зелёного» проверить не на чем — цитируемого кода нет.
- **ERR-2d | P2 | FIX→ProxyEndpointTests.cs не существует | FALSE | glob по tests\NetCat.Tests** | —
- **ERR-2e | P2 | FIX→RouterServiceTests.cs не существует | FALSE | glob** | —
- **ERR-2f | P2 | FIX→SettingsStoreTests.cs не существует | FALSE | glob; SettingsStore класс живёт в src\NetCat.Core\SettingsStore.cs** | —
- **ERR-2g | P2 | FIX→SubscriptionSchedulerTests.cs не существует | FALSE | glob** | —
- **ERR-2h | P2 | FIX→SmokeHarness.cs не существует | FALSE | glob** | —
- **ERR-2i | P3 | FIX→ProxyDiagnostics.cs не существует | FALSE | glob** | —
- **ERR-2j | P3 | FIX→ResourceProbe.cs не существует | FALSE | glob** | —
- **ERR-2k | P3 | FIX→RuntimeCoordinatorTests.cs не существует | FALSE | glob** | —
- **ERR-2l | P3 | FIX→не тот файл | FALSE | src\NetCat.Network\RuntimeInterfaces.cs (содержимое: IRouterRuntime/IZapretRuntime/IOpenVpnRuntime/IPhysicalNetworkProvider/ITunnelHealthInspector/IClock)** | `IRuntimeCoordinator` с `RunAsync/RequestReconcile` в файле нет; файл в src, не в tests.
- **ERR-2m | P3 | FIX→SignedComponentUpdatesTests.cs не существует | FALSE | glob** | —
- **ERR-2n | P3 | FIX→TelegramTests.cs не существует | FALSE | glob** | —
- **ERR-2o | P3 | FIX→тест отсутствует | FALSE | tests\NetCat.Tests\TcpListenerRecoveryTests.cs:1-94 (весь файл)** | файл есть (94 строки); цитируемого `AcceptAsync_WithDisposedListener_ThrowsObjectDisposedException` (:110-125) нет.
- **ERR-2p | P3 | FIX→тест-файл не существует | FALSE | StateObservationLogTests.cs — нет; класс StateObservationLog в src; тесты логирования в NovemberLoggingTests.cs:35** | —

**ERR-2: 16 FALSE (cite-провал; все P1 пакета валятся — согласуется с заметкой оркестратора «уровни возможно завышены»).**

## ERR-3 (24 находки; P2: 3a–3j, P3: 3k–3x)

- **ERR-3a | P2 | OK | TRUE | src\NetCat.Updater\ModuleUpdater.cs:615,645 (ровно 2 вхождения `trustPolicy: stagingTrust`); тест Candidate32Dev3FunctionalFixTests.cs:150-156** | —
- **ERR-3b | P2 | OK | TRUE | Candidate32Dev3FunctionalFixTests.cs:269-298; VersionedModuleUpdates.cs:369,376** | —
- **ERR-3c | P2 | OK | TRUE | Candidate32Dev3FunctionalFixTests.cs:181-221** | —
- **ERR-3d | P2 | OK | TRUE | Candidate32Dev3FunctionalFixTests.cs:244-267** | —
- **ERR-3e | P2 | OK | TRUE | Candidate32Dev5PortRetryTests.cs:79-99; OpenVpnSidecar.cs:238,259** | строки на месте.
- **ERR-3f | P2 | OK | TRUE | Candidate30AdapterTests.cs:162-163,194-196,250-251; MainViewModel.cs:516-521,528-531,562,473** | PendingRoutes public settable, RoutingProperties :473.
- **ERR-3g | P2 | OK | TRUE | Candidate26OpenVpnTests.cs:41-43** | слепой `Task.Delay(200)`.
- **ERR-3h | P2 | OK | СУЖЕНА | tests\NetCat.Tests\NetCat.Tests.csproj:1 (`<ProjectReference Include="../NetCat.LifetimeProbe/NetCat.LifetimeProbe.csproj" ReferenceOutputAssembly="false"/>`)** | премисса «LifetimeProbe не собирается при dotnet test только тест-проекта» опровергнута — ReferenceOutputAssembly="false" не исключает сборку проекта. Останется: хрупкость зашитого layout-пути `bin/<cfg>/net8.0-windows`.
- **ERR-3i | P2 | OK | TRUE | Candidate31RuntimeTrustTests.cs:22-29** | —
- **ERR-3j | P3 | FIX→:134 на :157 | TRUE | Candidate26NativeEgressTests.cs:157 (`catch when (outer < 1) { }`); логи :22; контраст :150,153** | off-by-23 > ±3; substance держится (проглоченное исключение с пустым catch).
- **ERR-3k | P3 | OK | TRUE | Candidate26NativeRoutes.cs:20-21; Candidate26RouteFixture.cs:37-38; третья копия Candidate18ReconnectTests.cs:60-65** | три копии фикстуры маршрутов.
- **ERR-3l | P3 | OK | TRUE | Candidate26RouteFixture.cs:56-57** | Stop без try/finally, FailCreate не сбрасывается.
- **ERR-3m | P3 | OK | TRUE | Candidate27EvidenceTests.cs:17-18** | `Assert.Equal(0,result.Code)` без вывода output.
- **ERR-3n | P3 | OK | TRUE | Candidate28HandoffTests.cs:264-267; семейство: Candidate29UpdateTests.cs:67-70, Candidate32ForcedCoreInstallTests.cs:332-334, Candidate31ProfileSecurityTests.cs:33, Candidate32FunctionalRecoveryTests.cs:20; источники ModuleUpdater.cs:96,108,110,469** | —
- **ERR-3o | P3 | OK | TRUE | Candidate26XrayTests.cs:65-68; Candidate28HandoffTests.cs:205-206; Candidate32GatewayAdmissionTests.cs:9-12** | рефлексия по приватной форме; `ExecuteReconcilePassAsync` подтверждён в RuntimeCoordinator.cs:523.
- **ERR-3p | P3 | OK | TRUE | Candidate29TransactionTests.cs:51-52** | —
- **ERR-3q | P3 | OK | TRUE | Candidate32GatewayPressureTests.cs:83** | grep `SafeTcp()` — единственное вхождение есть определение; вызовов нет.
- **ERR-3r | P3 | OK | TRUE | Candidate32GatewayPressureTests.cs:96-98** | комментарий «120 associate attempts … full10 flaked after 50 consecutive» дословен.
- **ERR-3s | P3 | OK | TRUE | Candidate31SubscriptionTests.cs:71-75** | сервер глотает 3 типа, клиент `ThrowsAnyAsync<HttpRequestException>`, `received==0` истинно при полном отказе.
- **ERR-3t | P3 | OK | TRUE | Candidate26ResolverTests.cs:24; Candidate27AddressTests.cs:34,39** | жёсткий `Throws<IOException>`/`Throws<TimeoutException>`.
- **ERR-3u | P3 | OK | TRUE | Candidate27AddressTests.cs:29,40** | магические счётчики reads=4/waits=3 и reads=41.
- **ERR-3v | P3 | OK | FALSE | StaleAdapterRouteSwitchTests.cs:274-276 (`combo.SelectedItem = real.Name; await vm.PendingRoutes; Assert.Equal(real.Name, store.Load().PhysicalInterface)`)** | находка снимается самим автором («пересечение проверить… тогда находка снимается») — позитивный путь валидного адаптера покрыт.
- **ERR-3w | P3 | OK | TRUE | Candidate26ResolverTests.cs:16-18; вызовы :22 (true,true), :24,:26,:30,:36 (default false,false)** | ветка `cname:true,multiple:false` мертва — подтверждено по всем вызовам Response.
- **ERR-3x | P3 | OK | FALSE | SubscriptionAcceptanceTests.cs:97-104 (`SubscriptionClient_ClassifiesHttpStatusErrors`: 401/403/404/429/502/503)** | находка сама формулирует условие снятия («возможно, покрыто в SubscriptionAcceptanceTests — тогда снимается») — покрытие найдено.

**ERR-3: 21 TRUE, 2 FALSE (3v, 3x), 1 СУЖЕНА (3h), 1 cite FIX (3j).**

## ERR-4 (26 находок; P2: 4a–4l, P3: 4m–4z) — все цитаты сверены дословно в этом прогоне

- **ERR-4a | P2 | OK | TRUE | Candidate8Tests.cs:242-251** | `OnExistingSignal` локальная, `restoreCount` не мутируется — `Assert.Equal(0, restoreCount)` по построению.
- **ERR-4b | P2 | OK | TRUE | Candidate8Tests.cs:555-561,570-576; FakeTunnelInspector.WaitForTunReadyAsync :165-180** | вызывается фейк, не координатор.
- **ERR-4c | P2 | OK | TRUE | Candidate8Tests.cs:706-710** | _комбинация `isPrivate || optIn` скопирована в тело теста.
- **ERR-4d | P2 | OK | TRUE | Candidate8Tests.cs:734-736** | `ThrowsAnyAsync<Exception>` + dummy-бинарник.
- **ERR-4e | P2 | OK | TRUE | Candidate32RecoveryTests.cs:139-155** | цикл — копия production `break`; production-цикл (ZapretService.cs:540) не исполняется.
- **ERR-4f | P2 | OK | TRUE | Candidate32RecoveryTests.cs:205-216** | catch-all с `DoesNotContain` одного сообщения.
- **ERR-4g | P2 | OK | TRUE | Candidate9Tests.cs:302-303,315-316** | негативный текстовый ассерт по точному пробельному виду строки.
- **ERR-4h | P2 | OK | TRUE | Candidate32ReleaseUiTests.cs:110-113** | порядок вхождений в текст App.xaml.cs.
- **ERR-4i | P2 | OK | TRUE | Candidate32RollbackAutoRestartTests.cs:112-115** | подсчёт вхождений текстового токена.
- **ERR-4j | P2 | OK | TRUE | Candidate32RollbackAutoRestartTests.cs:186-196** | `source` = весь MainViewModel.cs (~2036 строк); токены есть и в install-пути (:1223,1227).
- **ERR-4k | P2 | OK | TRUE | Candidate32ShellRecoveryTests.cs:209-217; дубль :45-67** | все 5 тестов файла — текстовый grep.
- **ERR-4l | P2 | OK | TRUE | Candidate32UpdaterRecoveryTests.cs:248-250** | литерал `6 or 87 or 1168`.
- **ERR-4m | P3 | OK | TRUE | ConnectionLatencyTests.cs:64-65** | `try { await serving; } catch { }`.
- **ERR-4n | P3 | OK | TRUE | Candidate32ReleaseUiTests.cs:7-27; копии Candidate32RollbackAutoRestartTests.cs:7-28, Candidate32ShellRecoveryTests.cs:7-28; инлайн Candidate32TrafficAndDisplayTests.cs:74-76; канон RoutingTests.cs:337; delegate Candidate25Tests.cs:15** | FindRoot продублирован.
- **ERR-4o | P3 | OK | TRUE | Candidate8Tests.cs:26-212 vs Candidate9Tests.cs:28-210; IsUsable Candidate9Tests.cs:154; FakeTunnelInspector Candidate8Tests.cs:149-181** | одинаковые имена фейков при расходящейся семантике.
- **ERR-4p | P3 | OK | TRUE | Candidate32UiAuditTests.cs:15-18 (`catch { }` в Dispose)** | 4 стратегии уборки сосуществуют.
- **ERR-4q | P3 | OK | TRUE | Candidate32UpdaterRecoveryTests.cs:13-14; ConnectionLatencyTests.cs:53; RoutingTests.cs:338-345** | TestArtifacts никогда не чистится.
- **ERR-4r | P3 | OK | TRUE | Candidate32RecoveryTests.cs:28** | рефлексия `GetField("gate")!` — NRE без имени при переименовании.
- **ERR-4s | P3 | OK | TRUE | Candidate32RecoveryTests.cs:279,285,298** | точные русские статусы.
- **ERR-4t | P3 | OK | TRUE | Candidate8Tests.cs:226-227** | поллинг реального времени 40×25 мс.
- **ERR-4u | P3 | OK | TRUE | Candidate32NaiveAcceptanceTests.cs:58** | DPAPI-файл: плейнтекст отсутствует всегда.
- **ERR-4v | P3 | OK | TRUE | Candidate32UdpOwnershipTests.cs:45-55** | фолбэк `udp ?? new UdpClient(...)` при `when (i < 29)` недостижим.
- **ERR-4w | P3 | OK | TRUE | Candidate32UiAuditTests.cs:190,205** | имя «ExactlyOneTerminalResult» vs `Contains` по префиксу.
- **ERR-4x | P3 | OK | TRUE | Candidate32NaiveAcceptanceTests.cs:29** | живая система `bin\`/env.
- **ERR-4y | P3 | OK | TRUE | Candidate32RetryOwnershipTests.cs:82-86** | WaitUntil 3 с → тусклый TaskCanceledException.
- **ERR-4z | P3 | OK | TRUE | Candidate32UpstreamRuntimeTrustTests.cs:6; xunit.runner.json:3-4; TestIsolation.cs:7** | коллекция избыточна при уже выключенной параллелизации.

**ERR-4: 26 TRUE.**

## ERR-5 (30 находок; P2: 5a–5c, P3: 5d–5ad)

- **ERR-5a | P2 | OK | TRUE | ModuleBundleAcceptanceTests.cs:61,63; artifacts\Protocol-Expansion-Full-Acceptance — не существует (glob)** | `original == current == <root>/bin/openvpn` — сравнение каталога с собой.
- **ERR-5b | P2 | OK | TRUE | GlobalTorNativeAcceptanceTests.cs:17-18; C:\ProgramData\NetCat-Audit-Private — не существует (glob)** | ранний `return` — ложный зелёный без единого ассерта.
- **ERR-5c | P2 | OK | TRUE | GlobalTorNativeAcceptanceTests.cs:58-61** | `directVpnPayload` только в evidence; `Assert` с ним — ни одного (grep по файлу).
- **ERR-5d | P3 | OK | TRUE | GlobalTorNativeAcceptanceTests.cs:17,19,23-24,65** | постоянное состояние ProgramData; finally — только StopAllAsync.
- **ERR-5e | P3 | OK | TRUE | NovemberFrontNativeTests.cs:33-37** | `catch(Exception)when(attempt<1){await Task.Delay(1000);}` глотает провалившийся ассерт первой попытки.
- **ERR-5f | P3 | OK | TRUE | NovemberSocketTests.cs:63; src\NetCat.Network\PortStartup.cs:128-129** | `startTcp` бросает на первой попытке — `pair` не присваивается, строка мертва.
- **ERR-5g | P3 | OK | TRUE | NovemberSocketTests.cs:48-59 и 78-89** | блок продублирован дословно.
- **ERR-5h | P3 | OK | TRUE | FullSecurityAuditTests.cs:231-251 (NC09); IndependentReAuditTests.cs:283-313 (F08)** | case 1/2 идентичны, F08 добавляет case 3; оба — реальный `cmd.exe ping`.
- **ERR-5i | P3 | OK | TRUE | ManagedTorGatewayTests.cs:66; Read :10-11** | `Read(stream,count)` возвращает `byte[count]` — `.Length==10` по построению.
- **ERR-5j | P3 | OK | TRUE | NovemberLifecycleTests.cs:69-71** | `Assert.InRange(vpn.ReturnPort,1,65535)` почти пуст.
- **ERR-5k | P3 | OK | TRUE | NovemberCircuitTests.cs:21-35** | имя обещает «NoTimersOrRetryTasks», но таймеры/задачи не inspected.
- **ERR-5l | P3 | OK | TRUE | GlobalTorUiTests.cs:29,44-50** | ~40 PNG пишутся, обратно не читаются; clip не проверяется пикселями.
- **ERR-5m | P3 | OK | TRUE | GlobalTorUiTests.cs:31-32,53** | `Theme.Apply` до try; восстановление — только в finally.
- **ERR-5n | P3 | OK | TRUE | GlobalTorUiTests.cs:20-23** | wall-clock цепочка 180 мс/пороги 9900/100/70.
- **ERR-5o | P3 | OK | TRUE | GlobalTorTransitionTests.cs:31; SlowOwnership :18 (250 мс)** | секундомер <100 мс против блокировки 250 мс.
- **ERR-5p | P3 | OK | TRUE | FullSecurityAuditTests.cs:377-387** | `AppContext.BaseDirectory` (test-bin) при сообщениях «Release output contains».
- **ERR-5q | P3 | OK | TRUE | FullSecurityAuditTests.cs:132-133,140-141,154-155** | «отсутствие по сну» 100 мс.
- **ERR-5r | P3 | OK | TRUE | IndependentReAuditTests.cs:337,339-342; 447,449-452** | Dispose в try, finally — только Directory.Delete.
- **ERR-5s | P3 | OK | TRUE | IndependentReAuditTests.cs:143-148** | DPAPI-шифртекст: `DoesNotContain` почти тавтологичен.
- **ERR-5t | P3 | OK | TRUE | IndependentAuditTests.cs:49-54; MainWindow.xaml.cs:950,965** | IndexOf-сегмент; helper-тело сделает ассерт слепым.
- **ERR-5u | P3 | OK | TRUE | IndependentAuditTests.cs:107,110** | рефлексия в BCL `Process._onExited`.
- **ERR-5v | P3 | OK | TRUE | IndependentAuditTests.cs:143** | `ThrowsAny<Exception>`.
- **ERR-5w | P3 | OK | TRUE | CorporateDnsRecoveryTests.cs:78-83** | только верхняя граница `captured <= 20`, нижней нет — captured=0 зелёный.
- **ERR-5x | P3 | OK | TRUE | ModuleUpdateAvailabilityTests.cs:85-90** | из 6 комбинаций `(supported,unapproved)` отсутствует `(2,true)`.
- **ERR-5y | P3 | OK | TRUE | LifetimeTests.cs:42,76,96,115,139; FinalCodeAuditTests.cs:27-28** | zapret-фикстура ×4 + зашитый TFM-путь ×2.
- **ERR-5z | P3 | OK | TRUE | NovemberFrontProxyTests.cs:223; :207 `int.Parse(authority[(split+1)..])`; фильтр :219** | note: `GetResult()` перевбрасывает первое исключение (не обёртка AggregateException) — неточность в формулировке, substance (второе исключение поверх первого в Dispose) держится.
- **ERR-5aa | P3 | OK | TRUE | NovemberFrontUiTests.cs:12-19** | owner/dialog без try/finally — утечка в STA при красном прогоне.
- **ERR-5ab | P3 | OK | TRUE | FullSecurityAuditTests.cs:318; ManualRecoverySelectionTests.cs:57; ModuleUpdateAvailabilityTests.cs:136; NovemberHealthTests.cs:66; DirectDiagnosticRoutingTests.cs:84** | пять дословных цитат сверены.
- **ERR-5ac | P3 | OK | TRUE | LifetimeTests.cs:47,59,74,86,94,111,135,151; RoutingTests.cs:338-345; DirectDiagnosticRoutingTests.cs:41; GeodataTests.cs:67; ManualRecoverySelectionTests.cs:20; GlobalTorUiTests.cs:25,38** | GUID-артефакты копятся без очистки.
- **ERR-5ad | P3 | OK | TRUE | DeletedSubscriptionProfileTests.cs:83; GlobalTorUiTests.cs:13; ManualRecoverySelectionTests.cs:45; ModuleUpdateAvailabilityTests.cs:83; NovemberHealthTests.cs:72; NovemberFrontUiTests.cs:7; Candidate32UiAuditTests.cs:11-17** | 24 partial-файла (grep); ложная атрибуция падений подтверждена.

**ERR-5: 30 TRUE.**

## ERR-6 (23 находки; P2: 6a–6f, P3: 6g–6w)

- **ERR-6a | P2 | OK | TRUE | PinnedPackageCompatibilityTests.cs:15,25; .github\workflows\ci.yml:38-53; artifacts\previous-reviewed-modules — пусто (glob)** | оба теста — ранний `return` локально.
- **ERR-6b | P2 | OK | TRUE | ProcessHostStopAsyncTests.cs:35-41** | `stopError`/`sw` присваиваются, не читаются; «instead of throwing» не ассертится.
- **ERR-6c | P2 | OK | TRUE | RuntimeTests.cs:47,68,76,87,98,106,117 (grep — ровно 7 вхождений `Path.Combine(root,"bin")`)** | расходимость с infra-контрактом ModuleRoot.
- **ERR-6d | P2 | OK | TRUE | RoutingTests.cs:170-177** | живой `Capture("")`; `Assert.NotNull(snapshot.Name)` проходит и для пустой строки.
- **ERR-6e | P2 | OK | TRUE | SubscriptionAliasRegressionTests.cs:212-247 (:223,232,233,242 delays; :230,239 TickCount; :243-244)** | WheelScrollLines×16/5 ±0.2 — wall-clock + системный параметр.
- **ERR-6f | P2 | OK | TRUE | OpenVpnOffNativeTests.cs:194-195 (Echo), :179-181 (Resolver), :210-211 (VpnEndpoint); :28 catch-фильтр; :113** | try охватывает весь while — один транзиентный exception убивает сервер навсегда.
- **ERR-6g | P3 | OK | TRUE | Candidate32UiAuditTests.cs:17 (`try { Directory.Delete(root, true); } catch { }`)** | молчаливая утечка temp-каталога.
- **ERR-6h | P3 | OK | TRUE | PortStartupTests.cs:61,71,86; QualityRegressionTests.cs:109** | delete вне finally — мусор при красном ассерте.
- **ERR-6i | P3 | OK | TRUE | StateTransactionTests.cs:8; StaleAdapterRouteSwitchTests.cs:42-47; ServiceRoutesTests.cs:73; RoutingTests.cs:338-345** | artifacts/test-logs растёт без очистки.
- **ERR-6j | P3 | OK | TRUE | OpenVpnOffNativeTests.cs:152 (static lastError), :135,142,146 (запись), :72,105 (чтение)** | сброса нет; теория с двумя кейсами (:16-17) наследует устаревшее сообщение.
- **ERR-6k | P3 | OK | TRUE | OpenVpnOffNativeTests.cs:230 (`destinationPort==53 || destinationPort > 0`)** | 53 > 0 — первая дизъюнкция мертва.
- **ERR-6l | P3 | OK | TRUE | RoutingTests.cs:301 (`var root = FindRoot();`)** | `root` не используется в :299-307 — grep подтверждает.
- **ERR-6m | P3 | OK | TRUE | OpenVpnHomeLayoutTests.cs:39-40** | `??` справа делает `if (output != null)` всегда истинным.
- **ERR-6n | P3 | OK | TRUE | StaleAdapterRouteSwitchTests.cs:178; семейство :102,:112,:217; OpenVpnCancellationTests.cs:21,69; QualityRegressionTests.cs:123; SubscriptionAcceptanceTests.cs:98-103** | текст статусов как неявный API.
- **ERR-6o | P3 | OK | TRUE | StaleAdapterRouteSwitchTests.cs:33-40 vs Candidate32UiAuditTests.cs:57-62 (логика «current or fallback» идентична); Theme.xaml только в Sta :41-46** | два常驻ных STA-диспетчера.
- **ERR-6p | P3 | OK | TRUE | PortStartupTests.cs:10-23 (30 попыток, без ExclusiveAddressUse); ServiceRoutesTests.cs:21-51; TestSockets.cs:59-92 (50 попыток, Exclusive=true, Drain на 10-й)** | три реализации с расходящейся семантикой.
- **ERR-6q | P3 | OK | TRUE | OpenVpnRetryTests.cs:99; OpenVpnCancellationTests.cs:39** | триггер по формату строки лога `PLAN [` + `StartOpenVpn`.
- **ERR-6r | P3 | OK | TRUE | RuntimeTests.cs:122 (`WaitAsync(TimeSpan.FromSeconds(1))`)** | бюджет 1 с реального времени на остановке живого RouterService.
- **ERR-6s | P3 | OK | TRUE | ServiceRoutesTests.cs:129 (фильтр finally); :56 (`int end=12;while(q[end]!=0)...` без границ)** | IndexOutOfRange dnsTask уйдёт поверх результата основного ассерта.
- **ERR-6t | P3 | OK | TRUE | ProxyHttpClientPoolTests.cs:28-33** | строковая рефлексия internal-типа; `GetMethod("Acquire")!` → NRE без имени.
- **ERR-6u | P3 | OK | TRUE | OpenVpnOffNativeTests.cs:26 (75 с дедлайн), :121-123 (150×3 с per-attempt, не слинкован с deadline)** | худший случай ≈465 с на вызов, вызовов два.
- **ERR-6v | P3 | OK | TRUE | ResourceUsageTests.cs:60-61 (64 КБ и 100×), :58-59 (METRICS)** | абсолютные байты аллокаций зависят от рантайма/JIT.
- **ERR-6w | P3 | OK | TRUE | ServiceRoutesTests.cs:132-164 (per-connection try); ProfileSwitchTests.cs:106-118 (one-shot с ассертами внутри); RuntimeTests.cs:25-45 (one-shot)** | четыре Varianta фейкового сервера с разной семантикой catch.

**ERR-6: 23 TRUE.**

---

## Сводка

| Пакет | Находок | TRUE | FALSE | СУЖЕНА | cite FIX |
|---|---|---|---|---|---|
| ERR-1 | 25 | 25 | 0 | 0 | 1 (1v: 25→24 файла) |
| ERR-2 | 16 | 0 | 16 | 0 | 16 (все — отсутствие/несоответствие цитируемого файла) |
| ERR-3 | 24 | 21 | 2 (3v, 3x) | 1 (3h) | 1 (3j: :134→:157) |
| ERR-4 | 26 | 26 | 0 | 0 | 0 |
| ERR-5 | 30 | 30 | 0 | 0 | 0 |
| ERR-6 | 23 | 23 | 0 | 0 | 0 |
| **Итого** | **144** | **125** | **18** | **1** | **2 substance-FIX + 16 cite-провалов ERR-2** |

**P1-вердикты (отдельно, по правилу «до двух раундов»):** ERR-2a, ERR-2b, ERR-2c — все **FALSE** на cite-check: NovemberSocketTests.cs физически 117 строк (цитируемые :231-321 отсутствуют), ProcessHostTests.cs/TelegramTests.cs не существуют в репозитории. Других P1 в пакетах нет. P1-уровни пакета ERR-2 завышены — подтверждение заметки оркестратора.

**P2:** 46 находок — 40 TRUE, 5 FALSE (ERR-2d–2h), 1 СУЖЕНА (ERR-3h).
**P3:** 95 находок — 85 TRUE, 10 FALSE (ERR-2i–2p, 3v, 3x).

**Ключевые артефакты верификации:**
1. ERR-2 — системная галлюцинация цитат субагента: ~28 из 30 файлов не существуют; все 16 находок пакета валятся на step 0 (переформулировка «что именно цитируется» не проходит).
2. ERR-3v и ERR-3x сняты **самими авторами** (условия «тогда находка снимается» выполнены: StaleAdapterRouteSwitchTests.cs:274-276; SubscriptionAcceptanceTests.cs:97-104) — не отбрасывание из-за сложности сценария (false-negative защита чиста).
3. ERR-3h — премисса опровергнута ProjectReference (NetCat.Tests.csproj:1); остаток — хрупкость layout-пути.
4. ERR-5z — единственная заметка о неточности формулировки (AggregateException vs перевброс первого исключения); вердикт не изменён.
5. Артефакты транскрипции (иероглифы в цитатах ERR-1/3/4) — зафиксированы при чтении, на вердикты не влияли.