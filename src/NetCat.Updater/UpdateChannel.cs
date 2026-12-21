using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using NetCat.Core;

namespace NetCat.Updater;
public static partial class UpdateChannel
{
    [DllImport("kernel32.dll", SetLastError=true)] private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("advapi32.dll", SetLastError=true)] private static extern bool OpenProcessToken(nint process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", SetLastError=true)] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, out int value, int size, out int returned);
    [DllImport("kernel32.dll", SetLastError=true)] private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);
    private static string SecureRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"NetCat","updates");
    private static byte[] Hash(string path) { using var file=File.OpenRead(path); return SHA256.HashData(file); }
    private static string Stage(string path) => UpdateCleanup.ValidateStage(path);
    public static async Task<UpdateJob> ReadLaunchJobAsync(string jobPath, CancellationToken ct)
    {
        var stage=Stage(Path.GetDirectoryName(Path.GetFullPath(jobPath))!);
        if(Path.GetFileName(jobPath)!="job.json") throw new InvalidDataException("Недопустимое задание обновления.");
        var job=JsonSerializer.Deserialize<UpdateJob>(await File.ReadAllTextAsync(jobPath, ct),JsonSettings.Options) ?? throw new InvalidDataException("Нет задания.");
        if(job.Root!=AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar) && Path.GetFullPath(job.Root).TrimEnd(Path.DirectorySeparatorChar)!=Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar)) throw new InvalidDataException("Задание относится к другой копии NetCat.");
        if(job.Stage!=stage || job.ParentId!=Environment.ProcessId || job.ParentStart!=Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks) throw new InvalidDataException("Задание устарело.");
        return job;
    }
    public static async Task LaunchAsync(string jobPath, string resumeToken = "")
    {
        if (resumeToken.Length > 0 && !ApplicationUpdateResumeStore.IsValidToken(resumeToken))
            throw new InvalidDataException("Недопустимое состояние восстановления обновления.");
        var job = (await ReadLaunchJobAsync(jobPath, CancellationToken.None)) with { ResumeToken = resumeToken };
        var stage = job.Stage;
        var helper=PortableUpdate.SafePath(stage,SeparateUpdater.StagedName);
        var worker = job.UpdaterSha256 is null ? null : (await ReleaseTrust.ReadSignedStageAsync(job, CancellationToken.None)).Updater;
        using var helperLease = worker is null
            ? new FileStream(helper, FileMode.Open, FileAccess.Read, FileShare.Read)
            : SeparateUpdater.Acquire(Environment.ProcessPath!, helper, worker);
        if (worker is null) UpdateAuthentication.HelperHash(Hash(Environment.ProcessPath!), SHA256.HashData(helperLease));
        var name="NetCat.Update."+Guid.NewGuid().ToString("N");
        using var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        using var deadline=new CancellationTokenSource(worker is null ? TimeSpan.FromSeconds(15) : TimeSpan.FromMinutes(6));
        var start=new ProcessStartInfo(helper) {UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        start.ArgumentList.Add("--apply-update"); start.ArgumentList.Add(name);
        using var process=Process.Start(start) ?? throw new IOException("Не удалось запустить помощник.");
        await pipe.WaitForConnectionAsync(deadline.Token);
        if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out var receiver)) throw new InvalidDataException("Не определён получатель задания.");
        UpdateAuthentication.Receiver(process.Id,checked((int)receiver));
        using var writer=new StreamWriter(pipe,leaveOpen:true) {AutoFlush=true}; using var reader=new StreamReader(pipe,leaveOpen:true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(job).AsMemory(),deadline.Token);
        var reply = await reader.ReadLineAsync(deadline.Token);
        if (reply != "ready")
            throw new IOException(reply is { Length: > 7 and <= 2000 } && reply.StartsWith("error: ", StringComparison.Ordinal)
                ? reply[7..] : "Помощник отклонил задание.");
    }
    public static async Task ReceiveAndApplyAsync(string pipeName, string? workerVersion = null)
    {
        // No JSON file supplied on the command line is ever opened by this entry point.
        UpdateAuthentication.PipeName(pipeName);
        var stage=Stage(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(deadline.Token);
        if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var pid)) throw new InvalidDataException("Не определён отправитель задания.");
        using var parent=Process.GetProcessById(checked((int)pid));
        if(!OpenProcessToken(parent.Handle,8,out var token)) throw new InvalidDataException("Не определены права отправителя.");
        using(token) if(!GetTokenInformation(token,20,out int elevated,sizeof(int),out _) || elevated==0) throw new InvalidDataException("Отправитель не является привилегированной копией NetCat.");
        var original=parent.MainModule?.FileName ?? throw new InvalidDataException("Нет пути отправителя.");
        byte[]? parentHash = null;
        if (workerVersion is null)
        {
            parentHash = Hash(original);
            UpdateAuthentication.HelperHash(parentHash, Hash(Environment.ProcessPath!));
        }
        using var reader=new StreamReader(pipe,leaveOpen:true); using var writer=new StreamWriter(pipe,leaveOpen:true) {AutoFlush=true};
        var line=await reader.ReadLineAsync(deadline.Token) ?? throw new InvalidDataException("Пустое задание.");
        if(line.Length>65536) throw new InvalidDataException("Слишком большое задание.");
        var job=JsonSerializer.Deserialize<UpdateJob>(line) ?? throw new InvalidDataException("Пустое задание.");
        var root=Path.GetDirectoryName(original)!;
        UpdateAuthentication.JobIdentity(job, new(parent.Id,parent.StartTime.ToUniversalTime().Ticks,original,true,parentHash ?? []), stage);
        if ((job.UpdaterSha256 is null) != (workerVersion is null) || (workerVersion is not null && job.RecoveryOnly))
            throw new InvalidDataException("Задание предназначено для другого обновлятора.");
        if (job.RecoveryOnly)
        {
            var backup = ValidateRecoveryJob(job);
            using (PublisherTrust.AcquireRestart(original, backup)) { }
            await writer.WriteLineAsync("ready".AsMemory(), deadline.Token);
            await ApplyRecoveryAsync(job with { Root=root, Stage=stage });
            return;
        }
        var sourceVersion = workerVersion is null ? null : FileVersionInfo.GetVersionInfo(original).ProductVersion?.Split('+')[0];
        if (workerVersion is not null && !ReleaseTrust.IsReleaseVersion(sourceVersion))
            throw new InvalidDataException("Не определена версия установленного NetCat.");
        if (workerVersion is null)
        {
            await ReleaseTrust.VerifyStageAsync(job, deadline.Token);
            PublisherTrust.RequireSamePublisher(original, PortableUpdate.SafePath(Path.Combine(stage,"payload"), "NetCat.exe"));
            await writer.WriteLineAsync("ready".AsMemory(),deadline.Token);
        }
        else
        {
            using var preparation = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try
            {
                using var stageLease = new FileStream(PortableUpdate.SafePath(stage, "active.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                var manifest = await ReleaseTrust.VerifyStageAsync(job, preparation.Token, sourceVersion, workerVersion);
                if (manifest.Updater!.Version != workerVersion) throw new InvalidDataException("Версия обновлятора не соответствует заданию.");
                using var workerLease = SeparateUpdater.Acquire(original, Environment.ProcessPath!, manifest.Updater);
                using (var updateLease = new FileStream(PortableUpdate.SafePath(root, "metadata/update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    DurableUpdate.RequireReadyForUpdate(root);
                    SeparateUpdater.RequireMonotonicVersion(root, manifest.Updater);
                }
                var payload = PortableUpdate.SafePath(stage, "payload");
                if (Directory.Exists(payload)) DurableUpdate.DeleteTree(stage, "payload");
                await PortableUpdate.VerifyPreparedPayloadAsync(manifest, stage, root, job.Pinned.ToHashSet(), job.ApplicationOnly, original, preparation.Token);
            }
            catch (Exception error)
            {
                // The application can retry this prepared job. The next worker clears any partial extraction.
                try { await writer.WriteLineAsync(("error: " + error.Message.Replace('\r', ' ').Replace('\n', ' ')).AsMemory(), preparation.Token); }
                catch (Exception pipeError) when (pipeError is IOException or OperationCanceledException) { }
                throw;
            }
            await writer.WriteLineAsync("ready".AsMemory(), preparation.Token);
        }
        await PortableUpdate.ApplyAuthenticatedJobAsync(job with {Root=root,Stage=stage}, sourceVersion, workerVersion);
    }
}
