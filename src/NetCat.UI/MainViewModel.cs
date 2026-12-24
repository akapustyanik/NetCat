using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.Updater;

namespace NetCat.UI;
public sealed class MainViewModel : ObservableObject, IDisposable, IDesiredRuntimeStateProvider
{
    private long propertyEvents;
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs args)
    {Interlocked.Increment(ref propertyEvents);base.OnPropertyChanged(args);}
    internal string UiProjectionMetrics=>$"posted={Interlocked.Read(ref projection.Posted)} executed={Interlocked.Read(ref projection.Executed)} coalesced={Interlocked.Read(ref projection.Coalesced)} propertyEvents={Interlocked.Read(ref propertyEvents)} maxQueueMs={projection.MaximumQueueMilliseconds:0.0}";
    public AppSettings State { get; }
    public SettingsStore Store { get; }
    public RouterService Router { get; }
    public ZapretService Zapret { get; }
    public TelegramService Telegram { get; }
    public ModuleUpdater Updater { get; }
    public string Bin { get; }
    public ObservableCollection<Profile> Profiles { get; } = [];
    public ObservableCollection<Profile> VpnProfiles { get; } = [];
    public ObservableCollection<Profile> OpenVpnProfiles { get; } = [];
    public ObservableCollection<RoutingRule> Rules { get; } = [];
    public ObservableCollection<StrategyResult> Strategies { get; } = [];
    public BatchedLog Logs { get; } = new();
    private readonly BufferedLog logQueue = new();
    private readonly CancellationTokenSource maintenanceLifetime = new();
    private readonly SystemTunnelHealth systemTunnelHealth = new();
    private ConfigurationSnapshot? trafficConfiguration;
    private string trafficPhysicalInterface = "";
    private readonly UiProjection projection;
    private readonly SemaphoreSlim profileCommitGate = new(1, 1);
    private long projectedRevision = -1;
    public PhysicalNetworkMonitor NetworkMonitor { get; }
    private readonly SemanticLogCoalescer coalescer = new();
    private Task logPump = Task.CompletedTask;
    private Task subscriptionPump = Task.CompletedTask;
    private readonly ApplicationMaintenanceScheduler maintenance;
    private readonly AutomaticApplicationUpdate applicationUpdate;
    public event Action<string>? ApplicationUpdatePrepared;
    public bool CanAutomaticallyUpdate => State.AutoUpdateNetCat && !State.PinnedModules.Contains("netcat") &&
        !Busy && !TestsBusy && !CheckingUpdates && !Recovering && !IsStartupRestoring &&
        PendingSelection.IsCompleted && PendingRoutes.IsCompleted && PendingOpenVpnSelection.IsCompleted && PendingTorSelection.IsCompleted && !Router.Reconfiguring &&
        NetCat.Core.WindowsExecutableTrust.IsElevated && PublisherCertificateTrust.IsEnrolled() &&
        PublisherTrust.IsTrusted(Environment.ProcessPath!);
    public void AutomaticUpdateLaunchFailed() => applicationUpdate.LaunchFailed();
    public string PublisherTrustStatus => PublisherCertificateTrust.IsEnrolled()
        ? "Сертификат NetCat добавлен для текущего пользователя Windows."
        : "Сертификат NetCat ещё не добавлен в доверенные.";
    public string PublisherFingerprint => "SHA256: " + PublisherCertificateTrust.Sha256;
    public void RefreshPublisherTrust() => OnPropertyChanged(nameof(PublisherTrustStatus));
    private readonly SemaphoreSlim subscriptionRefreshGate = new(1);
    public string LogMetrics { get; private set; } = "";

    public NetworkLifecycleState NetworkState => RuntimeCoordinator?.CurrentConvergenceState.Phase switch
    {
        ConvergencePhase.WaitingForPhysicalNetwork => NetworkLifecycleState.NetworkUnavailable,
        ConvergencePhase.Reconciling => NetworkLifecycleState.Rebuilding,
        _ => NetworkLifecycleState.Normal
    };
    public bool InNetworkTransition => NetworkState is NetworkLifecycleState.NetworkUnavailable or NetworkLifecycleState.Rebuilding;
    public bool IsNetworkRebuilding => NetworkState == NetworkLifecycleState.Rebuilding;
    public bool IsNetworkUnavailable => NetworkState == NetworkLifecycleState.NetworkUnavailable;

    public DesiredRuntimeState DesiredState { get; private set; } = new();
    private readonly object desiredLock = new();
    private bool isStartupRestoring;
    public bool IsStartupRestoring => isStartupRestoring;
    public bool VpnUpstreamDegraded { get; private set; }

    public DesiredRuntimeState GetCurrentDesiredState()
    {
        lock (desiredLock)
        {
            return DesiredState;
        }
    }

    public bool TunDesired
    {
        get => DesiredState.TunEnabled;
        set => UserRequestedTunChange(value);
    }

    public void UserRequestedVpnChange(bool enabled)
    {
        if(enabled&&DesiredState.TorEnabled&&State.Profiles.FirstOrDefault(p=>p.Id==State.MainProfileId) is {} selected)
        {
            try{FrontProxySettings.Validate(TorRoutingPolicy.VpnProfile(selected,true),State.SocksPort);}
            catch(FormatException error){Status=error.Message;NotifyState();return;}
        }
        UpdateDesiredState(d => d with { MainVpnEnabled = enabled, TunEnabled = State.Tun, SelectedVpnProfileId = State.MainProfileId });
        RuntimeCoordinator?.RequestReconcile(ReconcileReason.UserToggledVpn);
    }

    public void UserRequestedTunChange(bool enabled)
    {
        State.Tun = enabled;
        UpdateDesiredState(d => d with { TunEnabled = enabled });
        RuntimeCoordinator?.RequestReconcile(ReconcileReason.UserToggledTun);
        OnPropertyChanged(nameof(TunDesired));
        OnPropertyChanged(nameof(State));
    }

    public void UserRequestedZapretChange(bool enabled)
    {
        UpdateDesiredState(d => d with { ZapretEnabled = enabled });
        RuntimeCoordinator?.RequestReconcile(ReconcileReason.UserToggledZapret);
    }

    public void UserRequestedOpenVpnChange(bool enabled)
    {
        UpdateDesiredState(d => d with { OpenVpnEnabled = enabled, SelectedOpenVpnProfileId = OpenVpnProfile?.Id ?? State.OpenVpnProfileId });
        if (!enabled) RuntimeCoordinator?.CancelOpenVpnOperation();
        RuntimeCoordinator?.RequestReconcile(ReconcileReason.UserToggledOpenVpn);
    }
    public Task PendingTorSelection {get;private set;}=Task.CompletedTask;
    public void UserRequestedTorChange(bool enabled)
    {
        if(enabled&&DesiredState.MainVpnEnabled&&State.Profiles.FirstOrDefault(p=>p.Id==State.MainProfileId) is {} selected)
        {
            try{FrontProxySettings.Validate(TorRoutingPolicy.VpnProfile(selected,true),State.SocksPort);}
            catch(FormatException error){Status=error.Message;WriteLog("TOR_INTENT rejected=unsupported-profile");NotifyTorState();return;}
        }
        UpdateDesiredState(d=>d with{TorEnabled=enabled});
        // Desired intent is canonical, including while settings are committing.
        // Every writer reads the newest intent instead of persisting a stale click.
        PendingTorSelection=ConfigRepository.UpdateSettingsAsync(next=>{next.Tor.Enabled=GetCurrentDesiredState().TorEnabled;return next;});
        RuntimeCoordinator.RequestReconcile(ReconcileReason.UserToggledTor);
        NotifyState();NotifyTorState();
    }

    public void CancelCurrentOperation()
    {
        if (CanCancelOpenVpn) { UserRequestedOpenVpnChange(false); return; }
        WorkCancellation.Cancel();
        TestsCancellation.Cancel();

    }

    public void UserSelectedVpnProfile(Guid? profileId)
    {
        selectionChange.Cancel();
        selectionChange.Dispose();
        selectionChange = new();
        var ct = selectionChange.Token;
        var revision = Interlocked.Increment(ref selectionRevision);
        pendingMainProfileId = profileId;
        OnPropertyChanged(nameof(MainProfile));
        PendingSelection = Task.Run(async () =>
        {
            try
            {
                var snapshot = ConfigRepository.CurrentSettings;
                var profile = snapshot.Profiles.FirstOrDefault(p => p.Id == profileId && !p.IsOpenVpn)
                    ?? throw new InvalidOperationException("Выберите существующий VPN-профиль.");
                WriteLog($"VPN_PROFILE intent old={GetCurrentDesiredState().SelectedVpnProfileId} new={profileId}");
                // A broken main router/TUN must not make manual recovery depend on
                // a probe through that same broken network. Healthy switches still
                // validate the replacement before disturbing the active connection.
                var recoveringMain = RuntimeCoordinator.CurrentConvergenceState is { Phase: ConvergencePhase.Degraded } convergence &&
                    convergence.PendingComponents.Any(c => c is ComponentId.MainRouter or ComponentId.Tun);
                if (GetCurrentDesiredState().MainVpnEnabled && !recoveringMain)
                {
                    var tested = Router.PreflightOverride is { } test
                        ? await test(profile, snapshot, ct).ConfigureAwait(false)
                        : await Router.TestProfileAsync(profile, snapshot, ct).ConfigureAwait(false);
                    if (!tested.Success) throw new InvalidDataException("Новый профиль не прошёл проверку: " + TestFeedback.Summary(tested));
                    WriteLog($"VPN_PROFILE preflight result=ok target={profile.Id}");
                }
                await profileCommitGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (revision != Interlocked.Read(ref selectionRevision)) return;
                    await ConfigRepository.UpdateSettingsAsync(next =>
                    {
                        var current = next.Profiles.FirstOrDefault(p => p.Id == profileId);
                        if (ProfileConnectionChanged(profile, current)) throw new OperationCanceledException("Профиль изменён во время проверки.");
                        next.MainProfileId = profileId;
                        return next;
                    }, ct).ConfigureAwait(false);
                    // Once persisted, complete the intent commit even if a newer selection cancels preflight.
                    UpdateDesiredState(d => d with { SelectedVpnProfileId = profileId });
                    RuntimeCoordinator.RequestReconcile(ReconcileReason.UserSelectedVpnProfile);
                    await RuntimeCoordinator.ReconcileAsync(ReconcileReason.UserSelectedVpnProfile, maintenanceLifetime.Token).ConfigureAwait(false);
                }
                finally { profileCommitGate.Release(); }
                projection.Post(() => Status = "Профиль выбран");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                WriteLog("VPN_PROFILE failed: " + ex.Message);
                projection.Post(() => { if (revision == selectionRevision) Status = ProcessHost.Redact(ex.Message); });
            }
            finally
            {
                projection.Post(() =>
                {
                    if (revision != selectionRevision) return;
                    pendingMainProfileId = null;
                    OnPropertyChanged(nameof(MainProfile));
                    NotifyState();
                });
            }
        });
    }

    public void UserSelectedOpenVpnProfile(Guid? profileId)
    {
        PendingOpenVpnSelection = SelectOpenVpnAsync(profileId);
    }
    public Task PendingOpenVpnSelection { get; private set; } = Task.CompletedTask;
    private async Task SelectOpenVpnAsync(Guid? profileId)
    {
        try
        {
            await ConfigRepository.UpdateSettingsAsync(next =>
            {
                if (profileId.HasValue && !next.Profiles.Any(p => p.Id == profileId && p.IsOpenVpn))
                    throw new InvalidOperationException("Профиль OpenVPN не найден.");
                next.OpenVpnProfileId = profileId;
                return next;
            }).ConfigureAwait(false);
            UpdateDesiredState(d => d with { SelectedOpenVpnProfileId = profileId });
            RuntimeCoordinator.RequestReconcile(ReconcileReason.UserChangedSettings);
        }
        catch (Exception ex) { WriteLog("OPENVPN_SELECTION error=" + ex.Message); }
    }

    public void SetVpnUpstreamDegraded(bool degraded)
    {
        if (VpnUpstreamDegraded != degraded)
        {
            VpnUpstreamDegraded = degraded;
            NotifyState();
        }
    }

    public void UpdateDesiredState(Func<DesiredRuntimeState, DesiredRuntimeState> update)
    {
        lock (desiredLock)
        {
            var next = update(DesiredState) with { LastUpdatedUtc = DateTimeOffset.UtcNow };
            Store.SaveDesiredState(next);
            DesiredState = next;
        }
    }

    public void FlushDesiredState()
    {
        lock (desiredLock)
        {
            Store.SaveDesiredState(DesiredState);
        }
    }

    private async Task PumpLogsAsync()
    {
        var file = Path.Combine(Store.Root, "diagnostic.log"); long last = 0, reportedDropped = 0;
        try
        {
            while (!maintenanceLifetime.IsCancellationRequested)
            {
                await Task.Delay(200, maintenanceLifetime.Token).ConfigureAwait(false);
                var rawLines = logQueue.Drain();
                var count = logQueue.Received; var dropped = logQueue.Dropped;
                var now = DateTimeOffset.UtcNow;
                var uiLines = new List<string>();
                var diagLines = new List<string>();

                foreach (var line in rawLines)
                {
                    coalescer.Ingest(line, now, out var uiOut, out var diagOut, out var flushedSummary);
                    if (flushedSummary != null)
                    {
                        uiLines.Add(flushedSummary);
                        diagLines.Add(flushedSummary);
                    }
                    if (uiOut != null) uiLines.Add(uiOut);
                    if (diagOut != null) diagLines.Add(diagOut);
                }

                var expired = coalescer.FlushExpired(now);
                foreach (var summary in expired)
                {
                    uiLines.Add(summary);
                    diagLines.Add(summary);
                }

                if (dropped != reportedDropped)
                {
                    var msg = $"LOG_OVERFLOW dropped={dropped - reportedDropped}; total={dropped}";
                    uiLines.Add(msg);
                    diagLines.Add(msg);
                    reportedDropped = dropped;
                }

                if (diagLines.Count > 0)
                {
                    try
                    {
                        if (File.Exists(file) && new FileInfo(file).Length > 8 * 1024 * 1024) File.Move(file, file + ".1", true);
                        await File.AppendAllLinesAsync(file, diagLines).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }

                if (uiLines.Count > 0)
                {
                    if (Application.Current?.Dispatcher is { } dispatcher)
                    {
                        await dispatcher.InvokeAsync(() =>
                        {
                            Logs.Prepend(uiLines);
                            LogMetrics = $"{(count - last) * 5} строк/с · пропущено {dropped}";
                            OnPropertyChanged(nameof(LogMetrics));
                        }, System.Windows.Threading.DispatcherPriority.Background);
                    }
                    else
                    {
                        Logs.Prepend(uiLines);
                        LogMetrics = $"{(count - last) * 5} строк/с · пропущено {dropped}";
                        OnPropertyChanged(nameof(LogMetrics));
                    }
                }
                last = count;
            }
        }
        catch (OperationCanceledException) { }
    }

    public Task RetryNetworkAsync(CancellationToken ct)
    {
        RuntimeCoordinator.TriggerRetry();
        return Task.CompletedTask;
    }
    private string resourceCleanupSummary="";
    public string ResourceCleanupSummary {get=>resourceCleanupSummary;private set=>SetProperty(ref resourceCleanupSummary,value);}
    public bool CanCleanupResources=>!Busy&&!CheckingUpdates&&!Modules.Any(row=>row.UpdateActive);
    public async Task CleanupTemporaryResourcesAsync(bool includeActive,IReadOnlyDictionary<Guid,long> confirmed,CancellationToken ct)
    {
        if(Modules.Any(row=>row.UpdateActive)||CheckingUpdates)throw new InvalidOperationException("Дождитесь завершения обновления. Его staging и rollback не очищаются.");
        string summary="";
        await RuntimeCoordinator.RunResourceMaintenanceAsync(async token=>
        {
            var manager=NetCatResourceManager.Current;var scopes=manager.Snapshot();
            int[] Owners(IReadOnlyList<ResourceDescriptor> values)=>values.SelectMany(v=>v.NativePids??[]).Distinct().ToArray();
            var expectedStartTimes=new Dictionary<int,DateTimeOffset>();
            foreach(var s in scopes){if(s.NativePid>0&&s.NativeCreatedUtc.HasValue)expectedStartTimes[s.NativePid]=s.NativeCreatedUtc.Value;}
            var before=SocketOwnerInventory.Capture(Owners(scopes),expectedStartTimes);
            var folder=Path.Combine(Store.Root,"resource-diagnostics",DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N"));
            PrivateFiles.ProtectDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder,"before.json"),System.Text.Json.JsonSerializer.Serialize(before),token).ConfigureAwait(false);
            var errors=new List<string>();
            bool Approved(int pid)=>pid>0&&scopes.Any(s=>(s.NativePids??[]).Contains(pid)&&confirmed.TryGetValue(s.Id,out var expected)&&expected==s.Generation);
            bool stoppedTelegram=includeActive&&Telegram.Running&&Approved(Telegram.OwnedProcessId);
            if(includeActive)
            {
                // These services also hold leases/configuration files outside
                // the native job. Use their normal stop paths before jobs.
                if(stoppedTelegram)try{await Telegram.StopAsync().ConfigureAwait(false);}catch(Exception error){errors.Add("Telegram: "+error.GetType().Name);}
                Func<Task> stopZapret = Zapret.StopAsync;
                if(Approved(Zapret.ProcessId))try{await stopZapret().ConfigureAwait(false);}catch(Exception error){errors.Add("Zapret: "+error.GetType().Name);}
            }
            var cleaned=await manager.CleanupAsync(includeActive,token,confirmed).ConfigureAwait(false);
            var after=SocketOwnerInventory.Capture(Owners(manager.Snapshot()),expectedStartTimes);var probe=NetworkResourcePressure.Probe(4);
            if(!probe.Available)RuntimeCoordinator.MarkResourcesUnavailable();
            await File.WriteAllTextAsync(Path.Combine(folder,"after.json"),System.Text.Json.JsonSerializer.Serialize(new{After=after,Probe=probe,Cleanup=cleaned,Errors=errors}),CancellationToken.None).ConfigureAwait(false);
            var beforeProcesses=before.OwnedProcesses.Where(p=>p.Pid!=Environment.ProcessId).Select(p=>(p.Pid,p.CreatedUtc)).ToHashSet();
            var afterProcesses=after.OwnedProcesses.Select(p=>(p.Pid,p.CreatedUtc)).ToHashSet();
            var releasedPorts=before.OwnedPorts.Except(after.OwnedPorts).ToArray();
            int failed=cleaned.Items.Count(i=>i.Result=="cleanup-failed")+errors.Count;
            string statusText=failed==0&&probe.Available?"Результат: успешно.":failed==0?"Результат: частично выполнено (ресурсы сокетов ограничены ОС).":"Результат: не выполнено (ошибки при очистке компонентов).";
            summary=$"{statusText} Сокеты NetCat TCP: {before.OwnedTcp} (listen: {before.OwnedListeningTcp}, active: {before.OwnedActiveTcp}, time_wait: {before.OwnedTimeWaitTcp}) → {after.OwnedTcp} (listen: {after.OwnedListeningTcp}, active: {after.OwnedActiveTcp}, time_wait: {after.OwnedTimeWaitTcp}); UDP: {before.OwnedUdp} → {after.OwnedUdp}. "+
                $"Handles: {before.OwnedProcesses.Sum(p=>p.Handles)} → {after.OwnedProcesses.Sum(p=>p.Handles)}. "+
                $"Завершённых owned processes: {beforeProcesses.Except(afterProcesses).Count()}. Освобождённых портов NetCat: {releasedPorts.Length}. "+
                $"TCP bind (x4): {(probe.TcpAvailable?"доступен":"отказ")}; UDP bind (x4): {(probe.UdpAvailable?"доступен":"отказ")}. "+
                $"Не удалось очистить: {failed}. Сохранено активных/новых поколений: {cleaned.Items.Count(i=>i.Result is "active-preserved" or "unconfirmed-generation-preserved" or "skipped-new-generation")}. "+
                (failed>0||!probe.Available?"Требуется дальнейшая диагностика. ":"")+
                "TIME_WAIT сокеты освобождаются сетевым стеком Windows по истечении тайм-аута.";
            if(stoppedTelegram)summary+=" Telegram остановлен; при необходимости подключите его снова.";
            WriteLog("RESOURCE_CLEANUP "+summary);
            bool restoreRequested=includeActive&&failed==0&&probe.Available;
            return restoreRequested;
        },ct);
        ResourceCleanupSummary=summary;
    }

    public const string AutoPhysicalAdapterLabel = "Автоматически";
    public ObservableCollection<string> Adapters { get; } = [];
    public ObservableCollection<string> PhysicalAdapterChoices { get; } = [AutoPhysicalAdapterLabel];
    public string? SelectedPhysicalAdapter
    {
        get => string.IsNullOrEmpty(State.PhysicalInterface) ? AutoPhysicalAdapterLabel : State.PhysicalInterface;
        set
        {
            if (refreshing || publishing || value == null) return;
            var next = string.Equals(value, AutoPhysicalAdapterLabel, StringComparison.Ordinal) ? "" : value;
            if (string.Equals(next, State.PhysicalInterface, StringComparison.Ordinal)) return;
            State.PhysicalInterface = next;
        }
    }
    private void RefreshAdapters()
    {
        var names = PhysicalNetwork.Adapters().Select(a => a.Name).ToArray();
        if (Adapters.SequenceEqual(names, StringComparer.Ordinal)) return;
        Adapters.Clear();
        PhysicalAdapterChoices.Clear();
        PhysicalAdapterChoices.Add(AutoPhysicalAdapterLabel);
        foreach (var name in names)
        {
            Adapters.Add(name);
            PhysicalAdapterChoices.Add(name);
        }
        OnPropertyChanged(nameof(SelectedPhysicalAdapter));
    }
    public ObservableCollection<ModuleRow> Modules { get; } = [];
    public string[] ModeNames { get; } = ["По правилам", "Весь трафик"];
    public string[] ServiceNames { get; } = ["Через VPN", "Через Zapret"];
    public Profile? SelectedProfile { get; set; }
    private RoutingRule? selectedRule;
    public RoutingRule? SelectedRule { get => selectedRule; set => SetProperty(ref selectedRule, value); }
    public StrategyResult? SelectedStrategy { get; set; }
    private bool refreshing, disposed;
    private bool publishing;
    private bool interfaceScaleChanged;
    private bool appearanceChanged;
    public Task PendingAppearanceSave { get; private set; } = Task.CompletedTask;
    public void FlushAppearancePreference()
    {
        if (!appearanceChanged) return;
        try { Store.AppearancePreference.Flush(AppearanceValues.From(State)); }
        catch (Exception error) { WriteLog("Сохранение оформления: " + error.GetType().Name); }
    }
    private async Task SaveAppearancePreferenceAsync(AppearanceValues appearance)
    {
        try { await Store.AppearancePreference.SaveAsync(appearance); }
        catch (Exception error) { WriteLog("Сохранение оформления: " + error.GetType().Name); }
    }
    public Task PendingInterfaceScaleSave { get; private set; } = Task.CompletedTask;
    public void FlushInterfaceScalePreference()
    {
        if (!interfaceScaleChanged) return;
        try { Store.InterfaceScalePreference.Flush(State.InterfaceScale); }
        catch (Exception error) { WriteLog("Сохранение размера интерфейса: " + error.GetType().Name); }
    }
    private async Task SaveInterfaceScalePreferenceAsync(double scale)
    {
        try { await Store.InterfaceScalePreference.SaveAsync(scale); }
        catch (Exception error) { WriteLog("Сохранение размера интерфейса: " + error.GetType().Name); }
    }
    private AppSettings committed = new();
    private readonly SemaphoreSlim settingsGate = new(1);
    private int suppressReactiveApplyCount;
    public bool SuppressReactiveApply => suppressReactiveApplyCount > 0;
    public IDisposable CreateStartupBatch()
    {
        Interlocked.Increment(ref suppressReactiveApplyCount);
        return new BatchScope(() => Interlocked.Decrement(ref suppressReactiveApplyCount));
    }
    private sealed class BatchScope(Action onDispose) : IDisposable
    {
        private Action? action = onDispose;
        public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
    }
    private static readonly HashSet<string> RoutingProperties = [nameof(AppSettings.Tun),nameof(AppSettings.PhysicalInterface),nameof(AppSettings.Mode),nameof(AppSettings.YouTube),nameof(AppSettings.Discord),nameof(AppSettings.TelegramSocks),nameof(AppSettings.TelegramVpnDefault),nameof(AppSettings.TelegramSocksHost),nameof(AppSettings.TelegramSocksPort),nameof(AppSettings.DirectDns),nameof(AppSettings.OpenVpnDns),nameof(AppSettings.LocalDomains),nameof(AppSettings.OpenVpnDomains),nameof(AppSettings.SocksPort)];
    private void StateChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        if(publishing || refreshing || disposed) return;
        if (e.PropertyName is nameof(AppSettings.BaseColor) or nameof(AppSettings.AccentColor) or
            nameof(AppSettings.PanelBrightness) or nameof(AppSettings.HighContrastText))
        {
            var appearance = AppearanceValues.From(State);
            try { appearance.Validate(); }
            catch (FormatException) { return; }
            appearanceChanged = true;
            appearance.Apply(committed);
            PendingAppearanceSave = SaveAppearancePreferenceAsync(appearance);
            projection.Post(() => Theme.Apply(State));
            return;
        }
        if (e.PropertyName == nameof(AppSettings.InterfaceScale))
        {
            interfaceScaleChanged = true;
            committed.InterfaceScale = State.InterfaceScale;
            PendingInterfaceScaleSave = SaveInterfaceScalePreferenceAsync(State.InterfaceScale);
            return;
        }
        if(e.PropertyName==nameof(AppSettings.OpenVpnProfileId) && Router.OpenVpn.Running && State.OpenVpnProfileId!=Router.OpenVpn.ActiveProfileId)
        { State.OpenVpnProfileId=Router.OpenVpn.ActiveProfileId; OnPropertyChanged(nameof(OpenVpnProfile)); return; }
        if(e.PropertyName is nameof(AppSettings.YouTube) or nameof(AppSettings.Discord)) InvalidateScenarioTests();
        if(e.PropertyName is nameof(AppSettings.LocalDomains) or nameof(AppSettings.OpenVpnDomains))
        {
            OnPropertyChanged(nameof(HasDomainConflict));
            OnPropertyChanged(nameof(DomainConflictWarning));
        }
        foreach(var name in new[]{nameof(ModeIndex),nameof(YouTubeIndex),nameof(DiscordIndex),nameof(SelectedPhysicalAdapter),nameof(TelegramSocks),nameof(TelegramVpnDefault),nameof(TelegramRouteDescription),nameof(Scenario),nameof(TunDesired),nameof(ZapretStatus)}) OnPropertyChanged(name);
        if (e.PropertyName != null && RoutingProperties.Contains(e.PropertyName))
        {
            if (e.PropertyName == nameof(AppSettings.Tun) && !SuppressReactiveApply)
            {
                UserRequestedTunChange(State.Tun);
            }
            if (!HasDomainConflict) ScheduleRoutesApply();
        }
    }
    private int routesRevision;
    private bool applyingScenario;
    public void ScheduleRoutesApply()
    {
        if (refreshing || disposed || SuppressReactiveApply) return;
        routesRevision++;
        if (!applyingScenario) PendingRoutes = ApplyScenarioAsync();
    }
    private async Task ApplyScenarioAsync()
    {
        if (applyingScenario) return;
        applyingScenario = true;
        try
        {
            await Task.Delay(App.IsSmoke ? 20 : 150);
            while (!disposed)
            {
                while ((Busy || TestsBusy || pendingMainProfileId.HasValue) && !disposed) await Task.Delay(50);
                if (disposed) return;
                var revision = routesRevision;
                await RunAsync(ApplyRoutesAsync);
                if (revision == routesRevision) break;
            }
        }
        finally { applyingScenario = false; }
    }
    private CancellationTokenSource selectionChange = new();
    private Guid? pendingMainProfileId;
    private long selectionRevision;
    public Task PendingSelection { get; private set; } = Task.CompletedTask;
    // Selections, learned routes and failover also commit directly to the repository.
    public long SettingsRevision => ConfigRepository.Snapshot.Revision;
    public AppSettings CommittedSnapshot => ConfigRepository.CurrentSettings;
    public Profile? MainProfile
    {
        get => VpnProfiles.FirstOrDefault(p=>p.Id==(pendingMainProfileId ?? State.MainProfileId));
        set
        {
            if(refreshing || value==null || value.Id==(pendingMainProfileId ?? committed.MainProfileId)) return;
            UserSelectedVpnProfile(value.Id);
            OnPropertyChanged();
        }
    }
    public bool CanSelectOpenVpn => Idle;
    public Profile? OpenVpnProfile { get => OpenVpnProfiles.FirstOrDefault(p => p.Id == (Router.OpenVpn.ActiveProfileId ?? State.OpenVpnProfileId)); set { if(refreshing)return; UserSelectedOpenVpnProfile(value?.Id); OnPropertyChanged(); } }
    public int ModeIndex { get => (int)State.Mode; set { if(value is < 0 or > 1 || value==(int)State.Mode || refreshing) return; State.Mode = value == 1 ? RoutingMode.Global : RoutingMode.Rules; } }
    public int YouTubeIndex { get => (int)State.YouTube; set { if (value is < 0 or > 1 || value == (int)State.YouTube || refreshing) return; State.YouTube = (ServiceRoute)value; } }
    public int DiscordIndex { get => (int)State.Discord; set { if (value is < 0 or > 1 || value == (int)State.Discord || refreshing) return; State.Discord = (ServiceRoute)value; } }
    // Traffic prioritization: PriorityListEditor is the source of truth for list mutations;
    // the bound collection mirrors it, and CollectionChanged syncs State + the existing apply path.
    // Edits from the row controls replace the immutable record by id.
    private PriorityListEditor priorityEditor = new();
    public ObservableCollection<PriorityItem> PriorityItems { get; } = [];
    public bool PriorityEnabled { get => State.PriorityEnabled; set { if (value == State.PriorityEnabled || refreshing) return; State.PriorityEnabled = value; ScheduleRoutesApply(); } }
    internal static readonly int[] PriorityPresetMbit = [8, 16, 32]; // 720p / 1080p / 1440p
    private string newPriorityValue = string.Empty;
    public string NewPriorityValue { get => newPriorityValue; set => SetProperty(ref newPriorityValue, value); }
    public ICommand RemovePriorityCommand { get; }
    public void AddPriority(PriorityItemType type, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var item = new PriorityItem(Guid.NewGuid(), type, value.Trim());
        try { item = item with { Value = PriorityListEditor.MatchValue(item) }; }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        { Status = "Проверьте домен или имя приложения."; return; }
        if (PriorityItems.Any(i => i.Type == item.Type && i.Value.Equals(item.Value, StringComparison.OrdinalIgnoreCase)))
        { Status = "Такой приоритет уже есть в списке."; return; }
        priorityEditor.Add(item);
        PriorityItems.Add(item);
    }
    public void AddPriorityDomain()
    {
        var before = PriorityItems.Count;
        AddPriority(PriorityItemType.Domain, NewPriorityValue);
        if (PriorityItems.Count > before) NewPriorityValue = string.Empty;
    }
    public void RemovePriority(PriorityItem item)
    {
        int index = PriorityIndexOf(priorityEditor.Items, item);
        if (index < 0) return;
        priorityEditor.Remove(item);
        PriorityItems.RemoveAt(index);
    }
    internal void MovePriority(int from, int to)
    {
        priorityEditor.Move(from, to);
        PriorityItems.Move(from, to);
    }

    public void ApplyPriorityPreset(PriorityItem item, int presetIndex)
    {
        if (presetIndex < 0 || presetIndex >= PriorityPresetMbit.Length) return;
        var mbit = PriorityPresetMbit[presetIndex];
        if (priorityEditor.Items.FirstOrDefault(i => i.Id == item.Id) is not {} current || current.GuaranteeMbit == mbit) return;
        priorityEditor.ApplyPreset(item, mbit);
        ReplacePriorityItem(item);
    }
    // Ceiling field: empty ⇒ null (protected class); valid value ⇒ commit; invalid ⇒ do not commit.
    public bool SetPriorityLimit(PriorityItem item, string? text)
    {
        double? limit = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) || !double.IsFinite(parsed) || parsed < 1)
            { Status = "Потолок должен быть числом не меньше 1 Мбит/с."; return false; }
            limit = parsed;
        }
        if (priorityEditor.Items.FirstOrDefault(i => i.Id == item.Id) is not {} current || current.LimitMbit == limit) return true;
        priorityEditor.SetLimit(item, limit);
        ReplacePriorityItem(item);
        return true;
    }
    private void ReplacePriorityItem(PriorityItem item)
    {
        var index = PriorityIndexOf(priorityEditor.Items, item);
        if (index >= 0) PriorityItems[index] = priorityEditor.Items[index];
    }
    private static int PriorityIndexOf(IReadOnlyList<PriorityItem> items, PriorityItem item)
    {
        for (var i = 0; i < items.Count; i++) if (items[i].Id == item.Id) return i;
        return -1;
    }
    public Task PendingRoutes { get; set; } = Task.CompletedTask;
    private void InvalidateScenarioTests()
    {
        if (TestsBusy) TestsCancellation.Cancel();
        foreach (var strategy in Strategies) if (strategy.Scenario != State.Scenario) strategy.RestoreHistory(State);
    }
    public bool TelegramSocks { get => State.TelegramSocks; set { State.TelegramSocks = value; OnPropertyChanged(); OnPropertyChanged(nameof(TelegramVpnDefault)); OnPropertyChanged(nameof(TelegramRouteDescription)); } }
    public bool TelegramVpnDefault
    {
        get => State.TelegramVpnDefault;
        set
        {
            if (refreshing) return;
            RoutingPreset.SelectTelegramDefault(State, value);
            OnPropertyChanged(); OnPropertyChanged(nameof(TelegramSocks)); OnPropertyChanged(nameof(TelegramRouteDescription));
        }
    }
    public string TelegramRouteDescription => State.TelegramSocks
        ? $"Выбран внешний SOCKS5: {State.TelegramSocksHost}:{State.TelegramSocksPort}. Галочка ниже переключает на VPN и отключает внешний SOCKS5."
        : State.TelegramVpnDefault ? "Без WS proxy: через VPN. Если VPN отключён, трафик Telegram не перенаправляется скрыто напрямую."
        : "Без WS proxy: напрямую, в том числе в режиме «Весь трафик».";
    public bool HasDomainConflict => !string.IsNullOrEmpty(DomainConflictWarning);
    public string DomainConflictWarning
    {
        get
        {
            try
            {
                var directSet = RuleValidation.Domains(State.LocalDomains).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var ovpnSet = RuleValidation.Domains(State.OpenVpnDomains).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var overlaps = directSet.Intersect(ovpnSet, StringComparer.OrdinalIgnoreCase).ToArray();
                if (overlaps.Length > 0)
                    return $"Конфликт маршрутов: домен «{overlaps[0]}» указан одновременно для прямого выхода и через OpenVPN. Удалите дублирование перед применением.";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            return "";
        }
    }
    private string status = "Готов к настройке";
    public string Status { get => status; set => SetProperty(ref status, value); }
    private string journalActionStatus = "";
    public string JournalActionStatus { get => journalActionStatus; set => SetProperty(ref journalActionStatus, value); }
    private bool busy;
    public bool Busy { get => busy; set { SetProperty(ref busy, value); OnPropertyChanged(nameof(Idle)); OnPropertyChanged(nameof(CanCancelOperation));OnPropertyChanged(nameof(CanCleanupResources)); } }
    public bool Idle => !Busy;
    private bool testsBusy, checkingUpdates;
    public bool TestsBusy { get => testsBusy; private set { SetProperty(ref testsBusy,value); OnPropertyChanged(nameof(TestsIdle)); } }
    public bool TestsIdle => !TestsBusy;
    private string testStatus = "Тесты не запущены", updateStatus = "Проверка обновлений ещё не выполнялась";
    public string TestStatus { get => testStatus; set => SetProperty(ref testStatus,value); }
    public string UpdateStatus { get => updateStatus; set => SetProperty(ref updateStatus,value); }
    public bool CheckingUpdates { get => checkingUpdates; set { SetProperty(ref checkingUpdates,value); OnPropertyChanged(nameof(CanCheckUpdates));OnPropertyChanged(nameof(CanCleanupResources)); } }
    public bool CanCheckUpdates => !CheckingUpdates;
    public int AvailableUpdateCount => Modules.Count(m => m.CanSelectUpdate);
    public bool HasUpdates => AvailableUpdateCount > 0;
    public string UpdateNotification => $"Доступны обновления: {AvailableUpdateCount}. Выберите компоненты и нажмите «Обновить выбранные».";
    public string ProfileDetails => DesiredState.TorEnabled&&!DesiredState.MainVpnEnabled?"Сейчас используется Tor; выбранный профиль будет подключён при включении VPN":Router.VpnRunning && Router.ActiveProfileId != State.MainProfileId ? "Проверяется новый профиль · сейчас работает " + State.Profiles.FirstOrDefault(p=>p.Id==Router.ActiveProfileId)?.Name : MainProfile == null ? "Импортируйте подписку или профиль" : $"{MainProfile.Protocol.ToUpperInvariant()} · {MainProfile.Core}"+(Router.VpnRequested?" · "+Router.ActiveTransportLabel:"");
    public bool VpnConnected => Router.VpnRunning;
    public bool TelegramRunning => Telegram.Running;
    public bool TelegramReady => Telegram.Ready;
    public bool ZapretRunning => Zapret.Running;
    public string TelegramStatus => Telegram.Ready ? $"Работает · 127.0.0.1:{Telegram.Port}" : Telegram.Running ? "WS proxy запускается…" : "WS proxy выключен";
    public string TelegramButton => Telegram.Running ? "Остановить" : "Включить";
    private string healthDetails = "Подключите VPN для проверки доступа.";
    private int healthPort;
    private readonly TunDiagnosticPolicy tunDiagnostics = new();
    public bool Recovering { get; set; }
    public string HealthDetails =>
        DesiredState.TorEnabled&&!DesiredState.MainVpnEnabled?TorCardStatus+". Правила Direct / Proxy / Block сохраняются.":
        RuntimeCoordinator?.CurrentConvergenceState is { Phase: ConvergencePhase.Degraded } convergence ?
            $"Ожидают восстановления: {string.Join(", ", convergence.PendingComponents)}. {convergence.LastError}" :
        NetworkState == NetworkLifecycleState.NetworkUnavailable ? "Не удалось восстановить сеть. Нажмите «Повторить» на вкладке «Журнал»." :
        Router.RecoveryStatus.Length > 0 ? Router.RecoveryStatus :
        !Router.VpnRequested && !Router.Reconfiguring ?
            (Router.Running && Router.TunActive && DesiredState.OpenVpnEnabled ? "OpenVPN использует локальный TUN; основной VPN отключён." : "Подключите VPN для проверки доступа.") :
        healthDetails + (tunDiagnostics.Detail(RuntimeCoordinator?.CurrentObservedState?.TunStatus ?? TunStructuralStatus.Unknown) is { Length: > 0 } detail ? " · " + detail : "");

    public string VpnStatus => Presentation.Text;
    public ConnectionPhase ConnectionVisual => Presentation.Phase;

    private (string Text, ConnectionPhase Phase) Presentation
    {
        get
        {
            if(DesiredState.TorEnabled&&!DesiredState.MainVpnEnabled)
                return (TorSnapshot.State==TorState.Error?"Tor недоступен · Proxy закрыт":Router.TunActive&&Router.DependenciesHealthy?"Tor активен · самостоятельная маршрутизация":"Tor подключается · настраиваю TUN…", ConnectionPhase.Off);
            var convergence = RuntimeCoordinator?.CurrentConvergenceState;
            var observed = RuntimeCoordinator?.CurrentObservedState;
            var status = DescribeVpn(convergence?.PhysicalNetworkState ?? PhysicalNetworkAvailability.Unknown,
                RuntimeCoordinator?.MainRouterLifecycle ?? MainRouterLifecycle.StoppedByDesired,
                observed?.TunStatus, DesiredState.MainVpnEnabled || Router.VpnRequested,
                DesiredState.TunEnabled, Router.VpnRunning, Router.Reconfiguring, VpnUpstreamDegraded);
            return status.Phase == ConnectionPhase.Connected && activeTrafficTest?.Validate(Router.CaptureTrafficStamp()) is { Unavailable.Length: 0, Result.Success: false }
                ? ("VPN запущен · тест трафика не пройден", ConnectionPhase.Error) : status;
        }
    }

    private ActiveTrafficTest? activeTrafficTest;
    public string ActiveTrafficSummary => activeTrafficTest?.Validate(Router.CaptureTrafficStamp()).Summary ?? "Текущий TUN: передача данных не проверена";
    public string ActiveTrafficDetails => activeTrafficTest?.Validate(Router.CaptureTrafficStamp()).Details ?? "Проверка текущего TUN выполняет загрузку, отправку с проверкой эхо и UDP запросы без временного VPN.";

    public static string VpnStatusFor(PhysicalNetworkAvailability physical, MainRouterLifecycle lifecycle,
        TunStructuralStatus? tun, bool desired, bool tunEnabled, bool vpnRunning, bool reconfiguring, bool upstreamDegraded) =>
        DescribeVpn(physical, lifecycle, tun, desired, tunEnabled, vpnRunning, reconfiguring, upstreamDegraded).Text;

    internal static (string Text, ConnectionPhase Phase) DescribeVpn(PhysicalNetworkAvailability physical, MainRouterLifecycle lifecycle,
        TunStructuralStatus? tun, bool desired, bool tunEnabled, bool vpnRunning, bool reconfiguring, bool upstreamDegraded)
    {
        if (physical == PhysicalNetworkAvailability.Unknown)
            return ("Определяю состояние сети…", desired ? ConnectionPhase.Connecting : ConnectionPhase.Off);
        if (physical == PhysicalNetworkAvailability.Unavailable)
            return ("Физическая сеть недоступна · ожидание подключения…", desired ? ConnectionPhase.Error : ConnectionPhase.Off);
        if (!desired) return ("VPN отключён", ConnectionPhase.Off);
        if (lifecycle == MainRouterLifecycle.Starting || reconfiguring)
            return ("VPN подключается · TUN запускается…", ConnectionPhase.Connecting);
        if (tunEnabled && tun == TunStructuralStatus.StructuralFailure)
            return ("TUN недоступен · восстанавливаю…", ConnectionPhase.Error);
        if (!vpnRunning) return ("Нет доступа · ядро остановлено", ConnectionPhase.Error);
        if (upstreamDegraded) return ("VPN запущен · проверка доступа не пройдена", ConnectionPhase.Error);
        if (!tunEnabled || tun == TunStructuralStatus.Healthy)
            return ("VPN подключён", ConnectionPhase.Connected);
        return tun switch
        {
            TunStructuralStatus.Starting => ("VPN подключается · TUN запускается…", ConnectionPhase.Connecting),
            TunStructuralStatus.TransientDegraded => ("VPN подключён · проверяю TUN…", ConnectionPhase.Connecting),
            _ => ("Проверяю состояние TUN…", ConnectionPhase.Connecting)
        };
    }

    public void SetHealth(DelayResult profile, DelayResult? system)
    {
        if(Router.UsesBuiltInTor&&DesiredState.MainVpnEnabled)Router.Tor.ReportVpnPayload(profile.Success);
        VpnUpstreamDegraded = !profile.Success;
        tunDiagnostics.Observe(system, Router.TunActive, Router.SessionRevision);
        if (system is { Success: false } && tunDiagnostics.WeakFailures > 0)
            WriteLog($"TUN_DIAGNOSTIC classification=weak count={tunDiagnostics.WeakFailures} error={ProcessHost.Redact(system?.Error ?? "probe unavailable")}");
        healthDetails = "Профиль: " + TestFeedback.Summary(profile);
        if (HealthMonitor.LastFrontProxyCheck.State != FrontProxyHealth.NotUsed)
            healthDetails += " · " + HealthMonitor.LastFrontProxyCheck.Detail;
        NotifyState();
    }
    public string VpnButton => DesiredState.MainVpnEnabled ? "Отключить VPN" : "Подключить VPN";
    public string OpenVpnStatus
    {
        get
        {
            if (!DesiredState.OpenVpnEnabled)
            {
                return Router.OpenVpn.RequiresStop ? "OpenVPN останавливается и очищает маршруты…" : "OpenVPN отключён";
            }

            var retryState = RuntimeCoordinator?.OpenVpnRetryController?.State ?? OpenVpnRetryState.Idle;
            return retryState switch
            {
                OpenVpnRetryState.SuspendedFatal => "OpenVPN: критическая ошибка конфигурации или шифрования. Подключение приостановлено.",
                OpenVpnRetryState.SuspendedAuth => "OpenVPN: ошибка аутентификации. Проверьте логин и пароль.",
                OpenVpnRetryState.WaitingForRelevantChange => "OpenVPN: превышен лимит попыток. Ожидание изменения сети или ручного повтора.",
                OpenVpnRetryState.RetryScheduled => RuntimeCoordinator?.OpenVpnRetryController?.NextAttemptAt is {} next
                    ? $"OpenVPN: ошибка подключения, повтор через {Math.Max(1, (int)Math.Ceiling((next - (RuntimeCoordinator?.Clock.UtcNow ?? DateTimeOffset.UtcNow)).TotalSeconds))} с…"
                    : "OpenVPN: запланирован повтор подключения…",
                OpenVpnRetryState.Starting or OpenVpnRetryState.Connecting => "OpenVPN подключается…",
                OpenVpnRetryState.Connected => Router.TunActive ? "OpenVPN подключён" : "OpenVPN: только IP-маршруты; для корпоративных доменов включите TUN",
                _ => Router.OpenVpn.RuntimePhase switch
                {
                    OpenVpnRuntimePhase.LongReconnect => "OpenVPN долго переподключается; корпоративные маршруты закрыты. Можно выключить или повторить подключение.",
                    OpenVpnRuntimePhase.FailedCleanup => "OpenVPN: требуется повторная очистка маршрутов",
                    OpenVpnRuntimePhase.CleanupPending or OpenVpnRuntimePhase.Stopping => "OpenVPN останавливается и очищает маршруты…",
                    _ => Router.OpenVpn.Reconnecting ? "OpenVPN переподключается; корпоративные маршруты закрыты" : Router.OpenVpn.Running ? (Router.TunActive ? "OpenVPN подключён" : "OpenVPN: только IP-маршруты; для корпоративных доменов включите TUN") : "OpenVPN отключён"
                }
            };
        }
    }

    public bool CanCancelOpenVpn => DesiredState.OpenVpnEnabled && (RuntimeCoordinator.OpenVpnRuntime.Reconnecting || RuntimeCoordinator.OpenVpnRetryController.State is OpenVpnRetryState.Starting or OpenVpnRetryState.Connecting or OpenVpnRetryState.RetryScheduled);
    public bool CanCancelOperation => Busy || CanCancelOpenVpn;
    public string OpenVpnButton
    {
        get
        {
            if (!DesiredState.OpenVpnEnabled)
                return "Подключить OpenVPN";

            if (CanCancelOpenVpn) return "Отменить подключение";
            var retryState = RuntimeCoordinator?.OpenVpnRetryController?.State ?? OpenVpnRetryState.Idle;
            return retryState switch
            {
                OpenVpnRetryState.Starting or OpenVpnRetryState.Connecting or OpenVpnRetryState.RetryScheduled => "Отменить подключение",
                _ => "Отключить OpenVPN"
            };
        }
    }
    public string ZapretStatus => Zapret.Running
        ? "Запущен: " + Zapret.ActiveStrategy
        : (DesiredState.ZapretEnabled && State.YouTube != ServiceRoute.Zapret && State.Discord != ServiceRoute.Zapret
            ? "Zapret в ожидании · YouTube и Discord через VPN"
            : "Zapret остановлен");
    public string Scenario => $"YouTube → {RussianLabels.Of(State.YouTube)}; Discord → {RussianLabels.Of(State.Discord)}";
    public CancellationTokenSource WorkCancellation { get; private set; } = new();
    public CancellationTokenSource TestsCancellation { get; private set; } = new();
    public RuntimeCoordinator RuntimeCoordinator { get; }
    public TrafficMonitorService TrafficMonitor { get; }
    public RuntimeConfigurationRepository ConfigRepository { get; }
    public VpnHealthMonitorService HealthMonitor { get; }
    public double DownloadMbps => TrafficMonitor.DownloadMbps;
    public double UploadMbps => TrafficMonitor.UploadMbps;
    public string ActiveInterfaceName => TrafficMonitor.ActiveInterfaceName;
    public MainViewModel(SettingsStore store, AppSettings settings, RouterService? router = null, ZapretService? zapret = null)
    {
        projection = new UiProjection(ex => WriteLog("UI_PROJECTION error=" + ex.Message));
        Store = store; State = settings; SettingsMigration.Apply(State);
        DesiredState = store.LoadDesiredState();
        store.Diagnostic += WriteLog;
        if (store.DesiredRecoveredFromBackup)
        {
            Status = "Намерения подключения восстановлены из резервной копии; проверьте выбранные подключения.";
            WriteLog("DESIRED_STATE result=recovered-backup");
        }
        if (DesiredState.SelectedVpnProfileId == null && State.MainProfileId.HasValue)
        {
            DesiredState = DesiredState with { SelectedVpnProfileId = State.MainProfileId };
        }
        if (DesiredState.SelectedOpenVpnProfileId == null && State.OpenVpnProfileId.HasValue)
        {
            DesiredState = DesiredState with { SelectedOpenVpnProfileId = State.OpenVpnProfileId };
        }
        Modules.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(AvailableUpdateCount));
            OnPropertyChanged(nameof(HasUpdates));
            OnPropertyChanged(nameof(UpdateNotification));
        };
        Bin = Path.Combine(AppContext.BaseDirectory, "modules");
        if (!Directory.Exists(Bin) && Directory.Exists(Path.Combine(AppContext.BaseDirectory, "bin"))) Bin = Path.Combine(AppContext.BaseDirectory, "bin");
        if (!Directory.Exists(Bin)) { var candidate = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "bin")); if (Directory.Exists(candidate)) Bin = candidate; }
        Router = router ?? new(Bin, Path.Combine(store.Root, "runtime")); Zapret = zapret ?? new(Bin, Path.Combine(store.Root, "runtime", "zapret")); Updater = new(Bin,()=>Router.Running ? Router.LatencyPort : 0);
        TrafficMonitor = new TrafficMonitorService(() => PhysicalNetwork.TryCapture(GetTrafficPhysicalInterface()));

        Telegram = new(Bin,Path.Combine(store.Root,"runtime","telegram")); Telegram.Log += WriteLog;
        Router.Log += WriteLog; Zapret.Log += WriteLog; Updater.Log += WriteLog; Updater.Progress += ReportUpdateProgress; Router.Changed += NotifyState; Router.Tor.Changed += _ => projection.PostCoalesced("tor",NotifyTorState);
        Rules.CollectionChanged += (_,_) => { if(!refreshing) { State.Rules=Rules.ToList(); ScheduleRoutesApply(); } };
        PriorityItems.CollectionChanged += (_,_) => { if(!refreshing) { State.PriorityItems=PriorityItems.ToList(); ScheduleRoutesApply(); } };
        RemovePriorityCommand = new RelayCommand<PriorityItem>(item => { if (item != null) RemovePriority(item); });
        Refresh(); RefreshAdapters();
        foreach(var key in ModuleUpdater.Keys)
            Modules.Add(
                CreateModuleRow(
                    new ModuleCheck(
                        key,
                        Updater.InstalledVersion(key),
                        Updater.PreparedRelease(key)),
                    checkedAlready:false));
        committed=JsonSettings.Clone(State); State.PropertyChanged+=StateChanged;

        ConfigRepository = new RuntimeConfigurationRepository(State, store)
        {
            ProjectionFailed = ex => WriteLog("CONFIGURATION_PROJECTION error=" + ex.Message)
        };
        ConfigRepository.ConfigurationChanged += snapshot => projection.Post(() =>
        {
            if (snapshot.Revision <= projectedRevision) return;
            projectedRevision = snapshot.Revision;
            committed = snapshot.Read();
            PublishSettingsCore(snapshot.Read());
        });
        TrafficMonitor.SampleUpdated += _ => projection.Post(() =>
        {
            OnPropertyChanged(nameof(DownloadMbps));
            OnPropertyChanged(nameof(UploadMbps));
            OnPropertyChanged(nameof(ActiveInterfaceName));
        });

        RuntimeCoordinator = new RuntimeCoordinator(this, Router, Zapret, Router.OpenVpn)
        {
            GetSettings = () => ConfigRepository.CurrentSettings,
            CreateBatch = () => CreateStartupBatch(),
            Log = WriteLog,
            OnOpenVpnRoutesLearned = (profileId, routes, ct) => ConfigRepository.UpdateOpenVpnLearnedRoutesAsync(profileId, routes, ct),
            FailClosedGuard = new FailClosedGuard(log: WriteLog)
        };
        RuntimeCoordinator.OpenVpnRetryController.StateChanged += _ => projection.Post(NotifyState);
        RuntimeCoordinator.StateChanged += state =>
        {
            isStartupRestoring = state is StartupRestoreState.WaitingForNetwork or StartupRestoreState.Restoring;
            NotifyState();
        };
        RuntimeCoordinator.ConvergenceStateChanged += _ => NotifyState();
        RuntimeCoordinator.ObservedStateChanged += _ => NotifyState();
        NetworkMonitor = new PhysicalNetworkMonitor(RuntimeCoordinator, ConfigRepository);

        HealthMonitor = new VpnHealthMonitorService(
            ConfigRepository,
            Router,
            RuntimeCoordinator,
            GetCurrentDesiredState,
            update => UpdateDesiredState(update))
        {
            TestProfileFunc = (profile, s, ct) => Router.TestProfileAsync(profile, s, ct),
            CheckTunnelHealthFunc = systemTunnelHealth.CheckAsync,
            Log = WriteLog
        };

        HealthMonitor.HealthUpdated += (profileResult, systemResult) =>
        {
            if (profileResult != null)
            {
                var revision = Router.SessionRevision;
                projection.Post(() => { if (revision == Router.SessionRevision) SetHealth(profileResult, systemResult); });
            }
        };

        applicationUpdate = new AutomaticApplicationUpdate(
            () => CanAutomaticallyUpdate, () => Modules.FirstOrDefault(m => m.Key == "netcat" && m.CanSelectUpdate)?.Check.Release,
            (release, ct) => PortableUpdate.PrepareAsync(release, AppContext.BaseDirectory,
                State.PinnedModules, ct,
                Router.Running ? Router.LatencyPort : 0, ReportUpdateProgress, applicationOnly: true),
            job => ApplicationUpdatePrepared?.Invoke(job),
            ex => { UpdateStatus = "Автообновление NetCat отложено: " + ex.Message; WriteLog(UpdateStatus); });
        maintenance = new ApplicationMaintenanceScheduler(
            () => State, () => !Busy && !Recovering && !IsStartupRestoring,
            () => !TestsBusy, RunBackgroundProfileTestsAsync, CheckUpdatesAsync,
            ex => WriteLog("BACKGROUND_MAINTENANCE error=" + ProcessHost.Redact(ex.Message)),
            maintain: applicationUpdate.TickAsync);

        if (!App.IsSmoke)
        {
            maintenance.Start();
            HealthMonitor.Start();
            TrafficMonitor.StartSampling();
            NetworkMonitor.Start();
            var subscriptions = new SubscriptionScheduler(
                () => ConfigRepository.CurrentSettings.Subscriptions,
                async (sub, ct) => { await RefreshSubscriptionAsync(sub.Id, ct).ConfigureAwait(false); },
                () => !Busy && !TestsBusy && !IsStartupRestoring,
                (id, message) => WriteLog($"SUBSCRIPTION id={id} {message}"));
            subscriptionPump = subscriptions.RunAsync(maintenanceLifetime.Token);
        }

        logPump = Task.Run(PumpLogsAsync);

    }
    public TorSnapshot TorSnapshot => Router.Tor.Snapshot;
    public string TorStatus => TorSnapshot.State switch
    {
        TorState.Off => "Выключен", TorState.Starting => "Запускается", TorState.Bootstrapping => "Подключается",
        TorState.Ready => TorSnapshot.NetworkVerified?"Готов · HTTPS подтверждён":"Проверка передачи данных", TorState.Recovering => "Восстанавливается", TorState.Stopping => "Останавливается", _ => "Ошибка"
    };
    public string TorProcessDetails => $"Tor {TorSnapshot.Version} · " + (TorSnapshot.ProcessId > 0 ? $"процесс {TorSnapshot.ProcessId}" : "процесс остановлен") +
        $" · принято {TorSnapshot.ReceivedBytes / 1048576d:0.0} МБ · отправлено {TorSnapshot.SentBytes / 1048576d:0.0} МБ";
    public int TorBridgeModeIndex {get => (int)State.Tor.BridgeMode;set {if(!Enum.IsDefined((TorBridgeMode)value))return;State.Tor.BridgeMode=(TorBridgeMode)value;OnPropertyChanged();}}
    private void NotifyTorState()
    {
        foreach(var property in new[]{nameof(VpnStatus),nameof(ConnectionVisual),nameof(TorSnapshot),nameof(TorStatus),nameof(TorProcessDetails),nameof(TorCardStatus),nameof(TorModeDescription),nameof(TorEnabled),nameof(TorDiagnosticDetails),nameof(TorExitIpText),nameof(TorExitCountryText),nameof(TorExitProofText)})OnPropertyChanged(property);
    }
    public bool TorEnabled=>DesiredState.TorEnabled;
    private bool TorExitCurrent=>TorEnabled&&TorSnapshot.IsReady&&TorSnapshot.NetworkVerified&&TorSnapshot.ExitIp.Length>0&&TorSnapshot.ExitVerifiedUtc is {} when&&DateTimeOffset.UtcNow-when<TimeSpan.FromMinutes(3);
    public string TorExitIpText=>"Tor Exit IP: "+(TorExitCurrent?TorSnapshot.ExitIp:"Не определён");
    public string TorExitCountryText
    {
        get
        {
            string country="Не определена";
            if(TorExitCurrent&&TorSnapshot.ExitCountry.Length==2)
                try{country=new System.Globalization.RegionInfo(TorSnapshot.ExitCountry).DisplayName;}catch(ArgumentException){}
            return "Страна: "+country;
        }
    }
    public string TorExitProofText=>TorExitCurrent?$"Последний IP через собственный Tor SOCKS: {TorSnapshot.ExitVerifiedUtc!.Value.ToLocalTime():HH:mm:ss}. Tor Project: {(TorSnapshot.TorProjectConfirmed?"подтверждён":"не подтверждён")}. Разные цепи могут иметь разные выходы.":"Текущий выход Tor не подтверждён. IP VPN-сервера здесь не используется.";
    public string TorModeDescription=>TorRoutingPolicy.Mode(DesiredState.MainVpnEnabled,DesiredState.TorEnabled) switch
    {TorRoutingMode.TorOnly=>"Самостоятельная маршрутизация · TCP через Tor",TorRoutingMode.VpnOverTor=>"Tor — транспорт до VPN-сервера",_=>"Tor не используется"};
    public string TorCardStatus=>!TorEnabled?"Tor выключен":TorSnapshot.State switch
    {TorState.Ready=>!TorSnapshot.NetworkVerified?"Проверка передачи данных Tor…":Router.Running&&Router.UsesBuiltInTor?(DesiredState.MainVpnEnabled?(TorSnapshot.VpnVerified?"VPN через Tor · HTTPS подтверждён":"VPN использует Tor · передача ещё не подтверждена"):"Tor активен · самостоятельная маршрутизация"):"Tor передаёт данные · готовлю маршрутизацию",TorState.Bootstrapping=>$"Подключение к Tor: {TorSnapshot.Bootstrap}%",TorState.Recovering=>"Восстановление соединения…",TorState.Error=>"Не удалось подключиться к сети Tor",_=>TorSnapshot.Detail};
    private string TorStageLabel=>TorSnapshot.Stage switch
    {TorStartupStage.VerifyingComponents=>"Проверка компонентов",TorStartupStage.StartingProcess=>"Запуск tor.exe",TorStartupStage.StartingTransports=>"Запуск managed transports",TorStartupStage.FetchingBridges=>"Получение мостов",TorStartupStage.CheckingCircuits=>"Проверка цепей и передачи данных",TorStartupStage.Ready=>"Передача Tor подтверждена",TorStartupStage.Recovering=>"Восстановление",TorStartupStage.Error=>"Ошибка",TorStartupStage.Stopping=>"Остановка",TorStartupStage.Off=>"Выключен",_=>"Подключение к Tor"};
    public string TorDiagnosticDetails=>$"Этап: {TorStageLabel} · Control: {(TorSnapshot.ControlReady?"доступен":"ожидание")} · SOCKS: {(TorSnapshot.SocksReady?"доступен":"ожидание")}\n"+
        $"Цепи: {TorSnapshot.CircuitCount} · потоки: {TorSnapshot.StreamCount} · OR: {TorSnapshot.OrConnectionCount}\n"+
        $"HTTPS Tor: {(TorSnapshot.NetworkVerified?"подтверждён":"не подтверждён")} · VPN: {(TorSnapshot.VpnVerified?"подтверждён":"не подтверждён")}\n"+
        (TorSnapshot.StartedUtc is {} started?$"Прошло с запуска: {Math.Max(0,(DateTimeOffset.UtcNow-started).TotalSeconds):0} с. ":"")+
        (TorSnapshot.LastActivityUtc is {} activity?$"Активность: {activity.ToLocalTime():HH:mm:ss}. ":"")+
        (TorSnapshot.LastPayloadUtc is {} proof?$"Последний HTTPS-ответ: {proof.ToLocalTime():HH:mm:ss}. ":"")+
        (TorSnapshot.LastVpnPayloadUtc is {} vpnProof?$"Последний VPN HTTPS: {vpnProof.ToLocalTime():HH:mm:ss}. ":"")+
        (TorSnapshot.StageStartedUtc is {} stageStart?$"Текущая стадия: {Math.Max(0,(DateTimeOffset.UtcNow-stageStart).TotalSeconds):0} с. ":"")+
        $"Переподключений Control: {TorSnapshot.ControlReconnects}. "+
        (TorSnapshot.LastFailure.Length>0?"Последнее сообщение Tor: "+TorSnapshot.LastFailure:"");
    private Task CommitTorPreferencesAsync(CancellationToken ct)
    {
        var options=JsonSettings.Clone(State.Tor);options.Enabled=DesiredState.TorEnabled;_=TorOptions.BridgeLines(options);
        return UpdateSettingsAsync(next=>next.Tor=options,ct:ct);
    }
    public async Task SaveTorAsync(CancellationToken ct)
    {
        _=TorOptions.BridgeLines(State.Tor);
        await CommitTorPreferencesAsync(ct);
        if(DesiredState.TorEnabled)RuntimeCoordinator.RequestReconcile(ReconcileReason.UserChangedSettings);
    }
    public async Task StartTorAsync(bool restart,CancellationToken ct)
    {
        UserRequestedTorChange(true);await PendingTorSelection.WaitAsync(ct);await SaveTorAsync(ct);
        await RuntimeCoordinator.ReconcileAsync(restart?ReconcileReason.ManualTorRestart:ReconcileReason.UserToggledTor,ct);
    }
    public async Task StopTorAsync(CancellationToken ct)
    {UserRequestedTorChange(false);await PendingTorSelection.WaitAsync(ct);}
    public async Task FetchTorBridgesAsync(CancellationToken ct)
    {
        var bridges=await TorBridgeDiscovery.FetchAsync(PhysicalNetwork.Capture(State.PhysicalInterface),ct);
        State.Tor.Bridges=string.Join("\n",bridges);State.Tor.BridgeMode=TorBridgeMode.Custom;
        await SaveTorAsync(ct);OnPropertyChanged(nameof(TorBridgeModeIndex));
        TorVpnTestStatus=$"Получено obfs4-мостов от Tor Project: {bridges.Length}. Передача VPN проверяется отдельно.";
    }
    public async Task CheckBuiltinTorVpnAsync(CancellationToken ct)
    {
        var profile=MainProfile??throw new InvalidOperationException("Выберите TCP-профиль VPN.");
        var copy=JsonSettings.Clone(profile);copy.FrontProxy.Mode=FrontProxyMode.BuiltInTor;
        FrontProxySettings.Validate(copy,State.SocksPort);
        await StartTorAsync(false,ct);
        await Router.Tor.EnsureReadyAsync(JsonSettings.Clone(State.Tor),PhysicalNetwork.Capture(State.PhysicalInterface),ct);
        var result=await Router.TestProfileAsync(copy,JsonSettings.Clone(State),ct);
        TorVpnTestStatus=result.Success?"VPN через встроенный Tor передаёт HTTPS-данные.":"VPN через Tor не подтверждён: "+result.Error;
    }
    private string torVpnTestStatus="Tor готовность и реальная передача VPN проверяются отдельно.";
    public string TorVpnTestStatus {get=>torVpnTestStatus;private set=>SetProperty(ref torVpnTestStatus,value);}
    private readonly Dictionary<string, UpdateProgress> moduleProgress = new(StringComparer.OrdinalIgnoreCase);
    public void ReportUpdateProgress(UpdateProgress value) => projection.Post(() =>
    {
        if(!ModuleUpdater.Keys.Contains(value.Key))return;
        if (moduleProgress.TryGetValue(value.Key, out var previous) &&
            (value.Operation < previous.Operation || value.Operation == previous.Operation && value.Sequence <= previous.Sequence)) return;
        moduleProgress[value.Key] = value;
        Modules.FirstOrDefault(row => row.Key == value.Key)?.ApplyProgress(value);
        OnPropertyChanged(nameof(CanCleanupResources));
    });
    public void Refresh() => projection.Post(RefreshCore);

    private Task RunBackgroundProfileTestsAsync(CancellationToken ct) => RunTestsAsync(async testToken =>
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, testToken);
        var settings = JsonSettings.Clone(State);
        var candidates = settings.Profiles.Where(p => !p.IsOpenVpn && (p.Candidate || p.Id == settings.MainProfileId)).ToArray();
        foreach (var p in candidates)
        {
            TestStatus = "Фоновый тест: " + p.Name;
            var result = await Router.TestProfileAsync(p, settings, linked.Token);
            Profiles.FirstOrDefault(x => x.Id == p.Id)?.SetTestResult(result);
        }
    });

    private void RefreshCore()
    {
        refreshing = true;
        try
        {
            SettingsMigration.Apply(State);
            // Selection IDs must survive collection reset; ComboBox resets SelectedItem while clearing.
            var mainId = State.MainProfileId; var ovpnId = State.OpenVpnProfileId;
            // ListBox clears the two-way selection while its collection resets.
            // A committed snapshot also replaces rule objects; restore by ID.
            var selectedRuleId = SelectedRule?.Id;
            Profiles.Clear(); VpnProfiles.Clear(); OpenVpnProfiles.Clear();
            foreach (var p in State.Profiles)
            {
                if (OpenVpnConfiguration.MigrationDiagnostic(p) is {} diagnostic) { p.Result="Нужна совместимая конфигурация"; p.ResultDetails=diagnostic; }
                Profiles.Add(p); if (p.IsOpenVpn) OpenVpnProfiles.Add(p); else VpnProfiles.Add(p);
            }
            // An unchanged list keeps its containers, selection and any active drag.
            if (Json(Rules) != Json(State.Rules))
            {
                Rules.Clear();
                foreach (var r in State.Rules) Rules.Add(r);
            }
            if (!PriorityItems.SequenceEqual(State.PriorityItems))
            {
                priorityEditor = new PriorityListEditor();
                foreach (var i in State.PriorityItems) priorityEditor.Add(i);
                PriorityItems.Clear();
                foreach (var i in priorityEditor.Items) PriorityItems.Add(i);
            }
            SelectedRule = selectedRuleId is {} ruleId ? Rules.FirstOrDefault(r => r.Id == ruleId) : null;
            SettingsValidation.RepairSelections(State);
            var selectedStrategyName = Path.GetFileName(SelectedStrategy?.File);
            var previous = Strategies.ToDictionary(s => s.File, StringComparer.OrdinalIgnoreCase);
            Strategies.Clear(); foreach (var s in Zapret.Strategies()) { var item=previous.GetValueOrDefault(s.File,s); if(!TestsBusy) item.RestoreHistory(State); Strategies.Add(item); }
            var startupStrategy = Zapret.GetConfiguredStrategyPath(State);
            SelectedStrategy = Strategies.FirstOrDefault(s => string.Equals(Path.GetFileName(s.File), selectedStrategyName, StringComparison.OrdinalIgnoreCase))
                ?? Strategies.FirstOrDefault(s => s.File == startupStrategy);
            RefreshAdapters();
        }
        catch (Exception ex)
        {
            WriteLog("UI_PROJECTION error=" + ex.Message);
        }
        finally
        {
            refreshing = false;
        }
        OnPropertyChanged(nameof(TorBridgeModeIndex));
        OnPropertyChanged(nameof(PriorityEnabled));
        OnPropertyChanged(nameof(SelectedPhysicalAdapter));
        OnPropertyChanged(nameof(MainProfile)); OnPropertyChanged(nameof(OpenVpnProfile)); OnPropertyChanged(nameof(SelectedStrategy)); NotifyState();
    }
    public void NotifyState()
    {
        if (!projection.CheckAccess()) { projection.PostCoalesced("runtime",NotifyState); return; }
        OnPropertyChanged(nameof(DesiredState));NotifyTorState();
        OnPropertyChanged(nameof(ActiveTrafficSummary)); OnPropertyChanged(nameof(ActiveTrafficDetails));
        if (healthPort != Router.LatencyPort) { healthPort=Router.LatencyPort; VpnUpstreamDegraded=false; healthDetails="Проверяю профиль и системный маршрут. Это займёт несколько секунд."; }
        OnPropertyChanged(nameof(CanSelectOpenVpn)); OnPropertyChanged(nameof(OpenVpnProfile));
        foreach (var property in new[] { nameof(HealthDetails), nameof(VpnButton), nameof(OpenVpnStatus), nameof(OpenVpnButton), nameof(CanCancelOperation), nameof(CanCancelOpenVpn), nameof(ZapretStatus), nameof(Scenario), nameof(ProfileDetails), nameof(VpnConnected), nameof(TelegramStatus), nameof(TelegramButton), nameof(TelegramRunning), nameof(TelegramReady), nameof(ZapretRunning) }) OnPropertyChanged(property);
        foreach(var strategy in Strategies)
        {
            strategy.IsActive = Zapret.Running && Path.GetFileName(strategy.File) == Zapret.ActiveStrategy;
            strategy.IsPrimary = Path.GetFileName(strategy.File) == State.ZapretStrategy;
        }
    }
    public void WriteLog(string text)
    {
        var redacted = ProcessHost.Redact(text);
        logQueue.Add(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + redacted);
        if (text.Contains("The requested address is not valid") || text.Contains("WSAEADDRNOTAVAIL"))
        {
            NetworkMonitor?.Signal();
            logQueue.Add("DIRECT_BIND_STALE · refresh scheduled");
        }
    }
    private (bool Running,bool Requested,bool Tun,int Port,bool OpenVpn,Guid? OpenVpnId,OpenVpnRuntimePhase OpenVpnPhase,OpenVpnRetryState RetryState,bool Zapret,string Strategy,bool Telegram,bool TelegramReady)? runtimeSnapshot;
    public void PollRuntimeState()
    {
        if(activeTrafficTest is { Unavailable.Length: 0 } && activeTrafficTest.Validate(Router.CaptureTrafficStamp()) is { Unavailable.Length: > 0 } invalidated)
        {
            activeTrafficTest = invalidated; NotifyState();
        }
        var next=(Router.Running,Router.VpnRequested,Router.TunActive,Router.LatencyPort,Router.OpenVpn.Running,Router.OpenVpn.ActiveProfileId,Router.OpenVpn.RuntimePhase,RuntimeCoordinator?.OpenVpnRetryController?.State ?? OpenVpnRetryState.Idle,Zapret.Running,Zapret.ActiveStrategy,Telegram.Running,Telegram.Ready);
        if(runtimeSnapshot==next)return;
        runtimeSnapshot=next;NotifyState();
    }
    public async Task RunAsync(Func<CancellationToken, Task> work)
    {
        if (Busy) return; Busy = true; WorkCancellation.Dispose(); WorkCancellation = new();
        try { await work(WorkCancellation.Token); Status = "Готово"; }
        catch (OperationCanceledException) { Status = "Операция отменена"; }
        catch (Exception e) { Status = ProcessHost.Redact(e.Message); WriteLog(Status); }
        finally { Busy = false; NotifyState(); }
    }
    public async Task RunTestsAsync(Func<CancellationToken,Task> work)
    {
        if(TestsBusy)
        {
            WriteLog("ZAPRET_TEST_IGNORED · test already running");
            return;
        }
        TestsBusy=true; TestsCancellation.Dispose(); TestsCancellation=new();
        try { await work(TestsCancellation.Token); TestStatus="Проверка завершена"; }
        catch(OperationCanceledException) {
            TestStatus="Проверка отменена";
            foreach(var profile in Profiles.Where(p=>p.Result=="Проверяется…")) profile.SetTestResult(new(false,-1,"Проверка отменена пользователем"));
            foreach(var profile in Profiles.Where(p=>p.TrafficResult=="Проверяется…")) { profile.TrafficResult="Проверка отменена"; profile.TrafficDetails="Проверка отменена пользователем."; }
        }
        catch(TimeoutException te) { TestStatus="Превышено общее время проверки: " + ProcessHost.Redact(te.Message); WriteLog(TestStatus); }
        catch(Exception e) { TestStatus=ProcessHost.Redact(e.Message); WriteLog(TestStatus); }
        finally { TestsBusy=false; }
    }
    public ModuleRow CreateModuleRow(
        ModuleCheck check,
        bool checkedAlready = true)
    {
        var previous =
            Updater.CanRollback(check.Key)
                ? Updater.PreviousVersion(check.Key)
                : "";

        return new ModuleRow(
            check,
            State.PinnedModules.Contains(check.Key),
            checkedAlready,
            previous);
    }
    public async Task CheckUpdatesAsync(CancellationToken ct)
    {
        if(CheckingUpdates) return; CheckingUpdates=true; UpdateStatus="Проверяю обновления компонентов…";
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(45));
            var checks=
                await Updater.CheckAllAsync(
                    timeout.Token);

            ApplyModuleChecks(checks);
        }
        catch(OperationCanceledException) { UpdateStatus="Проверка обновлений прервана или истёк таймаут"; }
        finally { CheckingUpdates=false; OnPropertyChanged(nameof(HasUpdates)); }
    }
    public void ApplyModuleChecks(IReadOnlyList<ModuleCheck> checks)
    {
        Modules.Clear();
        foreach (var check in checks)
        {
            var row = CreateModuleRow(check);
            if (moduleProgress.TryGetValue(check.Key, out var progress)) row.ApplyProgress(progress);
            Modules.Add(row);
        }
        var errors = checks.Count(c => c.Error.Length > 0);
        UpdateStatus = HasUpdates ? UpdateNotification : errors > 0 ? "Проверка выполнена частично" :
            checks.Any(c => c.Available) ? "Нет обновлений, доступных для установки" : "Все компоненты актуальны";
        if (errors > 0) UpdateStatus += $" · Не удалось проверить: {errors}";
    }
    private static string Json(object? value) => System.Text.Json.JsonSerializer.Serialize(value,JsonSettings.Options);
    private static bool ProfileConnectionChanged(Profile? a,Profile? b) => a?.Id!=b?.Id || a?.Host!=b?.Host || a?.Port!=b?.Port || a?.Core!=b?.Core || a?.OutboundJson!=b?.OutboundJson || a?.OpenVpnConfig!=b?.OpenVpnConfig || a?.Username!=b?.Username || a?.Password!=b?.Password || !FrontProxySettings.Same(a?.FrontProxy,b?.FrontProxy);
    private bool RoutingChanged(AppSettings old,AppSettings next) => RoutingProperties.Any(name=>!Equals(typeof(AppSettings).GetProperty(name)!.GetValue(old),typeof(AppSettings).GetProperty(name)!.GetValue(next))) || Json(old.Rules)!=Json(next.Rules) || old.PriorityEnabled != next.PriorityEnabled || !old.PriorityItems.SequenceEqual(next.PriorityItems);
    public async Task SetVpnEnabledAsync(bool enabled,CancellationToken ct,string? reason=null)
    {
        await CommitDraftAsync(ct);
        UpdateDesiredState(d => d with { MainVpnEnabled = enabled, TunEnabled = State.Tun, SelectedVpnProfileId = State.MainProfileId });
        await RuntimeCoordinator.ReconcileAsync(ReconcileReason.UserToggledVpn, ct);
    }
    public async Task SetOpenVpnEnabledAsync(bool enabled,CancellationToken ct,string? reason=null)
    {
        if (!enabled)
        {
            UserRequestedOpenVpnChange(false);
            await RuntimeCoordinator.ReconcileAsync(ReconcileReason.UserToggledOpenVpn, ct);
            return;
        }
        await PendingOpenVpnSelection;
        await CommitDraftAsync(ct);
        UserRequestedOpenVpnChange(true);
        await RuntimeCoordinator.ReconcileAsync(ReconcileReason.UserToggledOpenVpn, ct);
    }
    public async Task SetTelegramEnabledAsync(bool enabled,CancellationToken ct)
    {
        if (enabled)
        {
            if (!Telegram.Running) await Telegram.StartAsync(CommittedSnapshot, ct);
        }
        else
        {
            if (Telegram.Running) await Telegram.StopAsync();
        }
        NotifyState();
    }
    public async Task SaveAsync() { await PendingInterfaceScaleSave; await PendingAppearanceSave; await CommitDraftAsync(CancellationToken.None); }
    private Action? applicationUpdateShutdownCompleted;
    // Exit-gate device: the update chain registers the proof callback here; whichever exit
    // completes first — a reentrant ExitAsync (a drain is already in flight) or the drain
    // itself — consumes it exactly once, so the chain's finally can no longer beat it.
    internal void ConsumeShutdownProof() => Interlocked.Exchange(ref applicationUpdateShutdownCompleted, null)?.Invoke();
    public async Task LaunchApplicationUpdateAsync(string jobPath, Func<Task> exit, CancellationToken ct)
    {
        if (Busy || TestsBusy || CheckingUpdates || IsStartupRestoring || Recovering ||
            !PendingSelection.IsCompleted || !PendingRoutes.IsCompleted || !PendingOpenVpnSelection.IsCompleted)
            throw new InvalidOperationException("Дождитесь завершения текущей операции перед обновлением NetCat.");
        Busy = true;
        try
        {
            UpdateStatus = "Перезапускаю NetCat для установки проверенного обновления; подключения восстановятся автоматически…";
            var handoff = new ApplicationUpdateHandoff(new ApplicationUpdateResumeStore(Store.Root));
            await handoff.RunAsync(jobPath, BuildIdentity.Version, Telegram.Running,
                async () => { await SaveAsync(); FlushDesiredState(); }, () =>
                { applicationUpdateShutdownCompleted = handoff.RecordSuccessfulShutdown; Busy = false; return exit(); }, ct);
        }
        finally { applicationUpdateShutdownCompleted = null; Busy = false; }
    }
    public async Task InstallPreparedModuleAsync(ModuleRelease release,CancellationToken ct)
    {
        if(release.Key == "zapret" && TestsBusy)
        {
            WriteLog("INSTALL_ZAPRET_REQUESTED · canceling active zapret tests");
            TestsCancellation.Cancel();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while(TestsBusy && sw.ElapsedMilliseconds < 5000)
            {
                await Task.Delay(50, ct);
            }
            if(TestsBusy) throw new InvalidOperationException("Дождитесь завершения теста или отмените его перед установкой.");
        }
        else if (TestsBusy && release.Key != "geoip" && release.Key != "geosite")
        {
            throw new InvalidOperationException("Дождитесь завершения теста или отмените его перед установкой.");
        }
        bool telegramWasRunning=Telegram.Running;
        bool torWasRunning=Router.Tor.Snapshot.ProcessId>0;
        await RuntimeCoordinator.RunModuleUpdateAsync(release.Key,async(restore,stop,token)=>
        {
            if(release.Key=="tg-ws-proxy"&&telegramWasRunning)await Telegram.StopAsync();
            try
            {
                await Updater.InstallPreparedAsync(release,State,token,async healthToken=>
                {
                    if(release.Key=="tg-ws-proxy"&&telegramWasRunning)
                    {
                        try{await Telegram.StartAsync(CommittedSnapshot,healthToken);if(!Telegram.Running)throw new IOException("Telegram update startup failed.");}
                        catch{await Telegram.StopAsync();throw;}
                    }
                    await restore(healthToken);
                    if(release.Key=="tor"&&torWasRunning&&GetCurrentDesiredState().TorEnabled)
                    {
                        await Router.Tor.StartAsync(JsonSettings.Clone(State.Tor),PhysicalNetwork.Capture(State.PhysicalInterface),healthToken);
                        using var controlTimeout=CancellationTokenSource.CreateLinkedTokenSource(healthToken);controlTimeout.CancelAfter(TimeSpan.FromSeconds(25));
                        while(Router.Tor.Snapshot.State is TorState.Starting or TorState.Off)await Task.Delay(100,controlTimeout.Token);
                        if(Router.Tor.Snapshot.State is not (TorState.Bootstrapping or TorState.Ready))throw new IOException("Tor не подтвердил собственный Control Protocol после обновления.");
                    }
                },async()=>{if(release.Key=="tg-ws-proxy")await Telegram.StopAsync();await stop();});
            }
            finally
            {
                // Recovery must not REPLACE the original install error (or surface as
                // «Операция отменена»): log failures, like the rollback path does.
                if(release.Key=="tg-ws-proxy"&&telegramWasRunning&&!Telegram.Running)
                {
                    try{using var recovery=new CancellationTokenSource(TimeSpan.FromSeconds(15));await Telegram.StartAsync(CommittedSnapshot,recovery.Token);}
                    catch(Exception ex){WriteLog($"UPDATE_INSTALL_RECOVERY module={release.Key} result=telegram-restart-failed error={ex.Message}");}
                }
                if(release.Key=="tor"&&torWasRunning&&GetCurrentDesiredState().TorEnabled&&Router.Tor.Snapshot.State==TorState.Off)
                {
                    try
                    {
                        using var recovery=new CancellationTokenSource(TimeSpan.FromSeconds(15));
                        await Router.Tor.StartAsync(JsonSettings.Clone(State.Tor),PhysicalNetwork.Capture(State.PhysicalInterface),recovery.Token);
                    }
                    catch(Exception ex){WriteLog($"UPDATE_INSTALL_RECOVERY module={release.Key} result=tor-restart-failed error={ex.Message}");}
                }
                NotifyState();
            }
        },ct);
    }
    public async Task RollbackModuleAsync(
        string key,
        CancellationToken ct)
    {
        if(!Updater.CanRollback(key))
            throw new InvalidOperationException(
                "Предыдущая версия компонента недоступна.");

        if(key=="openvpn")
            throw new InvalidOperationException(
                "OpenVPN исключён из общего механизма rollback.");

        if(key=="zapret" && TestsBusy)
        {
            WriteLog(
                "ROLLBACK_ZAPRET_REQUESTED · canceling active zapret tests");

            TestsCancellation.Cancel();

            var wait =
                System.Diagnostics.Stopwatch.StartNew();

            while(TestsBusy &&
                  wait.ElapsedMilliseconds < 5000)
            {
                await Task.Delay(
                    50,
                    ct);
            }

            if(TestsBusy)
                throw new InvalidOperationException(
                    "Не удалось остановить активный тест Zapret перед откатом.");
        }
        else if(TestsBusy &&
                key!="geoip" &&
                key!="geosite")
        {
            throw new InvalidOperationException(
                "Дождитесь завершения теста или отмените его перед откатом.");
        }

        var telegramWasRunning =
            Telegram.Running;

        await Updater.RunRollbackWithProgressAsync(key, checking => RuntimeCoordinator.RunModuleUpdateAsync(
            key,
            async(restore,stop,token) =>
            {
                var swapped =
                    false;

                if(key=="tg-ws-proxy" &&
                   telegramWasRunning &&
                   Telegram.Running)
                {
                    await Telegram.StopAsync();
                }

                try
                {
                    await Task.Run(() => Updater.Rollback(key), token);

                    swapped =
                        true;

                    WriteLog(
                        $"UPDATE_ROLLBACK module={key} result=swapped");
                    checking();

                    if(key=="tg-ws-proxy" &&
                       telegramWasRunning)
                    {
                        try
                        {
                            await Telegram.StartAsync(
                                CommittedSnapshot,
                                token);

                            if(!Telegram.Running)
                                throw new IOException(
                                    "Telegram rollback startup failed.");
                        }
                        catch
                        {
                            await Telegram.StopAsync();
                            throw;
                        }
                    }

                    await restore(
                        token);

                    WriteLog(
                        $"UPDATE_ROLLBACK_RESTART module={key} result=ready");
                }
                catch(Exception rollbackFailure)
                {
                    if(!swapped)
                    {
                        WriteLog(
                            $"UPDATE_ROLLBACK module={key} result=failed errorClass={rollbackFailure.GetType().Name}");

                        throw;
                    }

                    WriteLog(
                        $"UPDATE_ROLLBACK module={key} result=health-failed reverting=true error={rollbackFailure.Message}");

                    try
                    {
                        if(key=="tg-ws-proxy" &&
                           Telegram.Running)
                        {
                            await Telegram.StopAsync();
                        }

                        await stop();

                        // Rollback() swaps current <-> .previous.
                        // Calling it again restores the version that
                        // was active before this rollback attempt.
                        Updater.Rollback(
                            key);

                        WriteLog(
                            $"UPDATE_ROLLBACK module={key} result=reverted-to-original");

                        if(key=="tg-ws-proxy" &&
                           telegramWasRunning)
                        {
                            await Telegram.StartAsync(
                                CommittedSnapshot,
                                token);

                            if(!Telegram.Running)
                                throw new IOException(
                                    "Telegram recovery startup failed.");
                        }

                        await restore(
                            token);

                        WriteLog(
                            $"UPDATE_ROLLBACK_RECOVERY module={key} result=ready");
                    }
                    catch(Exception recoveryFailure)
                    {
                        throw new AggregateException(
                            "Откат не прошёл проверку, а автоматическое восстановление исходной версии также завершилось ошибкой.",
                            rollbackFailure,
                            recoveryFailure);
                    }

                    throw;
                }
                finally
                {
                    if(key=="tg-ws-proxy" &&
                       telegramWasRunning &&
                       !Telegram.Running)
                    {
                        try
                        {
                            using var recovery =
                                new CancellationTokenSource(
                                    TimeSpan.FromSeconds(15));

                            await Telegram.StartAsync(
                                CommittedSnapshot,
                                recovery.Token);
                        }
                        catch(Exception ex)
                        {
                            WriteLog(
                                $"UPDATE_ROLLBACK_RECOVERY module={key} result=telegram-restart-failed error={ex.Message}");
                        }
                    }

                    NotifyState();
                }
            },
            ct));
    }
    public async Task ApplyRoutesAsync(CancellationToken ct)
    {
        if (HasDomainConflict) throw new InvalidOperationException(DomainConflictWarning);
        await CommitDraftAsync(ct);
        await RuntimeCoordinator.ReconcileAsync(ReconcileReason.UserChangedSettings, ct);
    }
    private Task CommitDraftAsync(CancellationToken ct)
    {
        var desired=JsonSettings.Clone(State); desired.MainProfileId=committed.MainProfileId;
        desired.Rules=Rules.Select(JsonSettings.Clone).ToList();
        desired.TestIntervalSeconds=Math.Max(1,desired.TestIntervalSeconds); desired.TestTimeoutSeconds=Math.Clamp(desired.TestTimeoutSeconds,2,60); desired.FailureThreshold=Math.Clamp(desired.FailureThreshold,2,10);
        var baseline=JsonSettings.Clone(committed);
        var changes=typeof(AppSettings).GetProperties().Where(p=>p.CanWrite && Json(p.GetValue(desired))!=Json(p.GetValue(baseline))).ToArray();
        var physicalInterfaceChanged = changes.Any(p => p.Name == nameof(AppSettings.PhysicalInterface));
        return UpdateSettingsAsync(next=>
        {
            foreach(var property in changes)
            {
                if(property.Name==nameof(AppSettings.Profiles)) {next.Profiles=ProfileSettingsMerge.Merge(baseline.Profiles,desired.Profiles,next.Profiles);continue;}
                // Rebase unrelated changes; a stale draft must not overwrite a newer change to the same field.
                if(Json(property.GetValue(next))!=Json(property.GetValue(baseline)) && Json(property.GetValue(next))!=Json(property.GetValue(desired))) throw new OperationCanceledException("Настройки уже изменены другой операцией. Повторите изменение.");
                property.SetValue(next,property.GetValue(desired));
            }
        }, ct: ct, validateExtra: async (s, t) =>
        {
            // Reject newly selected unavailable adapters without blocking unrelated edits when a previously saved adapter is disconnected.
            if (physicalInterfaceChanged && !string.IsNullOrEmpty(s.PhysicalInterface))
            {
                await Task.Run(() => PhysicalNetwork.CaptureExact(s.PhysicalInterface), t);
            }
        });
    }
    public async Task UpdateSettingsAsync(Action<AppSettings> change, CancellationToken ct = default,
        long? expectedRevision = null, Func<bool>? canCommit = null,
        Func<AppSettings, CancellationToken, Task>? validateExtra = null)
    {
        await settingsGate.WaitAsync(ct);
        try
        {
            if (expectedRevision.HasValue && SettingsRevision != expectedRevision || canCommit?.Invoke() == false)
                throw new OperationCanceledException("Настройки изменены во время операции.");
            var old = ConfigRepository.CurrentSettings;
            var next = JsonSettings.Clone(old);
            change(next);
            SettingsValidation.Validate(next);
            if (validateExtra != null) await validateExtra(next, ct);
            await ConfigRepository.UpdateSettingsAsync(current =>
            {
                if (expectedRevision.HasValue && SettingsRevision != expectedRevision || canCommit?.Invoke() == false)
                    throw new OperationCanceledException("Настройки изменены во время операции.");
                foreach (var property in typeof(AppSettings).GetProperties().Where(p => p.CanWrite))
                {
                    if (Json(property.GetValue(old)) == Json(property.GetValue(next))) continue;
                    if (property.Name==nameof(AppSettings.Profiles)) {current.Profiles=ProfileSettingsMerge.Merge(old.Profiles,next.Profiles,current.Profiles);continue;}
                    if (Json(property.GetValue(current)) != Json(property.GetValue(old)))
                        throw new OperationCanceledException("Настройки уже изменены другой операцией.");
                    property.SetValue(current, property.GetValue(next));
                }
                return current;
            }, ct);
            if (RoutingChanged(old, next) || DesiredState.TorEnabled && Json(old.Tor)!=Json(next.Tor) || ProfileConnectionChanged(old.Profiles.FirstOrDefault(p => p.Id == old.MainProfileId), next.Profiles.FirstOrDefault(p => p.Id == next.MainProfileId)))
                RuntimeCoordinator.RequestReconcile(ReconcileReason.UserChangedSettings);
            projection.Post(() => Theme.Apply(State));
        }
        catch
        {
            await PublishSettingsAsync(ConfigRepository.CurrentSettings);
            throw;
        }
        finally { settingsGate.Release(); }
    }
    public Task UpdateSubscriptionAsync(Guid id,List<Profile> profiles,long expectedRevision,CancellationToken ct,bool approveSecurityChanges=false) => UpdateSettingsAsync(next=>
    {
        next.CopyFrom(SubscriptionMerge.Prepare(next,id,profiles,approveSecurityChanges));
    },ct:ct,expectedRevision:expectedRevision);
    public async Task<string> RefreshSubscriptionAsync(Guid id, CancellationToken ct, bool approveSecurityChanges = false, ImportResult? approvedDocument = null, long? approvedRevision = null, bool restoreExclusions = false)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, maintenanceLifetime.Token);
        ct = linked.Token;
        await subscriptionRefreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var sub = ConfigRepository.CurrentSettings.Subscriptions.Single(s => s.Id == id);
            var document = approvedDocument ?? ProfileImporter.ParseForImport(await new SubscriptionClient().ReadAsync(sub.Url, sub.AllowInsecureTransport, ct).ConfigureAwait(false), sub.Name);
            // NET-1b: capture the revision at the check/apply point. A background bump
            // during the 25-second download (learned routes, failover, user edits) then
            // cannot manufacture a false conflict — the check sees the revision applied with.
            var revision = approvedRevision ?? ConfigRepository.Snapshot.Revision;
            string summary = "";
            await UpdateSettingsAsync(next =>
            {
                var merged = SubscriptionMerge.Apply(next, id, document, approveSecurityChanges, restoreExclusions);
                next.CopyFrom(merged.Settings);
                summary = merged.Summary(document.ReceivedCount > 0 ? document.ReceivedCount : document.Profiles.Count + document.Errors.Count);
            }, ct:ct, expectedRevision:revision).ConfigureAwait(false);
            WriteLog($"SUBSCRIPTION id={id} {summary}");
            return summary + (document.Errors.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, document.Errors.Take(15)) : "");
        }
        finally { subscriptionRefreshGate.Release(); }
    }
    public async Task CommitFailoverAsync(Guid expectedActiveId,Guid winnerId,long expectedSessionRevision,CancellationToken ct)
    {
        await UpdateSettingsAsync(next=>
        {
            if(!next.AutoSwitch || !State.AutoSwitch) throw new OperationCanceledException("Автопереключение выключено.");
            if(Router.VpnRunning && Router.ActiveProfileId.HasValue && Router.ActiveProfileId.Value != expectedActiveId) throw new OperationCanceledException("Подключение уже изменилось.");
            if(Router.VpnRunning && Router.SessionRevision != expectedSessionRevision) throw new OperationCanceledException("Сессия изменилась.");
            next.MainProfileId=winnerId;
        },ct:ct,canCommit:()=>State.AutoSwitch && !pendingMainProfileId.HasValue);
        UpdateDesiredState(d => d with { SelectedVpnProfileId = winnerId });
        await (RuntimeCoordinator?.ReconcileAsync(ReconcileReason.VpnFailover, ct) ?? Task.CompletedTask);
    }

    public async Task UserRequestedZapretStrategyAsync(string file, bool? enableZapret = null, CancellationToken ct = default)
    {
        var strategyName = Path.GetFileName(file);
        await ConfigRepository.UpdateSettingsAsync(next =>
        {
            next.ZapretStrategy = strategyName;
            next.ApplyBestZapret = false;
            return next;
        }, ct).ConfigureAwait(false);

        if (enableZapret.HasValue)
        {
            UpdateDesiredState(d => d with { ZapretEnabled = enableZapret.Value });
            Store.SaveDesiredState(DesiredState);
        }

        if (RuntimeCoordinator != null)
        {
            await RuntimeCoordinator.ReconcileAsync(ReconcileReason.ZapretConfigurationChanged, ct).ConfigureAwait(false);
        }
    }
    public Task DeleteProfileAsync(Guid id,CancellationToken ct=default) => UpdateSettingsAsync(next=>
    {
        if (next.Profiles.FirstOrDefault(p => p.Id == id) is not { } deleted) return;
        var targets = SubscriptionMerge.DeletionTargets(next, deleted);
        if (targets.Any(p => Router.VpnRunning && Router.ActiveProfileId == p.Id || Router.OpenVpn.Running && Router.OpenVpn.ActiveProfileId == p.Id))
            throw new InvalidOperationException("Сначала остановите этот профиль.");
        foreach (var target in targets) SubscriptionMerge.ExcludeProfile(next, target);
        var ids = targets.Select(p => p.Id).ToHashSet();
        next.Profiles.RemoveAll(p => ids.Contains(p.Id)); SettingsValidation.RepairSelections(next);
    },ct:ct);
    public Task RestoreSubscriptionExclusionsAsync(Guid id, CancellationToken ct = default) => UpdateSettingsAsync(next =>
    {
        SubscriptionMerge.ClearExclusions(next, id);
    }, ct: ct);
    public Task ImportProfilesAsync(IEnumerable<Profile> profiles, Subscription? subscription = null, bool restoreExclusions = false) => UpdateSettingsAsync(next =>
    {
        var incoming = profiles.Select(JsonSettings.Clone).ToArray();
        foreach (var profile in incoming.Where(p => p.IsOpenVpn)) OpenVpnConfiguration.ValidateNewImport(profile.OpenVpnConfig);
        if (subscription != null) next.CopyFrom(SubscriptionMerge.Import(next, subscription, incoming, restoreExclusions));
        else next.Profiles.AddRange(incoming);
        SettingsValidation.RepairSelections(next);
    });
    public Task DeleteSubscriptionAsync(Guid id, CancellationToken ct = default) => UpdateSettingsAsync(next =>
    {
        var profiles = SubscriptionMerge.ProfilesForSubscription(next, id);
        if (profiles.Any(p => Router.VpnRunning && Router.ActiveProfileId == p.Id || Router.OpenVpn.Running && Router.OpenVpn.ActiveProfileId == p.Id))
            throw new InvalidOperationException("Сначала остановите профиль этой подписки.");
        SubscriptionMerge.RemoveSubscription(next, id);
    }, ct: ct);
    public async Task ApplyZapretAsync(bool enabled, string? file, CancellationToken ct)
    {
        TestsCancellation.Cancel();
        if (file != null)
            await UserRequestedZapretStrategyAsync(file, enabled, ct);
        else
        {
            UpdateDesiredState(d => d with { ZapretEnabled = enabled });
            await RuntimeCoordinator.ReconcileAsync(ReconcileReason.UserToggledZapret, ct);
        }
    }
    public async Task TestZapretAsync(StrategyResult[] items,IProgress<StrategyResult> progress,CancellationToken ct,Action<string>? statusCallback=null,bool autoSelect=false)
    {
        if(State.YouTube!=ServiceRoute.Zapret && State.Discord!=ServiceRoute.Zapret) throw new InvalidOperationException("Выберите хотя бы один сервис через Zapret.");
        var tested=JsonSettings.Clone(State); tested.ApplyBestZapret=false;
        // Auto Select scans every available strategy, but orders the most promising
        // candidates first. Historical PASS is only a priority hint: every candidate
        // is revalidated on the current network before it can be accepted.
        tested.BestZapretByScenario.TryGetValue(tested.Scenario, out var rememberedBest);

        var candidates = autoSelect
            ? items
                .Select((item, index) => new { Item = item, Index = index })
                .OrderBy(x =>
                {
                    var fileName = Path.GetFileName(x.Item.File);

                    if (!string.IsNullOrWhiteSpace(rememberedBest) &&
                        string.Equals(fileName, rememberedBest, StringComparison.OrdinalIgnoreCase))
                        return 0;

                    if (string.Equals(fileName, State.ZapretStrategy, StringComparison.OrdinalIgnoreCase))
                        return 1;

                    if (x.Item.Passed &&
                        string.Equals(x.Item.Scenario, tested.Scenario, StringComparison.Ordinal))
                        return 2;

                    return 3;
                })
                .ThenBy(x =>
                    x.Item.Passed &&
                    string.Equals(x.Item.Scenario, tested.Scenario, StringComparison.Ordinal)
                        ? x.Item.Delay
                        : int.MaxValue)
                .ThenBy(x => x.Index)
                .Select(x => x.Item)
                .ToArray()
            : items;

        // HTTPS/Gateway targets inside one strategy are executed concurrently.
        // This deadline is only a hard safety ceiling for Auto Select.
        var deadline = autoSelect
            ? TimeSpan.FromSeconds(
                Math.Clamp(
                    20 + candidates.Length * (tested.TestTimeoutSeconds + 5),
                    45,
                    120))
            : (TimeSpan?)null;

        if (autoSelect)
            WriteLog(
                "ZAPRET_AUTO_ORDER " +
                string.Join(",", candidates.Select(x => Path.GetFileName(x.File))));
        var best=await RuntimeCoordinator.RunZapretTestAsync(token => Zapret.TestAsync(tested,candidates,progress,token,statusCallback,deadline,stopAfterFirstAccepted:autoSelect), ct);
        await UpdateSettingsAsync(next=>
        {
            next.ZapretResults=tested.ZapretResults; next.BestZapretByScenario=tested.BestZapretByScenario;
            if(autoSelect && best!=null) next.ZapretStrategy=Path.GetFileName(best.File);
        }, ct: ct);
        if (autoSelect && best != null)
        {
            UpdateDesiredState(d => d with { ZapretEnabled = true });
            await RuntimeCoordinator.ReconcileAsync(ReconcileReason.UserToggledZapret, ct);
            if (!Zapret.ConfirmValidatedStrategy(CommittedSnapshot,best.File))
                throw new IOException("Выбранная стратегия не совпадает с запущенным Zapret.");
            SelectedStrategy = Strategies.FirstOrDefault(strategy => strategy.File == best.File);
            NotifyState();
        }
        WriteLog(best==null?"Рабочая стратегия для всех HTTPS-проверок не найдена.":"Лучший HTTPS результат: "+best.Name);
    }
    internal void RestoreSmokeDraft()
    {
        if (!App.IsSmoke) throw new InvalidOperationException();
        PublishSettings(committed);
    }
    public void AssertCommittedInvariant()
    {
        if(Json(committed)!=Json(Store.Load()) || Json(committed)!=Json(State)) throw new InvalidOperationException("State, committed и settings.dpapi различаются.");
        if(Router.VpnRunning && Router.ActiveProfileId!=committed.MainProfileId) throw new InvalidOperationException("Runtime использует другой профиль.");
    }
    private async Task PublishSettingsAsync(AppSettings value)
    {
        var copy = JsonSettings.Clone(value);
        await projection.PostAsync(() => PublishSettingsCore(copy));
    }
    private void PublishSettings(AppSettings value)
    {
        var copy = JsonSettings.Clone(value);
        projection.Post(() => PublishSettingsCore(copy));
    }

    private void PublishSettingsCore(AppSettings value)
    {
        try
        {
            value.InterfaceScale = interfaceScaleChanged ? State.InterfaceScale : Store.InterfaceScalePreference.Load(value.InterfaceScale);
            committed.InterfaceScale = value.InterfaceScale;
            var appearance = appearanceChanged ? AppearanceValues.From(State) : Store.AppearancePreference.Load(AppearanceValues.From(value));
            appearance.Apply(value);
            appearance.Apply(committed);
            var results = Profiles.ToDictionary(p => p.Id, p => (p.Host, p.Port, p.Protocol, p.Core, p.OutboundJson, FrontProxy:JsonSettings.Clone(p.FrontProxy), p.Result, p.ResultDetails, p.TrafficResult, p.TrafficDetails));
            publishing = true;
            try
            {
                State.CopyFrom(value);
                foreach (var p in State.Profiles)
                    if (results.TryGetValue(p.Id, out var prior) && p.Host == prior.Host && p.Port == prior.Port &&
                        p.Protocol == prior.Protocol && p.Core == prior.Core && p.OutboundJson == prior.OutboundJson && FrontProxySettings.Same(p.FrontProxy,prior.FrontProxy))
                    {
                        p.Result = prior.Result;
                        p.ResultDetails = prior.ResultDetails;
                        p.TrafficResult = prior.TrafficResult;
                        p.TrafficDetails = prior.TrafficDetails;
                    }
                RefreshCore();
            }
            finally
            {
                publishing = false;
            }
            foreach (var name in new[] { nameof(ModeIndex), nameof(YouTubeIndex), nameof(DiscordIndex), nameof(SelectedPhysicalAdapter), nameof(TelegramSocks), nameof(TelegramVpnDefault), nameof(TelegramRouteDescription), nameof(ZapretStatus) })
                OnPropertyChanged(name);
        }
        catch (Exception ex)
        {
            WriteLog("UI_PROJECTION error=" + ex.Message);
        }
    }
    public async Task EditProfileAsync(Profile edited,CancellationToken ct)
    {
        if(Busy)throw new InvalidOperationException("Дождитесь завершения текущей операции.");
        Busy=true;
        try
        {
            await UpdateSettingsAsync(next=>
            {
                if(Router.OpenVpn.Running && Router.OpenVpn.ActiveProfileId==edited.Id) throw new InvalidOperationException("Остановите текущий OpenVPN перед изменением его параметров.");
                var index=next.Profiles.FindIndex(p=>p.Id==edited.Id); if(index<0) throw new InvalidOperationException("Профиль уже удалён.");
                next.Profiles[index]=JsonSettings.Clone(edited);
                if(edited.FrontProxy.IsBuiltInTor)next.Tor.Enabled=true;
            },ct:ct,validateExtra:(s,t)=>Router.ValidateProfileConfigurationAsync(edited,s,t));
        }
        finally {Busy=false;}
    }
    public async Task TestAsync(IEnumerable<Profile> profiles, CancellationToken ct)
    {
        var settings=JsonSettings.Clone(State);
        foreach (var p in profiles.ToArray())
        {
            TestStatus = "Тест: " + p.Name; p.Result = "Проверяется…";
            var r = await Router.TestProfileAsync(JsonSettings.Clone(p), settings, ct); p.SetTestResult(r);
            WriteLog(p.Name + ": " + p.Result);
        }
        OnPropertyChanged(nameof(Profiles));
    }
    public async Task TestTrafficAsync(IEnumerable<Profile> profiles, CancellationToken ct)
    {
        var settings = JsonSettings.Clone(State);
        foreach(var p in profiles.ToArray())
        {
            ct.ThrowIfCancellationRequested();
            TestStatus = "Передача данных: " + p.Name; p.TrafficResult = "Проверяется…";
            p.TrafficDetails = "Проверка передачи данных выполняется.";
            var tested = await Router.TestProfileTrafficAsync(JsonSettings.Clone(p), settings, ct);
            p.SetTrafficTestResult(tested);
            WriteLog(p.Name + ": " + p.TrafficResult);
            if(p.Id == Router.ActiveProfileId) await TestActiveTrafficAsync(ct);
        }
    }
    public async Task TestActiveTrafficAsync(CancellationToken ct)
    {
        TestStatus = "Передача данных через текущий TUN…";
        activeTrafficTest = null;
        OnPropertyChanged(nameof(ActiveTrafficSummary));
        activeTrafficTest = await Router.TestActiveTrafficAsync(ct);
        WriteLog(activeTrafficTest.Summary);
        NotifyState();
    }
    // The sampler serializes calls. Only a new immutable committed snapshot
    // requires decoding profiles/settings; normal one-second ticks reuse the name.
    private string GetTrafficPhysicalInterface()
    {
        var snapshot = ConfigRepository?.Snapshot;
        if (snapshot == null) return "";
        if (!ReferenceEquals(snapshot, trafficConfiguration))
        {
            trafficPhysicalInterface = snapshot.Read().PhysicalInterface;
            trafficConfiguration = snapshot;
        }
        return trafficPhysicalInterface;
    }
    public void Dispose()
    {
        maintenance.Dispose();
        maintenanceLifetime.Cancel(); NetworkMonitor.Dispose();
        if(disposed)return; FlushInterfaceScalePreference(); FlushAppearancePreference(); disposed=true;projection.Dispose(); State.PropertyChanged-=StateChanged;
        Store.Diagnostic -= WriteLog;
        HealthMonitor.Dispose();
        systemTunnelHealth.Dispose();
        TrafficMonitor.Dispose();
        RuntimeCoordinator?.Dispose();
        maintenanceLifetime.Cancel();
        selectionChange.Cancel(); WorkCancellation.Cancel(); TestsCancellation.Cancel();
        try { Zapret.Dispose(); }
        finally { try { Telegram.Dispose(); } finally { try { Router.Dispose(); } finally { Updater.Dispose(); } } }
    }
    public async Task StopForExitAsync()
    {
        WriteLog($"APP_EXIT\n  pid={Environment.ProcessId}\n  reason=normal");
        maintenanceLifetime.Cancel(); NetworkMonitor.Dispose(); HealthMonitor.Stop(); TrafficMonitor.StopSampling();
        await maintenance.StopAsync(); await logPump; await subscriptionPump;
        selectionChange.Cancel();WorkCancellation.Cancel();TestsCancellation.Cancel();
        try {await PendingInterfaceScaleSave;await PendingAppearanceSave;await PendingSelection;await PendingRoutes;await SaveAsync();}
        finally
        {
            FlushDesiredState();
            // Serialize shutdown after any subscription/failover transaction already in flight.
            await settingsGate.WaitAsync();
            try { await RuntimeCoordinator.StopForShutdownAsync(); await Telegram.StopAsync(); }
            finally {settingsGate.Release();}
        }
        ConsumeShutdownProof();
    }
    private readonly SemaphoreSlim stopComponentsGate = new(1);
    public async Task StopComponentsAsync()
    {
        await stopComponentsGate.WaitAsync().ConfigureAwait(false);
        try
        {
            selectionChange.Cancel();
            TestsCancellation.Cancel();
            try { WorkCancellation.Cancel(); } catch (ObjectDisposedException) { }
            try { if (Telegram.Running) await Telegram.StopAsync(); } catch { }
            UpdateDesiredState(d => d with { MainVpnEnabled = false, TorEnabled = false, ZapretEnabled = false, OpenVpnEnabled = false });
            RuntimeCoordinator.RequestReconcile(ReconcileReason.UserStopAll);
            await RuntimeCoordinator.ReconcileAsync(ReconcileReason.UserStopAll, CancellationToken.None);
            if (Router.Running || Router.OpenVpn.IsRunning || Router.Tor.Snapshot.State != TorState.Off || !Router.OpenVpnGatewayReady || Zapret.Running)
                await RuntimeCoordinator.StopLeftoverRuntimeAsync();
            NotifyState();
            NotifyTorState();
        }
        finally
        {
            stopComponentsGate.Release();
        }
    }
}
public sealed class ModuleRow : ObservableObject
{
    public ModuleCheck Check { get; }

