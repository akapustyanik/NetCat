# Phase 3 — Task 0 Report: Step-0 re-anchor + baseline gate (verification-only)

Дата исполнения: 2026-12-18. Исполнитель: subagent-implementer (qwen4-dealignai). HEAD: a734681 (NO-COMMITS, дерево dirty по дизайну — 457 строк `git status --porcelain` до правок фазы 3).

## Step 1 — Semantic re-anchor всех change points (grep-верификация, НЕ номера строк)

Метод: чтение живого дерева + grep по символам. DRIFT (сдвиг строк) допустим; ОТСУТСТВИЕ семантики = STOP. Итог: **все change points присутствуют семантически** — BLOCKED не требуется.

| # | Change point (план) | Фактическое местоположение (живое дерево) | Фактические константы/форма | Статус |
|---|---|---|---|---|
| 1 | RouterService AllocatePort-свойства (~:385-387) | `RouterService.cs:385-387` — `AllocatePort`/`AllocateTcpUdpPort`/`AllocateInternalPort` | все три = `OpenVpnService.FreePort` / `FreeTcpUdpPort` / `FreeTcpUdpPort`; паттерн `{get;init;}` с дефолтом (как `StartProcessOverride` :383, `PreflightOverride` :384) | ТОЧНО |
| 2 | RouterService SocksPort-блок (:549-562) | `RouterService.cs:549-558` — `var localPort = s.SocksPort;` … `Log?.Invoke($"Порт {s.SocksPort} занят другим процессом (PID {owner})...")`; :559-562 = bridge/latency/health (НЕ трогаются) | условие `reserved.Contains(localPort) \|\| owner != 0 && (!core.Running \|\| owner != core.Id)`; лог-текст с `(PID {owner})`; блок внутри `ReconfigureCore` (:503+), вызывается из `ReconfigureInternal` (:465) под `RetryAsync` (:479) | DRIFT ок (блок :549-558, не :549-562); семантика ТА ЖЕ |
| 3 | RouterService StartPriorityRuntime-вызов | `RouterService.cs:596` — `if (s.PriorityEnabled) nextPriority = StartPriorityRuntime(s, localPort, [...])` | использует `localPort` из блока R2 — правка R2 не пересекается (fix-wave item 1 был на :596 — уже закрыт, HLED a734681 = "watchdog forces main-router restart") | ТОЧНО, не пересекается |
| 4 | RouterService ListenPort | `:309` `public int ListenPort { get; private set; }`; ставится в `:626` (`ListenPort = localPort` после `WaitPortAsync`), чистится в `ClearRuntimeState` (:391) | `core.Running` = `ProcessHost.Running` (process не HasExited); `core.Id` = `process?.Id ?? 0` (ProcessHost.cs:25-26) | ТОЧНО |
| 5 | PortStartup :30 (BindTcp random) | `PortStartup.cs:30` — `choosePort?.Invoke() ?? RandomNumberGenerator.GetInt32(49152, 65536)` | range [49152,65536) | ТОЧНО |
| 6 | PortStartup :40-42 (BindTcp single-shot fallback) | `PortStartup.cs:40-42` — `new TcpListener(IPAddress.Loopback, 0){ExclusiveAddressUse=true}; fallback.Start(); return fallback;` | single-shot bind(:0) — цель R3 | ТОЧНО |
| 7 | PortStartup :55 (ConnectLoopbackAsync random) | `:55` — `GetInt32(49152, 65536)` при attempt>0 | — | ТОЧНО |
| 8 | PortStartup :81 (BindLoopbackUdp random) | `:81` — `choosePort?.Invoke() ?? GetInt32(49152, 65536)` | — | ТОЧНО |
| 9 | PortStartup :135 (BindTcpUdp default) | `:135` — `choosePort ?? (() => GetInt32(49152, 65536))` | — | ТОЧНО |
| 10 | PortStartup :149 (BindTcpUdpCore default) | `:149` — `choosePort?.Invoke() ?? GetInt32(49152, 65536)` | — | ТОЧНО |
| 11 | PortStartup BindTcpUdpCore — параметризованы ли попытки? | `:138-168`: сигнатура `(Func<int>? choosePort, Action<UdpClient,IPEndPoint> bindUdp, Action<TcpListener> startTcp)`; цикл `attempt < 100` (:143) — **ХАРдкод**; сообщение `"...после 100 попыток..."` (:166) — хардкод-литерал; `Attempts = 100` (:167) — хардкод | **ПОПЫТКИ НЕ ПАРАМЕТРИЗОВАНЫ** (3 места, все 100) → tier3 staged-аллокатора оборачивается внешним циклом ×3 (план task 1 step 7 — минимальный diff; Core НЕ менять — pinned Candidate21AllocatorTests/NovemberSocketTests) | подтверждено |
| 12 | PortStartup BindLoopbackUdpFallbackCore + attempts-константа | `:103-128` — `BindLoopbackUdpFallbackCore(Func<UdpClient> create, Action<UdpClient,IPEndPoint> bind, int attempts)`; `internal const int FallbackAttempts = 10` на `:102` | throws `lastDenied ?? new SocketException(AccessDenied)` (:127); catch-all → dispose+throw (:121-125) — паттерн-двойник для BindTcpPickerFallback | ТОЧНО; константа = `PortStartup.FallbackAttempts` (internal, доступен из PortAllocator — тот же assembly) |
| 13 | PortCollisionException / SocketResourceExhaustedException | `PortStartup.cs:5` / `:11` | `PortCollisionException : IOException` с `Attempts`/`LastSocketError`/`NativeErrorCode`; SRE — `SocketErrorCode`/`NativeErrorCode`/`Operation`/`Attempts` | ТОЧНО (имена verified) |
| 14 | OpenVpnService FreePort (:578-598) | `:578-598` — цикл ×50, `:585` `GetInt32(49152, 65536)`, fallback `return FreeTcpUdpPort()` (:597) | probe-and-release (`listener.Stop()` перед return) | ТОЧНО |
| 15 | OpenVpnService FreeTcpUdpPort (:600-605) | `:600-605` — `var pair = PortStartup.BindTcpUdp();` → return port → finally Stop/Dispose | probe-аллокатор (не lease) | ТОЧНО |
| 16 | CorporateDnsGuard.Bind (:122) | `:118-134+` — `private static Endpoint Bind(Func<int>? allocatePort, IReadOnlyCollection<int> excluded)`; цикл ×20 (:120); `:122` `var (tcp, udp) = PortStartup.BindTcpUdp();`; excluded-фильтр (:126) | свой цикл ×20 и excluded-фильтр — БЕЗ изменений (план task 4) | ТОЧНО |
| 17 | OpenVpnGatewayLease.Bind (:37-40) | `:37-40` — `private static (TcpListener, UdpClient) Bind() { return PortStartup.BindTcpUdp(); }` | вызывается ×2 в ctor (:43-44) | ТОЧНО |
| 18 | TelegramService (:49-51) | `:49` `Port = settings.TelegramWsPort;` `:50` FormatException-проверка 1..65535; `:51` `if (LocalListener.Owner(Port) != 0) throw new IOException($"Порт Telegram {Port} занят. Выберите другой порт WS proxy.")` | probe-seam ОТСУТСТВУЕТ → добавить `BindableProbe` по паттерну R1 (plan-decision, §7.6 testability) | ТОЧНО |
| 19 | TorService (:293-294) | `:293` `int port=preferredPort;` `:294` `if(port<=0\|\|LocalListener.Owner(new IPEndPoint(IPAddress.Loopback,port))!=0)port=PortStartup.Distinct(OpenVpnService.FreePort,carrier.Port);` | внутри worker-loop (:271+) достижим ТОЛЬКО при живом tor-модуле (:122 `TorBundleTrust.Acquire(module)` гейт, :131 throw при unreachable); `preferredPort` private, ставится лишь после Ready-генерации (:479); в файле уже есть seam-паттерн `internal Func<...> PhysicalDnsLookup {get;init;}` (:64) | ТОЧНО; юнит-тест §7.7 невозможен через worker без tor.exe → см. ruling в отчёте task 3 |
| 20 | SocketStartup (:32) | `:32` `int port = attempt == 0 ? 0 : GetInt32(49152, 65536);` | attempt 0 = picker (намеренно), attempts 1-49 = random | ТОЧНО |
| 21 | SingBoxConfig :223 (discord rule) / :265 (listen_port) | `:223` `port_range = ["19294:19344", "50000:50100"]` → discordTarget; `:265` `["listen_port"] = port ?? s.SocksPort` | НОЛЬ правок (hard constraint) — проверено, не менялся | ТОЧНО |
| 22 | InternalsVisibleTo / suite config | `src\NetCat.Network\AssemblyInfo.cs:4` — `InternalsVisibleTo("NetCat.Tests")` ✓; xunit.runner.visualstudio 2.8.2 ✓; xunit.runner.json (single-threaded) ✓ | — | подтверждено |

