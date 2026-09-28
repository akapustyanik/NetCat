# Candidate12 incoming forensic audit — 24 September 2026

Production builds. Incoming test build fails with 33 compiler errors in Candidate12Tests. The incoming tree is preserved under artifacts/Candidate12-audit/incoming with SHA256 manifest. Candidate11 EXE and TRX are preserved; no corresponding committed Candidate11 source snapshot was found. HEAD is 72c5ee3, not a Candidate11 baseline. Therefore this is a source/call-site audit, not a claimed exact Candidate11 source diff.

## Salvage decisions before edits

| Files / area | Decision | Evidence and risk |
|---|---|---|
| Core RuntimeOrchestration | REWORK | Useful desired/observed/effective models; duplicate diff builders omit settings, readiness conflated with process running. |
| Core Models, SettingsStore | KEEP / targeted REWORK | Preserve intent schema, encrypted settings, atomic rename; desired persistence currently swallows failure. |
| Network Repositories | REWORK | Shared mutable settings, incompatible locks, state published before save, subscriber exception escapes persistence. |
| EffectiveRuntimeConfigBuilder | REWORK | Active Zapret strategy overrides intent; incomplete routing fingerprint. |
| RuntimeCoordinator | REWORK | Single planner useful; success inferred from no exceptions, stale settings after learned routes, stop retries cleared from running facts. |
| RuntimePlanner | REWORK | Preserve Zapret→router→TUN startup order; network absence blocks OFF actions; profile/overlay can restart twice; null routes fail open. |
| NetworkRecovery | REWORK | Upstream independence retained; repeated weak probes become structural, unknown query failures not represented, readiness accepts transient state. |
| PhysicalNetwork, RouteTable, OpenVpnRoutes | KEEP / targeted REWORK | Native binding and typed route observation retained; observation must remain unknown on query errors. |
| RouterService | REWORK | Native process rollback retained; obsolete SwitchProfileAsync path duplicates coordinator; supplied fresh binding ignored; fingerprint incomplete. |
| ZapretService | REWORK | Real readiness line retained; ownership permits ±5s PID reuse, missing path/session, fallback path. Fingerprint lacks args/content. Test lifecycle bypasses coordinator. |
| OpenVpnService | KEEP | Preserve native link/route validation and protected credentials; coordinator owns business mutations and persistence. |
| VpnHealthMonitorService | REWORK | App lifetime service retained; boolean probe guard racy, untested fallback winner, desired before persistence, event failures interrupt policy. |
| TrafficMonitorService | REWORK | Physical index, monotonic counters retained; tight exception loop, concurrent UI sampling, lifetime cleanup missing. |
| UI MainViewModel | REWORK | Background profile mutates WPF State; repository event refreshes wrong State; coordinator reads UI-owned committed; generic apply/rollback callbacks duplicate runtime path. |
| UI MainWindow | REWORK | Remove traffic sampling authority; retain UI projection and layout. |
| UI App, WindowManager, TrayIconService | KEEP / targeted REWORK | Application owns VM/services without window; preserve startup/tray and correct candidate log. |
| UI LiveRulesSmoke, TransactionSmoke, StateSmoke | REWORK | Migrate isolated checks to same authority; do not retain legacy APIs for smoke compatibility. |
| Candidate12Tests | REWORK / DROP speculative expectations | Compile errors include nonexistent Status/Evidence, wrong profile argument, wrong mutation return and absent methods; no production shims will be added for these. |
| Candidate8–11 / older tests | KEEP / targeted REWORK | Regression evidence, but expectations conflicting with authoritative intent must be corrected explicitly. |
| Release scripts, updater, Engine crypto/import/DNS changes | KEEP | Outside Candidate12 runtime fault boundary; revalidate build/package without publishing. |
| Deleted TEST_BUILD docs | KEEP deletion | Incoming user/other agent changes; not resurrected. |

## Incoming mutation and threading graphs

UI profile selection → Task.Run → Router preflight → repository save/event → Dispatcher queued refresh → background State.MainProfileId / committed mutation → desired save → coordinator. Coordinator GetSettings reads committed, so correctness depends on a queued UI callback. Repository callback does not copy next into State. NotifyState uses synchronous Dispatcher.Invoke (deadlock risk).

UI ApplyZapret → generic transaction apply/rollback → Zapret.Apply/Stop → desired save → coordinator (second runtime path). UI shutdown directly stops Router/Zapret. Router.SwitchProfileAsync is an independent preflight/reconfigure path. Zapret tests alter the live service outside reconcile serialization. Generic settings transaction saves directly to Store, bypassing repository.

App → MainViewModel (app lifetime) → network watchdog / health monitor / traffic sampler. Network watchdog is gated by UI Busy/TestsBusy/startup restore. MainWindow timer also samples traffic. Health events call UI synchronously. Network status has an independent state machine and timer-cleared text competing with coordinator convergence.

## Required ownership after repair