    public string Key =>
        Check.Key;

    public string Installed =>
        Check.Installed;

    public string Latest =>
        Check.Latest;

    public bool Available =>
        Check.Available;

    public VersionStatus VersionStatus =>
        Check.VersionStatus;

    public InstallabilityStatus Installability =>
        Check.Installability;

    public bool CanSelectUpdate =>
        Check.InstallableUpdate &&
        !Pinned;

    public string DisplayName =>
        Key switch
        {
            "tor" => "Tor",
            "geoip" => "GeoIP",
            "geosite" => "GeoSite",
            "netcat" => "NetCat",
            "xray" => "Xray",
            "openvpn" => "OpenVPN",
            "wintun" => "Wintun",
            "zapret" => "Zapret",
            "tg-ws-proxy" => "Telegram WS proxy",
            _ => Key
        };

    public string Description =>
        Key switch
        {
            "tor" => "Встроенный Tor · TCP-транспорт до VPN",
            "geoip" =>
                "Геоданные · страны и сети · Loyalsoldier",

            "geosite" =>
                "Геоданные · группы доменов · Loyalsoldier",

            "netcat" =>
                "Программа · перезапуск после обновления",

            "sing-box" =>
                "Маршрутизация · VPN-core",

            "xray" =>
                "VPN-core",

            "zapret" =>
                "Обход DPI",

            "tg-ws-proxy" =>
                "Telegram · WS proxy",

            "openvpn" =>
                "Корпоративный VPN · обновляется отдельно",

            "wintun" =>
                "Сетевой адаптер",

            _ => ""
        };

