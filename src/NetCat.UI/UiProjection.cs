using System.Windows.Threading;

namespace NetCat.UI;

// Capture the creating dispatcher even without Application/MainWindow (STA tests).
internal sealed class UiProjection:IDisposable
{
    private readonly object gate=new();
    private readonly Dictionary<string,Action> latest=[];
    private bool scheduled;
    private volatile bool disposed;
    internal long Posted,Executed,Coalesced;
    internal double MaximumQueueMilliseconds;
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Action<Exception> failed;
    public UiProjection(Action<Exception> failed) => this.failed = failed;
    public bool CheckAccess() => dispatcher.CheckAccess();
    public void Post(Action action)
    {
        if(disposed)return;
        Interlocked.Increment(ref Posted);var posted=System.Diagnostics.Stopwatch.GetTimestamp();
        void Project() { try {MaximumQueueMilliseconds=Math.Max(MaximumQueueMilliseconds,System.Diagnostics.Stopwatch.GetElapsedTime(posted).TotalMilliseconds);Interlocked.Increment(ref Executed); action(); } catch (Exception ex) { failed(ex); } }
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        if (dispatcher.CheckAccess()) Project();
        else _ = dispatcher.BeginInvoke(Project, DispatcherPriority.DataBind);
    }
    public void PostCoalesced(string key,Action action)
    {
        lock(gate)
        {
            if(disposed)return;
            if(latest.ContainsKey(key))Interlocked.Increment(ref Coalesced);
            latest[key]=action;if(scheduled)return;scheduled=true;
        }
        _=Schedule();
        async Task Schedule()
        {
            await Task.Delay(50).ConfigureAwait(false);
            Post(()=>
            {
                Action[] batch;lock(gate){batch=latest.Values.ToArray();latest.Clear();scheduled=false;}
                foreach(var item in batch)try{item();}catch(Exception error){failed(error);}
            });
        }
    }
    public Task PostAsync(Action action)
    {
        if(disposed)return Task.CompletedTask;
        void Project() { try { action(); } catch (Exception ex) { failed(ex); } }
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return Task.CompletedTask;
        if (dispatcher.CheckAccess()) { Project(); return Task.CompletedTask; }
        return dispatcher.InvokeAsync(Project, DispatcherPriority.Normal).Task;
    }
    public void Dispose(){disposed=true;lock(gate)latest.Clear();}
}
