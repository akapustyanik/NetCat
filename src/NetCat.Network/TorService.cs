using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NetCat.Core;
using NetCat.Engine;

namespace NetCat.Network;

public enum TorState { Off,Starting,Bootstrapping,Ready,Error,Recovering,Stopping }
public enum TorStartupStage { Off,VerifyingComponents,StartingProcess,StartingTransports,Connecting,Bootstrap,FetchingBridges,CheckingCircuits,Ready,Recovering,Error,Stopping }
public sealed record TorSnapshot(TorState State,int Bootstrap,int ProcessId,int SocksPort,long Generation,
    string Version,string Detail,long ReceivedBytes=0,long SentBytes=0,DateTimeOffset? RetryAt=null,
    TorStartupStage Stage=TorStartupStage.Off,bool ControlReady=false,bool SocksReady=false,bool CircuitEstablished=false,
    bool NetworkVerified=false,bool VpnVerified=false,int CircuitCount=0,int StreamCount=0,int OrConnectionCount=0,
    DateTimeOffset? StartedUtc=null,DateTimeOffset? LastActivityUtc=null,string LastFailure="",int NetworkMilliseconds=-1,DateTimeOffset? LastPayloadUtc=null,
    string ExitIp="",string ExitCountry="",DateTimeOffset? ExitVerifiedUtc=null,bool TorProjectConfirmed=false,DateTimeOffset? StageStartedUtc=null,DateTimeOffset? LastVpnPayloadUtc=null,int ControlReconnects=0)
{
    public bool IsReady=>State==TorState.Ready&&Bootstrap==100&&ProcessId>0&&SocksPort>0&&ControlReady&&SocksReady&&CircuitEstablished;
    public static TorSnapshot Off {get;}=new(TorState.Off,0,0,0,0,"","Tor выключен");
}