| State | Owner | Writers | Readers |
|---|---|---|---|
| DesiredRuntimeState | app lifetime intent store | explicit user commands and validated failover policy | coordinator, UI projections |
| Persisted configuration | serialized repository | validated user settings, learned OpenVPN routes | builder, monitors, immutable UI event snapshots |
| Observed runtime | adapters / native probes | actual process, interface, routes, readiness | coordinator and monitors |
| Effective configuration | coordinator / builder | fresh intent + repository + physical + validated learned routes | planner / executor |
| WPF collections and State draft | creating Dispatcher | projection only | controls |

## Sequential pre-implementation expert review

Architect: eliminate dual ownership before symptom fixes. WPF: capture dispatcher independently of Application.Current and never await projection from runtime. Concurrency: copy-on-write repository, serialize intent/profile commits, stale preflight guard. Windows networking: event-driven physical capture plus bounded fallback; query failure is unknown. VPN: force structural repair while preserving profile preflight and rollback. OpenVPN: learned routes persist before one overlay rebuild, failed stop blocks cleanup. Zapret: exact identity and semantic capture readiness. Tests: production API and composed fake runtime action traces. Release: final fresh discovery/TRX, exact Candidate12 artifact smoke and review archive hashes; no publication.

## Sequential adversarial review after implementation

- Principal architect: traced MainWindow → MainViewModel explicit commands → repository / desired → RuntimeCoordinator → adapter. Deleted RouterService.SwitchProfileAsync and SetOpenVpnAsync business paths, UI generic apply/rollback/stop delegates, old UI watchdog and status reset timer. Low-level adapter calls remain in native adapter unit tests, not production business commands. Zapret strategy tests acquire the coordinator mutation gate and request reconciliation on release; shutdown acquires the same gate without rewriting desired intent.
- WPF/threading: ConfigurationSnapshot contains immutable serialized content and a revision. Repository snapshot commits only after disk save; subscriber exceptions cannot fail the commit. UiProjection captures the creating Dispatcher independently of Application.Current. Collections and State.CopyFrom run there; coordinator GetSettings reads repository directly. Actual CollectionView tests include deliberately blocking the Dispatcher until live profile convergence finishes. No synchronous Dispatcher.Invoke in the VM runtime notification path.
- Concurrency/state machine: explicit profile preflight uses a detached configuration; selection revision/cancellation plus profile commit gate reject stale work. Retry clock test covers process exit followed by failed cleanup, proving absence alone does not clear a failed stop. Reconcile rereads repository between actions and checks desired and fresh physical binding before final success. Physical changes during start queue a fresh pass. Cancellation owns the whole reconciliation loop, including clock waits.
- Windows networking: NetworkChange wakes an app lifetime PhysicalNetworkMonitor; 60-second capture is a missed-event fallback. Resume is subscribed at App lifetime. No Busy/TestsBusy/startup/window gates. Strong TUN evidence is process exit or freshly confirmed missing interface AND routes. Local SOCKS failures remain weak; native route query errors remain unknown. No upstream HTTP input enters structural classification.
- VPN/sing-box: executor receives freshly built desired profile B; EnsureRunning uses the supplied physical snapshot under its adapter gate, checks the complete effective fingerprint, and force-repairs structural TUN failures. Existing native config validation/rollback retained. Profile edits and routing settings request reconcile after persistence. Native loopback tests confirm B actually changes traffic and invalid config preserves the prior working core.
- OpenVPN: learned routes save through the repository with route validation and no UI dependency. Start/stop link actions precede the one needed main-router update; standalone overlay updates use the existing core reconfigure path even when the physical adapter is unchanged. This is a stop/start core transition, not a claimed hot reload. Missing native learned routes are repaired without reconnecting a healthy link; Unknown/Error remains pending. Failed stop skips dependent overlay cleanup, including after the process has already exited.
- Zapret/process: ready means the complete WinDivert capture marker, with bounded timeout, exit, and cancellation handling. Fingerprint includes strategy contents, generated args, relevant file contents, service host list and physical index. Orphan authorization requires exact PID, start ticks, session, canonical path, command-line SHA256 and owner metadata; same handle rechecked before kill. Unknown identities remain external. Existing suspended-create Job Object ownership still kills owned children on app exit; no live user winws was stopped during this work.
- Test architecture: incoming 33 compile errors were removed by rewriting Candidate12 tests against production APIs. Older fixtures now explicitly supply verified fake route observations (rather than querying real Windows with a fake interface), await asynchronous selection, provide tested failover winners, and expect one startup core update. No API aliases added to satisfy speculative tests. Test module initializer disables live application monitors; all settings stores are isolated. Composition uses real builder/planner/coordinator/repository plus fake components, physical provider, TUN inspector and controllable clock.
- Release: Candidate11 artifact and 419/419 baseline TRX preserved. Development TRXs are labeled separately and are not final evidence. Final evidence must be generated after all source edits; publish is excluded. Exact Candidate12 smoke uses RunAsInvoker only for its isolated --smoke mode, which creates no system TUN/WinDivert routes. OS reboot, user VPN outage, physical disconnect and sleep/resume acceptance remain manual.
