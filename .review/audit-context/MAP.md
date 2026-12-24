<!-- Сохранено оркестратором из отчёта mapper (sessionID ses_d9d23dc40ffeSwqgeeeTPFvEXi), этап orient. -->

# MAP — NetCat (`D:\MyNetCat_v1.0`, HEAD `b435190f`, этап orient)

Ревью по рабочему дереву: есть незачкоммиченные правки (Directory.Build.props, scripts/*, docs/*; `global.json` удалён из дерева — `.review/coverage.md:4`). Цель — `net8.0-windows`, LangVersion 12, версия `1.0.6-tor.11` (`Directory.Build.props:3-10`).

---

## 1. Модули

Зависимости подтверждены по `ProjectReference` во всех csproj.

| Проект | Назначение | Ссылается на | Кто дёргает |
|---|---|---|---|
| **NetCat.Core** (36 файлов) | Фундамент: модели (`Models.cs`), хранилище настроек `SettingsStore` (dpapi+backup), `NetworkOwner` (мьютекс+pipe), валидаторы `RuleValidation`/`SettingsValidation`, `ProfileSecurity`, `PrivateFiles` (ACL), `AutostartService`, `BufferedLog`, `NetCatResourceManager`, `ApplicationUpdateResumeStore`, репозитории/`SettingsTransaction` | только NuGet `System.Security.Cryptography.ProtectedData` (`NetCat.Core.csproj:1`) | Engine, Network, Updater, UI, тесты |
| **NetCat.Engine** (25) | Корни доверия и целостность: `ModuleIntegrity` (pins из embedded `TrustedModules.json`/`TrustedRuntimes.json`/`TrustedTor.json` — `NetCat.Engine.csproj:1`), `ReviewedRuntimeTrust`/`UpstreamRuntimeTrust`/`UserApprovedCoreTrust`/`TorBundleTrust`/`RuntimeTrustReceipt`, `ProcessHost`/`OwnedProcess`, `ProfileImporter`, `SubscriptionMerge`/`SubscriptionDocument`, `SingBoxConfig`, `ZapretArguments`, `OpenVpnBundle`, `Geodata`/`GeodataCache`, `ComponentTrust`, `WinDivertDriverCleanup`, `WindowsExecutableTrust`, `PackageStagingValidator` | Core; NuGet BouncyCastle 2.6.2, YamlDotNet 16.3.0 (`NetCat.Engine.csproj:1`) | Network, Updater, UI; ReleaseTool — через Updater |
| **NetCat.Network** (69) | Исполняющая прослойка: `RuntimeCoordinator`, `RouterService` (sing-box+xray+tor), `ZapretService`, `TorService`, `OpenVpnService`, `TelegramService`, `SubscriptionClient`/`SubscriptionScheduler`, `VpnHealthMonitorService`, `TrafficMonitorService`, `PhysicalNetworkMonitor`, `NetworkRecovery`, `CorporateDnsGuard`, `LocalListener`, `FrontProxy*`, гейтвеи (`GuardedDirectGateway`, `ManagedTorGateway`, `OpenVpnDestination*`), `SystemTrafficProbe(Worker)` | Core + Engine (`NetCat.Network.csproj:1`) | UI (MainViewModel), тесты, probe-проекты |
| **NetCat.Updater** (21) | Обновления: `ModuleUpdater` (+`Progress`, `SignedComponentUpdates`), `UpdateChannel`/`UpdatePeer` (pipe-IPC с хелпером), `UpdateJournal` (`DurableUpdate`), `PortableUpdate`, `ComponentInstallJournal`, `PublisherTrust`/`PublisherCertificateTrust`, `ReleaseTrust`, `RecoveryChannel`, `StagedExecutableTrustPolicy` | Core + Engine (`NetCat.Updater.csproj:1`) | Core + Engine (`NetCat.Updater.csproj:1`) | UI, ReleaseTool, тесты |
| **NetCat.UI** (37, вкл. 4 xaml) | WPF-приложение `NetCat.exe` (`OutputType=WinExe`, manifest `app.manifest`, иконка — `NetCat.UI.csproj:1`): `App.xaml.cs`, `MainWindow`(+code-behind, 72 Click-обработчика), `MainViewModel` (~2036 строк), `TrayIconService`, `WindowManager`, `ApplicationMaintenanceScheduler`, `AutomaticApplicationUpdate`, `ApplicationUpdateHandoff`, диалоги/редакторы, smoke-классы | все четыре src-проекта; NuGet CommunityToolkit.Mvvm 8.4.0 (`NetCat.UI.csproj:1`) — **но ICommand/RelayCommand в коде не найдено**: grep по `ICommand|RelayCommand` в src/NetCat.UI пуст, все команды — Click-обработчики (`MainWindow.xaml.cs:63-1074`) | тесты, probe-проекты |
| **NetCat.ReleaseTool** (1) | CLI-подпись релизов (init/component/sign — `ReleaseTool/Program.cs`, прочитан ранее) | Updater (`NetCat.ReleaseTool.csproj:3`) | scripts/ |
| **tests/NetCat.Tests** (207 файлов) | xunit-тесты; ссылается на все src-проекта, включая UI (`NetCat.Tests.csproj:1`); параллелизация отключена (`TestIsolation.cs:7`), `App.IsSmoke=true` через ModuleInitializer (`TestIsolation.cs:13-17`) | все src | `dotnet test`, VmAcceptance |
| **probe/acceptance-проекты** (7 × Program.cs + Verification) | `TrustProbe`→Updater, `LifetimeProbe`→Network+Updater, `RecoveryProbe`→Updater, `ComponentAcceptance`→Updater, `ZapretParity`→Network, `RealAppAcceptance`→Core+Network, `VmAcceptance`→NetCat.Tests (соотв. csproj:1-5); `tests/Verification/PrivateAcceptanceTargets.Tests.ps1` — Pester-обвязка, зависит от `scripts/verification/Get-PrivateAcceptanceTargets.ps1` (`PrivateAcceptanceTargets.Tests.ps1:4`) | см. слева | scripts/ |

Направление вызовов по коду: UI→Network→Engine→Core; Updater→Engine→Core; всё запускается из `MainViewModel` (проводка в конструкторе — `MainViewModel.cs:776-906`).

---

## 2. Точки входа

**Приложение (NetCat.exe).** `App.OnStartup` (`App.xaml.cs:14`), `ShutdownMode=OnExplicitShutdown` (`:16`). CLI-ветки до остального запуска:
- `--release-driver <folder>` → `WinDivertDriverCleanup.TryCleanup`, коды выхода 0/3 (`App.xaml.cs:17-25`);
- `--probe-system-traffic` → JSON в stdout, таймаут 45 с; валидность: аргумент единственный и exe должен быть `NetCat.TrafficProbe.exe` (`App.xaml.cs:26-38`; `SystemTrafficProbeWorker.cs:10-13`);
- `--exit`/`--stop` → `NetworkOwner.ExitExistingAsync` (`App.xaml.cs:39-44`);
- `--apply-update <job>` → `UpdateChannel.ReceiveAndApplyAsync` (`App.xaml.cs:45-50`);
- `--smoke` (`:51`), `--update-resume=<token>` (`ApplicationUpdateResumeStore.cs:11-12`; потребление `App.xaml.cs:96-106`), `--update-resume-job=` (`ApplicationUpdateResumeStore.cs:12`), `--autostart` (`App.xaml.cs:179`), `--trace-routing` (`App.xaml.cs:127-132`), `--snapshots=` (`App.xaml.cs:249`).

Обычный старт: `NetworkOwner` — мьютекс+именованный pipe, SHOW/EXIT IPC между сессиями (`App.xaml.cs:54-61`; P/Invoke `NetworkOwner.cs:12-14`); probe `metadata/update.lock` (`:62-66`); focus-мьютекс `Local\NetCat.Focus` (`:67-68`); восстановление `DurableUpdate.Recover` (`:74-83`), `RecoverInterruptedInstalls` (`:87-90`); `SettingsStore` + Theme (`:91-92`); защита каталога `runtime/` и очистка секретов (`:108-116`); `NormalizeSources` профилей (`:117-124`); создание `MainViewModel` (`:125`); `RequestReconcile(Startup)` при `RestoreConnectionsOnStartup` (`:159-162`); resume-запуск Telegram (`:163-175`); трей с командами VPN/OpenVPN/Tor/Zapret/Telegram (`:186-224`); `networkOwner.Listen` (SHOW/EXIT) (`:226-232`); окно/скрытый автостарт (`:240-264`); `PowerModeChanged`→`NetworkMonitor.Signal()` на Resume (`:158`, `:285-286`); `OnSessionEnding` (`:271-284`); `OnExit` — в т.ч. `WinDivertDriverCleanup.TryCleanup` (`:288-303`).

**UI-обработчики.** 72 `*_Click`-хендлера в code-behind (`MainWindow.xaml.cs:63-1074`; привязки в `MainWindow.xaml:3-282`), все проходят через `VM.RunAsync`/`responsiveness.Measure`/`RunJournalActionAsync` (например `:63-69`, `:1055`, `:1074`). Таймер 1 с: `DispatcherTimer` (`MainWindow.xaml.cs:23`), старт `:46`, `TimerTick` (`:1075-1079`) — трафик/пинг/`PollRuntimeState`. `WindowClosing` (`:1141`).

**Фоновые циклы и Tasks.**
- `RuntimeCoordinator`: `ReconcileAsync` (`RuntimeCoordinator.cs:204`), цикл `ReconciliationLoopAsync`/`ReconciliationLoopCoreAsync` (`:416`, `:422`), `RequestReconcile` (`:153`), `TriggerRetry` (`:177`), `WaitForSignalOrDelayAsync` (`:1472`), `StopForShutdownAsync` (`:1516`), `StopLeftoverRuntimeAsync` (`:1535`), `RunModuleUpdateAsync` (`:1544`);
- `SubscriptionScheduler.RunAsync` — `PeriodicTimer` 1 мин + `Task.Delay(30с)` (`SubscriptionScheduler.cs:79-84`), backoff (`:19`, `:42`);
- `VpnHealthMonitorService` — `cts`/`loopTask`/`lifecycleGate` (`VpnHealthMonitorService.cs:24-26`), `ProbeOnceAsync` (`:13`);
- `PhysicalNetworkMonitor` — `InitialCapture`+`loop` через `Task.Run` (`PhysicalNetworkMonitor.cs:27-34`), `Signal` (`:21`), `ObserveTunnelOnceAsync` (`:77`);
- `ApplicationMaintenanceScheduler` (UI — `ApplicationMaintenanceScheduler.cs:8`);
- `AutomaticApplicationUpdate.TickAsync` — retry/очередь (`AutomaticApplicationUpdate.cs:27`);
- logPump (`diagnostic.log` — `MainViewModel.cs:264-266`) и subscriptionPump (`MainViewModel.cs:896-898`);
- `TrayIconService` — retry-таймер и `TaskbarCreated` (`TrayIconService.cs:21-27`);
- `UiProjection.Post` — коалесценция в dispatcher (`UiProjection.cs:18-22`).

**Внешние бинарники** — все через `ProcessHost.Start`/`StopAsync` (job object; `ProcessHost.cs:80`, `:165`; `Redact` — `:239`):
- sing-box: `RouterService.cs:338` (`StartCore`), также `:544`, `:599`, `:826`, `:871`;
- xray: `RouterService.cs:596`;
- tor: `TorService.cs:372` (+ проверка образа процесса через ntdll — `TorService.cs:906`);
- zapret/winws: `ZapretService.StartInternal` (`ZapretService.cs:336`), intent-revision+gate (`:327-335`), owner.json (`:115-130`);
- openvpn: `OpenVpnService.StartCoreAsync` — `ModuleIntegrity.AcquireForExecutable` до native load (`OpenVpnService.cs:159`), preflight (`:166-171`);
- telegram (python runner): `TelegramService.StartAsync` (`TelegramService.cs:29`), проверка порта (`:36`), секреты (`:80`);
- системные exe — allowlist powershell.exe/msiexec.exe/schtasks.exe (`WindowsExecutableTrust.cs:20`);
- само-запуск `NetCat.TrafficProbe.exe` (`SystemTrafficProbeWorker.cs:11-22`), вызов в `RouterService.cs:355`.

**Службы/драйверы/автозапуск.** WinDivert через SCM и реестр `Services\WinDivert` (`WinDivertDriverCleanup.cs:78`; известные хэши WinDivert.dll — `WinDivertDriverCleanup.cs:23-27`); Wintun-адаптер (`WintunAdapter`); автозапуск — schtasks/реестр HKCU Run (`AutostartService.cs:87-96`, `:304`).

**P/Invoke** (выборка, всего 40+): iphlpapi — `LocalListener.cs:161-162`, `DefaultRoutes.cs:5-7`, `RouteTable.cs:52-55`, `NetworkRecovery.cs:276`, `SystemTrafficProbe.cs:12`, `SocketOwnerInventory.cs:84-85`; advapi32 — `NetworkOwner.cs:12`, `UpdateChannel.cs:13-14`, `JournalActionFeedback.cs:133-136`; kernel32 — `NetworkOwner.cs:13`, `UpdateChannel.cs:12,15`, `TorService.cs:911`; crypt32 — `PublisherCertificateTrust.cs:124-126`; wintrust — `PublisherTrust.cs:14`; ntdll — `TorService.cs:906`; user32 — `TrayIntegration.cs:60`, `ExplorerDesktopShell.cs:749-797`, `HeaderSmoke.cs:11`; wtsapi32 — `DesktopIdentity.cs:6-7`; shell32 — `ProcessPickerWindow.xaml.cs:64`.

**IPC.** Именованный pipe `NetworkOwner` (SHOW/EXIT — `App.xaml.cs:226-232`); pipe апдейтера с аутентификацией по PID/токену клиента и сервера (`UpdateChannel.cs:12-15`); stdout-JSON probe-ветки (`App.xaml.cs:34`); порт управления OpenVPN (`OpenVpnService.cs:279`, `:580`); Tor ControlPort с SAFECOOKIE и проверкой владельца (`TorControlClient.cs:20-23`).

**Реестр.** HKCU Run (`AutostartService.cs:96`, `:304`), `Services\WinDivert` (`WinDivertDriverCleanup.cs:78`), shell-ассоциации (`ExplorerDesktopShell.cs:130`), VM Guest Parameters/BIOS (`PhysicalNetwork.cs:19-22`).

**Файлы конфигов/данных.** `settings.dpapi`(+`.bak`) — `SettingsStore.cs:32`, `:152-166`; `ui-state.json` (`:34`), `desired-state.json` (`:35`); `diagnostic.log` (`MainViewModel.cs:266`); `profiles.json`, `tor-bridges.txt` и исключения стейджинга (`PackageStagingValidator.cs:64-65`); `modules/`+`metadata/installed.json` (`ModuleUpdater.cs:255-266`); журнал `.transactions/<key>.json` (`ComponentInstallJournal.cs:16`); `owner.json` (`ZapretService.cs:115-119`); `openvpn-route.json` (`OpenVpnRouteJournal.cs:8-9`); tickets `update-resume/` (`ApplicationUpdateResumeStore.cs:20`); runtime-секреты (`PrivateFiles.cs:6`, `:24`); embedded-пины: `TrustedRuntimes/TrustedModules/TrustedTor/ReviewedPackageHistory/PackageComponentAllowlist.json` + `ReleasePublicKey.hex` (`NetCat.Engine.csproj:1`), `PublisherCertificate.cer` (Updater); пользовательские данные (не читались по правилу): `configs.txt`, `gateway.json`, `*.ovpn`, ключи, `.env`.

**Сетевые прослушиватели/клиенты.** `CorporateDnsGuard` — TCP+UDP, семафор capacity 256 (`CorporateDnsGuard.cs:11-25`); `TcpListenerRecovery.AcceptAsync` — ретраи транзиентных ошибок (`TcpListenerRecovery.cs:7-24`); порты: `PortStartup.cs:31-40`, `SocketStartup.cs:21-47`, `NetworkResourcePressure.cs:74,95`; гейтвеи: `GuardedDirectGateway.cs:159,284`, `ManagedTorGateway.cs:58-68`, `OpenVpnDestinationGateway.cs:48,92,205`; HTTPS-клиенты: подписки (`SubscriptionClient.cs:90-212`), GitHub releases (`ModuleUpdater.cs:142-154`), `check.torproject.org/api/ip` (`TorConnectionDiagnostics.cs:85`), Discord API (`ZapretProbes.cs:32`). HTTP-API у sing-box **не найдено**: grep по `/api/|ApiPort|api_port` в src пуст — управление только сгенерированным конфигом (`SingBoxConfig.cs:17`, inbounds `:228-255`) и наблюдением за портами (`LocalListener.Owner` — используется в ~15 местах, напр. `RouterService.cs:498`, `:798-812`, `TorService.cs:284,410`).

**CLI-аргументы ReleaseTool** — `ReleaseTool/Program.cs` (init/component/sign; прочитан ранее).

---

## 3. Акторы и доверие

| Актор | Уровень доверия | Чем обеспечивается (или нет) |
|---|---|---|
| Пользователь UI | высокий, но ввод не доверенный | валидация: `SettingsValidation.Validate` (`SettingsValidation.cs:6`), `RuleValidation.Validate/Domain/MatchesCidr` (`RuleValidation.cs:7-28`), клампы в `CommitDraftAsync` (`MainViewModel.cs:1454`) |
| ОС / администратор | привилегированный актор | `requireAdministrator` в `app.manifest`; SCM/реестр/schtasks/Wintun; проверка ACL receipt'ов до чтения — `RuntimeTrustReceipt.cs:16-22` |
| Локальная сеть (адаптер, DNS, шлюз) | недоверенная, меняющаяся | `PhysicalNetwork.Capture` (`PhysicalNetwork.cs:19-22`), `PhysicalNetworkMonitor` (`:27-34`), `NetworkRecovery` (`NetworkRecovery.cs:245-371`), `CorporateDnsGuard` (`:11-25`) |
| Внешние бинарники модулей | недоверены до pin-проверки | `ModuleIntegrity` (pins `:17`, lease `:33`, `:46`, `CheckPath` `:27`); receipt-цепочки: `UpstreamRuntimeTrust.cs:16-19`, `UserApprovedCoreTrust.cs:24-34` (только SagerNet/sing-box, XTLS/Xray-core), `ReviewedRuntimeTrust.cs:12-20`, `TorBundleTrust.cs:9-19` (fingerprint `:18`); one-shot `StagedExecutableTrustPolicy.cs:15-31`; системные exe — allowlist `WindowsExecutableTrust.cs:20` |
| Файлы конфигов/данных (profiles.json, ovpn, geodata, dpapi) | недоверены | `SettingsStore` (+`.bak` — `SettingsStore.cs:152-166`), `OpenVpnBundle.Read` + whitelist опций (`OpenVpnBundle.cs:9`, `:16`), `GeodataCache` (`GeodataCache.cs:10-21`), исключения стейджинга (`PackageStagingValidator.cs:64-65`) |
| Сетевые ответы (подписки, GitHub, DNS, мосты, probe-эндпоинты) | недоверены | политика fetch `SubscriptionClient.cs:90-212`; подпись релизов `ComponentTrust.Verify` (Ed25519, лимиты 2 МБ/64/32 — `ComponentManifest.cs:20-23`); `PublisherTrust.WinVerifyTrust` (`PublisherTrust.cs:14`); PUSH openvpn — строгий парсер (`OpenVpnPushParser.cs:15-19`) |
| Другие процессы NetCat (вторая инстанс, апдейтер-хелпер, TrafficProbe) | доверие через IPC-аутентификации | pipe+PID/токен (`UpdateChannel.cs:12-15`), мьютекс/pipe (`NetworkOwner.cs:12-14`, `App.xaml.cs:54-68`), валидность имени exe (`SystemTrafficProbeWorker.cs:12-13`) |
| Локальные слушатели (порты) | проверка владельца | `LocalListener.Owner` через GetExtendedTcpTable (`LocalListener.cs:161`); SAFTY-проверки в `TorControlClient.cs:23`, `TelegramService.cs:36`, `OpenVpnDestinationGateway.cs:48` |

Примечание: «sing-box API» из контекста задачи — отдельного API-клиента нет (см. §2); sing-box — недоверенный бинарник, наблюдаемый через порты/логи/health-пробы.

---

## 4. Состояние, переживающее вызов

**In-process (static/синглтоны/поля):**
- `GeodataCache.Shared` — кэш парсинга по (path, length, mtime), 3 попытки (`GeodataCache.cs:5-21`); читает и пишет сам.
- `App.IsSmoke` — static, пишет тест (`App.xaml.cs:13`; `TestIsolation.cs:17`).
- `OpenVpnRouteJournal.Gates/Pending` — static ConcurrentDictionary семафоров по пути (`OpenVpnRouteJournal.cs:16-18`).
- `RuntimeCoordinator` — `ObservedRuntimeState`, `syncRoot`, `resourceExhausted`, lifecycle-состояния (`RuntimeCoordinator.cs:65-66`, `:246-288`); пишет весь runtime-цикл, читает UI/мониторы.
- `MainViewModel` — `State`/`committed`/`settingsGate`/`stopComponentsGate`/pending-пайплайны (`MainViewModel.cs:1450-1459`, `:1837`, `:1188`); читает и пишет всё.
- `ZapretService.intent` (Interlocked revision — `ZapretService.cs:330`), `ownerInstanceId`; `VpnHealthMonitorService.isProbing/lifecycleGate` (`:24-29`).
- Мьютексы ОС: `Local\NetCat.Focus` (`App.xaml.cs:67`), `NetworkOwner` (`NetworkOwner.cs:12-14`).

**Файлы/данные на диске:** `settings.dpapi`+`.bak`, `ui-state.json`, `desired-state.json` (`SettingsStore.cs:32-35`; Load/Save — `:109`, `:180`, `:269`, `:287`, `:329`, `:366`); `diagnostic.log` (`MainViewModel.cs:266`); `runtime/` c секретами (создание/очистка — `App.xaml.cs:108-116`, `PrivateFiles.cs:6,24`); `modules/`, `metadata/installed.json`, `metadata/update.lock` (`ModuleUpdater.cs:255-266`; `App.xaml.cs:62-66`); `.transactions/*.json` (`ComponentInstallJournal.cs:16`); `owner.json` (`ZapretService.cs:115-130`); `openvpn-route.json` (`OpenVpnRouteJournal.cs:8-9`); `update-resume/` тикеты (`ApplicationUpdateResumeStore.cs:15-24`); journal-ы `DurableUpdate` (`UpdateJournal.cs:32-133`); receipt'ы `.netcat-user-approved-core.json` (`UserApprovedCoreTrust.cs:13-14`), `.netcat-upstream-trust.json` (`UpstreamRuntimeTrust.cs:18-19`), `runtime.lock.json (`ReviewedRuntimeTrust.cs:10-11`).

**ОС-состояние:** служба/драйвер WinDivert (`WinDivertDriverCleanup.cs:78`), Wintun-адаптер (`WintunAdapter`), задача автозапуска + HKCU Run (`AutostartService.cs:87-96`, `:304`), именованные pipe/мьютекс (`NetworkOwner`), дочерние процессы в job object (`ProcessHost.cs:80`, `OwnedProcess`).

**События (внутри процесса):** `RuntimeCoordinator.Log/LinkChanged`, `OpenVpnService.ProcessExited/LinkChanged/CandidateRoutes*` (`OpenVpnService.cs:28,65-68`), `TorService.AvailabilityLost/Changed` (`RouterService.cs:19-22`), `VpnHealthMonitorService.HealthUpdated` (`:10`), `MainViewModel.ApplicationUpdatePrepared` (`App.xaml.cs:133`).

---

## 5. Ранжированный список функций для .function-анализа (40)

1. `SettingsStore.Load` — `SettingsStore.cs:109` — недоверенный dpapi-файл + восстановление из `.bak` (`:152-166`); от результата зависит весь старт.
2. `SettingsStore.SaveAsync` — `SettingsStore.cs:180` — атомарная запись общего состояния настроек с бэкапом.
3. `SettingsStore.LoadDesiredState`/`SaveDesiredState` — `SettingsStore.cs:329`/`:366` — намерения подключения переживают рестарт; ветвление ошибок `:360`.
4. `MainViewModel.CommitDraftAsync` — `MainViewModel.cs:1450` — клампы пользовательского ввода (`:1454`), diff относительно committed baseline (`:1455-1457`), мутация хранилища.
5. `MainViewModel.StopForExitAsync` — `MainViewModel.cs:1820` — порядок остановки: пампы→cancellation→settingsGate→`StopForShutdownAsync`→Telegram (`:1823-1835`).
6. `RuntimeCoordinator.ReconcileAsync`/`ReconciliationLoopCoreAsync` (+`RequestReconcile`/`TriggerRetry`) — `RuntimeCoordinator.cs:204`/`:422`/`:153`/`:177` — ядро согласования desired↔observed; на корректности держится вся рантайм-модель.
7. `RuntimeCoordinator.StopForShutdownAsync`/`StopLeftoverRuntimeAsync` — `RuntimeCoordinator.cs:1516`/`:1535` — освобождение дочерних процессов и портов при выходе.
8. `RouterService.ApplyAsync` — `RouterService.cs:389` — применение сгенерированного конфига к живому ядру; горячий путь перезапуска.
9. `RouterService.EnsureRunningAsync` — `RouterService.cs:284`/`:287` — сходимость запуска ядра (sing-box+xray+tor).
10. `RouterService.SetVpnAsync` — `RouterService.cs:364` — переключение VPN с причиной и физическим снимком.
11. `SingBoxConfig.Build` — `SingBoxConfig.cs:17` — генерация конфига из недоверенных настроек/профилей; решения маршрутизации (`:83-128`, inbounds `:228-255`).
12. `ProfileImporter.ParseLink`/`Parse` — `ProfileImporter.cs:105`/`:26` — разбор недоверенной ссылки: 9 протоколов (`:90`), base64url-декод (`:91`).
13. `SubscriptionClient` — политика fetch `SubscriptionClient.cs:90-212` — лимиты размера/таймаута/редиректов на недоверенный HTTP.
14. `SubscriptionMerge.Apply`/`Prepare` — `SubscriptionMerge.cs:159`/`:156` — мутация настроек из документа подписки с сохранением ID/исключений.
15. `MainViewModel.RefreshSubscriptionAsync` — `MainViewModel.cs:1519` — путь «недоверенная подписка → общее состояние» с approval security-изменений.
16. `MainViewModel.UserRequested{Vpn,Tun,Zapret,OpenVpn,Tor}Change` — `MainViewModel.cs:90`/`:101`/`:110`/`:116`/`:123` — вход намерения пользователя в pending-пайплайн.
17. `OpenVpnService.StartCoreAsync` — `OpenVpnService.cs:154` — trust-lease до native load (`:159`), offline-preflight (`:166-171`).
18. `OpenVpnPushParser` — `OpenVpnPushParser.cs:15-19` — строгий разбор недоверенного PUSH из stdout процесса.
19. `OpenVpnBundle.Read` — `OpenVpnBundle.cs:16` — разбор .ovpn с whitelist файловых опций (`:9`).
20. `ProcessHost.Start`/`StopAsync` — `ProcessHost.cs:80`/`:165` — единственная воронка запуска всех бинарников (job object), Redact логов (`:239`).
21. `ModuleIntegrity.AcquireForExecutable`/`Acquire`/`CheckPath` — `ModuleIntegrity.cs:33`/`:46`/`:27` — trust-lease и path-границы; пины openvpn/sing-box/xray/tor (`:17`).
22. `WindowsExecutableTrust` — `WindowsExecutableTrust.cs:20` — enforcement allowlist powershell/msiexec/schtasks.
23. `LocalListener.Owner` — `LocalListener.cs:161` — проверка владельца порта через GetExtendedTcpTable; используется ~15 местами как барьер от чужого процесса.
24. `TorControlClient.ConnectAsync` — `TorControlClient.cs:20-23` — ControlPort принадлежит ожидаемому PID + SAFECOOKIE.
25. Запуск tor — `TorService.cs:372` — запуск с проверенными файлами; образ процесса через ntdll (`:906`).
26. `ZapretService.ApplyAsync`/`StartInternal` — `ZapretService.cs:327`/`:336` — intent-revision+gate против гонок запуска; запись owner.json (`:121-130`).
27. `TelegramService.StartAsync` — `TelegramService.cs:29` — запуск python-runner; занятость порта (`:36`), секреты (`:80`).
28. `NetworkOwner` — `NetworkOwner.cs:12-14` (+ `App.xaml.cs:54-61`) — единственный экземпляр и SHOW/EXIT IPC между сессиями.
29. `UpdateChannel` (pipe-auth + `ReceiveAndApplyAsync`) — `UpdateChannel.cs:12-15` — аутентификация процесса-хелпера апдейтера.
30. `DurableUpdate`-журнал — `UpdateJournal.cs:32-133` — crash-recovery обновления приложения; `Recover` при старте (`App.xaml.cs:82`).
31. `PortableUpdate.SafePath`/`Owns`/`RequireSuccessfulShutdown` — `PortableUpdate.cs:17`/`:26`/`:137` — path-traversal-граница и проверка корректного выхода хелпера.
32. `ModuleUpdater.InstallAsync`/`InstallPreparedAsync` (+`VerifyComponentAuthorization`) — `ModuleUpdater.Progress.cs:10`/`:25`; `SignedComponentUpdates.cs:17-20` — установка подписанных компонентов.
33. `ComponentTrust.Verify` — `ComponentManifest.cs:20-23` — Ed25519-подпись манифеста с жёсткими лимитами.
34. `ComponentInstallJournal.Capture`/`PathFor` — `ComponentInstallJournal.cs:13-18` — журнал откатываемости; пути только из фиксированных ключей (`:12-16`).
35. `RuntimeTrustReceipt.RequireAdministratorControl` — `RuntimeTrustReceipt.cs:16-22` — ACL-проверка до чтения receipt'а (иначе поздно).
36. `WinDivertDriverCleanup.TryCleanup` — `WinDivertDriverCleanup.cs:78` (+ хэши `:23-27`) — жизненный цикл драйвера/службы; вызывается и при OnExit (`App.xaml.cs:300`).
37. `PhysicalNetworkMonitor`/`PhysicalNetwork.Capture` — `PhysicalNetworkMonitor.cs:27-34`; `PhysicalNetwork.cs:19-22` — детект физической сети (включая VM-реестр), сигнал на Resume (`App.xaml.cs:285-286`).
38. `NetworkRecovery` — `NetworkRecovery.cs:245-371` (GetBestInterface `:276`) — восстановление после смены сети.
39. `VpnHealthMonitorService` — `VpnHealthMonitorService.cs:16-29` — цикл health-проб и failover; concurrency-состояние (`lifecycleGate`, `isProbing`).
40. `SubscriptionScheduler.TickAsync`/`BackoffMinutes` — `SubscriptionScheduler.cs:28`/`:19` — backoff и окно обновления подписок (`:37-45`).

**Значимые, но ниже порога 40** (для фазы охоты, с якорями): `RuleValidation.Validate` (`RuleValidation.cs:28`), `SettingsValidation.Validate/RepairSelections` (`SettingsValidation.cs:6`/`:43`), `ProfileSecurity.Warning/CertificateValidationDisabled` (`ProfileSecurity.cs:46`/`:8`), `AutostartService` (`AutostartService.cs:87-96`, `:304`), `SystemTrafficProbeWorker.IsValidInvocation` (`SystemTrafficProbeWorker.cs:12-13`), `ApplicationUpdateResumeStore.IsValidToken` (`ApplicationUpdateResumeStore.cs:24`), `CorporateDnsGuard` (`CorporateDnsGuard.cs:11-25`), `GeodataCache.Get` (`GeodataCache.cs:10-21`), `StagedExecutableTrustPolicy.Capture` (`StagedExecutableTrustPolicy.cs:31`), `PublisherTrust` (`PublisherTrust.cs:14`), `TcpListenerRecovery.AcceptAsync` (`TcpListenerRecovery.cs:7-24`), `PackageStagingValidator` (`PackageStagingValidator.cs:64-65`), `AutomaticApplicationUpdate.TickAsync` (`AutomaticApplicationUpdate.cs:27`), `MainViewModel.LaunchApplicationUpdateAsync` (`MainViewModel.cs:1190-1195`), `FrontProxyProbe` (`FrontProxyProbe.cs:11-22`).

---

## Open Questions

- **Неясно, чем обеспечен `--update-resume-job=`**: константа есть (`ApplicationUpdateResumeStore.cs:12`), потребление в `App.xaml.cs:96-106` проверяет только `TokenArgument`; нужен осмотр `ConsumeArguments` (`ApplicationUpdateResumeStore.cs:25+`).
- **Неясно, кто обеспечивает согласованность `settings.dpapi` ↔ `desired-state.json` ↔ `ui-state.json` при падении между записями**: `SaveAsync` (`SettingsStore.cs:180`) и `FlushDesiredState` (`MainViewModel.cs:1829`) вызываются раздельно; общей транзакции между тремя файлами ничего не найдено — проверять в `SettingsStore`/`CommitDraftAsync`.
- **Неясно поведение при гонке двух инстансов в разных сессиях**: `NetworkOwner` даёт pipe-SHOW (`App.xaml.cs:56-60`), но что происходит с `metadata/update.lock` и `owner.json` zapret в этот момент — нужно осмотреть `NetworkOwner.ShowExistingAsync` и `ZapretService.IsOwner` (`ZapretService.cs:110`).
- **Неясно, как обеспечивается, что port-ownership не отстает от смены владельца** между `LocalListener.Owner` и последующим `process.Start` (TOCTOU) — проверять в `RouterService.cs:798-826` и `TorService.cs:284`.
- **Неясна роль `CommunityToolkit.Mvvm`** (`NetCat.UI.csproj:1`): ICommand/RelayCommand не найдено; возможно, зависимость неиспользуется — проверять по `using CommunityToolkit` (grep не выполнялся по всему дереву).
- **Неясно покрытие тестами** новых trust-классов (`UserApprovedCoreTrust`, `ReviewedRuntimeTrust`, `StagedExecutableTrustPolicy`): содержимое 207 тест-файлов не читалось — нужно проверить `tests/NetCat.Tests` на наличие соответствующих фикстур.
- **Неясно,保证 ли `RequireAdministratorControl` для всех receipt'ов** (UserApproved/Upstream/RuntimeTrust): проверять вызовы в `ModuleIntegrity.Acquire` (`ModuleIntegrity.cs:46`).

---

## Назначено, но не прочитано

- **tests/NetCat.Tests**: 206 из 207 файлов (прочитан только `TestIsolation.cs`).
- **probe-проекты**: все 7 `Program.cs` (ZapretParity, VmAcceptance, RecoveryProbe, LifetimeProbe, TrustProbe, RealAppAcceptance, ComponentAcceptance) — не читались; `PrivateAcceptanceTargets.Tests.ps1` — прочитаны строки 1-40 из ~.
- **Крупные файлы — только фрагменты/сигнатуры**: `MainViewModel.cs` (~2036 строк; прочитано ~1-359, 776-925, 1000-1139, 1176-1250, 1444-1503, 1820-1879), `RuntimeCoordinator.cs` (~1610; сигнатуры + фрагменты), `ModuleUpdater.cs` (~1346; фрагменты 255-334 + сигнатуры), `MainWindow.xaml.cs` (1265; L1-120, 1075-1144 + сигнатуры хендлеров), `RouterService.cs` (~1015; L1-55 + сигнатуры), `TorService.cs` (~954; только сигнатуры/2 места), `OpenVpnService.cs` (602; L154-273 + сигнатуры).
- **NetCat.Network — не читались или частично**: FrontProxyRuntime, GuardedDirectGateway, ManagedTorGateway, SocketOwnerInventory, RouteTable, DefaultRoutes, SystemTunnelHealth, OpenVpnDestinationGateway/Dns, NetworkResourcePressure, PortStartup, SocketStartup, TorBridgeDiscovery, TorConnectionDiagnostics, ZapretProbes, FrontProxyProbe (L1-50), SystemTrafficProbe (фрагмент), CorporateDnsGuard (L1-50), OpenVpnRouteJournal (L1-70), VpnHealthMonitorService (L1-100), TrafficMonitorService, PhysicalNetwork, SystemTrafficProbe (L1-70).
- **NetCat.Engine — только сигнатуры/фрагменты**: SingBoxConfig, OpenVpnBundle, SubscriptionDocument, SubscriptionMerge, ProfileImporter, ComponentManifest (L1-67), GeodataCache (L1-31), PackageStagingValidator, WindowsExecutableTrust, ProcessIdentity; embedded-JSON (TrustedModules/TrustedRuntimes/TrustedTor/ReviewedPackageHistory/PackageComponentAllowlist) не читались.
- **NetCat.Updater — сигнатуры/фрагменты**: PortableUpdate, ModuleUpdater.Progress, SignedComponentUpdates (L1-60), ComponentInstallJournal (L1-60); ReleaseTrust/UpdatePeer/RecoveryChannel прочитаны ранее (см. summary).
- **NetCat.UI — не читались**: WindowManager, WindowPresentationSession, Theme, ExplorerDesktopShell (только grep), ProcessPickerWindow, HeaderSmoke, TrayIntegration, DesktopIdentity, JournalActionFeedback, RuleEditor, EditorDialog, FrontProxyEditor, ColorPickerWindow, SmoothScroll, UiResponsivenessMonitor, SelectedUpdateInstaller, smoke-классы (TransactionSmoke, StateSmoke, ScrollSmoke, LiveRulesSmoke), RussianLabelConverter, GlobalUsings, AssemblyInfo; `MainWindow.xaml` — только grep по Click.
- **NetCat.Core — частично**: Models.cs (L1-230 из полного), Repositories, SettingsTransaction, BufferedLog, ColorMath, BuildIdentity, InterfaceScalePreference, NetCatResourceManager (L1-60), ApplicationUpdateResumeStore (L1-80), AutostartService (L1-130).
- **По правилу не читались**: `configs.txt`, `gateway.json`, `*.ovpn`, `NetCat-Key-Backup/`, `.env`, `artifacts/`; `docs/`, `scripts/`, `bin/` — только листинги каталогов.