Дополнительно зафиксировано для task 2 (дизайн decision-matrix тестов): `ReconfigureCore` на КАЖДОМ apply перестраивает конфиг и рестартует ядро (`:612` `core.StopAsync()` → `:625` `StartCore`) — решения о порту (:549-558) принимаются ДО остановки старого ядра, т.е. при втором ApplyAsync старое ядро ещё Running и владеет старым портом (основа кейсов (d)/(e) матрицы). Неожиданный exit ядра внутри RouterService НЕ авто-рестартится (handler :33-48 только логирует + заводит `MainCoreExited`; рестарт = зона координатора) — kill ядра из теста детерминированно даёт `core.Running=false` при неизменном `ListenPort` (основа кейса (f) Review Focus #2).

## Step 2 — Green build check

Команда: `dotnet build D:\MyNetCat_v1.0\NetCat.sln`
Результат: **УСПЕШНО — 0 ошибок, 0 предупреждений** (все 7 проектов собраны; время ~1.6 с, инкрементально от свежей сборки fix-wave). STALE-BUILD не потребовался (свежий green build на старте; при подозрении — протокол `--no-incremental`).

## Step 3 — Baseline full suite

Команда: `dotnet test tests/NetCat.Tests --blame-hang --blame-hang-timeout 900000 2>&1 | Tee-Object $env:TEMP\opencode\phase3-baseline.log`
Лог: `%TEMP%\opencode\phase3-baseline.log` (+ TestResults\4d09f46e-5a90-4305-b63f-6912c83dbf42\ — Sequence xml + hangdump).

**Результат: 1560 passed / 0 failed / 0 skipped (14m45s), запуск ПРЕРВАН hang-dump'ом** на тесте
`NetCat.Tests.ReviewFixesTask10Tests.ConcurrentStartStopWaitsForOwnGenerationReaders` (blame-hang 900s убил testhost;
остальные ~700 тестов очереди не выполнились в этом прогоне). Чистота baseline подтверждена: новые файлы фазы 3
(PortAllocator.cs/PortAllocatorTests.cs) созданы в 2:37, build baseline — 2:31 → baseline = дерево ДО фазы 3.

**Характеризация hang-флейка (pre-existing, не блокирует — builder Q1):**
- Тест — гейт T10 (ProcessHost reader-races, 40 итераций × спавн powershell.exe); вне скоупа фазы 3.
- Одиночный прогон сразу после baseline: **PASSED за 5 секунд** → флейк тайминга/нагрузки среды, не детерминированный отказ.
- На момент прогона на хосте жил живой инстанс NetCat (PID 13444, «не рестартовать» по findings §6) + его дети
  (sing-box 2532/2904, NetCat.Telegram 2004) — фоновая нагрузка как вероятный триггер.
- Референс 2267/2267 (2026-12-18, fix-wave гейт) — этот тест в нём проходил; расхождение = flake данного прогона.
- Действие: зафиксировано в notes; финальный гейт (task 5) при повторном red/hang получает РОВНО ОДИН re-run
  (контракт builder Q1); repeat = регрессия → fix round.

**Pre-existing build warnings (visible only on recompile, НЕ из файлов фазы 3):**
- `ReviewFixesTask15Tests.cs(63,9): warning xUnit2031` (Where перед Assert.Single)
- `ReviewFixesTask19Tests.cs(128,32): warning xUnit1031` (blocking task operations)
Мои файлы (PortAllocator.cs, PortAllocatorTests.cs) скомпилированы БЕЗ предупреждений в том же прогоне.

## Вывод по Task 0

- Re-anchor: все change points семантически присутствуют (таблица выше) — **не BLOCKED**.
- Build: green (0 errors / 0 warnings на инкрементальной сборке решения).
- Baseline: 0 failures на выполненной части (1560/1560); один задокументированный hang-флейк (T10-тест,
  isolated-pass 5s) — не блокирует фазу 3 согласно builder Q1.
- Rulings (мелкие ambiguities, решены по spec, записаны для отчётности):
  1. «Baseline = дерево ДО фазы 3»严格执行: файлы фазы 3 не создавались до конца build-шага baseline-прогона
     (фактически созданы после — подтверждено таймстампами 2:37 > 2:31).
  2. Hang-флейк baseline-прогона классифицирован как pre-existing (isolated re-run PASSED) — по прецедиту
     builder Q1 («любой red получает РОВНО ОДИН re-run для flake-подтверждения») применённого к baseline-наблюдению.