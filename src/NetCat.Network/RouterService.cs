using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;

namespace NetCat.Network;
public sealed record RuntimeSnapshot(Guid? ActiveProfileId,int ListenPort,int LatencyPort,int HealthSourcePort,bool TunActive,bool VpnRequested,bool RequiresXray,bool RouterRequested = false);
public sealed class RouterService : IDisposable, IRouterRuntime
{
    private readonly string bin, runtime;
    public RouterService(string bin, string runtime)
    {
        this.bin = bin; this.runtime = runtime;
        // ERR-10f: observer-ошибки обоих хостов (sing-box/xray) — в diagnostic.log с причиной.
        core.LogObserverErrors("sing-box", line => Log?.Invoke(line));
        xray.LogObserverErrors("Xray", line => Log?.Invoke(line));
        Tor=new(Path.Combine(bin,"tor"),Path.Combine(runtime,"tor"));
        Tor.Log=line=>Log?.Invoke(line);
        core.ResourcePressureDetected+=SignalResourcePressure;xray.ResourcePressureDetected+=SignalResourcePressure;
        Tor.Changed+=snapshot=>{if(snapshot.State==TorState.Error&&TorConnectionDiagnostics.ResourcePressure(snapshot.LastFailure))SignalResourcePressure();};
        Tor.AvailabilityLost+=()=>{
            if(!UsesBuiltInTor)return;
            for(int i=0;i<3;i++)endpointCircuit.RecordNativeFailure("owned-tor-unavailable");
            if(!Reconfiguring)DependencyLost?.Invoke();
        };
        Tor.BecameReady+=()=>{
            if(UsesBuiltInTor){endpointCircuit.Reset();if(!Reconfiguring)DependencyLost?.Invoke();}
        };
        endpointCircuit.Log = line => Log?.Invoke(line);
        OpenVpn = new(Path.Combine(bin, "openvpn", "openvpn.exe"), Path.Combine(runtime, "openvpn"));
        core.Exited += (pid, code) =>
        {
            // ProcessHost suppresses intentional stops and replaced children.
            // Preserve the native exit reason before a later observation/retry
            // replaces it with the much less specific "TUN missing" symptom.
            if (pid != core.Id || Reconfiguring || !routerRequested) return;
            Log?.Invoke($"MAIN_CORE_EXIT pid={pid} code={code} hex=0x{code:X8} session={SessionRevision} unexpected=true");
            Changed?.Invoke();
            // T25: быстрый ретрай — триггер на process exit (exit code для
            // классификатора координатора; длительность жизни процессом
            // классифицирует координатор по своим часам).
            MainCoreExited?.Invoke(code);
            // A disruption is a reason to notify, never to terminate an unrelated app.
            MediaStall.RecordDisruption("core-exit");
        };
        xray.Exited += (pid, _) =>
        {
            // ProcessHost owns this exact child; queued exits from a replaced
            // child and intentional reconfiguration must not signal a loss.
            if (pid != xray.Id || Reconfiguring || !VpnRequested || !requiresXray) return;
            Log?.Invoke("XRAY_PROCESS unexpected_exit");
            DependencyLost?.Invoke();
        };
        resources=NetCatResourceManager.Current.RegisterWeak(this,"Маршрутизация NetCat",
            [NetCatResourceKind.ComponentScope,NetCatResourceKind.Listener,NetCatResourceKind.Socket,NetCatResourceKind.PortLease,NetCatResourceKind.DnsProxySessions,NetCatResourceKind.RouteScope],
            static owner=>owner.Running||(owner.openVpnSidecar?.Running==true)||owner.OpenVpn.IsRunning||owner.Tor.Snapshot.State is not (TorState.Off or TorState.Error),
            static(owner,expected,includeActive,ct)=>owner.CleanupOwnedResourcesAsync(expected,includeActive,ct),0);
    }
    private readonly NetCatResourceManager.Registration resources;
    private int resourcePressureObserved;
    private CancellationTokenSource resourceOperations=new();
    public event Action? ResourcePressureDetected;
    private void SignalResourcePressure()
    {
        if(Interlocked.Exchange(ref resourcePressureObserved,1)!=0)return;
        try{resourceOperations.Cancel();}catch(ObjectDisposedException){}
        ResourcePressureDetected?.Invoke();
    }
    public void ResetResourceFailures()
    {
        var previous=Interlocked.Exchange(ref resourceOperations,new());
        try{previous.Cancel();}catch(ObjectDisposedException){}
        try{previous.Dispose();}catch(ObjectDisposedException){}
        Interlocked.Exchange(ref resourcePressureObserved,0);
    }
    public async Task CaptureResourceDiagnosticAsync(string stage,CancellationToken ct)
    {
        if(stage is not ("before" or "after"))throw new ArgumentException("Invalid snapshot stage.");
        var owners=NetCatResourceManager.Current.Snapshot().SelectMany(r=>r.NativePids??[]).Distinct();
        var snapshot=SocketOwnerInventory.Capture(owners);var folder=Path.Combine(runtime,"resource-diagnostics");PrivateFiles.ProtectDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder,DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")+"-"+stage+".json"),System.Text.Json.JsonSerializer.Serialize(snapshot),ct).ConfigureAwait(false);
    }
    public async Task CleanupResourcePressureAsync(CancellationToken ct)
    {
        try{resourceOperations.Cancel();}catch(ObjectDisposedException){}
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            SessionRevision++;resources.SetGeneration(SessionRevision);
            // Preserve the independent OpenVPN process and its sidecar.
            await StopIndependentlyAsync(()=>core.StopAsync(),()=>xray.StopAsync(),()=>Tor.StopAsync()).ConfigureAwait(false);
            ClearRuntimeState(true);
        }
        finally{gate.Release();Changed?.Invoke();}
        if(!OpenVpn.IsRunning)await CleanupOwnedResourcesAsync(SessionRevision,false,ct).ConfigureAwait(false);
    }
    private readonly ProcessHost core = new(), xray = new();
    private RoutingTraceCapture? routingTrace;
    public string? RoutingTracePath => routingTrace?.Path;
    public void EnableRoutingTrace() => routingTrace ??= new RoutingTraceCapture(runtime);
    private readonly SemaphoreSlim gate = new(1);
    private readonly SemaphoreSlim probes = new(2);
    public NetworkSnapshot? ActivePhysical { get; private set; }
    public long NetworkRevision { get; private set; }
    public string RecoveryStatus { get; private set; } = "";
    private bool networkRefresh;
    private NetworkSnapshot? coordinatorBinding;
    private AppSettings activeSettings = new();
    public Func<string, NetworkSnapshot> CaptureBinding { get; init; } = name => PhysicalNetwork.ResolveCurrentBinding(name);
    public long SessionRevision { get; private set; }
    private bool logsAttached, requiresXray,gatewayEventsAttached;
    private OpenVpnSidecar? openVpnSidecar;
    private GuardedDirectGateway? guardedDirect;
    private GuardedVpnGateway? guardedVpn;
    private StuckDialWatchdog? stuckDialWatchdog;
    private MediaStallWatchdog? mediaStallWatchdog;
    // T7: traffic-prioritization hosting cohort for the ACTIVE config (null = OFF).
    // Rebuilt on every apply; the previous cohort stays alive until the new core owns
    // its new return listener, so a rollback can restore a priority-ON config.
    private PriorityRuntime? priorityRuntime;
    // T7 test seam (brief Step 1): BulkRelay construction goes through this factory;
    // the rollback test throws here on bind.
    public Func<TokenBucket, int, string?, BulkRelay>? BulkRelayFactory { get; init; }
    // T7 sizing (rulings 3/6 + T5 chunk contract): BulkRelay reads 16 KiB chunks and
    // TryConsume(n) can never afford n > capacityBytes — every hosted bucket capacity
    // stays well above 16 KiB. The PI loop's capacity bound uses a fixed conservative
    // default (r9: a ProfileTrafficProbe per apply is too heavy); capacityBytes=0
    // (constant-budget degraded mode) is a deliberate fallback, never the hosting default.
    private const double PriorityBucketCapacityBytes = 65_536;            // 64 KiB ≥ 16 KiB
    private const double PriorityLinkCapacityBytesPerSecond = 12_500_000; // 100 Mbit/s conservative default
    private const double PriorityBackgroundInitialRate = 1_000_000;       // default guarantee: 8 Mbit/s = 1 MB/s
    private static readonly TimeSpan PriorityTickInterval = TimeSpan.FromSeconds(3); // rate-limit contract: 3-5 s
    public event Action<int>? StuckDialRecovery;
    public void NotifyWatchdogReconcileCompleted() { stuckDialWatchdog?.NotifyReconcileCompleted(); mediaStallWatchdog?.Heartbeat(); }
    // A core error cannot identify a stalled Discord session. Notify only.
    private MediaStallWatchdog MediaStall => mediaStallWatchdog ??= new MediaStallWatchdog
    {
        Log = l => Log?.Invoke(l),
        Notify = l => Log?.Invoke(l),
    };
    private CorporateDnsGuard? corporateDns;
    private bool invalidateInternalPorts;
    private readonly HashSet<int> retiredVpnReturns = [];
    private readonly VpnEndpointCircuit endpointCircuit = new();
    private string? endpointTransportFingerprint;
    private Profile? activeFrontProfile;
    public FrontProxyCheck LastFrontProxyCheck { get; private set; } = FrontProxyCheck.Direct;
    private readonly CorporateDomainGuard domainGuard = new();
    public CorporateDomainGuard DomainGuard => domainGuard;
    private readonly object gatewayLock = new();
    // Standalone callers retain the guarded contract until intent is supplied.
    // RuntimeCoordinator always publishes authoritative ON/OFF before routing.
    private volatile bool openVpnRoutingRequested = true;
    private volatile bool openVpnOwnershipReleasePending;
    public bool OpenVpnGatewayReady => !openVpnOwnershipReleasePending && (openVpnSidecar?.Running == true || (!IsRunning && !OpenVpn.IsRunning));
    public void InvalidateOpenVpnOverlay() => openVpnSidecar?.Invalidate();
    public bool OpenVpnOverlayReady => openVpnSidecar?.Active == true;
    public event Action? OpenVpnOverlayLost;
    public void SetOpenVpnIntent(bool enabled)
    {
        // Fast, in-memory intent publication. Ownership files and adapter
        // inspection belong to the serialized worker, never a UI click.
        openVpnRoutingRequested=enabled;domainGuard.SetEnabled(enabled);
        guardedDirect?.SetProtectionEnabled(enabled);
        if(openVpnSidecar is {} sidecar)sidecar.RoutingRequested=enabled;
    }
    public void PrepareDomainOwnership(AppSettings settings)
    {
        lock (gatewayLock)
        {
            domainGuard.Prepare(settings);
            corporateDns?.Prepare(settings);
            guardedDirect?.Update(settings, OpenVpn.Link, OpenVpnOwnership.Build(settings, OpenVpn.Link));
        }
    }
    public void PrepareDomainOwnership(AppSettings settings, bool openVpnRequested)
    {
        lock (gatewayLock)
        {
            openVpnRoutingRequested = openVpnRequested;
            if (openVpnRequested) openVpnOwnershipReleasePending = false;
            domainGuard.SetEnabled(openVpnRequested);
            guardedDirect?.SetProtectionEnabled(openVpnRequested);
            if (openVpnSidecar != null)
            {
                openVpnSidecar.RoutingRequested = openVpnRequested;
                // Existing main processes watch these rule-set files. Releasing
                // automatic domains/prefixes does not restart main VPN or TUN.
                if (!openVpnRequested)
                {
                    try { openVpnSidecar.RememberRoutes(settings); openVpnOwnershipReleasePending = false; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Keep UI intent/cancellation usable. The coordinator's
                        // existing overlay retry handles locked ownership files.
                        openVpnOwnershipReleasePending = true;
                        Log?.Invoke("OPENVPN_OFF release=pending error=" + ProcessHost.Redact(ex.Message));
                    }
                }
            }
            PrepareDomainOwnership(settings);
        }
    }
    public void PrepareDomainOwnership(AppSettings settings, Func<bool> openVpnRequested)
    {
        lock (gatewayLock) PrepareDomainOwnership(settings, openVpnRequested());
    }
    private OpenVpnSidecar GatewaySidecar
    {
        get
        {
            lock (gatewayLock)
            {
            if (openVpnSidecar != null) return openVpnSidecar;
            GuardedDirectGateway? nextDirect = null; CorporateDnsGuard? nextDns = null;
            GuardedVpnGateway? nextVpn = null; OpenVpnSidecar? nextSidecar = null;
            try
            {
                nextDirect = new(domainGuard);
                nextDirect.SetProtectionEnabled(openVpnRoutingRequested);
                nextDns = new(domainGuard, AllocateInternalPort);
                nextVpn = new(domainGuard, endpointCircuit);
                nextVpn.Start(PortStartup.Distinct(AllocateInternalPort,
                    nextDns.DirectReturnPort, nextDns.VpnReturnPort, nextDns.DirectPort, nextDns.VpnPort, nextDirect.Port, nextVpn.Port));
                nextSidecar = new(SingBox, Path.Combine(runtime, "openvpn-gateway"), OpenVpn.DestinationLeases, AllocateInternalPort);
            }
            catch
            {
                try { nextSidecar?.Dispose(); }
                finally { nextVpn?.Dispose(); nextDns?.Dispose(); nextDirect?.Dispose(); }
                throw;
            }
            // Publish one complete cohort. A failed constructor must not leave
            // a listener without its accept loop or poison the next attempt.
            guardedDirect = nextDirect; corporateDns = nextDns; guardedVpn = nextVpn; openVpnSidecar = nextSidecar;
            openVpnSidecar.Log = line => Log?.Invoke(line);
            // NET-2a: перезапуски циклов DNS-защиты (с причиной) — в общий лог.
            corporateDns.Log = line => Log?.Invoke(line);
            // NET-3c: крахи accept-цикла и сбои обслуживания direct-гейтвея — в общий лог.
            guardedDirect.Log = line => Log?.Invoke(line);
            openVpnSidecar.OwnershipPrepared = (settings,link,ownership) => { domainGuard.Prepare(settings); corporateDns.Prepare(settings); guardedDirect.Update(settings,link,ownership); };
            openVpnSidecar.RoutingRequested = openVpnRoutingRequested;
            OpenVpn.CandidateGenerationPrepared += guardedDirect.Candidate;
            OpenVpn.CandidateGenerationInvalidated += guardedDirect.ClearCandidate;
            openVpnSidecar.ProcessExited += (_, _) => OpenVpnOverlayLost?.Invoke();
            if(!gatewayEventsAttached)
            {
                OpenVpn.ProcessExited += (_, _) => _ = DeactivateLostOpenVpnAsync();
                OpenVpn.LinkChanged += () => { openVpnSidecar?.Invalidate(); OpenVpnOverlayLost?.Invoke(); };
                gatewayEventsAttached=true;
            }
            return openVpnSidecar;
            }
        }
    }
    private async Task DeactivateLostOpenVpnAsync()
    {
        try { if (openVpnSidecar != null) await openVpnSidecar.DeactivateAsync(() => !OpenVpn.IsRunning).ConfigureAwait(false); }
        catch (Exception ex) { Log?.Invoke("OPENVPN_SIDECAR deactivate_error=" + ex.Message); }
    }
    public Task ApplyOpenVpnOverlayAsync(AppSettings settings, OpenVpnLink? link, CancellationToken ct)
        => ApplyOpenVpnOverlayAsync(settings, link, () => true, ct);
    public Task ApplyOpenVpnOverlayAsync(AppSettings settings, OpenVpnLink? link, Func<bool> stillCurrent, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (gatewayLock)
        {
            if (link == null && openVpnSidecar == null)
            {
                if (!stillCurrent()) throw new OperationCanceledException("Состояние OpenVPN изменилось.");
                return Task.CompletedTask;
            }
            return GatewaySidecar.ApplyAsync(settings, link, ct, stillCurrent);
        }
    }
    public OpenVpnService OpenVpn { get; }
    internal GuardedDirectGateway? DirectGatewayForDiagnostics=>guardedDirect;
    public TorService Tor {get;}
    public async Task EnsureTorAsync(AppSettings settings,NetworkSnapshot physical,CancellationToken ct)
    {
        if(!settings.Tor.Enabled)return;
        try{await Tor.StartAsync(settings.Tor,physical,ct).ConfigureAwait(false);}
        catch(Exception error)when(error is IOException or InvalidDataException or UnauthorizedAccessException)
        {Log?.Invoke("TOR_START rejected=true failClosed=true errorClass="+error.GetType().Name);}
    }
    public Task RestartTorAsync(AppSettings settings,NetworkSnapshot physical,CancellationToken ct)=>settings.Tor.Enabled?Tor.RestartAsync(settings.Tor,physical,ct):Task.CompletedTask;
    public string DependencyName=>UsesBuiltInTor&&!Tor.Snapshot.IsReady?"tor":"xray";
    public bool UsesBuiltInTor=>torOnlyActive||activeFrontProfile?.FrontProxy.IsBuiltInTor==true;
    private bool torOnlyActive;
    public TorRoutingMode ConnectionMode=>TorRoutingPolicy.Mode(VpnRequested,UsesBuiltInTor);
    public string ActiveTransportLabel=>UsesBuiltInTor?"встроенный Tor":activeFrontProfile?.FrontProxy.Mode switch
    {FrontProxyMode.Socks5=>"внешний SOCKS5",FrontProxyMode.HttpConnect=>"внешний HTTP CONNECT",_=>"прямое подключение к VPN"};
    public bool VpnRequested { get; private set; }
    private bool routerRequested;
    public Guid? ActiveProfileId { get; private set; }
    public bool ZapretAvailable { get; set; }
    public bool Running => core.Running;
    public bool IsRunning => Running;
    public bool VpnRunning => VpnRequested && core.Running && DependenciesHealthy;
    public bool DependenciesHealthy => (!requiresXray || xray.Running)&&(!UsesBuiltInTor||Tor.Snapshot.IsReady);
    public bool AwaitingTransport => Running && (!requiresXray || xray.Running) && UsesBuiltInTor && !Tor.Snapshot.IsReady;
    public event Action? DependencyLost;
    public int ListenPort { get; private set; }
    public int LatencyPort { get; private set; }
    public int HealthSourcePort { get; private set; }
    public bool TunActive { get; private set; }
    public bool Reconfiguring { get; private set; }
    private string? activeConfigFingerprint;
    public string? ActiveConfigFingerprint => activeConfigFingerprint;
    public int StartCount { get; private set; }
    // T25: переопределение stack tun-inbound (gvisor-fallback по счётчику
    // TUN-failed); null = «mixed» (дефолт). Входит в config fingerprint —
    // переключение стека вызывает рестарт, а не пропускается по совпадению.
    public string? TunStackOverride { get; set; }

    public static string ComputeConfigFingerprint(AppSettings settings, NetworkSnapshot? physical, Profile? mainProfile, OpenVpnLink? openVpnLink, string? tunStack = null)
    {
        var desired = new DesiredRuntimeState { MainVpnEnabled = mainProfile != null, TorEnabled=settings.Tor.Enabled,TunEnabled = settings.Tun,
            SelectedVpnProfileId = mainProfile?.Id ?? settings.MainProfileId, OpenVpnEnabled = openVpnLink != null,
            SelectedOpenVpnProfileId = settings.OpenVpnProfileId };
        var effective = EffectiveRuntimeConfigBuilder.Build(settings, desired, physical, openVpnLink?.LearnedRoutes);
        return $"{effective.VpnProfileId}|{effective.TunEnabled}|{effective.PhysicalBindingFingerprint}|{effective.RoutingRulesFingerprint}|{effective.DnsPolicyFingerprint}|{effective.OpenVpnEnabled}|{effective.LearnedOpenVpnRoutesFingerprint}|{tunStack ?? "mixed"}";
    }

    public Task EnsureRunningAsync(AppSettings settings, NetworkSnapshot physical, string reason, CancellationToken ct)
        => EnsureRunningAsync(settings, physical, true, reason, ct);

    public async Task EnsureRunningAsync(AppSettings settings, NetworkSnapshot physical, bool mainVpnEnabled, string reason, CancellationToken ct)
    {
        var profile = mainVpnEnabled ? settings.Profiles.FirstOrDefault(p => p.Id == settings.MainProfileId && !p.IsOpenVpn)
            ?? throw new InvalidOperationException("Выберите основной VPN-профиль.") : null;
        var targetFingerprint = ComputeConfigFingerprint(settings, physical, profile, OpenVpn.Link, TunStackOverride);

        if (reason != "restart-structural-tun" && Running && (DependenciesHealthy||AwaitingTransport) && !Reconfiguring && activeConfigFingerprint == targetFingerprint)
        {
            return;
        }

        await SetVpnAsync(settings, true, ct, reason: reason, physical: physical, mainVpnEnabled: mainVpnEnabled);
        activeConfigFingerprint = targetFingerprint;
        StartCount++;
    }

    public async Task EnsureStoppedAsync(CancellationToken ct)
    {
        await StopRouterAsync(ct).ConfigureAwait(false);
        await Tor.StopAsync().ConfigureAwait(false);
    }

    private async Task StopRouterAsync(CancellationToken ct)
    {
        if (routerRequested || Running || VpnRequested)
            await SetVpnAsync(JsonSettings.Clone(activeSettings), false, ct, reason: "stop").ConfigureAwait(false);
        if (!Running && !OpenVpn.IsRunning && openVpnSidecar != null)
            await openVpnSidecar.DeactivateAsync(() => !Running && !OpenVpn.IsRunning).ConfigureAwait(false);
    }

    public async Task SuspendModuleAsync(string key, CancellationToken ct)
    {
        if (key == "sing-box" && openVpnSidecar != null)
            await openVpnSidecar.DeactivateAsync().ConfigureAwait(false);
        await StopRouterAsync(ct).ConfigureAwait(false);
        // Geodata is loaded by the router. Tor owns neither database nor the TUN.
        if (key is not ("geoip" or "geosite")) await Tor.StopAsync().ConfigureAwait(false);
    }

    public async Task RefreshPhysicalAsync(AppSettings settings, NetworkSnapshot physical, string reason, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            coordinatorBinding = physical;
            SessionRevision++;resources.SetGeneration(SessionRevision);
            await ReconfigureInternal(settings, ct, reason: reason);
            activeSettings = JsonSettings.Clone(settings);
            activeConfigFingerprint = ComputeConfigFingerprint(settings, physical, settings.Profiles.FirstOrDefault(p => p.Id == ActiveProfileId), OpenVpn.Link, TunStackOverride);
        }
        finally { coordinatorBinding = null; gate.Release(); }
    }
    public event Action<string>? Log;
    public event Action? Changed;
    // T25: неожиданное завершение ядра sing-box (фильтр pid/Reconfiguring —
    // в обработчике core.Exited выше); аргумент — exit code.
    public event Action<int>? MainCoreExited;
    public Action<ProcessHost,string,string[]>? StartProcessOverride { get; init; }
    public Func<Profile,AppSettings,CancellationToken,Task<DelayResult>>? PreflightOverride {get;init;}
    public Func<int> AllocatePort {get;init;} = OpenVpnService.FreePort;
    public Func<int> AllocateTcpUdpPort {get;init;} = OpenVpnService.FreeTcpUdpPort;
    public Func<int> AllocateInternalPort {get;init;} = OpenVpnService.FreeTcpUdpPort;
    // port-audit phase 3 §5.3: bindability ground truth (WinNAT/HNS reservations have no
    // owning PID — the Owner-table check alone is blind to them). Same seam pattern as
    // StartProcessOverride/PreflightOverride above; default = exclusive-bind probe.
    // (lambda, not method group: the optional probe param blocks Func<int,bool> conversion — CS0123)
    public Func<int,bool> BindableProbe {get;init;} = port => PortAllocator.IsBindableTcp(port);
    private void StartCore(string config) { if(StartProcessOverride is {} start) start(core,SingBox,["run","-c",config]); else core.Start(SingBox,["run","-c",config]); }
    private void ClearRuntimeState(bool clearRequest)
    {
        DisposePriorityCohort(Interlocked.Exchange(ref priorityRuntime, null));
        ActiveProfileId=null; ListenPort=LatencyPort=HealthSourcePort=0; TunActive=false; requiresXray=false;torOnlyActive=false;
        activeFrontProfile=null; LastFrontProxyCheck=FrontProxyCheck.Direct;
        activeConfigFingerprint = null;
        if(clearRequest) { routerRequested=false; VpnRequested=false; ActivePhysical=null; RecoveryStatus=""; }
    }
    public RuntimeSnapshot CaptureRuntime() => new(ActiveProfileId,ListenPort,LatencyPort,HealthSourcePort,TunActive,VpnRequested,requiresXray,routerRequested);
    public ActiveTrafficStamp CaptureTrafficStamp() => new(ActiveProfileId, SessionRevision, NetworkRevision, core.Id, TunActive && VpnRunning && !Reconfiguring);
    public async Task<ActiveTrafficTest> TestActiveTrafficAsync(CancellationToken ct,
        Func<CancellationToken, Task<TrafficTestResult>>? measure = null)
    {
        ct.ThrowIfCancellationRequested();
        var stamp = CaptureTrafficStamp();
        if(!stamp.TunActive || stamp.ProfileId == null)
            return new(stamp, null, "VPN/TUN не готов");
        var result = await (measure?.Invoke(ct) ?? SystemTrafficProbeWorker.MeasureAsync(runtime, ct)).ConfigureAwait(false);
        return new ActiveTrafficTest(stamp, result).Validate(CaptureTrafficStamp());
    }
    private void RestoreRuntime(RuntimeSnapshot snapshot)
    {
        ActiveProfileId=snapshot.ActiveProfileId; ListenPort=snapshot.ListenPort; LatencyPort=snapshot.LatencyPort;
        HealthSourcePort=snapshot.HealthSourcePort; TunActive=snapshot.TunActive; VpnRequested=snapshot.VpnRequested; requiresXray=snapshot.RequiresXray; routerRequested=snapshot.RouterRequested;
    }
    public string SingBox => Path.Combine(bin, "sing-box", "sing-box.exe");
    public async Task SetVpnAsync(AppSettings s, bool enabled, CancellationToken ct = default, string reason = "vpn-toggle", NetworkSnapshot? physical = null, bool? mainVpnEnabled = null)
    {
        SessionRevision++;resources.SetGeneration(SessionRevision);
        await gate.WaitAsync(ct);
        var old = VpnRequested; var oldRouterRequested=routerRequested; var previous=CaptureRuntime();
        try
        {
            coordinatorBinding = physical;
            routerRequested = enabled;
            VpnRequested = enabled && (mainVpnEnabled ?? true);
            await ReconfigureInternal(s, ct, previous, reason: reason);
            activeSettings = JsonSettings.Clone(s);
            if (enabled)
            {
                var profile = s.Profiles.FirstOrDefault(p => p.Id == s.MainProfileId && !p.IsOpenVpn);
                activeConfigFingerprint = ComputeConfigFingerprint(s, ActivePhysical, profile, OpenVpn.Link);
            }
            else
            {
                activeConfigFingerprint = null;
            }
        }
        catch { routerRequested = core.Running && oldRouterRequested; VpnRequested = core.Running && old; Changed?.Invoke(); throw; }
        finally { coordinatorBinding = null; gate.Release(); }
    }
    public async Task ApplyAsync(AppSettings s, CancellationToken ct = default, string reason = "apply")
    {
        SessionRevision++;resources.SetGeneration(SessionRevision);
        await gate.WaitAsync(ct); try { await ReconfigureInternal(s, ct, reason: reason); activeSettings=JsonSettings.Clone(s); } finally { gate.Release(); }
    }
    private int[] InternalPorts(AppSettings settings) => [settings.SocksPort, ListenPort, LatencyPort, HealthSourcePort,
        guardedDirect?.Port ?? 0, guardedVpn?.Port ?? 0, guardedVpn?.ReturnPort ?? 0,
        corporateDns?.DirectPort ?? 0, corporateDns?.VpnPort ?? 0, corporateDns?.DirectReturnPort ?? 0, corporateDns?.VpnReturnPort ?? 0,
        openVpnSidecar?.Gateway.SocksPort ?? 0, openVpnSidecar?.Gateway.DnsPort ?? 0];
    private int[] OwnedProcessIds() => [core.Id, xray.Id, openVpnSidecar?.ProcessId ?? 0,Tor.Snapshot.ProcessId];
    public async Task<FrontProxyCheck> CheckFrontProxyAsync(CancellationToken ct)
    {
        var profile = activeFrontProfile; var physical = ActivePhysical;
        if (profile?.FrontProxy.Enabled != true) return FrontProxyCheck.Direct;
        if (physical == null) return new(FrontProxyHealth.Unavailable,false,false,"Нет подтверждённого физического подключения к промежуточному прокси.");
        try
        {
            if(profile.FrontProxy.IsBuiltInTor&&!Tor.Snapshot.IsReady)
                return LastFrontProxyCheck=new(FrontProxyHealth.Unavailable,false,false,Tor.Snapshot.Detail);
            if (!profile.FrontProxy.IsBuiltInTor && TunActive && profile.FrontProxy.IsLoopback &&
                !FrontProxyRuntime.ResolveLocalProcessPath(profile.FrontProxy, OwnedProcessIds()).Equals(profile.FrontProxy.EffectiveProcessPath,StringComparison.OrdinalIgnoreCase))
                return LastFrontProxyCheck = new(FrontProxyHealth.RecursionRejected,true,false,"Программа локального прокси изменилась. Проверьте путь в настройках профиля; прямой обход VPN не выполняется.");
            return LastFrontProxyCheck = await FrontProxyProbe.CheckAsync(profile,physical,activeSettings.DirectDns,ct).ConfigureAwait(false);
        }
        catch(FrontProxyUnavailableException error) { return LastFrontProxyCheck = error.Result; }
    }
    private async Task ReconfigureInternal(AppSettings s, CancellationToken ct, RuntimeSnapshot? previous = null, string reason = "manual")
    {
        Reconfiguring = true; Changed?.Invoke();
        Log?.Invoke($"ROUTER_RECONFIG reason={reason}");
        var requested=VpnRequested; var requestedRouter=routerRequested;
        previous ??= CaptureRuntime();
        try {
            // OFF must remain usable when no new sockets can be allocated.
            // A retry from a previous start must not run before the stop path.
            if (!requestedRouter)
            {
                await ReconfigureCore(s, ct, previous);
                return;
            }
            await PortStartup.RetryAsync(async attempt=>{
            InternalReturnPorts? candidate = null;
            if(invalidateInternalPorts && corporateDns != null)
            {
                // A free-port probe is not a lease. Invalidate the entire failed
                // return allocation before generating the next runtime config.
                var dnsPorts = corporateDns.PlanReturnPorts(AllocateInternalPort, s.SocksPort, ListenPort, LatencyPort,
                    openVpnSidecar?.Gateway.SocksPort ?? 0, openVpnSidecar?.Gateway.DnsPort ?? 0);
                var vpnPort = guardedVpn?.ReturnPort ?? 0;
                if(guardedVpn != null)
                {
                    vpnPort = PortStartup.Distinct(AllocateInternalPort,retiredVpnReturns
                        .Concat([guardedVpn.ReturnPort, dnsPorts.Direct, dnsPorts.Vpn, s.SocksPort]).Select(p=>(int?)p).ToArray());
                }
                candidate = new(dnsPorts, vpnPort);
                Log?.Invoke($"INTERNAL_PORT_REALLOCATE attempt={attempt+1} phase=prepared direct={dnsPorts.Direct} vpn={dnsPorts.Vpn}");
            }
            try { routerRequested=requestedRouter; VpnRequested=requested;await ReconfigureCore(s,ct,previous,candidate);return true; }
            catch(Exception e) when(e is PortCollisionException || e is SocketException se && se.SocketErrorCode==SocketError.AddressAlreadyInUse)
            { invalidateInternalPorts=true;throw; }
        },ct); }
        finally { Reconfiguring = false; Changed?.Invoke(); }
    }
    private sealed record InternalReturnPorts(CorporateDnsGuard.ReturnPorts Dns, int Vpn);
    private async Task ReconfigureCore(AppSettings s, CancellationToken ct,RuntimeSnapshot previousState, InternalReturnPorts? candidate = null)
    {
        if (!logsAttached)
        {
            core.Line += line => {
                ObserveEndpointFailure(line);
                stuckDialWatchdog ??= new StuckDialWatchdog(count => { ResetResourceFailures(); activeConfigFingerprint = null; StuckDialRecovery?.Invoke(count); })
                { Log = l => Log?.Invoke(l), Notify = l => Log?.Invoke(l) };
                stuckDialWatchdog.GuardedPort = guardedVpn?.Port ?? 0;   // перецелка на каждой строке; SetPort чистит буфер только при смене
                stuckDialWatchdog.Feed(line);
                MediaStall.Observe(line);// T26 C3: широкая EACCES-волна (любой bind/connect forbidden) — детект media-stall
                if (routingTrace?.Capture(line) != true) Log?.Invoke("sing-box: " + line);
            };
            xray.Line += line => Log?.Invoke("Xray: " + line);
            OpenVpn.Log += line => Log?.Invoke("OpenVPN: " + line);
            OpenVpn.Warning += line => Log?.Invoke("OpenVPN: " + line);
            logsAttached = true;
        }
        // A local router can own TUN for OpenVPN without enabling a main VPN outbound.
        if (!routerRequested) { endpointCircuit.Reset(); endpointTransportFingerprint=null; activeFrontProfile=null; torOnlyActive=false; LastFrontProxyCheck=FrontProxyCheck.Direct; await core.StopAsync(); await xray.StopAsync(); if (!OpenVpn.Running && openVpnSidecar != null) await openVpnSidecar.DeactivateAsync(() => !OpenVpn.IsRunning); ClearRuntimeState(true); Changed?.Invoke(); return; }
        var physical = coordinatorBinding ?? await Task.Run(() => CaptureBinding(s.PhysicalInterface), ct);
        var stored = VpnRequested ? s.Profiles.FirstOrDefault(p => p.Id == s.MainProfileId && !p.IsOpenVpn) ?? throw new InvalidOperationException("Выберите основной VPN-профиль.") : null;
        var selected=stored==null?null:TorRoutingPolicy.VpnProfile(stored,s.Tor.Enabled);
        var torOnly=!VpnRequested&&s.Tor.Enabled;
        if(torOnly)
        {
            try{await Tor.StartAsync(s.Tor,physical,ct).ConfigureAwait(false);}
            catch(Exception error)when(error is IOException or UnauthorizedAccessException or InvalidDataException){Log?.Invoke("TOR_START rejected=true failClosed=true errorClass="+error.GetType().Name);}
            var front=Tor.FrontEndpoint();selected=TorRoutingPolicy.TorOnlyProfile(front.Port,front.Username,front.Password);
            s=JsonSettings.Clone(s);s.Tun=true;
        }
        if (selected != null) SettingsMigration.NormalizeCore(selected);
        var proxyCheck = selected == null || torOnly ? FrontProxyCheck.Direct : await FrontProxyRuntime.PrepareAsync(selected,s,physical,InternalPorts(s),OwnedProcessIds(),ct,Tor,prepareFailClosed:s.Tor.Enabled);
        if (s.TelegramSocks && !await SocksAvailableAsync(s.TelegramSocksHost,s.TelegramSocksPort,ct))
        {
            Log?.Invoke("Внешний SOCKS5 Telegram недоступен. Маршрут Telegram сохранён; автоматического перехода на VPN нет. Проверьте сервер или отключите внешний SOCKS5.");
        }
        OpenVpnRouteJournal.CheckPath(runtime); PrivateFiles.ProtectDirectory(runtime);
        var gateway = GatewaySidecar;
        domainGuard.Prepare(s);
        corporateDns?.Prepare(s);
        if (!gateway.Running)
        {
            try { await gateway.ApplyAsync(s, null, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log?.Invoke("OPENVPN_GATEWAY_REJECTING error=" + ProcessHost.Redact(ex.Message)); OpenVpnOverlayLost?.Invoke(); }
        }
        var localPort = s.SocksPort;
        int?[] reserved=[gateway.Gateway.SocksPort,gateway.Gateway.DnsPort,corporateDns!.DirectPort,corporateDns.VpnPort,
            corporateDns.DirectReturnPort,corporateDns.VpnReturnPort,guardedDirect!.Port,guardedVpn!.Port,guardedVpn.ReturnPort,
            candidate?.Dns.Direct, candidate?.Dns.Vpn, candidate?.Vpn];
        var owner = LocalListener.Owner(localPort);
        var selfOwned = core.Running && owner == core.Id;
        // Bindability, not just ownership: WinNAT/HNS-reserved ports have NO owning PID
        // (GetExtendedTcpTable → 0), so a free-looking port can still be forbidden (10013).
        // A real bind probe is the only ground truth. (port-audit design §5.3)
        bool blocked = reserved.Contains(localPort)
            || owner != 0 && !selfOwned                  // ≡ old condition: owner!=0 && (!core.Running || owner!=core.Id)
            || !selfOwned && !BindableProbe(localPort);  // new: forbidden → reallocate; never against a self-owned port
        if (blocked)
        {
            if (core.Running && ListenPort > 0 && ListenPort != s.SocksPort && !reserved.Contains(ListenPort)
                && LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, ListenPort)) == core.Id)
            {
                localPort = ListenPort; // session stability — no churn on every apply (CALL C3)
                Log?.Invoke($"Порт {s.SocksPort} недоступен. Сессия продолжает на 127.0.0.1:{localPort}.");
            }
            else
            {
                localPort = PortStartup.Distinct(AllocatePort, reserved);
                Log?.Invoke(owner != 0
                    ? $"Порт {s.SocksPort} занят другим процессом (PID {owner}). Для этой сессии выбран 127.0.0.1:{localPort}."
                    : $"Порт {s.SocksPort} зарезервирован системой или запрещён (Winsock 10013). Для этой сессии выбран 127.0.0.1:{localPort}.");
            }
        }
        int? bridge = selected?.Core == "Xray" ? PortStartup.Distinct(AllocateTcpUdpPort, reserved.Append(localPort).ToArray()) : null;
        int? latencyPort = null;
        if (selected != null) latencyPort = PortStartup.Distinct(AllocatePort,reserved.Concat([localPort,bridge]).ToArray());
        var healthPort = s.Tun && selected != null ? PortStartup.Distinct(AllocatePort,reserved.Concat([localPort,bridge,latencyPort]).ToArray()) : 0;
        bool ovpnRunning = OpenVpn.Running;
        if (!ovpnRunning)
        {
            var explicitOvpn = s.Rules.Where(r => r.Enabled && r.Target == RouteTarget.OpenVpn && r.Kind == RuleKind.IpCidr).Select(r => r.Value);
            var ovpnProf = s.Profiles.FirstOrDefault(p => p.Id == s.OpenVpnProfileId && p.IsOpenVpn);
            var learned = openVpnRoutingRequested ? ovpnProf?.LearnedRoutes ?? (IEnumerable<string>)Array.Empty<string>() : [];
            var blockedRoutes = explicitOvpn.Concat(learned).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var r in blockedRoutes)
            {
                Log?.Invoke($"Маршрут {r} требует OpenVPN, но OpenVPN отключён.");
            }
        }
        gateway.RememberRoutes(s, ovpnRunning ? OpenVpn.Link : null);
        guardedDirect!.Bind(physical);
        // T7: priority hosting is all-or-nothing BEFORE the config is built — Build
        // references the relays' OWN ports. Any failure inside this transaction disposes
        // the partial cohort and rethrows, so the last-good config stays active (the
        // rollback mirrors the start-failure catch below).
        PriorityRuntime? nextPriority = null;
        var previousPriority = priorityRuntime;
        // Rollback snapshots, hoisted: the start-failure catch below (and File.Move /
        // StartCore after it) reference them even when the transaction fails before
        // the snapshots were taken.
        var next = Path.Combine(runtime, "router.next.json");
        var active = Path.Combine(runtime, "router.json");
        var xrayFile = Path.Combine(runtime, "xray.json");
        string? old = null, oldXray = null;
        bool oldRunning = false, oldXrayRunning = false, previousTorOnly = false;
        Profile? previousFront = null;
        FrontProxyCheck previousFrontCheck = LastFrontProxyCheck;
        string? previousTransport = endpointTransportFingerprint;
        try
        {
            if (s.PriorityEnabled) nextPriority = StartPriorityRuntime(s, localPort, [.. reserved, localPort, bridge, latencyPort, healthPort]);
            var stableGateway = gateway.Gateway with { GuardedDirectPort = guardedDirect.Port, GuardedDirectUsername = guardedDirect.Username, GuardedDirectPassword = guardedDirect.Password,
                GuardedVpnPort=guardedVpn!.Port,VpnReturnPort=candidate?.Vpn ?? guardedVpn.ReturnPort,GuardedVpnUsername=guardedVpn.Username,GuardedVpnPassword=guardedVpn.Password,
                GuardedDirectDnsPort=corporateDns!.DirectPort,GuardedVpnDnsPort=corporateDns.VpnPort,DirectDnsReturnPort=candidate?.Dns.Direct ?? corporateDns.DirectReturnPort,VpnDnsReturnPort=candidate?.Dns.Vpn ?? corporateDns.VpnReturnPort };
            var config = await Task.Run(() => SingBoxConfig.Build(s, physical, selected, null, s.Tun, port: localPort, xrayPort: bridge, zapretRunning: ZapretAvailable, latencyPort: latencyPort, healthSourcePort: healthPort, geodataDirectory: bin, openVpnGateway: stableGateway, tunStack: TunStackOverride,
                priorityEnabled: s.PriorityEnabled, bulkReturnPort: nextPriority?.BulkReturnPort ?? 0, clashApiPort: nextPriority?.ClashApiPort ?? 0, clashApiSecret: nextPriority?.Secret, bulkEndpoints: nextPriority?.Endpoints, bulkRelayPort: nextPriority?.BackgroundRelay?.Port ?? 0), ct);
            routingTrace?.Configure(config);
            OpenVpnRouteJournal.CheckPath(next); OpenVpnRouteJournal.CheckPath(active);
            await File.WriteAllTextAsync(next, config.ToJsonString(JsonSettings.Options), ct);
            await ValidateAsync(next, ct);
            old = File.Exists(active) ? await File.ReadAllTextAsync(active, ct) : null;
            oldRunning = core.Running; oldXrayRunning = xray.Running;
            previousFront = activeFrontProfile; previousFrontCheck = LastFrontProxyCheck;
            previousTorOnly = torOnlyActive;
            previousTransport = endpointTransportFingerprint;
            oldXray = File.Exists(xrayFile) ? await File.ReadAllTextAsync(xrayFile, ct) : null;
            await core.StopAsync(); await xray.StopAsync(); LatencyPort = 0;
        }
        catch (Exception e)
        {
            DisposePriorityCohort(nextPriority);
            if (e is not OperationCanceledException && s.PriorityEnabled) Log?.Invoke("Приоритизация трафика не запустилась. Восстановлена предыдущая рабочая конфигурация. " + ProcessHost.Redact(e.Message));
            throw;
        }
        try
        {
            if (previousState.TunActive && StartProcessOverride == null) await TunnelInspection.WaitReleasedAsync(ct);
            if (bridge.HasValue) await StartXrayAsync(selected!, bridge.Value, physical, xray, Path.Combine(runtime, "xray.json"), ct, RuleValidation.Domains(s.LocalDomains));
            File.Move(next, active, true);
            StartCore(active);
            await WaitPortAsync(localPort, core, ct); ListenPort = localPort;
            if (latencyPort.HasValue) { await WaitPortAsync(latencyPort.Value, core, ct); LatencyPort = latencyPort.Value; }
            if (candidate != null)
            {
                // The old gateway targets remain unchanged until the complete
                // replacement core owns its new internal return listeners.
                await WaitPortAsync(candidate.Dns.Direct, core, ct);
                await WaitPortAsync(candidate.Dns.Vpn, core, ct);
                if (selected != null) await WaitPortAsync(candidate.Vpn, core, ct);
                retiredVpnReturns.Add(guardedVpn.ReturnPort);
                corporateDns.CommitReturnPorts(candidate.Dns);
                guardedVpn.SetReturnPort(candidate.Vpn);
                invalidateInternalPorts = false;
            }
            ActiveProfileId = VpnRequested?selected?.Id:null;
            var transport = selected == null ? "off" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes($"{selected.Id}|{selected.Core}|{selected.Host}|{selected.Port}|{selected.OutboundJson}|{System.Text.Json.JsonSerializer.Serialize(selected.FrontProxy,JsonSettings.Options)}|{physical.Name}|{physical.Address}")));
            if (endpointTransportFingerprint != transport) { endpointCircuit.Reset(); endpointTransportFingerprint = transport; }
            activeFrontProfile = selected == null ? null : JsonSettings.Clone(selected);
            torOnlyActive=torOnly;
            if(s.Tor.Enabled)Tor.ResetVpnPayload();
            if (activeFrontProfile != null)
            {
                activeFrontProfile.FrontProxy.RuntimeProcessPath=selected!.FrontProxy.RuntimeProcessPath;
                activeFrontProfile.FrontProxy.RuntimeServerAddress=selected.FrontProxy.RuntimeServerAddress;
                activeFrontProfile.FrontProxy.RuntimePort=selected.FrontProxy.RuntimePort;
                activeFrontProfile.FrontProxy.RuntimeUsername=selected.FrontProxy.RuntimeUsername;
                activeFrontProfile.FrontProxy.RuntimePassword=selected.FrontProxy.RuntimePassword;
            }
            LastFrontProxyCheck = proxyCheck;
            requiresXray = bridge.HasValue;
            HealthSourcePort = healthPort; TunActive = s.Tun; ActivePhysical = physical; NetworkRevision++; RecoveryStatus = "";
            Log?.Invoke($"Маршрутизатор запущен; физический адаптер: {physical.Name}; DNS: {physical.Dns}; OpenVPN: {(OpenVpn.Running ? "подключён" : "отключён")}");
            if(!s.Tor.Enabled&&Tor.Snapshot.State!=TorState.Off)await Tor.StopAsync().ConfigureAwait(false);
            // T7: commit the new cohort — the new core owns its new return listener and
            // clash_api. The previous cohort belonged to the replaced config (its return
            // listener died with the old core) and is disposed here, never on the failure
            // paths: a rolled-back config still needs its own cohort.
            priorityRuntime = nextPriority;
            if (nextPriority != null && s.PriorityItems.Any(i => !i.LimitMbit.HasValue))
                RunControlTicks(nextPriority);
            DisposePriorityCohort(previousPriority);
        }
        catch(Exception startError)
        {
            // T7: a failed start must not leave the partial priority cohort bound —
            // the rollback below restores the last-good config (old cohort, if any,
            // stays alive: it still serves the restored config's return listener).
            DisposePriorityCohort(nextPriority);
            await core.StopAsync(); await xray.StopAsync();
            VpnRequested = false;
            // Resource exhaustion is not a bad configuration. Immediately
            // launching the old core consumes more of the exhausted resource.
            if (oldRunning && old != null && !networkRefresh&&!NetworkResourcePressure.IsFailure(startError))
            {
                try
                {
                    var previous = JsonNode.Parse(old)!;
                    var previousOpenVpn = previous["outbounds"]!.AsArray().FirstOrDefault(n => n?["tag"]?.ToString() == "openvpn");
                    if (previousOpenVpn?["type"]?.ToString() == "direct" && (!OpenVpn.Running || previousOpenVpn["inet4_bind_address"]?.ToString() != OpenVpn.Link?.Address)) throw new IOException("Старый OpenVPN-адаптер уже отключён.");
                    if (oldXrayRunning && oldXray != null)
                    {
                        await File.WriteAllTextAsync(xrayFile, oldXray);
                        xray.Start(Path.Combine(bin, "xray", "xray.exe"), ["run", "-c", xrayFile]);
                        await WaitPortAsync((int)JsonNode.Parse(oldXray)!["inbounds"]![0]!["port"]!, xray, CancellationToken.None);
                    }
                    await File.WriteAllTextAsync(active, old); StartCore(active);
                    await WaitPortAsync(previousState.ListenPort, core, CancellationToken.None);
                    if(previousState.LatencyPort>0) await WaitPortAsync(previousState.LatencyPort,core,CancellationToken.None);
                    var previousInbounds=previous["inbounds"]!.AsArray();
                    int PreviousPort(string tag)=>(int)previousInbounds.First(n=>n?["tag"]?.ToString()==tag)!["listen_port"]!;
                    corporateDns?.RestoreReturnPorts(PreviousPort("dns-direct-return"),PreviousPort("dns-vpn-return"));
                    if (previousState.VpnRequested) guardedVpn?.SetReturnPort(PreviousPort("vpn-return"));
                    RestoreRuntime(previousState);
                    activeFrontProfile=previousFront; LastFrontProxyCheck=previousFrontCheck;
                    torOnlyActive=previousTorOnly;
                    endpointTransportFingerprint=previousTransport; endpointCircuit.Reset();
                    Log?.Invoke("Новая конфигурация не запустилась. Восстановлена предыдущая рабочая конфигурация.");
                }
                catch (Exception restoreError) { await core.StopAsync(); await xray.StopAsync(); ClearRuntimeState(true); Log?.Invoke("Восстановление подключения: " + ProcessHost.Redact(restoreError.Message)); }
            }
            else ClearRuntimeState(true);
            throw;
        }
        finally { Changed?.Invoke(); }
    }
    // T7: builds one hosting cohort of the feature (all-or-nothing, the GuardedVpnGateway
    // cohort pattern): any relay bind failure disposes EVERY partial resource
    // and propagates, so the caller keeps the last-good config active (rollback).
    // The background bucket starts at the default guarantee (8 Mbit/s = 1 MB/s) and is
    // resized by the PI loop; capped relays get a STATIC bucket (LimitMbit × 1_000_000 / 8
    // bytes/s — no PI on capped relays, ruling 6). All bucket capacities are ≥ 16 KiB
    // (r9/T5 chunk contract). The secret is generated per cohort (ruling 5) and lives
    // only in the wire handshakes and the protected config file — never logged.
    private PriorityRuntime StartPriorityRuntime(AppSettings s, int socksPort, int?[] reserved)
    {
        var secret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        // The previous cohort's ports are still owned by the old core until it stops —
        // never reuse them for the new config.
        var occupied = reserved.Concat([priorityRuntime?.BulkReturnPort ?? 0, priorityRuntime?.ClashApiPort ?? 0]).ToArray();
        var bulkReturnPort = PortStartup.Distinct(AllocateInternalPort, occupied);
        var clashApiPort = PortStartup.Distinct(AllocateInternalPort, [.. occupied, bulkReturnPort]);
        var lifetime = new CancellationTokenSource();
        TokenBucket? backgroundBucket = null;
        BulkRelay? backgroundRelay = null;
        PriorityControlLoop? loop = null;
        var capped = new List<BulkRelay>();
        var endpoints = new List<PriorityBulkEndpoint>();
        try
        {
            // With only caps (or an empty list) there is no protected demand signal.
            // Avoid an accidental permanent 8 Mbit/s limit on unrelated traffic.
            bool adaptive = s.PriorityItems.Any(i => !i.LimitMbit.HasValue);
            backgroundBucket = new TokenBucket(adaptive ? PriorityBackgroundInitialRate : PriorityLinkCapacityBytesPerSecond, PriorityBucketCapacityBytes);
            backgroundRelay = CreateBulkRelay(backgroundBucket, bulkReturnPort, secret);
            ObserveAcceptLoop(backgroundRelay, lifetime);
            foreach (var item in s.PriorityItems.Where(i => i.LimitMbit.HasValue))
            {
                // Ruling 6: a capped relay is statically shaped — its bucket never sees PI.
                var relay = CreateBulkRelay(new TokenBucket(item.LimitMbit!.Value * 1_000_000 / 8, PriorityBucketCapacityBytes), bulkReturnPort, secret);
                capped.Add(relay);
                endpoints.Add(new PriorityBulkEndpoint(item.Id, relay.Port));
                ObserveAcceptLoop(relay, lifetime);
            }
            // Sensor: experimental.clash_api (degrades to a constant budget when
            // unavailable — global constraint). Capacity bound: fixed conservative
            // default (r9). Latency guard: ConnectionLatency.MeasureAsync behind the
            // SOCKS port (the loop's documented latency-degradation path).
            loop = new PriorityControlLoop(backgroundBucket, new PriorityClassifier(s.PriorityItems),
                new ClashApiConnectionsClient(clashApiPort, secret),
                s.PriorityItems.Where(i => i.LimitMbit == null).Sum(i => i.GuaranteeMbit),
                s.PriorityItems.Where(i => i.LimitMbit.HasValue).Sum(i => i.LimitMbit!.Value),
                ct => ConnectionLatency.MeasureAsync(socksPort, s.TestUrl, ct, s.TestTimeoutSeconds),
                time: null, capacityBytes: PriorityLinkCapacityBytesPerSecond);

        }
        catch
        {
            // All-or-nothing: a failed capped relay must not leave a half-applied cohort.
            lifetime.Cancel();
            lifetime.Dispose();
            foreach (var relay in new[] { backgroundRelay }.Concat(capped)) try { relay?.Dispose(); } catch (Exception error) when (error is not ObjectDisposedException) { }
            try { loop?.Dispose(); } catch (Exception error) when (error is not ObjectDisposedException) { }
            throw;
        }
        return new PriorityRuntime(backgroundBucket!, backgroundRelay, capped, bulkReturnPort, clashApiPort, secret, endpoints, loop!, lifetime);
    }
    private BulkRelay CreateBulkRelay(TokenBucket bucket, int returnPort, string password)
        => BulkRelayFactory?.Invoke(bucket, returnPort, password) ?? new BulkRelay(bucket, returnPort, password: password);
    // T7: accept-loop supervision (ruling 4's "accept" half). BulkRelay's accept loop
    // retries transient failures (TcpListenerRecovery) and exits when the listener dies.
    // The codebase pattern for gateway accept crashes (NET-3c) is log-only: the next
    // apply/restart rebuilds every relay from scratch. The secret is never logged.
    private void ObserveAcceptLoop(BulkRelay relay, CancellationTokenSource lifetime)
    {
        var port = relay.Port;
        _ = relay.RunAsync(lifetime.Token).ContinueWith(_ =>
        {
            if (!lifetime.IsCancellationRequested)
                Log?.Invoke($"Приоритетный ретранслятор (порт {port}) остановил приём соединений; фоновый шейпинг восстановится при следующем применении конфигурации.");
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }
    // T7: tick pacing for the PI loop (rate-limit contract: one tick per 3-5 s). The loop
    // never throws from steady state; cancellation is shutdown (its documented contract).
    private void RunControlTicks(PriorityRuntime runtime)
    {
        var lifetime = runtime.Lifetime;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!lifetime.IsCancellationRequested)
                {
                    // A stopped or replaced core no longer owns these loopback ports.
                    try
                    {
                        if (core.Running && !Reconfiguring &&
                            LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, runtime.ClashApiPort)) == core.Id)
                            await runtime.ControlLoop.StepAsync(lifetime.Token);
                    }
                    catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
                    {
                        // Transient failures reading the Windows listener table skip only this sample.
                    }
                    await Task.Delay(PriorityTickInterval, lifetime.Token);
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (ObjectDisposedException) { }
        });
    }
    // T7: cohort disposal that never throws — a cleanup failure must not mask the
    // operation that caused it (the error is logged in Russian, like the other
    // cleanup paths).
    private void DisposePriorityCohort(PriorityRuntime? cohort)
    {
        if (cohort == null) return;
        try { cohort.Dispose(); }
        catch (Exception error) { Log?.Invoke("Очистка ресурсов приоритизации: " + ProcessHost.Redact(error.Message)); }
    }
    public static async Task<bool> SocksAvailableAsync(string host,int port,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var tcp = IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip)
                ? await PortStartup.ConnectLoopbackAsync(new IPEndPoint(ip, port), timeout.Token).ConfigureAwait(false)
                : await ConnectTcpAsync(host, port, timeout.Token).ConfigureAwait(false);
            using var stream=tcp.GetStream(); await stream.WriteAsync(new byte[] {5,1,0},timeout.Token); var response=new byte[2]; await stream.ReadExactlyAsync(response,timeout.Token); return response[0]==5 && response[1]==0;
        }
        catch(Exception e) when(e is SocketException or IOException || e is OperationCanceledException && !ct.IsCancellationRequested) { return false; }
    }
    private static async Task<TcpClient> ConnectTcpAsync(string host, int port, CancellationToken ct)
    {
        var tcp = new TcpClient();
        try { await tcp.ConnectAsync(host, port, ct).ConfigureAwait(false); return tcp; }
        catch { tcp.Dispose(); throw; }
    }
    private void ObserveEndpointFailure(string line)
    {
        if (Reconfiguring || !VpnRequested || !line.Contains("[vpn-user]", StringComparison.OrdinalIgnoreCase)) return;
        if (line.Contains("lookup ", StringComparison.OrdinalIgnoreCase) &&
            (line.Contains("i/o timeout", StringComparison.OrdinalIgnoreCase) || line.Contains("deadline exceeded", StringComparison.OrdinalIgnoreCase)))
            endpointCircuit.RecordNativeFailure("bootstrap-unavailable");
        else if (line.Contains("dial tcp", StringComparison.OrdinalIgnoreCase) && line.Contains("i/o timeout", StringComparison.OrdinalIgnoreCase))
            endpointCircuit.RecordNativeFailure("vpn-transport-timeout");
        else if (line.Contains("127.0.0.1:", StringComparison.OrdinalIgnoreCase) && line.Contains("actively refused", StringComparison.OrdinalIgnoreCase))
            endpointCircuit.RecordNativeFailure("local-transport-unavailable");
    }
    public async Task ValidateAsync(string path, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var result = await ProcessHost.RunAsync(SingBox, ["check", "-c", path], timeout.Token);
        if (result.Code != 0) throw new InvalidDataException("sing-box отклонил конфигурацию: " + ProcessHost.Redact(result.Output));
    }
    public async Task ValidateProfileConfigurationAsync(Profile profile,AppSettings settings,CancellationToken ct)
    {
        if(profile.IsOpenVpn) {OpenVpnConfiguration.Validate(profile.OpenVpnConfig);return;}
        // Native `check` validates syntax without dialing. Runtime credentials
        // are created only by the owned service during actual preparation.
        profile=JsonSettings.Clone(profile);
        if(profile.FrontProxy.IsBuiltInTor)
        {
            profile.FrontProxy.RuntimePort=49152;
            profile.FrontProxy.RuntimeUsername="netcat-validation";
            profile.FrontProxy.RuntimePassword="syntax-check-only";
        }
        var folder=Path.Combine(runtime,"validate-"+Guid.NewGuid().ToString("N")); PrivateFiles.ProtectDirectory(folder);
        try
        {
            var physical=PhysicalNetwork.Capture(settings.PhysicalInterface);var file=Path.Combine(folder,"profile.json");
            if(profile.Core=="Xray")
            {
                await File.WriteAllTextAsync(file,XrayConfig.Build(profile,AllocateTcpUdpPort(),physical.Address,physical:physical).ToJsonString(),ct);
                var result=await ProcessHost.RunAsync(Path.Combine(bin,"xray","xray.exe"),["run","-test","-c",file],ct);
                if(result.Code!=0)throw new InvalidDataException("Xray отклонил профиль: "+ProcessHost.Redact(result.Output));
            }
            else
            {
                await File.WriteAllTextAsync(file,SingBoxConfig.Build(settings,physical,profile,null,false,AllocatePort(),geodataDirectory:bin).ToJsonString(),ct);
                await ValidateAsync(file,ct);
            }
        }
        finally {if(Directory.Exists(folder)) Directory.Delete(folder,true);}
    }
    public async Task<DelayResult> TestProfileAsync(Profile profile, AppSettings settings, CancellationToken ct, bool verbose = false)
    {
        try{return await PortStartup.RetryAsync(_=>TestProfileOnceAsync(profile,settings,ct,verbose),ct);}
        catch(PortCollisionException e){return new(false,-1,e.Message);}
    }
    private Task<DelayResult> TestProfileOnceAsync(Profile profile, AppSettings settings, CancellationToken ct, bool verbose) =>
        RunIsolatedProfileProbeAsync(profile, settings, ct, verbose, settings.TestTimeoutSeconds,
            (port, token) => ConnectionLatency.MeasureAsync(port, settings.TestUrl, token, settings.TestTimeoutSeconds),
            error => new DelayResult(false, -1, error));

    public async Task<TrafficTestResult> TestProfileTrafficAsync(Profile profile, AppSettings settings, CancellationToken ct)
    {
        // OpenVPN has a shared lifecycle; a manual data test must never start/stop it.
        if(profile.IsOpenVpn) return TrafficTestResult.Failed("Эта проверка доступна для профилей основного VPN");
        try
        {
            return await PortStartup.RetryAsync(_ => RunIsolatedProfileProbeAsync(profile, settings, ct, false, 45,
                (port, token) => ProfileTrafficProbe.MeasureAsync(port, token), TrafficTestResult.Failed, traffic: true), ct);
        }
        catch(PortCollisionException) { return TrafficTestResult.Failed("Не удалось выделить локальные порты проверки"); }
    }

    private async Task<T> RunIsolatedProfileProbeAsync<T>(Profile profile, AppSettings settings, CancellationToken ct, bool verbose,
        int timeoutSeconds, Func<int, CancellationToken, Task<T>> measure, Func<string, T> failure, bool traffic = false)
    {
        if(Volatile.Read(ref resourcePressureObserved)!=0)return failure("Сетевые ресурсы недоступны; новые проверки временно остановлены.");
        CancellationToken resToken;
        try{resToken=resourceOperations.Token;}catch(ObjectDisposedException){resToken=CancellationToken.None;}
        using var resourceCancellation=CancellationTokenSource.CreateLinkedTokenSource(ct,resToken);
        ct=resourceCancellation.Token;
        profile=TorRoutingPolicy.VpnProfile(profile,settings.Tor.Enabled);
        SettingsMigration.NormalizeCore(profile);
        var testGate = profile.IsOpenVpn ? gate : probes;
        await testGate.WaitAsync(ct);
        var testRuntime = Path.Combine(runtime, "probe-" + Guid.NewGuid().ToString("N"));
        var diagnostics = new System.Collections.Concurrent.ConcurrentQueue<string>();
        bool temporaryOvpn = false;
        ProcessHost? testCore = null, testXray = null;
        try
        {
            OpenVpnRouteJournal.CheckPath(testRuntime);
            PrivateFiles.ProtectDirectory(testRuntime);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds + (profile.IsOpenVpn ? 60 : 10)));
            var token = timeout.Token; var physical = PhysicalNetwork.Capture(settings.PhysicalInterface); var port = AllocatePort();
            if (!profile.IsOpenVpn) await FrontProxyRuntime.PrepareAsync(profile,ProbeSettings(),physical,InternalPorts(settings),OwnedProcessIds(),token,Tor);
            AppSettings ProbeSettings() { var copy=JsonSettings.Clone(settings);copy.Tun=false;return copy; }
            var s = new AppSettings { SocksPort = port, Mode = RoutingMode.Global, DirectDns = settings.DirectDns, PhysicalInterface = settings.PhysicalInterface };
            testCore = new ProcessHost(); testXray = new ProcessHost();
            void Trace(string line) { diagnostics.Enqueue(line); while(diagnostics.Count>(verbose?16:3))diagnostics.TryDequeue(out _); }
            testCore.Line+=Trace; testXray.Line+=Trace;
            JsonObject conf; int? bridge = profile.Core == "Xray" ? AllocateTcpUdpPort() : null;
            if (profile.IsOpenVpn)
            {
                if (OpenVpn.Running && OpenVpn.ActiveProfileId != profile.Id) throw new InvalidOperationException("Сначала остановите текущий OpenVPN-профиль.");
                if (!OpenVpn.Running) { await OpenVpn.StartAsync(profile, settings.OpenVpnDns, token); temporaryOvpn = true; }
                s.Mode = RoutingMode.Rules; s.Fallback = RouteTarget.OpenVpn;
                conf = SingBoxConfig.Build(s, physical, null, OpenVpn.Link, false, port);
            }
            else
            {
                if (bridge.HasValue) await StartXrayAsync(profile, bridge.Value, physical, testXray, Path.Combine(testRuntime, "xray.json"), token, RuleValidation.Domains(settings.LocalDomains));
                conf = SingBoxConfig.Build(s, physical, profile, null, false, port, bridge);
            }
            // Testing is a dedicated proxy: no TUN, no changes to the active selector.
            conf["route"]!["rules"] = new JsonArray();
            if (profile.IsOpenVpn) conf["route"]!["final"] = "openvpn";
            if(verbose) conf["log"]!["level"]="debug";
            var path = Path.Combine(testRuntime, "test.json"); Directory.CreateDirectory(testRuntime);
            await File.WriteAllTextAsync(path, conf.ToJsonString(JsonSettings.Options), token); await ValidateAsync(path, token);
            testCore.Start(SingBox, ["run", "-c", path]); await WaitPortAsync(port, testCore, token);
            return await measure(port, token);
        }
        catch (PortCollisionException) { throw; }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if(traffic) return failure(e is OperationCanceledException ? "Истекло время запуска проверки" : $"Не удалось запустить ядро проверки ({e.GetType().Name})");
            var message=e is OperationCanceledException ? $"Нет HTTP-ответа за {settings.TestTimeoutSeconds} с" : e.Message;
            if (e is not OperationCanceledException)
                for (var inner = e.InnerException; inner != null; inner = inner.InnerException) message += " · " + inner.Message;
            if(!diagnostics.IsEmpty) message+=" · "+string.Join(" · ",diagnostics);
            return failure(ProcessHost.Redact(message));
        }
        finally
        {
            // Wait for owned children and their output readers before deleting
            // configs. A Windows sharing/ACL failure must never consume a probe
            // slot permanently, including cancellation and failed startup.
            try
            {
                try { await StopProbeCoreAsync(testCore); }
                finally { await StopProbeCoreAsync(testXray); }
            }
            finally
            {
                try { if (temporaryOvpn) await OpenVpn.StopAsync(); }
                finally
                {
                    try { if (Directory.Exists(testRuntime)) Directory.Delete(testRuntime, true); }
                    finally { testGate.Release(); }
                }
            }
        }
    }
    private static async Task StopProbeCoreAsync(ProcessHost? process)
    {
        if (process == null) return;
        try { await process.StopAsync().ConfigureAwait(false); }
        finally { process.Dispose(); }
    }
    public static async Task WaitPortAsync(int port, ProcessHost process, CancellationToken ct)
    {
        for (var i = 0; i < 100; i++)
        {
            ct.ThrowIfCancellationRequested();
            var owner=LocalListener.Owner(port);
            if(owner!=0 && owner!=process.Id)throw new PortCollisionException($"Порт {port} занят другим процессом (PID {owner}).");
            if (!process.Running)
            {
                var output=process.LastOutput;
                if(TorConnectionDiagnostics.ResourcePressure(output))throw new SocketResourceExhaustedException(new SocketException(10055),"native core startup",1);
                if(PortStartup.IsCollision(output))throw new PortCollisionException("Внутренний порт занят: "+output);
                throw new IOException("Ядро завершилось до запуска: " + output);
            }
            if (LocalListener.Owner(port) == process.Id)
            {
                // The OS confirms ownership of a listening socket. Empty TCP probes caused
                // spurious SOCKS handshake failures in Xray's log on every start/test.
                await Task.Delay(120, ct);
                if (process.Running && LocalListener.Owner(port) == process.Id) return;
            }
            await Task.Delay(100, ct);
        }
        throw new TimeoutException("Ядро не открыло локальный порт.");
    }
    private async Task StartXrayAsync(Profile p, int port, NetworkSnapshot net, ProcessHost process, string file, CancellationToken ct, IEnumerable<string>? localDomains = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var localHost = !p.Host.Contains('.') || net.Suffixes.Concat(localDomains ?? []).Concat(new[] { "local", "lan", "home.arpa" }).Any(s => p.Host.Equals(s,StringComparison.OrdinalIgnoreCase) || p.Host.EndsWith("."+s,StringComparison.OrdinalIgnoreCase));
        await File.WriteAllTextAsync(file, XrayConfig.Build(p, port, net.Address, localHost ? net.Dns : null, net).ToJsonString(JsonSettings.Options), ct);
        var exe = Path.Combine(bin, "xray", "xray.exe");
        var validation = await ProcessHost.RunAsync(exe, ["run", "-test", "-c", file], ct);
        if (validation.Code != 0) throw new InvalidDataException("Xray отклонил конфигурацию: " + ProcessHost.Redact(validation.Output));
        process.Start(exe, ["run", "-c", file]); await WaitPortAsync(port, process, ct);
    }
    public async Task<bool> RefreshNetworkAsync(AppSettings settings, bool force, string reason, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (!routerRequested && !OpenVpn.Running) return false;
            NetworkSnapshot current;
            try { current = await Task.Run(() => CaptureBinding(settings.PhysicalInterface), ct); }
            catch (InvalidOperationException)
            {
                RecoveryStatus = "Прямой маршрут временно недоступен: физический интерфейс изменился";
                // Preserve interception with a rejecting router when possible. Merely
                // stopping TUN would let Windows send traffic through another adapter.
                if (ActivePhysical != null) await BlockUnavailableNetworkAsync(ct);
                ActivePhysical = null;
                Log?.Invoke(RecoveryStatus); Changed?.Invoke(); return false;
            }
            if (!force && Running && PhysicalNetwork.SameBinding(ActivePhysical, current)) return false;
            var requested = VpnRequested;
            var health = await TunnelInspection.ReadAsync(Running, ListenPort, TunActive, ct);
            Log?.Invoke($"NETWORK_REBUILD revision={NetworkRevision}; reason={reason}; interface={current.Name}; index={current.Index}; IPv4={current.Address}; configured={ActivePhysical?.Address}; default={current.DefaultRoute}; IPv6={current.HasIpv6DefaultRoute}; DNS={current.Dns}; TUN={health}; VPN={ActiveProfileId}; OpenVPN={OpenVpn.ActiveProfileId}");
            networkRefresh = true;
            try { await ReconfigureInternal(settings, ct, reason: $"network-refresh: {reason}"); return true; }
            catch { VpnRequested = requested; RecoveryStatus = "Восстановление сети отложено; доступна повторная попытка"; throw; }
            finally { networkRefresh = false; }
        }
        finally { gate.Release(); }
    }
    private async Task BlockUnavailableNetworkAsync(CancellationToken ct)
    {
        var active = Path.Combine(runtime, "router.json");
        if (!File.Exists(active)) return;
        var prior = JsonNode.Parse(await File.ReadAllTextAsync(active, ct))!;
        var blocked = new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = "warn", ["timestamp"] = true },
            ["inbounds"] = prior["inbounds"]!.DeepClone(),
            ["outbounds"] = new JsonArray(new JsonObject { ["type"] = "direct", ["tag"] = "unavailable", ["bind_interface"] = ActivePhysical!.Name }),
            ["route"] = new JsonObject { ["rules"] = new JsonArray(new JsonObject { ["action"] = "reject" }), ["final"] = "unavailable", ["default_interface"] = ActivePhysical.Name }
        };
        var file = Path.Combine(runtime, "router.blocked.json"); await File.WriteAllTextAsync(file, blocked.ToJsonString(), ct); await ValidateAsync(file, ct);
        await core.StopAsync(); await xray.StopAsync();
        if (TunActive && StartProcessOverride == null) await TunnelInspection.WaitReleasedAsync(ct);
        File.Move(file, active, true); StartCore(active);
        await WaitPortAsync(ListenPort, core, ct);
        if (LatencyPort > 0) await WaitPortAsync(LatencyPort, core, ct);
        requiresXray = false;
    }
    public Task StopAllAsync() => StopAllCoreAsync(advanceResourceGeneration: true);
    private async Task StopAllCoreAsync(bool advanceResourceGeneration)
    {
        if (advanceResourceGeneration)
        {
            SessionRevision++;
            resources.SetGeneration(SessionRevision);
        }
        routerRequested=false; VpnRequested=false; await gate.WaitAsync();
        try { await StopIndependentlyAsync(
            () => openVpnSidecar?.DeactivateAsync() ?? Task.CompletedTask,
            () => core.StopAsync(), () => xray.StopAsync(), () => OpenVpn.StopAsync(),()=>Tor.StopAsync()); }
        finally { ClearRuntimeState(true); gate.Release(); Changed?.Invoke(); }
    }
    internal static async Task StopIndependentlyAsync(params Func<Task>[] stops)
    {
        var errors = new List<Exception>();
        foreach (var stop in stops) { try { await stop().ConfigureAwait(false); } catch (Exception error) { errors.Add(error); } }
        if (errors.Count > 0) throw new AggregateException("Не все компоненты завершились штатно; остановка остальных выполнена.", errors);
    }
    private async Task CleanupOwnedResourcesAsync(long expected,bool includeActive,CancellationToken ct)
    {
        if(SessionRevision!=expected)return;
        // Stop active children without invoking resources.SetGeneration(SessionRevision),
        // which would cancel this active cleanup's own NetCatResourceManager token.
        if(includeActive){await StopAllCoreAsync(advanceResourceGeneration: false).ConfigureAwait(false);}
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if(Running||(openVpnSidecar?.Running==true)||OpenVpn.IsRunning||SessionRevision!=expected)return;
            lock(gatewayLock)
            {
                if(Running||(openVpnSidecar?.Running==true)||OpenVpn.IsRunning||SessionRevision!=expected)return;
                if(guardedDirect!=null)
                {
                    OpenVpn.CandidateGenerationPrepared-=guardedDirect.Candidate;
                    OpenVpn.CandidateGenerationInvalidated-=guardedDirect.ClearCandidate;
                }
                var errors=new List<Exception>();
                foreach(var owned in new IDisposable?[]{openVpnSidecar,corporateDns,guardedDirect,guardedVpn,priorityRuntime})
                    try{owned?.Dispose();}catch(Exception error){errors.Add(error);}
                if(errors.Count>0)throw new AggregateException("Не все шлюзы удалось освободить.",errors);
                openVpnSidecar=null;corporateDns=null;guardedDirect=null;guardedVpn=null;priorityRuntime=null;
            }
        }
        finally{gate.Release();}
    }
    private int isDisposed;
    public void Dispose()
    {
        if(Interlocked.Exchange(ref isDisposed,1)!=0)return;
        // Disposal must reach every owned resource even when one cleanup fails.
        var errors = new List<Exception>();
        resources.Dispose();
        try{resourceOperations.Cancel();}catch(ObjectDisposedException){}
        try{resourceOperations.Dispose();}catch(ObjectDisposedException){}
        foreach (var item in new IDisposable?[] { routingTrace, corporateDns, guardedDirect, guardedVpn, openVpnSidecar, priorityRuntime, core, xray, OpenVpn,Tor })
            try { item?.Dispose(); } catch (Exception error) { errors.Add(error); }
        ClearRuntimeState(true);
        if (errors.Count > 0) throw new AggregateException("Не все ресурсы маршрутизатора удалось освободить.", errors);
    }
    // T7: one hosting instance of traffic prioritization for one active config. The
    // cohort dies as a unit (GuardedVpnGateway cohort pattern): relays, the control
    // loop and the lifetime token. Buckets need no disposal (plain state). Disposal is
    // idempotent; the accept/tick tasks end on their own (they treat cancellation as
    // shutdown — BulkRelay.RunAsync / PriorityControlLoop.StepAsync contracts).
    private sealed class PriorityRuntime : IDisposable
    {
        private readonly List<IDisposable> owned = [];
        private int disposed;
        private readonly CancellationTokenSource lifetime;
        public PriorityControlLoop ControlLoop { get; }
        public CancellationTokenSource Lifetime => lifetime;
        public TokenBucket BackgroundBucket { get; }
        public BulkRelay? BackgroundRelay { get; }
        public IReadOnlyList<BulkRelay> CappedRelays { get; }
        public IReadOnlyList<PriorityBulkEndpoint> Endpoints { get; }
        public int BulkReturnPort { get; }
        public int ClashApiPort { get; }
        public string Secret { get; }
        public PriorityRuntime(TokenBucket backgroundBucket, BulkRelay? backgroundRelay, IReadOnlyList<BulkRelay> cappedRelays,
            int bulkReturnPort, int clashApiPort, string secret, IReadOnlyList<PriorityBulkEndpoint> endpoints,
            PriorityControlLoop loop, CancellationTokenSource lifetime)
        {
            ControlLoop = loop;
            BackgroundBucket = backgroundBucket; BackgroundRelay = backgroundRelay; CappedRelays = cappedRelays;
            BulkReturnPort = bulkReturnPort; ClashApiPort = clashApiPort; Secret = secret; Endpoints = endpoints;
            this.lifetime = lifetime;
            foreach (var relay in new[] { backgroundRelay }.Concat(cappedRelays)) if (relay != null) owned.Add(relay);
            owned.Add(loop);
            owned.Add(lifetime);
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            var errors = new List<Exception>();
            try { lifetime.Cancel(); } catch (ObjectDisposedException) { }
            foreach (var item in owned) try { item.Dispose(); } catch (Exception error) when (error is not ObjectDisposedException) { errors.Add(error); }
            if (errors.Count > 0) throw new AggregateException("Не все ресурсы приоритизации удалось освободить.", errors);
        }
    }
}
public static class XrayConfig
{
    public static JsonObject Build(Profile p, int port, string bindAddress, string? endpointDns = null, NetworkSnapshot? physical = null)
    {
        FrontProxySettings.Validate(p);
        var src = JsonNode.Parse(p.OutboundJson)!.AsObject(); JsonObject output;
        if (src["protocol"] != null)
        {
            output = src;
            var server = output["settings"]?["vnext"]?[0] ?? output["settings"]?["servers"]?[0];
            if (server != null) { server["address"] = p.Host; server["port"] = p.Port; }
        }
        else
        {
            if (p.Protocol is not ("vless" or "vmess" or "trojan")) throw new NotSupportedException("Для Xray выберите VLESS, VMess, Trojan или вставьте Xray outbound JSON.");
            var user = new JsonObject { ["id"] = src["uuid"]?.ToString(), ["encryption"] = "none", ["flow"] = src["flow"]?.ToString() ?? "" };
            if (p.Protocol == "vmess") { user.Remove("encryption"); user["security"] = "auto"; }
            var server = new JsonObject { ["address"] = p.Host, ["port"] = p.Port, ["users"] = new JsonArray(user) };
            var settings = new JsonObject { ["vnext"] = new JsonArray(server) };
            if (p.Protocol == "trojan") settings = new JsonObject { ["servers"] = new JsonArray(new JsonObject { ["address"] = p.Host, ["port"] = p.Port, ["password"] = src["password"]?.ToString() }) };
            var stream = new JsonObject { ["network"] = "tcp", ["security"] = "none" };
            if (src["tls"] is JsonObject tls && (bool?)tls["enabled"] == true)
            {
                var reality = tls["reality"] is JsonObject; stream["security"] = reality ? "reality" : "tls";
                var detail = new JsonObject { ["serverName"] = tls["server_name"]?.ToString() ?? p.Host, ["fingerprint"] = tls["utls"]?["fingerprint"]?.ToString() ?? "chrome" };
                if (reality) { detail["publicKey"] = tls["reality"]!["public_key"]?.ToString(); detail["shortId"] = tls["reality"]!["short_id"]?.ToString() ?? ""; }
                else { detail["allowInsecure"] = (bool?)tls["insecure"] ?? false; if(tls["alpn"]!=null)detail["alpn"]=tls["alpn"]!.DeepClone(); }
                stream[reality ? "realitySettings" : "tlsSettings"] = detail;
            }
            if (src["transport"] is JsonObject transport)
            {
                var type = transport["type"]!.ToString(); stream["network"] = type;
                stream[type + "Settings"] = type switch { "ws" => new JsonObject { ["path"] = transport["path"]?.DeepClone(), ["headers"] = transport["headers"]?.DeepClone() }, "grpc" => new JsonObject { ["serviceName"] = transport["service_name"]?.DeepClone() }, _ => throw new NotSupportedException("Xray transport: поддерживаются TCP, WS, gRPC.") };
            }
            output = new JsonObject { ["protocol"] = p.Protocol, ["settings"] = settings, ["streamSettings"] = stream };
        }
        output["tag"] = "proxy"; output["sendThrough"] = bindAddress;
        // A separate gRPC stream per UDP source remains idle after a SOCKS UDP
        // association closes. Real nginx frontends advertise 128 streams; the
        // 129th source then stalls while existing TCP still works. Bound UDP
        // carriers with XUDP instead of increasing the frontend limit. Negative
        // TCP concurrency disables TCP mux; UDP/443 remains allowed. Explicit
        // native Xray mux settings belong to the user and must be preserved.
        if (output["protocol"]?.ToString() == "trojan" &&
            output["streamSettings"]?["network"]?.ToString() == "grpc" &&
            !output.ContainsKey("mux"))
        {
            output["mux"] = new JsonObject
            {
                ["enabled"] = true, ["concurrency"] = -1,
                ["xudpConcurrency"] = 16, ["xudpProxyUDP443"] = "allow"
            };
        }
        var streamOptions = output["streamSettings"] as JsonObject ?? new JsonObject();
        if (output["streamSettings"] == null) output["streamSettings"] = streamOptions;
        var sockets = streamOptions["sockopt"] as JsonObject ?? new JsonObject();
        if (streamOptions["sockopt"] == null) streamOptions["sockopt"] = sockets;
        sockets["domainStrategy"] = "ForceIPv4";
        var outbounds = new JsonArray(output, new JsonObject { ["tag"] = "dns-direct", ["protocol"] = "freedom", ["sendThrough"] = bindAddress });
        if (p.FrontProxy.Enabled)
        {
            sockets["dialerProxy"] = FrontProxyConfig.Tag;
            sockets["domainStrategy"] = "AsIs"; // VPN endpoint name is resolved by the outer proxy.
            output.Remove("sendThrough");
            outbounds.Add(FrontProxyConfig.Xray(p, physical ?? new("", 0, bindAddress, "", [])));
        }
        // Resolve the server through a dedicated direct outbound, never through system
        // DNS/FakeIP left by another tunnel, and never through the VPN being bootstrapped.
        return new JsonObject
        {
            ["log"] = new JsonObject { ["loglevel"] = "warning" },
            ["dns"] = new JsonObject { ["servers"] = new JsonArray(endpointDns ?? "https://1.1.1.1/dns-query"), ["queryStrategy"] = "UseIPv4", ["tag"] = "bootstrap" },
            ["routing"] = new JsonObject { ["rules"] = new JsonArray(new JsonObject { ["type"] = "field", ["inboundTag"] = new JsonArray("bootstrap"), ["outboundTag"] = "dns-direct" }) },
            ["inbounds"] = new JsonArray(new JsonObject { ["listen"] = "127.0.0.1", ["port"] = port, ["protocol"] = "socks", ["settings"] = new JsonObject { ["auth"] = "noauth", ["udp"] = true } }),
            ["outbounds"] = outbounds
        };
    }
}