    public string Glyph =>
        Key switch
        {
            "sing-box" => "S",
            "xray" => "X",
            "zapret" => "Z",
            "tg-ws-proxy" => "T",
            "openvpn" => "O",
            _ => "W"
        };

    public bool Pinned { get; }

    public string PreviousVersion { get; }

    public bool CanRollback =>
        !string.IsNullOrWhiteSpace(
            PreviousVersion);

    public bool SupportsVersionSelection =>
        ModuleUpdater.SupportsVersionSelection(
            Key);

    public bool CanPin =>
        Key != "openvpn";

    public string PinButtonText =>
        Pinned
            ? "Снять закрепление"
            : "Закрепить текущую версию";

    public string RollbackButtonText =>
        CanRollback
            ? $"Откатить на {PreviousVersion}"
            : "Откат недоступен";

    private readonly string status;
    private UpdateProgress? update;
    public string Status => update?.Status ?? status;
    public double UpdatePercent => update?.Percent ?? 0;
    public bool UpdateIndeterminate => update?.Indeterminate ?? false;
    public bool ShowProgress => update != null && update.Phase is not (UpdateProgressPhase.Failed or UpdateProgressPhase.Cancelled);
    public bool UpdateActive=>update!=null&&update.Phase is not (UpdateProgressPhase.Completed or UpdateProgressPhase.Failed or UpdateProgressPhase.Cancelled);
    public string DownloadSpeed => update is { Phase: UpdateProgressPhase.Downloading, BytesPerSecond: > 0 } p
        ? p.BytesPerSecond >= 1024 * 1024 ? $"{p.BytesPerSecond / (1024 * 1024):0.0} МБ/с"
        : p.BytesPerSecond >= 1024 ? $"{p.BytesPerSecond / 1024:0.0} КБ/с" : $"{p.BytesPerSecond:0} Б/с" : "";
    public string UpdateDetails => update is { Phase: UpdateProgressPhase.Downloading } p
        ? p.TotalBytes is > 0 ? $"{p.Bytes / 1048576d:0.0} / {p.TotalBytes / 1048576d:0.0} МБ"
        : $"{p.Bytes / 1048576d:0.0} МБ · размер неизвестен" : Status;
    public void ApplyProgress(UpdateProgress value)
    {
        if (value.Kind == ModuleUpdateKind.Standard && value.Version.Length > 0 &&
            value.Version != (Check.Release?.Version ?? Installed)) return;
        if (value.Key != Key || update != null && (value.Operation < update.Operation ||
            value.Operation == update.Operation && value.Sequence <= update.Sequence)) return;
        update = value;
        foreach (var property in new[] { nameof(Status), nameof(UpdatePercent), nameof(UpdateIndeterminate),
            nameof(ShowProgress), nameof(UpdateActive), nameof(DownloadSpeed), nameof(UpdateDetails) }) OnPropertyChanged(property);
    }

    private bool selected;

    public bool Selected
    {
        get => selected;

        set =>
            SetProperty(
                ref selected,
                value && CanSelectUpdate);
    }

    public ModuleRow(
        ModuleCheck check,
        bool pinned,
        bool checkedAlready = true,
        string previousVersion = "")
    {
        Check = check;
        Pinned = pinned;
        PreviousVersion = previousVersion;

        if(pinned)
        {
            status =
                $"Версия {Installed} закреплена";
        }
        else if(!checkedAlready)
        {
            status =
                "Ожидает проверки";
        }
        else
        {
            status =
                check.Status;
        }

        Selected =
            CanSelectUpdate;
    }
}
