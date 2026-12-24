using System.Diagnostics;

namespace NetCat.Core;

public enum NetCatResourceKind { ComponentScope,NativeJob,Socket,Listener,PortLease,DnsProxySessions,Worker,Timer,Cancellation,RouteScope,TrustLease }
public sealed record ResourceDescriptor(Guid Id,Guid InstanceId,int OwnerPid,DateTimeOffset OwnerCreatedUtc,string Component,
    long Generation,DateTimeOffset CreatedUtc,bool Active,bool Cleaning,NetCatResourceKind[] Kinds,int NativePid=0,DateTimeOffset? NativeCreatedUtc=null,int[]? NativePids=null);
public sealed record ResourceCleanupItem(Guid Id,string Component,string Result,string ErrorClass="");
public sealed record ResourceCleanupResult(IReadOnlyList<ResourceDescriptor> Before,IReadOnlyList<ResourceDescriptor> After,IReadOnlyList<ResourceCleanupItem> Items);

// Tracks ownership scopes, not guessed counts of objects inside those scopes.
// Scope cleanup delegates are supplied by the actual owner; this manager never
// finds/kills a process by name, takes over foreign sockets or deletes routes.
public sealed class NetCatResourceManager
{
    private sealed record Entry(ResourceDescriptor Descriptor,Func<bool> Active,Func<long,bool,CancellationToken,Task> Cleanup,int Order,Func<int[]>? Members=null);
    public static NetCatResourceManager Current {get;}=new();
    public Guid InstanceId {get;}=Guid.NewGuid();
    private readonly int ownerPid=Environment.ProcessId;
    private readonly DateTimeOffset ownerCreated=OwnerStart();
    private readonly object gate=new();
    private readonly Dictionary<Guid,Entry> entries=[];
    private readonly Dictionary<Guid,CancellationTokenSource> activeCleanups=[];
    private readonly SemaphoreSlim cleaning=new(1,1);
    private static DateTimeOffset OwnerStart(){using var process=Process.GetCurrentProcess();return process.StartTime.ToUniversalTime();}
    public Registration Register(string component,NetCatResourceKind[] kinds,Func<bool> active,Func<long,bool,CancellationToken,Task> cleanup,int order=100)
    {
        var id=Guid.NewGuid();
        lock(gate)entries.Add(id,new(new(id,InstanceId,ownerPid,ownerCreated,component,0,DateTimeOffset.UtcNow,false,false,kinds.ToArray()),active,cleanup,order));
        return new(this,id);
    }
    public Registration RegisterWeak<T>(T owner,string component,NetCatResourceKind[] kinds,Func<T,bool> active,Func<T,long,bool,CancellationToken,Task> cleanup,int order=100,Func<T,int[]>? nativeMembers=null)where T:class
    {
        var weak=new WeakReference<T>(owner);
        var registration=Register(component,kinds,()=>weak.TryGetTarget(out var value)&&active(value),
            (generation,includeActive,ct)=>weak.TryGetTarget(out var value)?cleanup(value,generation,includeActive,ct):Task.CompletedTask,order);
        if(nativeMembers!=null)lock(gate){var item=entries[registration.Id];entries[registration.Id]=item with{Members=()=>weak.TryGetTarget(out var value)?nativeMembers(value):[]};}
        return registration;
    }
    public IReadOnlyList<ResourceDescriptor> Snapshot()
    {
        Entry[] copy;lock(gate)copy=entries.Values.ToArray();
        return copy.Select(item=>item.Descriptor with {Active=IsActive(item),NativePids=Members(item)}).ToArray();
    }
    private static int[] Members(Entry item){try{var m=item.Members?.Invoke();return m!=null&&m.Length>0?m:(item.Descriptor.NativePid>0?[item.Descriptor.NativePid]:[]);}catch{return item.Descriptor.NativePid>0?[item.Descriptor.NativePid]:[];}}
    private static bool IsActive(Entry item){try{return item.Active();}catch{return true;}}
    public async Task<ResourceCleanupResult> CleanupAsync(bool includeActive,CancellationToken ct,IReadOnlyDictionary<Guid,long>? confirmedActive=null)
    {
        if(!await cleaning.WaitAsync(0,ct).ConfigureAwait(false))throw new InvalidOperationException("Очистка уже выполняется.");
        try
        {
            var before=Snapshot();var results=new List<ResourceCleanupItem>();Entry[] copy;
            lock(gate)copy=entries.Values.OrderBy(e=>e.Order).ToArray();
            foreach(var item in copy)
            {
                ct.ThrowIfCancellationRequested();
                long targetGeneration;
                CancellationTokenSource? itemCts=null;
                lock(gate)
                {
                    if(!entries.TryGetValue(item.Descriptor.Id,out var latest)||latest.Descriptor.Generation!=item.Descriptor.Generation)
                    {results.Add(new(item.Descriptor.Id,item.Descriptor.Component,"skipped-new-generation"));continue;}
                    targetGeneration=latest.Descriptor.Generation;
                    itemCts=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    if(activeCleanups.Remove(item.Descriptor.Id,out var priorCts))priorCts.Dispose();
                    activeCleanups[item.Descriptor.Id]=itemCts;
                    entries[item.Descriptor.Id]=latest with{Descriptor=latest.Descriptor with{Cleaning=true}};
                }
                try
                {
                    bool active=IsActive(item);
                    if(active)
                    {
                        if(!includeActive)
                        {results.Add(new(item.Descriptor.Id,item.Descriptor.Component,"active-preserved"));continue;}
                        if(confirmedActive==null||!confirmedActive.TryGetValue(item.Descriptor.Id,out var approved)||approved!=targetGeneration)
                        {results.Add(new(item.Descriptor.Id,item.Descriptor.Component,"unconfirmed-generation-preserved"));continue;}
                    }
                    await item.Cleanup(targetGeneration,active && includeActive,itemCts.Token).ConfigureAwait(false);
                    lock(gate)
                    {
                        if(!entries.TryGetValue(item.Descriptor.Id,out var current)||current.Descriptor.Generation!=targetGeneration)
                        {results.Add(new(item.Descriptor.Id,item.Descriptor.Component,"cleanup-superseded"));}
                        else
                        {results.Add(new(item.Descriptor.Id,item.Descriptor.Component,"cleanup-completed"));}
                    }
                }
                catch(OperationCanceledException)when(!ct.IsCancellationRequested)
                {results.Add(new(item.Descriptor.Id,item.Descriptor.Component,"cleanup-failed","TimeoutException"));}
                catch(Exception error)when(!ct.IsCancellationRequested)
                {results.Add(new(item.Descriptor.Id,item.Descriptor.Component,"cleanup-failed",error.GetType().Name));}
                finally
                {
                    lock(gate)
                    {
                        if(activeCleanups.Remove(item.Descriptor.Id,out var currentCts))currentCts.Dispose();
                        if(entries.TryGetValue(item.Descriptor.Id,out var latest))entries[item.Descriptor.Id]=latest with{Descriptor=latest.Descriptor with{Cleaning=false}};
                    }
                }
            }
            return new(before,Snapshot(),results);
        }
        finally{cleaning.Release();}
    }
    public sealed class Registration:IDisposable
    {
        private readonly NetCatResourceManager manager;private readonly Guid id;private int disposed;
        public Guid Id=>id;
        internal Registration(NetCatResourceManager manager,Guid id){this.manager=manager;this.id=id;}
        ~Registration(){Dispose();}
        public void SetComponent(string name)
        {lock(manager.gate)if(manager.entries.TryGetValue(id,out var item))manager.entries[id]=item with{Descriptor=item.Descriptor with{Component=name}};}
        public void SetGeneration(long generation,int nativePid=0,DateTimeOffset? nativeCreatedUtc=null)
        {
            lock(manager.gate)if(manager.entries.TryGetValue(id,out var item))
            {
                if(item.Descriptor.Generation!=generation&&manager.activeCleanups.TryGetValue(id,out var inFlight))
                {
                    try{inFlight.Cancel();}catch(ObjectDisposedException){}
                }
                manager.entries[id]=item with{Descriptor=item.Descriptor with{Generation=generation,NativePid=nativePid,NativeCreatedUtc=nativeCreatedUtc}};
            }
        }
        public void Dispose()
        {
            if(Interlocked.Exchange(ref disposed,1)==0)
            {
                lock(manager.gate)
                {
                    if(manager.activeCleanups.Remove(id,out var inFlight))
                    {
                        try{inFlight.Cancel();}catch(ObjectDisposedException){}
                        inFlight.Dispose();
                    }
                    manager.entries.Remove(id);
                }
            }
            GC.SuppressFinalize(this);
        }
    }
}
