using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using NetCat.Core;

namespace NetCat.Engine;
public sealed class ProcessHost : IDisposable
{
    public static string PowerShellPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
    private Process? process;
    private SafeFileHandle job;
    private readonly object sync = new();
    private bool disposed, stopping;
    private long generation;
    private Task readers = Task.CompletedTask;
    private IDisposable? moduleLease;
    private readonly IExecutableTrustPolicy? trustPolicy;
    private readonly NetCatResourceManager.Registration resources;
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> output = new();
    public event Action<string>? Line;
    public event Action<int, int>? Exited;
    public event Action? ResourcePressureDetected;
    public Action<Exception>? ObserverError { get; set; }
    public bool Running { get { lock(sync) return process is { HasExited: false }; } }
    public int Id { get { lock(sync) return process?.Id ?? 0; } }
    /// <summary>Reports exited PID and exit code once the underlying process has terminated.</summary>
    public bool TryGetExited(out int pid, out int exitCode) { lock(sync) { if(process is { HasExited: true } current) { pid=current.Id; try { exitCode=current.ExitCode; } catch { exitCode=-1; } return true; } pid=0; exitCode=0; return false; } }
    public string LastOutput => string.Join(Environment.NewLine, output);
    public ProcessHost(IExecutableTrustPolicy? trustPolicy=null)
    {
        this.trustPolicy=trustPolicy;job=NewJob();
        resources=NetCatResourceManager.Current.RegisterWeak(this,"Native job",[NetCatResourceKind.NativeJob,NetCatResourceKind.Worker,NetCatResourceKind.TrustLease],static owner=>owner.Running,
            static async(owner,expected,includeActive,_)=>
            {
                Task stop;lock(owner.sync){if(owner.Running&&owner.generation!=expected)return;stop=includeActive&&owner.Running?owner.StopAsync():Task.CompletedTask;}
                await stop.ConfigureAwait(false);lock(owner.sync){if(expected>=0&&owner.generation!=expected)return;}await owner.ReleaseIdleResourcesAsync(expected).ConfigureAwait(false);
            },nativeMembers:static owner=>owner.JobMembers());
    }
    private async Task ReleaseIdleResourcesAsync(long expected = -1)
    {
        Task drain;
        lock(sync)
        {
            if(disposed||Running||stopping||(expected>=0&&generation!=expected))return;
            // Closing this held job handle kills only its own descendants,
            // including a grandchild whose root process has already exited.
            job.Dispose();drain=readers;
            process?.Dispose();process=null;moduleLease?.Dispose();moduleLease=null;
        }
        await drain.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }
    private int[] JobMembers()
    {
        lock(sync)
        {
            if(disposed||job.IsClosed||job.IsInvalid)return [];
            for(int bytes=4096;bytes<=1024*1024;bytes*=2)
            {
                var data=Marshal.AllocHGlobal(bytes);
                try
                {
                    if(!QueryInformationJobObject(job,3,data,bytes,out _))
                    {if(Marshal.GetLastWin32Error()==234)continue;throw new System.ComponentModel.Win32Exception();}
                    int count=Marshal.ReadInt32(data,4);if(count<0||count>(bytes-8)/IntPtr.Size)throw new IOException("Invalid owned job member table.");
                    return Enumerable.Range(0,count).Select(i=>checked((int)Marshal.ReadIntPtr(data,8+i*IntPtr.Size))).ToArray();
                }
                finally{Marshal.FreeHGlobal(data);}
            }
            throw new IOException("Owned job member table exceeded its bound.");
        }
    }
    private static SafeFileHandle NewJob()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        var info = new JobInfo(); info.BasicLimitInformation.LimitFlags = 0x2000;
        if (job.IsInvalid || !SetInformationJobObject(job, 9, ref info, (uint)Marshal.SizeOf<JobInfo>())) { var error=new System.ComponentModel.Win32Exception(); job.Dispose(); throw error; }
        return job;
    }
    public void Start(string executable, IEnumerable<string> args, string? directory = null, bool log = true, IDictionary<string, string>? environment = null)
    {
        lock(sync)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if (Running || stopping) throw new InvalidOperationException("Процесс уже запущен или останавливается.");
            var currentGeneration = ++generation;
            resources.SetComponent(Path.GetFileName(executable));
            job.Dispose(); job=NewJob();
            output.Clear(); process?.Dispose(); process=null;
            moduleLease?.Dispose(); moduleLease=trustPolicy==null?ModuleIntegrity.AcquireForExecutable(executable):trustPolicy.AcquireExecutable(executable);
            OwnedProcess.Started started;
            void OnProcessExited(object? sender, EventArgs _)
            {
                if (sender is not Process currentProc) return;
                int pid = 0, exitCode = -1;
                try { pid = currentProc.Id; exitCode = currentProc.ExitCode; } catch { }
                Delegate[]? handlersList = null;
                lock (sync)
                {
                    if (stopping || disposed || generation != currentGeneration) return;
                    if (Exited is { } handlers) handlersList = handlers.GetInvocationList();
                }
                if (handlersList != null)
                {
                    foreach (Action<int, int> handler in handlersList)
                    {
                        lock (sync)
                        {
                            if (stopping || disposed || generation != currentGeneration) break;
                        }
                        try { handler(pid, exitCode); } catch (Exception error) { ReportObserverError(error); }
                    }
                }
            }
            try { started=OwnedProcess.Start(job,executable,args,directory,environment,OnProcessExited); process=started.Process;resources.SetGeneration(currentGeneration,process.Id,process.StartTime.ToUniversalTime()); }
            catch { moduleLease?.Dispose(); moduleLease=null; throw; }
            void ProcessLine(string data)
            {
                // Stale-tree guard (CONC-1a): readers that outlive a Stop timeout must not feed the
                // next generation's cleared output or raise Line after Dispose — same pattern as the
                // OnProcessExited guard above.
                lock(sync) { if (disposed || generation != currentGeneration) return; }
                if(SocketPressureClassifier.IsPressure(data)&&ResourcePressureDetected is {} pressureObservers)
                    foreach(Action observer in pressureObservers.GetInvocationList())try{observer();}catch(Exception error){ReportObserverError(error);}
                output.Enqueue(Redact(data)); while(output.Count>64) output.TryDequeue(out _);
                if (Line is { } handlers)
                    foreach (Action<string> handler in handlers.GetInvocationList())
                        try { handler(log ? Redact(data) : data); } catch (Exception error) { ReportObserverError(error); }
            }
            async Task Read(StreamReader reader)
            {
                using(reader)
                {
                    char[] buffer = new char[4096];
                    var lineBuilder = new System.Text.StringBuilder();
                    const int maxLine = 65536;
                    int charsRead;
                    while ((charsRead = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                    {
                        for (int i = 0; i < charsRead; i++)
                        {
                            char c = buffer[i];
                            if (c == '\r') continue;
                            if (c == '\n' || lineBuilder.Length >= maxLine)
                            {
                                string data = lineBuilder.ToString();
                                lineBuilder.Clear();
                                ProcessLine(data);
                            }
                            else
                            {
                                lineBuilder.Append(c);
                            }
                        }
                    }
                    if (lineBuilder.Length > 0)
                    {
                        ProcessLine(lineBuilder.ToString());
                    }
                }
            }
            readers=Task.WhenAll(Task.Run(()=>Read(started.Output)),Task.Run(()=>Read(started.Error)));
        }
    }
    private void ReportObserverError(Exception error)
    {
        try { ObserverError?.Invoke(error); } catch { }
    }
    public async Task StopAsync()
    {
        Process? current;
        Task drain;
        bool wasRunning = false;
        lock(sync)
        {
            if(disposed)return;
            current=process;
            drain=readers;
            wasRunning = current is { HasExited: false };
            if(job is { } jobRef && !jobRef.IsClosed && !jobRef.IsInvalid && !TerminateJobObject(jobRef,1)) throw new System.ComponentModel.Win32Exception();
            if(wasRunning) stopping=true;
        }
        try
        {
            if(current!=null)
            {
                try { await current.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
                catch(TimeoutException timeout)
                {
                    ReportObserverError(timeout);
                    try { current.Kill(entireProcessTree: true); } catch { }
                    try { await current.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                    catch(TimeoutException retimeout) { ReportObserverError(retimeout); }
                }
            }
            // Snapshot semantics (CONC-1a): a concurrent Start may reassign `readers` while this
            // stop sits between the lock block and here; awaiting the snapshot keeps StopAsync on
            // its own generation. Fault absorption (SEC-2a): a faulted reader is reported through
            // ObserverError instead of escaping to cleanup callers, whose own cleanup would be skipped.
            try { await drain.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch(TimeoutException readersTimeout) { ReportObserverError(readersTimeout); }
            catch(Exception readersFault) { ReportObserverError(readersFault); }
        }
        // Unconditional release: a process that survived TerminateJobObject+Kill (driver I/O
        // hang) must not pin the host as Running forever. The stale tree is reaped by
        // KILL_ON_JOB_CLOSE when the next Start disposes the held job handle.
        finally { lock(sync) { if(ReferenceEquals(process,current)) { current?.Dispose(); process=null; moduleLease?.Dispose();moduleLease=null; } stopping=false; } }
    }
    public static async Task<(int Code, string Output)> RunAsync(string executable, IEnumerable<string> args, CancellationToken ct = default, IDictionary<string, string>? environment = null, IExecutableTrustPolicy? trustPolicy=null, int maxCharacters = 1024 * 1024)
    {
        using var host=new ProcessHost(trustPolicy); var text=new System.Text.StringBuilder();
        bool truncated = false;
        host.Line+=line=>
        {
            lock(text)
            {
                if(text.Length >= maxCharacters)
                {
                    if(!truncated)
                    {
                        truncated = true;
                        text.AppendLine("[... вывод обрезан по достижении лимита ...]");
                    }
                    return;
                }
                int remaining = maxCharacters - text.Length;
                if(line.Length > remaining)
                {
                    text.Append(line.AsSpan(0, remaining));
                    truncated = true;
                    text.AppendLine();
                    text.AppendLine("[... вывод обрезан по достижении лимита ...]");
                }
                else
                {
                    text.AppendLine(line);
                }
            }
        };
        host.Start(executable,args,log:false,environment:environment);
        try
        {
            await host.process!.WaitForExitAsync(ct); var code=host.process.ExitCode;
            // One-shot commands must not retain detached descendants holding the output pipes.
            if(!TerminateJobObject(host.job,1)) throw new System.ComponentModel.Win32Exception();
            await host.readers.WaitAsync(ct); return(code,text.ToString());
        }
        catch { await host.StopAsync(); throw; }
    }
    public static string Redact(string text)
    {
        text = Regex.Replace(text, @"\x1B\[[0-?]*[ -/]*[@-~]", "");
        text = Regex.Replace(text, @"(?i)(socks5?|naive\+https|naive|https?|tg|vless|vmess|trojan|ss|hysteria2|tuic)://[^\s""']+", "[адрес скрыт]");
        if (Regex.IsMatch(text, "(?i)(password|secret|private.key|auth.token|authorization|api.key|bearer|uuid|-----BEGIN.*KEY-----)")) return "[строка с параметрами авторизации скрыта]";
        text = Regex.Replace(text, @"\b[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\b", "[идентификатор скрыт]");
        return text;
    }
    public void Dispose()
    {
        Process? procToWait = null;
        lock(sync)
        {
            if(disposed) return;
            disposed = true;
            if(job is { } jobRef)
            {
                if(!jobRef.IsClosed && !jobRef.IsInvalid)
                {
                    try { TerminateJobObject(jobRef, 1); } catch { }
                }
                jobRef.Dispose();
            }
            procToWait = process;
            process = null;
            moduleLease?.Dispose();
            moduleLease = null;
            resources.Dispose();
        }
        if(procToWait != null)
        {
            try { procToWait.WaitForExit(1000); } catch { }
            try { procToWait.Dispose(); } catch { }
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct BasicLimits { public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass; }
    [StructLayout(LayoutKind.Sequential)] private struct IoCounters { public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }
    [StructLayout(LayoutKind.Sequential)] private struct JobInfo { public BasicLimits BasicLimitInformation; public IoCounters IoInfo; public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(SafeFileHandle job, int cls, ref JobInfo info, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateJobObject(SafeFileHandle job,uint code);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool QueryInformationJobObject(SafeFileHandle job,int cls,nint data,int length,out int returned);
}
