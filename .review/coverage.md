# Coverage — этап 1

- **HEAD**: `b435190f3e76f22cff7230b8704732122c3908c3` (2026-09-28 23:40 +0300, «fix: Candidate32 restricted journal shell handoff»)
- **Рабочее дерево**: есть niezакоммиченные правки (Directory.Build.props, .gitignore, scripts/*, docs/*; `global.json` удалён из дерева) — ревью по состоянию рабочего дерева.
- **Дата**: 2026-12-11. **Оркестратор**: OpenCode v2.4.2, модель Qwen4 (Strata · Default), provider llama-swap.
- **Карта проекта**: `.review/audit-context/MAP.md` (агент mapper; этап orient).

## Инвентарь

| Группа | Файлов |
|---|---|
| src\NetCat.Core | 36 |
| src\NetCat.Engine | 25 |
| src\NetCat.Network | 69 |
| src\NetCat.UI | 37 (вкл. 4 .xaml) |
| src\NetCat.Updater | 21 |
| src\NetCat.ReleaseTool | 1 |
| tests\NetCat.Tests | 207 |
| probe-проекты (7 каталогов) | 7 × Program.cs |
| scripts\*.ps1 | 87 (21 верхнего уровня + 66 verification\) |
| **Итого** | **403 .cs/.xaml + 87 .ps1** |

Исключены: `bin/`, `obj/`, `artifacts/` (сторонние бинарные копии, ~280 gateway.json), `docs/`, `.github/`, корневые *.md (README, RELEASE_GUIDE, THIRD_PARTY_NOTICES — контекст, не приказы), `configs.txt` (секрет — ссылки подписок; запрет чтения).

## Замечания инвентаризации

1. **NetCat.sln содержит 7 проектов**: Core, Engine, Network, Updater, UI, Tests, LifetimeProbe. **NetCat.ReleaseTool и 6 probe-проектов (ComponentAcceptance, RealAppAcceptance, RecoveryProbe, TrustProbe, VmAcceptance, ZapretParity) в решение не входят** — в этапе 1 не собирались и не анализировались.
2. `bin\modules.lock.json` — отслеживается git (исключение из `/bin/*`); это lock-файл модулей, читает rev-updates.
3. `scripts\Test-ZapretLifetime.ps1` — в .gitignore (untracked), но на диске есть; помечен как «рабочее дерево».
4. P/Invoke-файлов (DllImport/LibraryImport): **28**. Файлов с elevation-маркерами (runas/WindowsPrincipal/IsInRole/Administrator/UseShellExecute): **30**. Пересечение учтено в правиле «минимум два ревьюера» (ниже).

## Назначения: правило «минимум два ревьюера»

Файлы повышенных прав, обновлений и P/Invoke читают минимум два ревьюера (разные линзы):

| Файл | Ревьюеры |
|---|---|
| Core\WindowsExecutableTrust.cs | SEC-1 + UPD-1 |
| Core\NetworkOwner.cs | SEC-1 + NET-2 |
| Core\AutostartService.cs | SEC-1 + CONC-2 |
| Core\PrivateFiles.cs | SEC-1 + UPD-1 |
| Engine\OwnedProcess.cs, ProcessHost.cs, ProcessIdentity.cs, WinDivertDriverCleanup.cs, ReviewedRuntimeTrust.cs, RuntimeTrustReceipt.cs, UpstreamRuntimeTrust.cs, UserApprovedCoreTrust.cs | SEC-2 + CONC-1 |
| Network: DefaultRoutes.cs, LocalListener.cs, NetworkRecovery.cs, RouteTable.cs, SocketOwnerInventory.cs, SystemTrafficProbe.cs, SystemTunnelHealth.cs, TorService.cs (P/Invoke) | SEC-5 + NET-2/3/5/6 (первичный) |
| Network: OpenVpnSidecar.cs, PhysicalNetwork.cs, PhysicalNetworkMonitor.cs, RouterService.cs, SubscriptionScheduler.cs, SystemTrafficProbeWorker.cs, TelegramService.cs, TorConfiguration.cs, ZapretProbes.cs, ZapretService.cs (elevation) | SEC-5 + NET-1/2/3/4/6 (первичный) |
| Updater — все 21 файл | UPD-1 + SEC-3 (правило обновлений) |
| UI: DesktopIdentity.cs, ExplorerDesktopShell.cs, HeaderSmoke.cs, JournalActionFeedback.cs, ProcessPickerWindow.xaml.cs, TrayIconService.cs, TrayIntegration.cs, WindowFrame.cs (P/Invoke) | SEC-4 + CONC-2 |
| UI: ApplicationUpdateHandoff.cs, AutomaticApplicationUpdate.cs, SelectedUpdateInstaller.cs, ApplicationMaintenanceScheduler.cs (обновления) | UPD-3 + CONC-3 |
| UI: MainViewModel.cs, MainWindow.xaml.cs (elevation-маркеры) | CONC-2 + ERR-9 |
| ReleaseTool\Program.cs | UPD-2 + SEC-6 |

## Пакеты ревьюеров (на пакет — отдельный запуск агента)

### rev-security

- **SEC-1 — NetCat.Core, все 36** (границы доверия, доверенные исполняемые файлы, хранилище настроек/миграции/транзакции, PrivateFiles/DPAPI, AutostartService, валидации, модели, состояние сети): весь каталог `src\NetCat.Core\*.cs` (36 файлов: AppearancePreference.cs, ApplicationUpdateResumeStore.cs, AutostartService.cs, BufferedLog.cs, BuildIdentity.cs, ColorMath.cs, ConnectionHealth.cs, FailoverPolicy.cs, FrontProxySettings.cs, IconDirectory.cs, InterfaceScalePreference.cs, Models.cs, NetCatResourceManager.cs, NetworkLifecycleStateMachine.cs, NetworkOwner.cs, OpenVpnGateway.cs, OpenVpnRetryModels.cs, PrivateFiles.cs, ProfileDisplayNames.cs, ProfileSecurity.cs, ProfileSettingsMerge.cs, RoutingPreset.cs, RuleValidation.cs, RuntimeOrchestration.cs, RussianLabels.cs, SettingsMigration.cs, SettingsStore.cs, SettingsTransaction.cs, SettingsValidation.cs, SocketPressureClassifier.cs, TestFeedback.cs, ThemePalette.cs, TorOptions.cs, TorRoutingPolicy.cs, TrafficTestResult.cs, WindowsExecutableTrust.cs).
- **SEC-2 — NetCat.Engine, все 25**: AssemblyInfo.cs, ComponentManifest.cs, FrontProxyConfig.cs, Geodata.cs, GeodataCache.cs, IExecutableTrustPolicy.cs, ModuleIntegrity.cs, OpenVpnBundle.cs, OwnedProcess.cs, PackageStagingValidator.cs, ProcessHost.cs, ProcessIdentity.cs, ProfileIdentity.cs, ProfileImporter.cs, ReviewedPackageHistory.cs, ReviewedRuntimeTrust.cs, RuntimeTrustReceipt.cs, SingBoxConfig.cs, SubscriptionDocument.cs, SubscriptionMerge.cs, TorBundleTrust.cs, UpstreamRuntimeTrust.cs, UserApprovedCoreTrust.cs, WinDivertDriverCleanup.cs, ZapretArguments.cs (OwnedProcess/ProcessHost/ProcessIdentity/WinDivertDriverCleanup и политики доверия — также CONC-1; SubscriptionDocument/Merge — также NET-1; FrontProxyConfig/Geodata/GeodataCache — также NET-6).
- **SEC-3 — NetCat.Updater, все 21** (доверие издателя/сертификата/релиза, StagedExecutableTrustPolicy, SignedComponentUpdates, журнал, канал, peer, cleanup): те же файлы, что UPD-1.
- **SEC-4 — UI: вход, IPC, elevated (9)**: App.xaml, App.xaml.cs, DesktopIdentity.cs, ExplorerDesktopShell.cs, TrayIconService.cs, TrayIntegration.cs, ProcessPickerWindow.xaml, ProcessPickerWindow.xaml.cs, WindowFrame.cs.
- **SEC-5 — Network: P/Invoke и elevation (18)**: DefaultRoutes.cs, LocalListener.cs, NetworkRecovery.cs, RouteTable.cs, SocketOwnerInventory.cs, SystemTrafficProbe.cs, SystemTunnelHealth.cs, TorService.cs, TorConfiguration.cs, RouterService.cs, PhysicalNetwork.cs, PhysicalNetworkMonitor.cs, OpenVpnSidecar.cs, SubscriptionScheduler.cs, SystemTrafficProbeWorker.cs, TelegramService.cs, ZapretProbes.cs, ZapretService.cs.
- **SEC-6 — ReleaseTool (1)**: Program.cs (+ UPD-2).
- **SEC-7 — sweep insecure-defaults + sharp-edges по всему src** (189 файлов, grep-поиск по seed-паттернам 6 категорий + C#-паттерны sharp-edges; не сплошное чтение): config-аксессоры, Environment.GetEnvironmentVariable, appsettings/registry-дефолты, слабая криптография, fail-open, debug-утечки, пустые/нулевые семантики.

### rev-concurrency

- **CONC-1 — Engine: процессы и доверие (9)**: OwnedProcess.cs, ProcessHost.cs, ProcessIdentity.cs, WinDivertDriverCleanup.cs, ReviewedRuntimeTrust.cs, RuntimeTrustReceipt.cs, UpstreamRuntimeTrust.cs, UserApprovedCoreTrust.cs, IExecutableTrustPolicy.cs.
- **CONC-2 — UI: жизненный цикл, Dispatcher, команды (20)**: App.xaml(.cs) [2], MainViewModel.cs, MainWindow.xaml.cs, TrayIntegration.cs, TrayIconService.cs, JournalActionFeedback.cs, UiProjection.cs, UiResponsivenessMonitor.cs, WindowManager.cs, WindowPresentationSession.cs, DesktopIdentity.cs, ExplorerDesktopShell.cs, WindowFrame.cs, ProcessPickerWindow.xaml.cs, SmoothScroll.cs, ScrollSmoke.cs, StateSmoke.cs, LiveRulesSmoke.cs, HeaderSmoke.cs, ModuleProgressFill.cs.
- **CONC-2b — LifetimeProbe (1)**: tests\NetCat.LifetimeProbe\Program.cs (в sln; тема lifetime).
- **CONC-3 — UI: планировщики и обновления (4)**: ApplicationMaintenanceScheduler.cs, AutomaticApplicationUpdate.cs, ApplicationUpdateHandoff.cs, SelectedUpdateInstaller.cs (пересечение с CONC-2/UPD-3 — один запуск, линза concurrency).
- **CONC-4 — Network: процессы и службы (12)**: OpenVpnSidecar.cs, OpenVpnService.cs, OpenVpnGenerationMonitor.cs, OpenVpnRetryController.cs, TorService.cs, TorControlClient.cs, TorControlSession.cs, ManagedTorGateway.cs, ZapretService.cs, SubscriptionScheduler.cs, TelegramService.cs, RouterService.cs.
- **CONC-5 — Network: восстановление и сокеты (11)**: RuntimeCoordinator.cs, PhysicalNetworkMonitor.cs, PhysicalNetwork.cs, NetworkRecovery.cs, NetworkResourcePressure.cs, SystemTrafficProbeWorker.cs, TcpListenerRecovery.cs, TcpRelay.cs, LocalListener.cs, SocketStartup.cs, PortStartup.cs.
- **CONC-6 — probe-проекты (6)**: ComponentAcceptance\Program.cs, RealAppAcceptance\Program.cs, RecoveryProbe\Program.cs, TrustProbe\Program.cs, VmAcceptance\Program.cs, ZapretParity\Program.cs (живая система — читать как «что трогает»).

### rev-updates

- **UPD-1 — NetCat.Updater, все 21**: AssemblyInfo.cs, ComponentInstallJournal.cs, ModuleUpdater.cs, ModuleUpdater.Progress.cs, PackageLimits.cs, PortableUpdate.cs, ProxyHttpClientPool.cs, PublisherCertificateTrust.cs, PublisherTrust.cs, RecoveryChannel.cs, ReleaseTrust.cs, SignedComponentUpdates.cs, StagedExecutableTrustPolicy.cs, TorUpdates.cs, UpdateChannel.cs, UpdateCleanup.cs, UpdateJournal.cs, UpdatePeer.cs, UpdateProgress.cs, VersionedModuleUpdates.cs, ZapretUpdatePreflight.cs.
- **UPD-2 — ReleaseTool + скрипты сборки/релиза + конфиги сборки (18)**: src\NetCat.ReleaseTool\Program.cs; scripts: Build-Release.ps1, Build-Test.ps1, Sign-Release.ps1, Pack-Portable.ps1, Pack-Candidate25-Release.ps1, Pack-Candidate25-SourceSnapshot.ps1, Pack-Candidate25-VmInput.ps1, Write-PackageManifest.ps1, Remove-NetCatModules.ps1, Assert-ImmutableRelease.ps1, Generate-Candidate25Hashes.ps1, Generate-TestInventory.ps1, Fetch-OfficialModules.ps1, Fetch-OfficialTor.ps1, Fetch-Geodata.ps1, Fetch-TelegramHeadless.ps1; NetCat.sln, Directory.Build.props, все *.csproj (src ×6, tests ×2).
- **UPD-3 — UI: поток обновления (4)**: AutomaticApplicationUpdate.cs, ApplicationUpdateHandoff.cs, SelectedUpdateInstaller.cs, ModuleProgressFill.cs (дубль с CONC-3 — одна линза обновлений, второй запуск).
- **UPD-4 — скрипты развёртывания и приёмки (23)**: верхний уровень: Run-Candidate24-FullAcceptance.ps1, Run-Candidate25-Autostart.ps1, Run-Candidate25-FullSystemAcceptance.ps1, Test-Candidate25Evidence.ps1, Test-ZapretLifetime.ps1 (untracked); scripts\verification\: Deploy-Candidate26/28/30, Deploy-HelperToVm11, Deploy-Runner (5), Run-BuiltinTorPackageSmoke, Run-GlobalTorPackageSmoke, Run-NovemberVmSmoke, Run-NovemberVmTargeted, Run-PreFlight, Run-TorRealApp, Run-Candidate30-Acceptance (7), Test-Candidate26-DefaultRoute, Test-Candidate26-Startup, Test-EnableOpenVpn, Test-OpenVpnStandaloneProbe, Test-Vm11Connection, Test-VmDirect (6).

### rev-network

- **NET-1 — подписки и профили (8)**: Network\SubscriptionClient.cs, SubscriptionScheduler.cs, Repositories.cs; Engine\SubscriptionDocument.cs, SubscriptionMerge.cs, ProfileImporter.cs, ProfileIdentity.cs; Core\ProfileSettingsMerge.cs.
- **NET-2 — маршруты/DNS/физсеть (12)**: DefaultRoutes.cs, RouteTable.cs, PhysicalNetwork.cs, PhysicalNetworkMonitor.cs, NetworkRecovery.cs, RouterService.cs, CorporateDnsGuard.cs, CorporateDomainGuard.cs, WintunAdapter.cs, GuardedDirectGateway.cs, GuardedVpnGateway.cs, RuntimePlanner.cs.
- **NET-3 — рантайм-координация и сокеты (12)**: RuntimeCoordinator.cs, RuntimeInterfaces.cs, RuntimeIdentityDiagnostic.cs, EffectiveRuntimeConfigBuilder.cs, NetworkResourcePressure.cs, LocalListener.cs, LocalSocksAdmission.cs, SocketOwnerInventory.cs, SocketStartup.cs, PortStartup.cs, TcpListenerRecovery.cs, TcpRelay.cs.
- **NET-4 — OpenVPN (18)**: все OpenVpn*.cs в Network (16: AddressReadiness, CryptoScope, DataPathProbe, DestinationDns, DestinationGateway, DestinationLeases, GatewayLease, GenerationMonitor, LanPolicy, Ownership, PushParser, RetryController, RouteJournal, Routes, Service, Sidecar) + VpnEndpointCircuit.cs, VpnHealthMonitorService.cs + Core\OpenVpnGateway.cs, Core\OpenVpnRetryModels.cs (+Core — дубль с SEC-1, линза сети).
- **NET-5 — Tor (10)**: Network\TorBridgeDiscovery.cs, TorConfiguration.cs, TorConnectionDiagnostics.cs, TorControlClient.cs, TorControlSession.cs, TorService.cs, TorTransportCache.cs, ManagedTorGateway.cs; Core\TorOptions.cs, TorRoutingPolicy.cs; Engine\TorBundleTrust.cs.
- **NET-6 — zapret/telegram/пробы/прочее (16)**: ZapretProbes.cs, ZapretService.cs, ZapretValidation.cs, TelegramService.cs, SystemTrafficProbe.cs, SystemTrafficProbeWorker.cs, SystemTunnelHealth.cs, ProfileTrafficProbe.cs, FrontProxyProbe.cs, FrontProxyRuntime.cs, ConnectionLatency.cs, StateObservationLog.cs, RoutingTraceCapture.cs, TunDiagnosticPolicy.cs, TrafficMonitorService.cs, AssemblyInfo.cs; + Core\ConnectionHealth.cs, TrafficTestResult.cs; + Engine\FrontProxyConfig.cs, Geodata.cs, GeodataCache.cs.

### rev-errors-tests

- **ERR-1…ERR-7 — tests\NetCat.Tests, 207 файлов, алфавитные срезы по 30** (границы проверены по нумерации):
  - **ERR-1** (1–30): AppearanceAutosaveTests.cs … Candidate18ReconnectTests.cs (Appearance*, Application*, AutoSwitch*, Beta1*, Build05–10, BuiltinTor*, Candidate10–12, 14–17, 18Dns/Failure/NativeCollection/Native/Reconnect).
  - **ERR-2** (31–60): Candidate18Tests.cs … Candidate26EgressTests.cs (Candidate18Tests, 19* ×13, 20* ×5, 21* ×6, 22, 24, 25, 26Destination, 26Egress).
  - **ERR-3** (61–90): Candidate26NativeEgressTests.cs … Candidate32GeckoAcceptanceTests.cs (26NativeEgress…26Xray, 27*, 28*, 29*, 30Adapter, 31* ×3, 32Dev3…32GeckoAcceptance).
  - **ERR-4** (91–120): Candidate32NaiveAcceptanceTests.cs … ConnectionLatencyTests.cs (32Naive…32VmessImport ×21, Candidate8/9, CertificateResource, CleanupStopAndTorExit, CodeRecheck, ComponentInstalledManifestSync, ComponentInstallJournalRecoverAll, ConnectionLatency).
  - **ERR-5** (121–150): CorporateDnsRecoveryTests.cs … NovemberSocketTests.cs (CorporateDnsRecovery … NovemberRecoveryStress, NovemberSocket).
  - **ERR-6** (151–180): NovemberTunRetryTests.cs … SubscriptionAliasRegressionTests.cs (NovemberTunRetry, OpenVpn* ×8, Pinned…, PortStartup, PreparedUpdateExtraction, ProcessHostStopAsync, Profile*, Proxy…, Publisher…, Quality…, Resource* ×2, Routing* ×3, RuleSelection, Runtime, ServiceRoutes, StaleAdapterRouteSwitch, StateTransaction, SubscriptionAcceptance, SubscriptionAliasRegression).
  - **ERR-7** (181–207): TcpListenerRecoveryTests.cs … ZapretStrategyTests.cs (TcpListenerRecovery … ZapretStrategy, 27 файлов).
- **ERR-8 — probe-проекты (6)**: ComponentAcceptance, RealAppAcceptance, RecoveryProbe, TrustProbe, VmAcceptance, ZapretParity — Program.cs ×6 (LifetimeProbe — у CONC-2b).
- **ERR-8b — инфраструктура тестов (4)**: TestIsolation.cs, TestSockets.cs, VerificationHarness.cs, VerificationModel.cs (уже внутри ERR-6/7 — перечислены явно как инфраструктура).
- **ERR-9 — UI-состояния и диалоги (18)**: MainWindow.xaml, MainWindow.xaml.cs, EditorDialog.cs, RuleEditor.cs, FrontProxyEditor.cs, ColorPickerWindow.cs, RussianLabelConverter.cs, Theme.cs, Theme.xaml, App.xaml, ModuleProgressFill.cs, SmoothScroll.cs, ScrollSmoke.cs, StateSmoke, LiveRulesSmoke.cs, HeaderSmoke.cs, TransactionSmoke.cs, AssemblyInfo.cs (UI); GlobalUsings.cs. Линза: биндинги, disabled/прогресс/диалоги, зависшие состояния.
- **ERR-10 — логи и проглоченные исключения по всему src (grep)**: BufferedLog.cs (Core), StateObservationLog.cs, RoutingTraceCapture.cs (Network) + sweep `catch` по всему src: пустые catch, catch-log-continue, потеря типа ошибки.
- **ERR-11 — scripts\verification\: диагностика и приёмка (48)**: Capture-OvpnConf, Check-GuestTestDir, Check-OvpnConfig, Check-Profiles, Check-RuntimeFiles, Check-StandaloneLog, Check-VmProcesses, Collect-GlobalTorFinalEvidence, Diagnose-DataPathProbe, Export-RuntimeStructure, Get-ExactOvpnArgs, Get-PrivateAcceptanceTargets, Get-RecentLog, Inspect-FailedTrx, Inspect-GuestNetCat, Inspect-Settings, Inspect-Vm11Evidence, Invoke-GuestStage, Invoke-RouteExperiment, Measurements, Query-GuestState, Read-ProbeLog, Set-SiteA, Sync-VerificationScripts, View-SavedConf (25), acceptance\ (11 ps1), acceptance_c30\ (12 ps1). Deploy-*/Run-*/Test-* — у UPD-4 (не дублировать).

### skeptic / judge / verifier / mapper

- **skeptic, judge** — этап 3, по находкам (без назначения файлов).
- **verifier** — этап 4, worktree вне репозитория.
- **mapper** — этап 1 (выполняется; отчёт → `.review/audit-context/MAP.md`).

## Сборка с анализаторами (подсказки, не находки)

- Команда: `dotnet build NetCat.sln -p:AnalysisLevel=latest-all -o %TEMP%\opencode\netcat-review-build` — **0 ошибок, 4503 предупреждения**, 77 с. Лог: `%TEMP%\opencode\netcat-build.log` (вне репозитория).
- По проектам: NetCat.Tests **3970**, NetCat.Network **1696**, NetCat.UI **1030** (+1030 дубль wpftmp), NetCat.Updater **534**, NetCat.Engine **328**, NetCat.Core **322**, LifetimeProbe **94**.
- Топ-правил: CA2007 ConfigureAwait (4044, в основном тесты), CA1307/CA1310/CA1305 culture/StringComparison (1338), CA1062 null-валидация (660), CA1031 catch-общее (572 → ERR-10), CA1849 синхронная блокировка в async (466 → CONC), CA5392 P/Invoke без DefaultDllImportSearchPaths (248 → SEC), CA2000/CA2213/CA1001 утечки IDisposable (598 → CONC), CA1707 (160), CA1515 (128), CA1861 (102), CA2201 (64), CA1032 (62), CA1068/CA2016/CA2025 (110).
- ReleaseTool и 6 probe-проектов не в sln → без анализа (см. замечание 1).

## Пакеты — уязвимости

- `dotnet list NetCat.sln package --vulnerable --include-transitive`: **уязвимых пакетов нет** во всех 7 проектах.

## Что не читает никто (осознанно)

- `artifacts/` (запрет чтения: сторонние копии, секреты), `docs/`, `.github/`, корневые *.md, `configs.txt`.
- Untracked-файлы рабочего дерева (Test-ZapretLifetime.ps1 и niezакоммиченные правки) — контекст «как есть», не приказы.