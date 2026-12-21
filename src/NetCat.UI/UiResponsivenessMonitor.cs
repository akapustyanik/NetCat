using System.Diagnostics;
using System.Windows.Threading;

namespace NetCat.UI;
public sealed record UiResponsivenessSnapshot(long Samples,double MaximumLatencyMilliseconds,double P95LatencyMilliseconds,double MaximumActionMilliseconds,double CpuPercent);
internal sealed class UiResponsivenessMonitor:IDisposable
{
    private readonly DispatcherTimer timer;
    private readonly Action<UiResponsivenessSnapshot> report;
    private readonly Queue<double> recent=new();
    private readonly Process process=Process.GetCurrentProcess();
    private long expected,lastReport=Stopwatch.GetTimestamp(),samples;
    private TimeSpan lastCpu;
    private double maximum,maximumAction;
    private int disposed;
    public UiResponsivenessMonitor(Dispatcher dispatcher,Action<UiResponsivenessSnapshot> report)
    {
        this.report=report;lastCpu=process.TotalProcessorTime;
        timer=new DispatcherTimer(TimeSpan.FromMilliseconds(100),DispatcherPriority.Background,Tick,dispatcher);
        expected=Stopwatch.GetTimestamp();timer.Start();
    }
    public void Measure(string action,Action work)
    {long start=Stopwatch.GetTimestamp();try{work();}finally{maximumAction=Math.Max(maximumAction,Stopwatch.GetElapsedTime(start).TotalMilliseconds);}}
    private void Tick(object? sender,EventArgs args)
    {
        double delay=Math.Max(0,Stopwatch.GetElapsedTime(expected).TotalMilliseconds-100);expected=Stopwatch.GetTimestamp();
        samples++;maximum=Math.Max(maximum,delay);recent.Enqueue(delay);while(recent.Count>128)recent.Dequeue();
        if(Stopwatch.GetElapsedTime(lastReport).TotalSeconds>=30)
        {
            // Максимумы — по окну отчёта, а не за всё время: all-time max скрывал текущие
            // регрессии за однократными всплесками (maxLatencyMs залипал на 4125,6).
            var snapshot=Capture();maximum=0;maximumAction=0;
            try{report(snapshot);}catch{}lastReport=Stopwatch.GetTimestamp();lastCpu=process.TotalProcessorTime;
        }
    }
    public UiResponsivenessSnapshot Capture()
    {
        var sorted=recent.Order().ToArray();var p95=sorted.Length==0?0:sorted[(int)Math.Floor((sorted.Length-1)*.95)];
        return new(samples,maximum,p95,maximumAction,Math.Max(0,(process.TotalProcessorTime-lastCpu).TotalSeconds/Math.Max(.001,Stopwatch.GetElapsedTime(lastReport).TotalSeconds)/Environment.ProcessorCount*100));
    }
    public void Dispose(){if(Interlocked.Exchange(ref disposed,1)!=0)return;timer.Stop();timer.Tick-=Tick;process.Dispose();}
}