// This service owns only the verified bundled process tree. It neither finds
// an external Tor nor uses its port/data/configuration. Caller cancellation
// cancels a wait, while Stop/Restart owns the lifetime of the shared worker.
public sealed class TorService(string module,string root):IDisposable
{
    private readonly SemaphoreSlim lifecycle=new(1);
    private readonly object stateGate=new();
    private CancellationTokenSource? lifetime;
    private Task? worker;
    private ProcessHost? owned;
    private TaskCompletionSource<TorSnapshot> ready=NewReady();
    private TorSnapshot snapshot=TorSnapshot.Off;
    private string configurationKey="";
    private long generation;
    private int preferredPort;
    private bool disposed;
    private NetCatResourceManager.Registration? resources;
    private long networkVerifiedGeneration,vpnVerifiedGeneration,lastProofTicks,vpnProofTicks;
    private int networkMilliseconds=-1;
    private Task? payloadProbe;
    private TorExitObservation? exitObservation;
    private long exitGeneration;
    private string exitCountryCode = "";
    private string exitStreamCircuit = "", exitBuiltCircuits = "";
    private int forceExitProbe;
    private long transportSavedGeneration;
    private long moatUpgradeGeneration;
    private readonly object payloadHttpGate=new();
    private (long Epoch,int Pid,int Port,HttpMessageHandler Handler,HttpClient Client)? payloadHttp;
    private int deadPathStrikes,deadPathRestartRequested;
    public enum AutoTransportStage { Direct, MoatObfs4, BundledObfs4, BundledSnowflake, BundledWebTunnel, BundledMeek, CachedBridges, CachedDirect }
    internal TimeSpan BootstrapStallLimit {get;set;}=TimeSpan.FromSeconds(90);
    internal TimeSpan BootstrapAttemptLimit {get;set;}=TimeSpan.FromMinutes(6);
    internal int MaximumRecoveryAttempts {get;set;}=3;
    // NET-6: exhaustion of the Auto cascade is not immediately terminal. Regional
    // DPI states change over time (the same network was all-RST at one point and
    // reachable minutes later), so a one-shot cascade misses transient windows.
    // Bounded slow retries restart the cascade from Direct with a fresh attempt
    // budget; a truly dead network still reaches the terminal error after the
    // retry budget (~35 minutes with defaults). Injectable for tests.
    internal int MaximumAutoRetries {get;set;}=5;
    internal TimeSpan AutoRetryDelay {get;set;}=TimeSpan.FromMinutes(3);
    // NET-5a: consecutive failed payload probes escalate into a generation
    // rotation; the limit is injectable for tests.
    internal int DeadPathStrikeLimit {get;set;}=3;
    internal int DeadPathStrikes => Volatile.Read(ref deadPathStrikes);
    internal bool DeadPathRestartRequested => Volatile.Read(ref deadPathRestartRequested)!=0;
    internal Func<string, NetworkSnapshot, CancellationToken, Task<IPAddress[]>>? PhysicalDnsLookup {get;init;}
    // port-audit phase 3 §5.3: bindability seam (PhysicalDnsLookup pattern). Lambda form (CS0123).
    internal Func<int,bool> BindableProbe {get;init;} = port => PortAllocator.IsBindableTcp(port);
    // port-audit phase 3 §5.3: the :294 reallocation condition, extracted for testability —
    // the worker loop is unreachable from unit tests (gated by the real tor.exe trust check,
    // TorBundleTrust.Acquire). Semantics = old condition || bind-probe: WinNAT/HNS
    // reservations have no owning PID, so the Owner table alone is blind to them.
    internal bool SocksPortNeedsReallocation(int port)
        => port<=0||LocalListener.Owner(new IPEndPoint(IPAddress.Loopback,port))!=0||!BindableProbe(port);
    internal void ResetVpnPayload(){Interlocked.Exchange(ref vpnVerifiedGeneration,0);Interlocked.Exchange(ref vpnProofTicks,0);}
    public void ReportVpnPayload(bool success)
    {
        if(!success){ResetVpnPayload();return;}
        var current=Snapshot;if(!current.IsReady)return;
        Interlocked.Exchange(ref vpnVerifiedGeneration,current.Generation);
        Interlocked.Exchange(ref vpnProofTicks,DateTimeOffset.UtcNow.UtcTicks);
        Interlocked.Exchange(ref networkVerifiedGeneration,current.Generation);
        Interlocked.Exchange(ref lastProofTicks,DateTimeOffset.UtcNow.UtcTicks);
    }
    private ManagedTorGateway? gateway;
    public string Executable=>Path.GetFullPath(Path.Combine(module,"tor.exe"));
    internal (int Port,string Username,string Password) FrontEndpoint()
    {
        lock(stateGate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            RegisterResources();
            gateway??=new(()=>Snapshot){Log=Diagnostic};return(gateway.Port,gateway.Username,gateway.Password);
        }
    }
    public TorSnapshot Snapshot=>Volatile.Read(ref snapshot);
    public event Action<TorSnapshot>? Changed;
    public event Action? AvailabilityLost;
    public event Action? BecameReady;
    public Action<string>? Log {get;set;}
    internal Action<string>? NativeDiagnostic {get;set;}
    internal Action<PhysicalEgressEvidence>? PhysicalEgressObserved {get;set;}
    private static TaskCompletionSource<TorSnapshot> NewReady()=>new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<TorSnapshot> EnsureReadyAsync(TorOptions options,NetworkSnapshot physical,CancellationToken ct)
    {
        if(!options.Enabled)throw new InvalidOperationException("Включите встроенный Tor в настройках NetCat.");
        await StartAsync(options,physical,ct).ConfigureAwait(false);
        Task<TorSnapshot> wait;lock(stateGate){if(Snapshot.IsReady)return Snapshot;wait=ready.Task;}
        try{return await wait.WaitAsync(TimeSpan.FromMinutes(8),ct).ConfigureAwait(false);}
        catch(TimeoutException){throw new IOException("Tor ещё не завершил bootstrap. Проверьте статус и мосты в разделе Tor; прямое соединение с VPN не выполняется.");}
    }
    public async Task StartAsync(TorOptions options,NetworkSnapshot physical,CancellationToken ct=default)
    {
        if(!options.Enabled)throw new InvalidOperationException("Встроенный Tor выключен.");
        _=TorOptions.BridgeLines(options);
        var copy=JsonSettings.Clone(options);
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{Options=copy,physical.Name,physical.Index,physical.Address,physical.Ipv6Address,physical.HasIpv6DefaultRoute}))));
        await lifecycle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            RegisterResources();
            if(worker is {IsCompleted:false}&&key==configurationKey)return;
            // Terminal failure is latched. Reconcile cannot create unlimited
            // generations; explicit restart/configuration change is required.
            if(lifetime!=null&&key==configurationKey&&Snapshot.State==TorState.Error)return;
            await StopInternalAsync().ConfigureAwait(false);
            Publish(new(TorState.Starting,0,0,0,generation,TorBundleTrust.Manifest.Version,"Проверка компонентов Tor",Stage:TorStartupStage.VerifyingComponents));
            ModuleIntegrity.CheckPath(root);PrivateFiles.ProtectDirectory(root);PrivateFiles.ProtectDirectory(Path.Combine(root,"data"));
            // Verify before any launch; lifetime holds a second execution lease.
            using(var trust=TorBundleTrust.Acquire(module)){}
            lock(stateGate)
            {
                ObjectDisposedException.ThrowIf(disposed,this);
                configurationKey=key;lifetime=new();ready=NewReady();
                var token=lifetime.Token;worker=Task.Run(()=>RunAsync(copy,physical,token));
            }
        }
        catch(Exception error)when(error is not OperationCanceledException)
        {Publish(new(TorState.Error,0,0,0,generation,TorBundleTrust.Manifest.Version,"Компоненты Tor не прошли проверку или недоступны. Канал Proxy закрыт.",Stage:TorStartupStage.Error));throw;}
        finally{lifecycle.Release();}
    }
    public async Task StopAsync(long expectedGeneration = -1)
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (expectedGeneration >= 0 && Snapshot.Generation != expectedGeneration) return;
            await StopInternalAsync().ConfigureAwait(false);
        }
        finally{lifecycle.Release();}
    }
    public async Task RestartAsync(TorOptions options,NetworkSnapshot physical,CancellationToken ct=default)
    {await StopAsync().ConfigureAwait(false);await StartAsync(options,physical,ct).ConfigureAwait(false);}
    private async Task StopInternalAsync()
    {
        if(lifetime!=null)
        {
            Publish(Snapshot with {State=TorState.Stopping,Stage=TorStartupStage.Stopping,Detail="Останавливаю встроенный Tor"});
            await lifetime.CancelAsync().ConfigureAwait(false);
            if(worker!=null)await worker.ConfigureAwait(false);
            lifetime.Dispose();lifetime=null;worker=null;
        }
        lock(stateGate){if(!ready.Task.IsCompleted)ready.TrySetCanceled();}
        Publish(TorSnapshot.Off with {Generation=generation,Version=TorBundleTrust.Manifest.Version});
    }
    private void Publish(TorSnapshot next)
    {
        bool fireAvailabilityLost = false;
        bool fireBecameReady = false;
        lock(stateGate)
        {
            if(disposed)return;
            if(next.Generation<snapshot.Generation&&next.State!=TorState.Off)return;
            var before=snapshot;snapshot=next;
            if(before.IsReady&&!next.IsReady){gateway?.Invalidate();ResetVpnPayload();fireAvailabilityLost=true;}
            if(!before.IsReady&&next.IsReady)fireBecameReady=true;
        }
        if(fireAvailabilityLost) SafeCall(AvailabilityLost);
        if(fireBecameReady) SafeCall(BecameReady);
        foreach(var handler in Changed?.GetInvocationList()??[])
            try{((Action<TorSnapshot>)handler)(next);}catch{}
    }
    private static void SafeCall(Action? observers)
    {foreach(var handler in observers?.GetInvocationList()??[])try{((Action)handler)();}catch{}}
    private void Diagnostic(string line){try{Log?.Invoke(line);}catch{}}

    private async Task RunAsync(TorOptions options,NetworkSnapshot physical,CancellationToken ct)
    {
        int failures=0;string[] cachedBridges=[];string[] discoveredBridges=[];string[] discoveredWebTunnelBridges=[];string lastNetworkFailure="";
        TorTransportRecord? cachedTransport=null;
        bool hasWarmStartBridges=false;
        var autoStage=AutoTransportStage.Direct;
        var autoAttemptStarted=DateTimeOffset.UtcNow;
        // NET-6: bounded background retry state for the Auto cascade.
        int autoRetries=0;
        TimeSpan pendingDelay=TimeSpan.Zero;
        if(options.BridgeMode==TorBridgeMode.Auto)
        {
            cachedTransport=TorTransportCache.Load(root,physical);
            if(cachedTransport!=null&&!cachedTransport.IsExpired&&cachedTransport.HttpsVerified)
            {
                if(cachedTransport.TransportType=="bridges"&&cachedTransport.Bridges.Length>0)
                {
                    cachedBridges=cachedTransport.Bridges;
                    hasWarmStartBridges=true;
                    if(cachedTransport.Origin is "verified_bundled_snowflake" or "verified_bundled_meek")
                    {
                        var moatUpgrades=TorTransportCache.ConsumeMoatCandidates(root,physical);
                        if(moatUpgrades.Length>0)
                        {
                            discoveredBridges=moatUpgrades;
                            autoStage=AutoTransportStage.MoatObfs4;
                            Diagnostic($"TOR_AUTO upgradeCandidate=moat_over_tor count={moatUpgrades.Length} fallbackCache={cachedTransport.Origin}");
                        }
                        else
                        {
                            autoStage=AutoTransportStage.CachedBridges;
                            Diagnostic($"TOR_AUTO cachedTransport=bridges count={cachedBridges.Length} origin={cachedTransport.Origin} skippingMoatDiscovery=true");
                        }
                    }
                    else
                    {
                        autoStage=AutoTransportStage.CachedBridges;
                        Diagnostic($"TOR_AUTO cachedTransport=bridges count={cachedBridges.Length} origin={cachedTransport.Origin} skippingMoatDiscovery=true");
                    }
                }
                else if(cachedTransport.TransportType=="direct")
                {
                    autoStage=AutoTransportStage.CachedDirect;
                    Diagnostic("TOR_AUTO cachedTransport=direct");
                }
            }
        }
        try
        {
            // The protected lock coordinates any accidental second service for
            // the same data directory; the app's NetworkOwner remains global.
            using var instance=new FileStream(Path.Combine(root,"instance.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            // This carrier is owned by Tor's worker, never by the main router.
            // Bind + IP_UNICAST_IF selects the physical NIC even with TUN up.
            int currentTorPid=0;
            long currentTorStartTicks=0;
            var authorizedExecutables=new HashSet<string>(
                new[]{"tor.exe","pluggable_transports/lyrebird.exe","pluggable_transports/conjure-client.exe","pluggable_transports/webtunnel-client.exe"}
                    .Select(p=>Path.GetFullPath(Path.Combine(module,p)))
                    .Where(File.Exists),
                StringComparer.OrdinalIgnoreCase);
            authorizedExecutables.Add(Executable);
            using var egress=new GuardedDirectGateway
            {
                AuthorizeClientPid=pid=>IsAuthorizedTorClientPid(pid,Volatile.Read(ref currentTorPid),Volatile.Read(ref currentTorStartTicks),Executable,authorizedExecutables),
                Log=Diagnostic
            };
            int allowPtHostResolution=0;
            IReadOnlySet<string> allowedPtHosts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            egress.SetProtectionEnabled(false);egress.DomainGuard.SetEnabled(false);egress.Bind(physical);
            egress.ResolveHostOverride=async(host,token)=>
            {
                if(Volatile.Read(ref allowPtHostResolution)==0||string.IsNullOrWhiteSpace(host))
                    throw new IOException("Tor relay egress requires an IP address.");
                var normalized=host.Trim().TrimEnd('.');
                var hosts=Volatile.Read(ref allowedPtHosts);
                if(!hosts.Contains(normalized))
                    throw new IOException("Tor egress permits only verified pluggable-transport hosts.");
                return await ResolvePtHostAsync(normalized,physical,ct,token).ConfigureAwait(false);
            };
            egress.EgressObserved=value=>{try{PhysicalEgressObserved?.Invoke(value);}catch{}};
            var carrier=new TorPhysicalProxy(egress.Port,egress.Username,egress.Password);
            int resourcePressure=0;
            Task<TorTransportGroups>? discoveryTask=null;
            if(options.BridgeMode==TorBridgeMode.Auto&&!hasWarmStartBridges&&autoStage!=AutoTransportStage.CachedDirect)
            {
                discoveryTask=DiscoverGroupsAsync();
            }
            async Task<TorTransportGroups> DiscoverGroupsAsync()
            {
                try{return await TorBridgeDiscovery.FetchTransportGroupsAsync(physical,ct).ConfigureAwait(false);}
                catch(SocketResourceExhaustedException){Interlocked.Exchange(ref resourcePressure,1);return new TorTransportGroups([],[]);}
                catch(Exception error)when(error is IOException or HttpRequestException or OperationCanceledException or FormatException or System.Text.Json.JsonException)
                {lastNetworkFailure=error is TorBridgeDiscoveryException typed?typed.Message:"Moat: "+error.GetType().Name+". Пробую встроенные транспорты Tor.";Diagnostic("TOR_BRIDGES discoveryUnavailable=true fallback=bundled-transports errorClass="+error.GetType().Name+" stage="+(error is TorBridgeDiscoveryException failure?failure.Stage:"unknown"));return new TorTransportGroups([],[]);}
            }
            while(!ct.IsCancellationRequested)
            {
                bool switchStage=false;
                long epoch=Interlocked.Increment(ref generation);
                Volatile.Write(ref exitCountryCode, "");
                Volatile.Write(ref exitStreamCircuit, "");
                Volatile.Write(ref exitBuiltCircuits, "");
                Interlocked.Exchange(ref forceExitProbe, 0);
                // NET-5a: the dead-path strike chain belongs to one generation.
                Interlocked.Exchange(ref deadPathStrikes, 0);
                Interlocked.Exchange(ref deadPathRestartRequested, 0);
                resources?.SetGeneration(epoch);
                var run=Path.Combine(root,"run-"+epoch+"-"+Guid.NewGuid().ToString("N"));
                PrivateFiles.ProtectDirectory(run);
                var files=new TorRuntimeFiles(run,Path.Combine(root,"data"),Path.Combine(run,"torrc"),Path.Combine(run,"cookie"),Path.Combine(run,"control-port"));
                using var process=new ProcessHost().LogObserverErrors("TOR_CORE", Diagnostic);owned=process;int expectedExit=0,coreExitReported=0;
                void ReportUnexpectedExit(int pid,int code){if(Volatile.Read(ref expectedExit)==0&&!ct.IsCancellationRequested&&!switchStage&&Interlocked.CompareExchange(ref coreExitReported,1,0)==0)Diagnostic($"TOR_CORE_EXIT pid={pid} code={code} hex=0x{code:X8} generation={epoch} unexpected=true");}
                using var processLifetime=CancellationTokenSource.CreateLinkedTokenSource(ct);
                try
                {
                    if(Volatile.Read(ref resourcePressure)!=0)throw new SocketResourceExhaustedException(new System.Net.Sockets.SocketException(10055),"Moat allocation",1);
                    var manifest=TorBundleTrust.Describe(module);
                    int port=preferredPort;
                    if(SocksPortNeedsReallocation(port))port=PortStartup.Distinct(OpenVpnService.FreePort,carrier.Port);
                    int controlPort=PortStartup.Distinct(OpenVpnService.FreePort,carrier.Port,port);
                    var effective=JsonSettings.Clone(options);
                    bool usesBridges=false;
                    string[] stageBridges=[];
                    string stageOrigin="direct";
                    if(options.BridgeMode==TorBridgeMode.Auto)
                    {
                        while(true)
                        {
                            if(autoStage is AutoTransportStage.Direct or AutoTransportStage.CachedDirect)
                            {
                                effective.BridgeMode=TorBridgeMode.None;
                                effective.Bridges="";
                                stageOrigin="direct";
                                break;
                            }
                            if(autoStage==AutoTransportStage.CachedBridges)
                            {
                                stageBridges=cachedBridges;
                                stageOrigin="cached_confirmed";
                            }
                            else if(autoStage==AutoTransportStage.MoatObfs4)
                            {
                                stageBridges=discoveredBridges;
                                stageOrigin="moat_discovery";
                            }
                            else if(autoStage==AutoTransportStage.BundledObfs4)
                            {
                                stageBridges=TorConfiguration.BundledBridges(module,"obfs4");
                                stageOrigin="verified_bundled_obfs4";
                            }
                            else if(autoStage==AutoTransportStage.BundledSnowflake)
                            {
                                stageBridges=TorConfiguration.BundledBridges(module,"snowflake");
                                stageOrigin="verified_bundled_snowflake";
                            }
                            else if(autoStage==AutoTransportStage.BundledWebTunnel)
                            {
                                stageBridges=discoveredWebTunnelBridges.Length>0
                                    ?discoveredWebTunnelBridges
                                    :TorConfiguration.BundledWebTunnelBridges(module);
                                stageOrigin=discoveredWebTunnelBridges.Length>0?"external_webtunnel":"verified_bundled_webtunnel";
                            }
                            else if(autoStage==AutoTransportStage.BundledMeek)
                            {
                                // NET-6: strip the utls option the CDN front rejects (see BundledMeekBridges).
                                stageBridges=TorConfiguration.BundledMeekBridges(module);
                                stageOrigin="verified_bundled_meek";
                            }
                            if(stageBridges.Length>0)
                            {
                                usesBridges=true;
                                effective.BridgeMode=TorBridgeMode.Custom;
                                effective.Bridges=string.Join("\n",stageBridges);
                                Diagnostic($"TOR_AUTO stage={autoStage} origin={stageOrigin} bridges={stageBridges.Length}");
                                break;
                            }
                            if(!TryAdvanceAutoStage(ref autoStage,discoveredBridges,discoveredWebTunnelBridges))
                                throw new TorBootstrapUnavailableException("Встроенные транспорты Tor недоступны.");
                        }
                    }
                    else
                    {
                        usesBridges=effective.BridgeMode is not (TorBridgeMode.None or TorBridgeMode.Auto);
                        if(effective.BridgeMode==TorBridgeMode.Custom)
                            stageBridges=TorOptions.BridgeLines(effective);
                        else if(effective.BridgeMode==TorBridgeMode.BundledObfs4)
                            stageBridges=TorConfiguration.BundledBridges(module,"obfs4");
                    }
                    var ptHosts=TorConfiguration.AllowedPtHosts(module,stageBridges);
                    Volatile.Write(ref allowedPtHosts,ptHosts);
                    bool requiresHostResolution=stageBridges.Any(b=>b.StartsWith("snowflake ",StringComparison.Ordinal)||b.StartsWith("meek_lite ",StringComparison.Ordinal)||b.StartsWith("webtunnel ",StringComparison.Ordinal));
                    Interlocked.Exchange(ref allowPtHostResolution,requiresHostResolution?1:0);
                    await File.WriteAllTextAsync(files.Configuration,TorConfiguration.BuildManaged(module,files,effective,physical,port,false,carrier,controlPort),ct).ConfigureAwait(false);
                    await File.WriteAllTextAsync(files.Configuration+".defaults","# NetCat managed defaults; external Tor configuration is not used.\n",ct).ConfigureAwait(false);
                    Publish(new(TorState.Starting,0,0,0,epoch,manifest.Version,"Запуск tor.exe",Stage:TorStartupStage.StartingProcess,StartedUtc:DateTimeOffset.UtcNow));
                    process.Exited+=ReportUnexpectedExit;
                    // No raw bridge/cookie/Control Protocol messages enter logs.
                    var nativeLogGate=new object();var lastWarning=DateTimeOffset.MinValue;int suppressedWarnings=0;string lastNativeFailure="",lastWarningCategory="";
                    process.Line+=line=>
                    {
                        try{NativeDiagnostic?.Invoke(line);}catch{}
                        if(TorConnectionDiagnostics.ResourcePressure(line))Interlocked.Exchange(ref resourcePressure,1);
                        var warning=line.Contains("[warn]",StringComparison.OrdinalIgnoreCase)||line.Contains("[err]",StringComparison.OrdinalIgnoreCase);
                        // Snowflake reports broker failures as notice-level managed transport messages.
                        if(!warning&&!line.Contains("broker failure EOF",StringComparison.OrdinalIgnoreCase))return;
                        lock(nativeLogGate)
                        {
                            var category=TorConnectionDiagnostics.NativeWarning(line);
                            if(category=="snowflake_broker_eof")lastNativeFailure="Snowflake: посредник закрыл соединение до ответа (EOF).";
                            else if(category=="meek_front_eof")lastNativeFailure="Meek: соединение к CDN-фронту закрыто до ответа (EOF).";
                            if(line.Contains("Proxy Client",StringComparison.OrdinalIgnoreCase))lastNativeFailure="Tor сообщает об отказе подключения через proxy/мост.";
                            else if(line.Contains("clock",StringComparison.OrdinalIgnoreCase))lastNativeFailure="Tor сообщает о возможной ошибке системного времени.";
                            else if(line.Contains("circuit",StringComparison.OrdinalIgnoreCase))lastNativeFailure="Tor сообщает об ошибке построения цепи.";
                            if(category==lastWarningCategory&&DateTimeOffset.UtcNow-lastWarning<TimeSpan.FromSeconds(30)){suppressedWarnings++;return;}
                            Diagnostic($"TOR_NATIVE warning={warning.ToString().ToLowerInvariant()} generation={epoch} category={category} stage={autoStage} progress={Snapshot.Bootstrap} suppressed={suppressedWarnings}");
                            suppressedWarnings=0;lastWarning=DateTimeOffset.UtcNow;lastWarningCategory=category;
                        }
                    };
                    ct.ThrowIfCancellationRequested();
                    process.Start(Path.Combine(module,"tor.exe"),["--defaults-torrc",files.Configuration+".defaults","-f",files.Configuration],directory:module);
                    long startedTicks=0;
                    try{using var startedProcess=Process.GetProcessById(process.Id);startedTicks=startedProcess.StartTime.Ticks;}
                    catch(Exception error)when(error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
                    Volatile.Write(ref currentTorStartTicks,startedTicks);
                    Volatile.Write(ref currentTorPid,process.Id);
                    Publish(Snapshot with{ProcessId=process.Id});
                    using(var startup=CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        startup.CancelAfter(TimeSpan.FromSeconds(20));
                        while(!File.Exists(files.ControlPortFile)||!File.Exists(files.Cookie))
                        {if(!process.Running)throw new IOException("Tor завершился до открытия ControlPort.");await Task.Delay(50,startup.Token).ConfigureAwait(false);}
                    }
                    controlPort=TorConfiguration.ReadControlPort(files.ControlPortFile);
                    using var connect=CancellationTokenSource.CreateLinkedTokenSource(ct);connect.CancelAfter(TimeSpan.FromSeconds(8));
                    using var control=new TorControlSession(token=>TorControlClient.ConnectAsync(controlPort,process.Id,files.Cookie,token));
                    control.StatusEvent+=line=>
                    {
                        var failure=TorConnectionDiagnostics.ControlEvent(line);
                        if(failure.Length>0)lock(nativeLogGate)lastNativeFailure=failure;
                    };
                    await control.ConnectAsync(connect.Token).ConfigureAwait(false);
                    bool hadReady=false;var started=DateTimeOffset.UtcNow;var lastProgressAt=started;int lastProgress=-1;DateTimeOffset? healthySince=null;
                    DateTimeOffset nextPayloadProbe=DateTimeOffset.MinValue,lastActivity=started;long lastBytes=0;
                    while(!ct.IsCancellationRequested)
                    {
                        if(Volatile.Read(ref resourcePressure)!=0)throw new SocketResourceExhaustedException(new System.Net.Sockets.SocketException(10055),"Tor native allocation",1);
                        if(!process.Running)throw new IOException("Процесс Tor завершился.");
                        using var query=CancellationTokenSource.CreateLinkedTokenSource(ct);query.CancelAfter(TimeSpan.FromSeconds(8));
                        var response=await control.CommandAsync("GETINFO version status/bootstrap-phase net/listeners/socks process/pid traffic/read traffic/written status/circuit-established circuit-status stream-status orconn-status",query.Token).ConfigureAwait(false);
                        ct.ThrowIfCancellationRequested();
                        if(!response.Contains("process/pid="+process.Id))throw new IOException("Control Protocol не подтвердил PID Tor.");
                        var version=TorConfiguration.Version(response);
                        if(version!=manifest.Version)throw new IOException("Версия запущенного Tor не соответствует проверенному пакету.");
                        int progress=TorConfiguration.Bootstrap(response);int socks=0;
                        if(progress==100)
                        {
                            socks=TorConfiguration.SocksPort(response);
                            if(LocalListener.Owner(new IPEndPoint(IPAddress.Loopback,socks))!=process.Id)throw new IOException("SOCKS Tor не принадлежит текущему процессу.");
                            if(!hadReady&&!await RouterService.SocksAvailableAsync("127.0.0.1",socks,query.Token).ConfigureAwait(false))throw new IOException("SOCKS5 Tor ещё не отвечает.");
                        }
                        long Bytes(string key)=>long.TryParse(response.FirstOrDefault(l=>l.StartsWith(key+"="))?[(key.Length+1)..],out long value)?Math.Max(0,value):0;
                        bool established=response.Contains("status/circuit-established=1");
                        int Entries(string key)
                        {int index=Array.IndexOf(response,key+"=");if(index<0)return 0;int count=0;while(++index<response.Length&&response[index]!="OK"&&!System.Text.RegularExpressions.Regex.IsMatch(response[index],@"^[a-z][a-z0-9/-]*="))count++;return count;}
                        long received=Bytes("traffic/read"),sent=Bytes("traffic/written");if(received+sent!=lastBytes){lastBytes=received+sent;lastActivity=DateTimeOffset.UtcNow;}
                        if(progress!=lastProgress)
                        {
                            lastProgress=progress;lastProgressAt=DateTimeOffset.UtcNow;
                            Diagnostic($"TOR_BOOTSTRAP generation={epoch} stage={autoStage} progress={progress} controlReady=true");
                        }
                        var overallElapsed=DateTimeOffset.UtcNow-autoAttemptStarted;
                        var stallElapsed=DateTimeOffset.UtcNow-lastProgressAt;
                        var stageElapsed=DateTimeOffset.UtcNow-started;
                        // NET-5b: the overall budget is shared by the whole cascade. When
                        // it expires with stages left, the next stage receives its own
                        // per-generation caps (a reserve) instead of an immediate terminal
                        // error; only the last stage (BundledMeek) terminates on exhaustion.
                        var overallExhausted=options.BridgeMode==TorBridgeMode.Auto&&!hadReady&&overallElapsed>BootstrapAttemptLimit;
                        if(!hadReady&&(options.BridgeMode!=TorBridgeMode.Auto&&(stallElapsed>BootstrapStallLimit||stageElapsed>BootstrapAttemptLimit)
                            ||overallExhausted&&!CanAdvanceAutoStage(autoStage)))
                            throw new TorBootstrapUnavailableException("Bootstrap не продвигается. Проверьте доступность сети и укажите действующие мосты.");
                        var state=progress==100&&established&&socks>0?TorState.Ready:DateTimeOffset.UtcNow-lastProgressAt>TimeSpan.FromMinutes(3)?TorState.Error:TorState.Bootstrapping;
                        long proof=Interlocked.Read(ref lastProofTicks);
                        bool verified=Volatile.Read(ref networkVerifiedGeneration)==epoch&&DateTimeOffset.UtcNow.UtcTicks-proof<TimeSpan.FromSeconds(90).Ticks;
                        var stage=state==TorState.Ready?(verified?TorStartupStage.Ready:TorStartupStage.CheckingCircuits):progress>=95?TorStartupStage.CheckingCircuits:progress<2&&effective.BridgeMode is TorBridgeMode.BundledObfs4 or TorBridgeMode.Custom?TorStartupStage.StartingTransports:TorStartupStage.Bootstrap;
                        string lastFailure;lock(nativeLogGate)lastFailure=lastNativeFailure.Length>0?lastNativeFailure:lastNetworkFailure;
                        var next=new TorSnapshot(state,progress,process.Id,socks,epoch,manifest.Version,
                            state==TorState.Ready?(verified?"Tor передаёт HTTPS-данные. Передача VPN подтверждается отдельно.":"Control, цепь и SOCKS готовы; проверяю передачу данных Tor."):state==TorState.Error?"Bootstrap не завершён. Проверьте сеть и мосты; прямой обход выключен.":AutoStageDetail(options.BridgeMode,autoStage),received,sent,
                            Stage:stage,ControlReady:true,SocksReady:socks>0,CircuitEstablished:established,NetworkVerified:verified,VpnVerified:Volatile.Read(ref vpnVerifiedGeneration)==epoch&&DateTimeOffset.UtcNow.UtcTicks-Interlocked.Read(ref vpnProofTicks)<TimeSpan.FromSeconds(90).Ticks,
                            CircuitCount:Entries("circuit-status"),StreamCount:Entries("stream-status"),OrConnectionCount:Entries("orconn-status"),StartedUtc:started,LastActivityUtc:lastActivity,LastFailure:lastFailure,NetworkMilliseconds:Volatile.Read(ref networkMilliseconds),LastPayloadUtc:proof>0?new DateTimeOffset(proof,TimeSpan.Zero):null,
                            StageStartedUtc:lastProgressAt,LastVpnPayloadUtc:Interlocked.Read(ref vpnProofTicks)>0?new DateTimeOffset(Interlocked.Read(ref vpnProofTicks),TimeSpan.Zero):null,ControlReconnects:control.Reconnects);
                        var (streamCircuit, builtCircuits) = TorConnectionDiagnostics.ActiveExitCircuits(response);
                        var exit=Volatile.Read(ref exitObservation);
                        bool hasValidExit = exit != null && DateTimeOffset.UtcNow - exit.VerifiedUtc < TimeSpan.FromMinutes(3);
                        bool activeExitChanged = false;
                        if(Volatile.Read(ref exitGeneration)==epoch&&exit!=null)
                        {
                            if(streamCircuit.Length>0&&exitStreamCircuit.Length>0&&streamCircuit!=exitStreamCircuit)
                                activeExitChanged=true;
                            else if(builtCircuits.Length>0&&exitBuiltCircuits.Length>0&&builtCircuits!=exitBuiltCircuits&&DateTimeOffset.UtcNow-exit.VerifiedUtc>=TimeSpan.FromSeconds(10))
                                activeExitChanged=true;
                        }
                        if(next.IsReady&&Volatile.Read(ref exitGeneration)==epoch&&exit!=null&&hasValidExit)
                        {
                            var cachedCountry = Volatile.Read(ref exitCountryCode);
                            string country;
                            if(cachedCountry.Length==2)country=cachedCountry;
                            else
                            {
                                // Cosmetic lookup: a failed GETINFO must not tear down a Ready
                                // generation (mirrors the guarded payload-probe lookup below).
                                try{country=TorConnectionDiagnostics.Country(await control.CommandAsync("GETINFO ip-to-country/"+exit.Address,query.Token).ConfigureAwait(false),IPAddress.Parse(exit.Address));}
                                catch(Exception err)when(err is IOException or System.Net.Sockets.SocketException or OperationCanceledException or ObjectDisposedException or FormatException){country="";}
                            }
                            if(country.Length==2)Volatile.Write(ref exitCountryCode,country);
                            next=next with{ExitIp=exit.Address,ExitCountry=country,ExitVerifiedUtc=exit.VerifiedUtc,TorProjectConfirmed=exit.TorProjectConfirmed};
                        }
                        Publish(next);
                        if(next.IsReady)
                        {
                            preferredPort=socks;lock(stateGate)ready.TrySetResult(next);
                            if(!hadReady)Diagnostic($"TOR_READY generation={epoch} pid={process.Id} bootstrap=100 socksOwned=true stage={autoStage} origin={stageOrigin}");
                            hadReady=true;healthySince??=DateTimeOffset.UtcNow;
                            if(activeExitChanged)
                            {
                                Interlocked.Exchange(ref forceExitProbe, 1);
                                nextPayloadProbe=DateTimeOffset.UtcNow;
                            }
                            if(DateTimeOffset.UtcNow>=nextPayloadProbe&&(payloadProbe==null||payloadProbe.IsCompleted))
                            {
                                nextPayloadProbe=DateTimeOffset.UtcNow+TimeSpan.FromSeconds(30);
                                var captureSocks=socks;var capturePid=process.Id;var captureOrigin=stageOrigin;var captureStage=autoStage;
                                var captureStreamCircuit=streamCircuit;var captureBuiltCircuits=builtCircuits;
                                payloadProbe=VerifyPayloadAsync(epoch,capturePid,captureSocks,()=>
                                {
                                    if(Interlocked.Exchange(ref transportSavedGeneration,epoch)!=epoch)
                                        SaveTransportCache(options,effective,usesBridges,stageBridges,cachedTransport,physical,captureOrigin);
                                    if(options.BridgeMode==TorBridgeMode.Auto&&captureStage is AutoTransportStage.BundledSnowflake or AutoTransportStage.BundledWebTunnel or AutoTransportStage.BundledMeek&&discoveredBridges.Length==0&&Interlocked.CompareExchange(ref moatUpgradeGeneration,epoch,0)!=epoch)
                                    {
                                        Interlocked.Exchange(ref moatUpgradeGeneration,epoch);
                                        _=DiscoverReachableMoatCandidatesAsync(captureSocks,capturePid,physical,processLifetime.Token);
                                    }
                                },processLifetime.Token,captureStreamCircuit,captureBuiltCircuits,async(ip,lookupCt)=>
                                {
                                    try{return TorConnectionDiagnostics.Country(await control.CommandAsync("GETINFO ip-to-country/"+ip,lookupCt).ConfigureAwait(false),ip);}
                                    catch(Exception err)when(err is IOException or System.Net.Sockets.SocketException or OperationCanceledException or ObjectDisposedException){return "";}
                                });
                            }
                            if(DateTimeOffset.UtcNow-healthySince>=TimeSpan.FromSeconds(60))failures=0;
                            // NET-5a: the strike chain confirmed a dead HTTPS path — rotate
                            // the generation through the existing recovery path (fresh tor,
                            // fresh circuit) instead of staying Ready with no confirmed
                            // traffic. The flag is consumed once per generation.
                            if(Interlocked.Exchange(ref deadPathRestartRequested,0)!=0)
                                throw new IOException("HTTPS-путь через Tor не подтверждён серией проб. Перезапускаю поколение.");
                        }
                        else healthySince=null;
                        // Adaptive cascade: if we're stuck on a stage that has no bridges to try
                        // (e.g. BundledWebTunnel with empty pt_config), skip immediately rather than
                        // waiting for the full timeout. This prevents wasting time on stages that
                        // are known to be unavailable in the current configuration.
                        bool shouldSkipStage = !next.IsReady && !hadReady && options.BridgeMode == TorBridgeMode.Auto
                            && autoStage is AutoTransportStage.BundledWebTunnel or AutoTransportStage.BundledSnowflake or AutoTransportStage.BundledMeek
                            && stageBridges.Length == 0;
                        if(!next.IsReady&&!hadReady&&options.BridgeMode==TorBridgeMode.Auto&&(ShouldAdvanceAutoStage(autoStage,stageBridges,progress,stallElapsed,stageElapsed,BootstrapStallLimit)||overallExhausted||shouldSkipStage))
                        {
                            if(autoStage is AutoTransportStage.CachedBridges or AutoTransportStage.CachedDirect)
                            {
                                TorTransportCache.Delete(root);
                                cachedBridges=[];
                                Diagnostic($"TOR_AUTO staleCacheCleared=true previous={autoStage} progress={progress}");
                                discoveryTask??=DiscoverGroupsAsync();
                            }
                            if(autoStage is AutoTransportStage.Direct or AutoTransportStage.CachedDirect or AutoTransportStage.CachedBridges)
                            {
                                Publish(Snapshot with{Stage=TorStartupStage.FetchingBridges,Detail="Получение мостов obfs4 от Tor Project…"});
                                try
                                {
                                    var discovered=discoveryTask!=null?await discoveryTask.ConfigureAwait(false):await DiscoverGroupsAsync().ConfigureAwait(false);
                                    discoveredBridges=discovered.Obfs4;
                                    discoveredWebTunnelBridges=discovered.WebTunnel;
                                    Diagnostic("TOR_BOOTSTRAP directDeadlineReached=true next="+(discovered.Obfs4.Length>0?"official-moat-obfs4":"bundled_obfs4")+" count="+discovered.Obfs4.Length+" webtunnelCount="+discovered.WebTunnel.Length);
                                }
                                catch(Exception error)when(!ct.IsCancellationRequested && error is IOException or InvalidDataException or HttpRequestException or OperationCanceledException or FormatException or System.Text.Json.JsonException)
                                {lastNetworkFailure="Moat API не ответил ("+error.GetType().Name+"). Переключаюсь на встроенные транспорты.";Diagnostic("TOR_BRIDGES discoveryUnavailable=true fallback=bundled-transports errorClass="+error.GetType().Name);}
                            }
                            var previousStage=autoStage;
                            if(previousStage==AutoTransportStage.BundledWebTunnel&&stageBridges.Length==0)
                                autoStage=AutoTransportStage.BundledMeek;
                            else if(!TryAdvanceAutoStage(ref autoStage,discoveredBridges,discoveredWebTunnelBridges))
                                throw new TorBootstrapUnavailableException("Bootstrap не продвигается ни напрямую, ни через встроенные транспорты Tor.");
                            Diagnostic($"TOR_AUTO fallback from={previousStage} to={autoStage} progress={progress}");
                            switchStage=true;
                            break;
                        }
                        await Task.Delay(TimeSpan.FromSeconds(1),ct).ConfigureAwait(false);
                    }
                }
                catch(OperationCanceledException)when(ct.IsCancellationRequested){break;}
                catch(Exception error)
                {
                    if(ct.IsCancellationRequested)break;
                    try{NativeDiagnostic?.Invoke("TOR_RECOVERY_DETAIL "+ProcessHost.Redact(error.Message));}catch{}
                    lock(stateGate){if(ready.Task.IsCompleted)ready=NewReady();}
                    failures=Math.Min(failures+1,1000);
                    // NET-6: cascade exhaustion in Auto mode earns a bounded slow
                    // background retry before the terminal error. The retry resets
                    // the cascade to Direct with a fresh attempt budget; transient
                    // DPI windows then get re-checked instead of missed forever.
                    if(error is TorBootstrapUnavailableException&&options.BridgeMode==TorBridgeMode.Auto&&autoRetries<MaximumAutoRetries)
                    {
                        autoRetries++;
                        TorTransportCache.Delete(root);
                        autoStage=AutoTransportStage.Direct;
                        // NET-6b: the retry pause (pendingDelay, consumed at the end of this
                        // loop iteration) elapses before the retried cascade starts. Anchor the
                        // attempt budget to the moment the cascade will actually run (now + delay)
                        // so the pause does not eat into BootstrapAttemptLimit — otherwise a
                        // 3-minute pause halves the 6-minute budget and guillotines BundledMeek
                        // mid-bootstrap (observed in VM11: meek killed at ~60s by overallExhausted).
                        autoAttemptStarted=DateTimeOffset.UtcNow.Add(AutoRetryDelay);
                        // Re-run Moat discovery on the retry: bundled obfs4 bridges can be
                        // stale (TCP-open but dead at the PT handshake), while a fresh Moat
                        // response — if the SNI block lifted — may supply working bridges.
                        discoveryTask=null;
                        pendingDelay=AutoRetryDelay;
                        var minutes=Math.Max(1,(int)AutoRetryDelay.TotalMinutes);
                        Publish(new(TorState.Recovering,0,0,0,epoch,Snapshot.Version,"Tor не подключился. Автоматический повтор через "+minutes+" мин (попытка "+autoRetries+"/"+MaximumAutoRetries+").",RetryAt:DateTimeOffset.UtcNow+AutoRetryDelay,Stage:TorStartupStage.Recovering,LastFailure:ProcessHost.Redact(error.Message)));
                        Diagnostic($"TOR_AUTO_RETRY attempt={autoRetries}/{MaximumAutoRetries} retrySeconds={AutoRetryDelay.TotalSeconds:0}");
                    }
                    else if(error is TorBootstrapUnavailableException or SocketResourceExhaustedException||failures>=MaximumRecoveryAttempts)
                    {
                        if(error is TorBootstrapUnavailableException&&options.BridgeMode==TorBridgeMode.Auto)
                        {
                            TorTransportCache.Delete(root);
                        }
                        var detail=error is SocketResourceExhaustedException?"Сетевые ресурсы исчерпаны. Новые попытки Tor остановлены; проверьте владельцев сокетов в журнале.":"Tor не подключился. Автоматические попытки остановлены; укажите действующие мосты или повторите запуск вручную.";
                        Publish(new(TorState.Error,Snapshot.Bootstrap,0,0,epoch,Snapshot.Version,detail,Stage:TorStartupStage.Error,LastFailure:ProcessHost.Redact(error.Message)));
                        lock(stateGate)ready.TrySetException(new IOException(detail,error));
                        Diagnostic($"TOR_TERMINAL generation={epoch} failures={failures} errorClass={error.GetType().Name} automaticRetry=false");
                        break;
                    }
                    else
                    {
                        var delay=RuntimePlanner.GetBackoff(failures);
                        pendingDelay=delay;
                        Publish(new(TorState.Recovering,0,0,0,epoch,Snapshot.Version,"Восстанавливаю встроенный Tor. Прямой обход VPN выключен.",RetryAt:DateTimeOffset.UtcNow+delay,Stage:TorStartupStage.Recovering,LastFailure:ProcessHost.Redact(error.Message)));
                        Diagnostic($"TOR_RECOVERY generation={epoch} failure={failures} errorClass={error.GetType().Name} retrySeconds={delay.TotalSeconds:0}");
                    }
                }
                finally
                {
                    if(!ct.IsCancellationRequested&&!switchStage&&process.TryGetExited(out int exitedPid,out int exitCode))ReportUnexpectedExit(exitedPid,exitCode);
                    Interlocked.Exchange(ref expectedExit,1);
                    await processLifetime.CancelAsync().ConfigureAwait(false);
                    if(payloadProbe!=null)
                        try{await payloadProbe.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);}catch(Exception error)when(error is OperationCanceledException or TimeoutException){}
                    // A cancelled GETINFO can close its control connection.
                    // Authenticate a fresh owned connection, request shutdown,
                    // and bound the grace period before killing the owned job.
                    if(process.Running)
                    {
                        using var shutdown=new CancellationTokenSource(TimeSpan.FromSeconds(3));
                        try
                        {
                            int controlPort=TorConfiguration.ReadControlPort(files.ControlPortFile);
                            using var graceful=await TorControlClient.ConnectAsync(controlPort,process.Id,files.Cookie,shutdown.Token).ConfigureAwait(false);
                            await graceful.CommandAsync("SIGNAL SHUTDOWN",shutdown.Token).ConfigureAwait(false);
                            while(process.Running)await Task.Delay(50,shutdown.Token).ConfigureAwait(false);
                        }
                        catch(Exception error)when(error is IOException or System.Net.Sockets.SocketException or OperationCanceledException or ObjectDisposedException){}
                    }
                    try{await process.StopAsync().ConfigureAwait(false);}catch(Exception error){Diagnostic("TOR_STOP errorClass="+error.GetType().Name);}
                    Volatile.Write(ref currentTorPid,0);
                    Volatile.Write(ref currentTorStartTicks,0);
                    owned=null;
                    ResetPayloadHttp();
                    // Only this generation's private service files are deleted.
                    // Consensus/guards in DataDirectory persist across restart.
                    try{ModuleIntegrity.CheckPath(run);Directory.Delete(run,true);}catch(IOException){}catch(UnauthorizedAccessException){}
                }
                if(!ct.IsCancellationRequested&&!switchStage&&failures>0)await Task.Delay(pendingDelay,ct).ConfigureAwait(false);
            }
        }
        catch(OperationCanceledException)when(ct.IsCancellationRequested){}
        catch(Exception error)
        {
            Publish(new(TorState.Error,0,0,0,generation,TorBundleTrust.Manifest.Version,"Не удалось получить безопасное владение встроенным Tor."));
            lock(stateGate)ready.TrySetException(new IOException("Запуск встроенного Tor недоступен ("+error.GetType().Name+")."));
        }
    }
    public void Dispose()
    {
        Task? drain;
        lock(stateGate)
        {
            if(disposed)return;disposed=true;
            lifetime?.Cancel();
            drain=worker;
            owned?.Dispose();gateway?.Dispose();ResetPayloadHttp();
            resources?.Dispose();resources=null;
            if(!ready.Task.IsCompleted)ready.TrySetCanceled();
        }
        if(drain!=null)try{drain.Wait(TimeSpan.FromSeconds(5));}catch{}
    }
    private void RegisterResources()
    {
        lock(stateGate)resources??=NetCatResourceManager.Current.RegisterWeak(this,"Встроенный Tor",
            [NetCatResourceKind.ComponentScope,NetCatResourceKind.Socket,NetCatResourceKind.Listener,NetCatResourceKind.Worker,NetCatResourceKind.Cancellation],
            static owner=>owner.Snapshot.State is not (TorState.Off or TorState.Error),
            static async(owner,expected,includeActive,ct)=>
            {
                if(owner.Snapshot.Generation!=expected)return;
                if(!includeActive&&owner.Snapshot.State is not (TorState.Off or TorState.Error))return;
                ct.ThrowIfCancellationRequested();if(includeActive)await owner.StopAsync(expected).ConfigureAwait(false);
                lock(owner.stateGate){if(owner.Snapshot.Generation==expected){owner.gateway?.Dispose();owner.gateway=null;}}
            },10);
    }
    private async Task<IPAddress[]> ResolvePtHostAsync(string host,NetworkSnapshot physical,CancellationToken lifetimeToken,CancellationToken callToken)
    {
        if(PhysicalDnsLookup is {} customLookup)
        {
            var custom=await customLookup(host,physical,callToken).ConfigureAwait(false);
            var validCustom=custom.Where(TorConnectionDiagnostics.IsPublicTorExitIp).ToArray();
            if(validCustom.Length==0)throw new IOException("Physical DNS returned no public IPv4 for Tor PT host.");
            return validCustom;
        }
        if(physical.Index<=0||!IPAddress.TryParse(physical.Address,out var source)||source.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork||
           !IPAddress.TryParse(physical.Dns,out var dns)||dns.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)
            throw new IOException("Для встроенных транспортов Tor требуется подтверждённый физический DNS.");
        var link=new OpenVpnLink(physical.Name,physical.Index,physical.Address,"0.0.0.0",physical.Dns);
        var resolved=await OpenVpnDestinationDns.ResolveAsync(host,link,()=>!lifetimeToken.IsCancellationRequested,callToken).ConfigureAwait(false);
        var valid=resolved.Select(r=>r.Address).Where(TorConnectionDiagnostics.IsPublicTorExitIp).ToArray();
        if(valid.Length==0)throw new IOException("Физический DNS не вернул публичный IPv4 для транспорта Tor.");
        return valid;
    }
    internal static bool TryAdvanceAutoStage(ref AutoTransportStage stage,string[] moatBridges,IReadOnlyList<string>? webTunnelBridges=null)
    {
        var webTunnels=(IReadOnlyList<string>)(webTunnelBridges??Array.Empty<string>());
        switch(stage)
        {
            case AutoTransportStage.CachedBridges:
            case AutoTransportStage.CachedDirect:
                stage=NextBridgeStage(AutoTransportStage.BundledObfs4,moatBridges,webTunnels);
                return true;
            case AutoTransportStage.Direct:
                stage=NextBridgeStage(AutoTransportStage.BundledObfs4,moatBridges,webTunnels);
                return true;
            case AutoTransportStage.MoatObfs4:
                stage=NextBridgeStage(AutoTransportStage.BundledObfs4,moatBridges,webTunnels);
                return true;
            case AutoTransportStage.BundledObfs4:
                if(webTunnels.Count>0)stage=AutoTransportStage.BundledWebTunnel;
                else stage=AutoTransportStage.BundledSnowflake;
                return true;
            case AutoTransportStage.BundledSnowflake:
                // The shared overall budget may expire before this generation starts a new
                // process. Still allow the deterministic final cascade transition when no
                // external WebTunnel is available; otherwise preserve the discovered route.
                stage=webTunnels.Count>0?AutoTransportStage.BundledWebTunnel:AutoTransportStage.BundledMeek;
                return true;
            case AutoTransportStage.BundledWebTunnel:
                stage=AutoTransportStage.BundledMeek;
                return true;
            default:
                return false;
        }
    }
    private static AutoTransportStage NextBridgeStage(AutoTransportStage candidate,IReadOnlyList<string> obfs4Bridges,IReadOnlyList<string> webTunnelBridges)
    {
        while(true)
        {
            if(candidate is AutoTransportStage.BundledWebTunnel && webTunnelBridges.Count > 0) return candidate;
            if(candidate is not (AutoTransportStage.MoatObfs4 or AutoTransportStage.BundledObfs4) || obfs4Bridges.Count > 0) return candidate;
            if(candidate == AutoTransportStage.BundledMeek) return candidate;
            if(!TryAdvanceAutoStage(ref candidate,[],webTunnelBridges))return AutoTransportStage.BundledMeek;
        }
    }
    // NET-5b: does the cascade still have a stage after the current one?
    private static bool CanAdvanceAutoStage(AutoTransportStage stage)
    {
        var candidate=stage;
        return TryAdvanceAutoStage(ref candidate,[],[]);
    }
    internal static bool ShouldAdvanceAutoStage(AutoTransportStage stage,string[] stageBridges,int progress,TimeSpan stallElapsed,TimeSpan stageElapsed,TimeSpan stallLimit)
    {
        if(stage==AutoTransportStage.CachedBridges)
        {
            if(stageBridges.Any(b=>b.StartsWith("snowflake ",StringComparison.Ordinal)))stage=AutoTransportStage.BundledSnowflake;
            else if(stageBridges.Any(b=>b.StartsWith("meek_lite ",StringComparison.Ordinal)))stage=AutoTransportStage.BundledMeek;
        }
        TimeSpan Cap(int seconds)=>TimeSpan.FromSeconds(seconds)<stallLimit?TimeSpan.FromSeconds(seconds):stallLimit;
        return stage switch
        {
            AutoTransportStage.Direct=>progress<=10?stallElapsed>=Cap(20)||stageElapsed>=Cap(30):stageElapsed>=Cap(45),
            AutoTransportStage.CachedDirect=>progress<=10?stallElapsed>=Cap(20):stageElapsed>=Cap(45),
            AutoTransportStage.CachedBridges=>progress<=10?stallElapsed>=Cap(25):stageElapsed>=Cap(50),
            AutoTransportStage.MoatObfs4=>progress<=10?stallElapsed>=Cap(25):stageElapsed>=Cap(55),
            AutoTransportStage.BundledObfs4=>progress<=10?stallElapsed>=Cap(25):stageElapsed>=Cap(50),
            AutoTransportStage.BundledSnowflake=>progress<=15?stallElapsed>=Cap(60):stallElapsed>=Cap(45)||stageElapsed>=TimeSpan.FromSeconds(120),
            AutoTransportStage.BundledWebTunnel=>progress<=15?stallElapsed>=Cap(45):stallElapsed>=Cap(30)||stageElapsed>=TimeSpan.FromSeconds(90),
            AutoTransportStage.BundledMeek=>stallElapsed>=Cap(progress<=15?45:90),
            _=>false
        };
    }
    private static string AutoStageDetail(TorBridgeMode mode,AutoTransportStage stage)
    {
        if(mode!=TorBridgeMode.Auto)return "Tor подключается к сети…";
        return stage switch
        {
            AutoTransportStage.Direct or AutoTransportStage.CachedDirect=>"Подключаюсь к Tor напрямую…",
            AutoTransportStage.MoatObfs4=>"Подключаюсь через мосты obfs4 от Tor Project…",
            AutoTransportStage.BundledObfs4=>"Пробую комплектные мосты obfs4…",
            AutoTransportStage.BundledSnowflake=>"Переключаюсь на встроенный транспорт Snowflake…",
            AutoTransportStage.BundledWebTunnel=>"Переключаюсь на встроенный транспорт WebTunnel…",
            AutoTransportStage.BundledMeek=>"Переключаюсь на встроенный транспорт Meek…",
            AutoTransportStage.CachedBridges=>"Подключаюсь через сохранённый проверенный транспорт Tor…",
            _=>"Tor подключается к сети…"
        };
    }
    internal void TestSaveTransportCache(TorOptions options,TorOptions effective,bool autoBridges,string[] discoveredBridges,TorTransportRecord? cachedTransport,NetworkSnapshot physical) =>
        SaveTransportCache(options, effective, autoBridges, discoveredBridges, cachedTransport, physical, null);

    private void SaveTransportCache(TorOptions options,TorOptions effective,bool autoBridges,string[] discoveredBridges,TorTransportRecord? cachedTransport,NetworkSnapshot physical,string? stageOrigin)
    {
        if(options.BridgeMode!=TorBridgeMode.Auto)return;
        try
        {
            string[] bridgesToSave=[];
            string origin=stageOrigin??"direct";
            if(autoBridges)
            {
                if(discoveredBridges.Length>0)
                {
                    bridgesToSave=discoveredBridges;
                    origin=stageOrigin??(cachedTransport!=null&&cachedTransport.Bridges.SequenceEqual(discoveredBridges)?"cached_confirmed":"moat_discovery");
                }
                else
                {
                    bridgesToSave=TorOptions.BridgeLines(effective);
                    origin=stageOrigin??"verified_bundled";
                }
            }
            var sig=TorTransportCache.ComputeSignature(physical);
            TorTransportCache.Save(root,new TorTransportRecord(
                autoBridges?"bridges":"direct",
                effective.BridgeMode.ToString(),
                bridgesToSave,
                origin,
                DateTimeOffset.UtcNow,
                TimeSpan.FromDays(7),
                sig,
                true));
            Diagnostic($"TOR_TRANSPORT_CACHE_SAVED transport={(autoBridges?"bridges":"direct")} origin={origin} sig={sig} httpsVerified=true");
        }
        catch{}
    }
    private async Task DiscoverReachableMoatCandidatesAsync(int socksPort,int pid,NetworkSnapshot physical,CancellationToken ct)
    {
        try
        {
            var bridges=await TorBridgeDiscovery.FetchThroughSocksAsync(socksPort,pid,ct).ConfigureAwait(false);
            if(bridges.Length==0||physical.Index<=0||!IPAddress.TryParse(physical.Address,out var source)||source.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)
                return;
            var link=new OpenVpnLink(physical.Name,physical.Index,physical.Address,"0.0.0.0",physical.Dns);
            var reachable=new List<string>();
            foreach(var line in bridges)
            {
                var parts=line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                if(parts.Length<2||!IPEndPoint.TryParse(parts[1],out var ep)||ep.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)
                    continue;
                using var socket=new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork,System.Net.Sockets.SocketType.Stream,System.Net.Sockets.ProtocolType.Tcp);
                try
                {
                    OpenVpnDestinationDns.Bind(socket,link);
                    using var probeCts=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    probeCts.CancelAfter(TimeSpan.FromMilliseconds(1800));
                    await socket.ConnectAsync(ep.Address,ep.Port,probeCts.Token).ConfigureAwait(false);
                    reachable.Add(line);
                }
                catch when(!ct.IsCancellationRequested){}
            }
            if(reachable.Count>0)
            {
                TorTransportCache.SaveMoatCandidates(root,physical,reachable.ToArray());
                Diagnostic($"TOR_MOAT_UPGRADE_SAVED reachable={reachable.Count} total={bridges.Length}");
            }
        }
        catch when(!ct.IsCancellationRequested){}
    }

    private void ResetPayloadHttp()
    {
        (long Epoch,int Pid,int Port,HttpMessageHandler Handler,HttpClient Client)? previous;
        lock(payloadHttpGate){previous=payloadHttp;payloadHttp=null;}
        if(previous is {} active)
        {
            try{active.Client.Dispose();}catch{}
            try{active.Handler.Dispose();}catch{}
        }
    }

    // NET-5a: consecutive failed probes escalate into a generation rotation
    // (deadPathRestartRequested) instead of an endless Ready state with no
    // confirmed traffic. Teardown cancellation does not count (ct guard).
    private void RecordDeadPathStrike(long epoch,string errorClass)
    {
        var strikes=Interlocked.Increment(ref deadPathStrikes);
        if(strikes>=DeadPathStrikeLimit)Interlocked.Exchange(ref deadPathRestartRequested,1);
        Diagnostic($"TOR_PAYLOAD generation={epoch} httpsConfirmed=false errorClass={errorClass} vpnPayload=not-measured strikes={strikes}");
    }

    private (HttpClient Client,bool Reused) AcquirePayloadClient(long epoch,int pid,int port)
    {
        lock(payloadHttpGate)
        {
            if(payloadHttp is {} existing && existing.Epoch==epoch && existing.Pid==pid && existing.Port==port)
                return (existing.Client,true);
            var stale=payloadHttp;
            payloadHttp=null;
            if(stale is {} s)
            {
                try{s.Client.Dispose();}catch{}
                try{s.Handler.Dispose();}catch{}
            }
            var handler=HttpHandlerFactory(port);
            var client=new HttpClient(handler,disposeHandler:false){Timeout=Timeout.InfiniteTimeSpan};
            payloadHttp=(epoch,pid,port,handler,client);
            return (client,false);
        }
    }

    private static HttpMessageHandler DefaultHttpHandlerFactory(int port) =>
        new SocketsHttpHandler
        {
            UseProxy=true,
            Proxy=new WebProxy("socks5://127.0.0.1:"+port),
            AllowAutoRedirect=false,
            ConnectTimeout=TimeSpan.FromSeconds(8),
            PooledConnectionLifetime=TimeSpan.FromMinutes(3),
            PooledConnectionIdleTimeout=TimeSpan.FromMinutes(3)
        };

    private static readonly Func<int, HttpMessageHandler> DefaultHttpHandlerDelegate = DefaultHttpHandlerFactory;
    internal Func<int, HttpMessageHandler> HttpHandlerFactory { get; init; } = DefaultHttpHandlerDelegate;

    internal Func<int, int, CancellationToken, Task<TorExitObservation>> ExitProbe { get; init; } =
        TorExitProbe.QueryAsync;

    internal TorExitObservation? ObservedExit => Volatile.Read(ref exitObservation);

    internal Task TestVerifyPayloadAsync(long epoch, int pid, int port, Action? onHttpsConfirmed, CancellationToken ct, string streamCircuit = "", string builtCircuits = "", Func<IPAddress, CancellationToken, Task<string>>? countryLookup = null) =>
        VerifyPayloadAsync(epoch, pid, port, onHttpsConfirmed, ct, streamCircuit, builtCircuits, countryLookup);

    private async Task VerifyPayloadAsync(long epoch,int pid,int port,Action? onHttpsConfirmed,CancellationToken ct,string streamCircuit="",string builtCircuits="",Func<IPAddress,CancellationToken,Task<string>>? countryLookup=null)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            if(LocalListener.Owner(new IPEndPoint(IPAddress.Loopback,port))!=pid){ResetPayloadHttp();return;}
            var (http,reusedClient)=AcquirePayloadClient(epoch,pid,port);
            using var response=await http.GetAsync("https://www.gstatic.com/generate_204",HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false);
            if(response.StatusCode!=HttpStatusCode.NoContent){ResetPayloadHttp();RecordDeadPathStrike(epoch,"HttpStatus"+(int)response.StatusCode);return;}
            Interlocked.Exchange(ref deadPathStrikes,0);
            long measuredMs=watch.ElapsedMilliseconds;
            // Measure steady-state warm HTTP RTT right after the cold TLS handshake so HTTP-пинг
            // matches VPN's post-warmup HTTP latency instead of counting multi-RTT TLS setup.
            if(!reusedClient && ReferenceEquals(HttpHandlerFactory,DefaultHttpHandlerDelegate))
            {
                try
                {
                    var warmWatch=System.Diagnostics.Stopwatch.StartNew();
                    using var warmDeadline=CancellationTokenSource.CreateLinkedTokenSource(ct);warmDeadline.CancelAfter(TimeSpan.FromSeconds(5));
                    using var warmResponse=await http.GetAsync("https://www.gstatic.com/generate_204",HttpCompletionOption.ResponseHeadersRead,warmDeadline.Token).ConfigureAwait(false);
                    if(warmResponse.StatusCode==HttpStatusCode.NoContent)
                        measuredMs=warmWatch.ElapsedMilliseconds;
                }
                catch when(!ct.IsCancellationRequested){}
            }
            if(Snapshot.Generation==epoch && Snapshot.ProcessId==pid && Snapshot.IsReady)
            {
                var proofTicks=DateTimeOffset.UtcNow.UtcTicks;
                var ms=(int)Math.Min(int.MaxValue,measuredMs);
                Interlocked.Exchange(ref networkVerifiedGeneration,epoch);
                Interlocked.Exchange(ref lastProofTicks,proofTicks);
                Interlocked.Exchange(ref networkMilliseconds,ms);
                var currentSnapshot=Snapshot;
                if(currentSnapshot.Generation==epoch && currentSnapshot.ProcessId==pid && currentSnapshot.IsReady)
                    Publish(currentSnapshot with
                    {
                        NetworkVerified=true,
                        NetworkMilliseconds=ms,
                        LastPayloadUtc=new DateTimeOffset(proofTicks,TimeSpan.Zero),
                        Stage=TorStartupStage.Ready,
                        Detail="Tor передаёт HTTPS-данные. Передача VPN подтверждается отдельно."
                    });
                Diagnostic($"TOR_PAYLOAD generation={epoch} httpsConfirmed=true latencyMs={measuredMs} reused={reusedClient} vpnPayload=not-measured");
                var currentExit=Volatile.Read(ref exitObservation);
                var prevStreamCircuit = Volatile.Read(ref exitStreamCircuit);
                var prevBuiltCircuits = Volatile.Read(ref exitBuiltCircuits);
                bool circuitTriggered = Interlocked.Exchange(ref forceExitProbe, 0) != 0 ||
                    (streamCircuit.Length > 0 && prevStreamCircuit.Length > 0 && streamCircuit != prevStreamCircuit) ||
                    (builtCircuits.Length > 0 && prevBuiltCircuits.Length > 0 && builtCircuits != prevBuiltCircuits);
                bool needExitProbe = circuitTriggered ||
                    Volatile.Read(ref exitGeneration)!=epoch ||
                    currentExit is not { TorProjectConfirmed:true } ||
                    DateTimeOffset.UtcNow-currentExit.VerifiedUtc>=TimeSpan.FromSeconds(45);
                if(!needExitProbe)
                {
                    try{onHttpsConfirmed?.Invoke();}catch{}
                    return;
                }
                using var identityDeadline=CancellationTokenSource.CreateLinkedTokenSource(ct);identityDeadline.CancelAfter(TimeSpan.FromSeconds(25));
                try
                {
                    var identity=await ExitProbe(port,pid,identityDeadline.Token).ConfigureAwait(false);
                    string country = "";
                    if (countryLookup != null && IPAddress.TryParse(identity.Address, out var parsedIp))
                        country = await countryLookup(parsedIp, identityDeadline.Token).ConfigureAwait(false);
                    if(Snapshot.Generation==epoch&&Snapshot.ProcessId==pid&&Snapshot.IsReady)
                    {
                        Volatile.Write(ref exitObservation,identity);
                        Volatile.Write(ref exitGeneration,epoch);
                        if(streamCircuit.Length>0)Volatile.Write(ref exitStreamCircuit,streamCircuit);
                        if(builtCircuits.Length>0)Volatile.Write(ref exitBuiltCircuits,builtCircuits);
                        Volatile.Write(ref exitCountryCode, country);
                        Diagnostic($"TOR_EXIT generation={epoch} ipObservedThroughOwnedSocks=true torProjectConfirmed={identity.TorProjectConfirmed}");
                        var withExit=Snapshot;
                        if(withExit.Generation==epoch&&withExit.ProcessId==pid&&withExit.IsReady)
                        {
                            var preservedCountry = country.Length==2 ? country : (string.Equals(withExit.ExitIp, identity.Address, StringComparison.OrdinalIgnoreCase) ? withExit.ExitCountry : "");
                            if(preservedCountry.Length==2)Volatile.Write(ref exitCountryCode, preservedCountry);
                            Publish(withExit with{ExitIp=identity.Address,ExitCountry=preservedCountry,ExitVerifiedUtc=identity.VerifiedUtc,TorProjectConfirmed=identity.TorProjectConfirmed});
                        }
                        if(identity.TorProjectConfirmed)
                        {
                            try{onHttpsConfirmed?.Invoke();}catch{}
                        }
                    }
                }
                catch(Exception error)when(error is HttpRequestException or IOException or OperationCanceledException or TorExitRejectedException or System.Text.Json.JsonException)
                {if(!ct.IsCancellationRequested)Diagnostic($"TOR_EXIT generation={epoch} confirmed=false errorClass={error.GetType().Name}");}
            }
        }
        catch(Exception error)when(error is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            ResetPayloadHttp();
            if(!ct.IsCancellationRequested)RecordDeadPathStrike(epoch,error.GetType().Name);
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation { public nint ExitStatus, PebBaseAddress, AffinityMask, BasePriority, UniqueProcessId, InheritedFromUniqueProcessId; }
    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process,int processInformationClass,out ProcessBasicInformation info,int processInformationLength,out int returnLength);
    private static int ParentProcessId(Process process)
        => NtQueryInformationProcess(process.Handle,0,out var info,Marshal.SizeOf<ProcessBasicInformation>(),out _)==0
            ? checked((int)info.InheritedFromUniqueProcessId) : 0;
    [System.Runtime.InteropServices.DllImport("kernel32.dll",EntryPoint="QueryFullProcessImageNameW",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    private static extern bool QueryFullProcessImageName(IntPtr process,int flags,[System.Runtime.InteropServices.Out] char[] exeName,ref int size);

    private static string? TryProcessExecutablePath(Process process)
    {
        if(OperatingSystem.IsWindows())
        {
            try
            {
                var buffer=new char[1024];
                int length=buffer.Length;
                if(QueryFullProcessImageName(process.Handle,0,buffer,ref length)&&length>0)
                    return new string(buffer,0,length);
            }
            catch(Exception error)when(error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException){}
        }
        try{return process.MainModule?.FileName;}
        catch{return null;}
    }

    internal static bool IsAuthorizedTorClientPid(int pid,int activeTorPid,long activeTorStartTicks,string torExecutable,IReadOnlySet<string> allowedExecutables)
    {
        if(pid<=0||activeTorPid<=0)return false;
        try
        {
            using var candidate=Process.GetProcessById(pid);
            var mainPath=TryProcessExecutablePath(candidate);
            if(string.IsNullOrWhiteSpace(mainPath))return false;
            var normalized=Path.GetFullPath(mainPath);
            if(pid==activeTorPid)
            {
                if(!normalized.Equals(Path.GetFullPath(torExecutable),StringComparison.OrdinalIgnoreCase))return false;
                return activeTorStartTicks<=0||Math.Abs(candidate.StartTime.Ticks-activeTorStartTicks)<=TimeSpan.FromSeconds(5).Ticks;
            }
            if(!allowedExecutables.Contains(normalized))return false;
            if(ParentProcessId(candidate)!=activeTorPid)return false;
            return activeTorStartTicks<=0||candidate.StartTime.Ticks>=activeTorStartTicks-TimeSpan.FromSeconds(2).Ticks;
        }
        catch(Exception error)when(error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
