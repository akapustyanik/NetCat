using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using NetCat.Core;

namespace NetCat.Updater;
public sealed record PackageFile(string Path,string Sha256);
public sealed record PackageComponent(string Key,string Version,List<PackageFile> Files);
public sealed record PackageManifest(int Schema,string Version,List<PackageComponent> Components, string? Channel = null, ReleasePackage? Package = null, List<PackageFile>? ExtraFiles = null);
public sealed record UpdateJob(string Root,string Stage,int ParentId,long ParentStart,string ArchiveHash,string[] Pinned,bool Smoke=false, string Version="", string Asset="", bool RecoveryOnly=false, string ResumeToken="");

public static class PortableUpdate
{
    public const string ManifestPath = "metadata/release-manifest.json";
    private static readonly HashSet<string> Keys = ["tor","netcat","sing-box","xray","zapret","tg-ws-proxy","openvpn","wintun","geoip","geosite"];
    public static string SafePath(string root,string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Contains('\\') || relative.Contains(':') || relative.Split('/').Any(s=>s is "" or "." or ".." || s.EndsWith('.') || s.EndsWith(' '))) throw new InvalidDataException("Недопустимый путь в пакете.");
        var full=Path.GetFullPath(Path.Combine(root,relative)); var prefix=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        if(!full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Путь выходит из папки NetCat.");
        for(var node=new FileInfo(full) as FileSystemInfo;node!=null;node=node is DirectoryInfo d?d.Parent:((FileInfo)node).Directory)
        { if(node.Exists && (node.Attributes&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException("Ссылки файловой системы в обновлении запрещены."); if(node.FullName.TrimEnd('\\').Equals(Path.GetFullPath(root).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)) break; }
        return full;
    }
    public static bool Owns(string key,string path) => key switch
    {
        "netcat" => path=="NetCat.exe",
        "tg-ws-proxy" => path.StartsWith("modules/tg-ws-proxy/",StringComparison.Ordinal) || path.StartsWith("modules/tg-runtime/",StringComparison.Ordinal),
        "wintun" => path.StartsWith("modules/wintun/",StringComparison.Ordinal) || path is "modules/sing-box/wintun.dll" or "modules/openvpn/wintun.dll",
        "sing-box" => path.StartsWith("modules/sing-box/",StringComparison.Ordinal) && path!="modules/sing-box/wintun.dll",
        "openvpn" => path.StartsWith("modules/openvpn/",StringComparison.Ordinal) && path!="modules/openvpn/wintun.dll",
        _ => Keys.Contains(key) && path.StartsWith("modules/"+key+"/",StringComparison.Ordinal)
    };
    public static async Task<PackageManifest> VerifyAsync(string root,CancellationToken ct)
    {
        var manifest=JsonSerializer.Deserialize<PackageManifest>(await File.ReadAllTextAsync(SafePath(root,ManifestPath),ct),JsonSettings.Options) ?? throw new InvalidDataException("Нет манифеста обновления.");
        if(manifest.Schema!=1 || manifest.Components.Count!=Keys.Count || !manifest.Components.Select(c=>c.Key).ToHashSet().SetEquals(Keys)) throw new InvalidDataException("Неполный пакет NetCat или неизвестный формат.");
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var c in manifest.Components)
        {
            if(c.Files.Count==0 || ModuleUpdater.ParseVersion(c.Version)==null) throw new InvalidDataException("Нет файлов или версии компонента.");
            foreach(var f in c.Files)
            {
                if(!Owns(c.Key,f.Path)||!seen.Add(f.Path)) throw new InvalidDataException("Файл не принадлежит компоненту или повторяется.");
                var path=SafePath(root,f.Path); await using var file=File.OpenRead(path);
                if(!Convert.ToHexString(await SHA256.HashDataAsync(file,ct)).Equals(f.Sha256,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Повреждён файл: "+f.Path);
            }
        }
        if(manifest.Components.Single(c=>c.Key=="netcat").Version!=manifest.Version) throw new InvalidDataException("Версии программы и пакета различаются.");
        return manifest;
    }
    public static List<PackageComponent> Plan(PackageManifest manifest,Func<string,string> installed,ISet<string> pinned) => manifest.Components.Where(c=>!pinned.Contains(c.Key)&&ModuleUpdater.IsNewer(c.Version,installed(c.Key))).ToList();
    public static async Task<string> PrepareAsync(ModuleRelease release,string root,ISet<string> pinned,CancellationToken ct,int proxyPort=0,Action<UpdateProgress>? progress=null)
    {
        var reporting=new UpdateProgressSession("netcat",progress,release.Version);
        if(release.Key!="netcat" || release.Repository!="akapustyanik/NetCat" || !release.Url.StartsWith("https://github.com/akapustyanik/NetCat/releases/download/",StringComparison.Ordinal) || !System.Text.RegularExpressions.Regex.IsMatch(release.Sha256,"^[a-fA-F0-9]{64}$")) throw new InvalidDataException("Непроверенный источник NetCat.");
        // Restart/recovery require Authenticode. Reject an unsupported source
        // before download, staging or asking the running application to exit.
        PublisherTrust.RequireSamePublisher(Environment.ProcessPath!, Environment.ProcessPath!);
        var updateRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"NetCat");
        PrivateFiles.ProtectDirectory(updateRoot,true); updateRoot=Path.Combine(updateRoot,"updates"); PrivateFiles.ProtectDirectory(updateRoot,true);
        var stage=Path.Combine(updateRoot,Guid.NewGuid().ToString("N")); PrivateFiles.ProtectDirectory(stage,true);
        try
        {
        reporting.Stage(UpdateProgressPhase.Preparing,0,true);
        using var stageLease=new FileStream(Path.Combine(stage,"active.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        using var http=ModuleUpdater.CreateClient(proxyPort); http.Timeout=TimeSpan.FromMinutes(15);
        var signed = await ReleaseTrust.FetchAsync(http, release.Url, release.Version, ReleaseTrust.CurrentVersion, ct);
        ReleaseTrust.RememberVersion(root, signed.Manifest);
        if (!signed.Manifest.Package!.Sha256.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Подписанный SHA-256 изменился после проверки.");
        await File.WriteAllBytesAsync(Path.Combine(stage, "release-manifest.json"), signed.Bytes, ct);
        await File.WriteAllBytesAsync(Path.Combine(stage, "release-manifest.sig"), signed.Signature, ct);
        using var response=await http.GetAsync(release.Url,HttpCompletionOption.ResponseHeadersRead,ct); response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > 1024L * 1024 * 1024) throw new InvalidDataException("Архив превышает 1 ГБ.");
        await using(var input=await response.Content.ReadAsStreamAsync(ct)) await using(var output=File.Create(Path.Combine(stage,"package.zip")))
            await PackageLimits.CopyAsync(input,output,1024L*1024*1024,ct,reporting.Download,response.Content.Headers.ContentLength);
        reporting.Stage(UpdateProgressPhase.Verifying,80,true);
        await ExtractVerifiedAsync(stage,release.Sha256,ct);
        var manifest=await VerifyAsync(Path.Combine(stage,"payload"),ct);
        if(manifest.Version.TrimStart('v')!=release.Version.TrimStart('v')) throw new InvalidDataException("Манифест не соответствует GitHub-релизу.");
        await ReleaseTrust.VerifyPayloadAsync(signed.Manifest, Path.Combine(stage,"payload"), ct);
        PublisherTrust.RequireSamePublisher(Environment.ProcessPath!, SafePath(Path.Combine(stage,"payload"), "NetCat.exe"));
        var updater=new ModuleUpdater(Path.Combine(root,"modules"));
        if(Plan(manifest,updater.InstalledVersion,pinned).Count==0) throw new InvalidOperationException("В пакете нет более новых незакреплённых компонентов.");
        var job=new UpdateJob(root,stage,Environment.ProcessId,Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks,release.Sha256,pinned.ToArray(),Version:release.Version,Asset:release.Asset);
        var jobPath=Path.Combine(stage,"job.json"); await File.WriteAllTextAsync(jobPath,JsonSerializer.Serialize(job,JsonSettings.Options),ct);
        File.Copy(Environment.ProcessPath!,Path.Combine(stage,"NetCat.Update.exe"));
        reporting.Stage(UpdateProgressPhase.Prepared,85);
        return jobPath;
        }
        catch (OperationCanceledException) { reporting.Stage(UpdateProgressPhase.Cancelled,0); UpdateCleanup.TryRemoveStage(stage); throw; }
        catch { reporting.Stage(UpdateProgressPhase.Failed,0); UpdateCleanup.TryRemoveStage(stage); throw; }
    }
    public static async Task ExtractVerifiedAsync(string stage,string hash,CancellationToken ct)
        => await ExtractVerifiedAsync(stage, hash, "payload", ct);

    // Preparation already created payload. The authenticated helper independently
    // hashes and extracts the archive into a fresh directory before applying it.
    public static async Task<string> ExtractForApplyAsync(string stage,string hash,CancellationToken ct)
    {
        var directory = "apply-payload-" + Guid.NewGuid().ToString("N");
        await ExtractVerifiedAsync(stage, hash, directory, ct);
        return SafePath(stage, directory);
    }

    private static async Task ExtractVerifiedAsync(string stage,string hash,string directory,CancellationToken ct)
    {
        var zip=SafePath(stage,"package.zip"); await using(var file=File.OpenRead(zip))
            if(!Convert.ToHexString(await SHA256.HashDataAsync(file,ct)).Equals(hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("SHA-256 архива не совпадает.");
        await PackageLimits.ExtractAsync(zip, SafePath(stage, directory), ct, byteLimit: 2L * 1024 * 1024 * 1024, entryLimit: 50000);
    }
    public static Task LaunchAsync(string jobPath, string resumeToken = "") => UpdateChannel.LaunchAsync(jobPath, resumeToken);

    public static string ResumeIdentity(UpdateJob job) => Convert.ToHexString(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(job with
        {
            ResumeToken = "",
            Root = Path.GetFullPath(job.Root).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant(),
            Stage = Path.GetFullPath(job.Stage).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant()
        }, JsonSettings.Options)));

    private static string ShutdownProof(UpdateJob job)
    {
        if (!ApplicationUpdateResumeStore.IsValidToken(job.ResumeToken))
            throw new InvalidDataException("Недопустимое состояние завершения обновления.");
        return Path.Combine(job.Stage, "shutdown-" + job.ResumeToken + ".ok");
    }

    public static void RecordSuccessfulShutdown(UpdateJob job)
    {
        using var file = new FileStream(ShutdownProof(job), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        var bytes = System.Text.Encoding.ASCII.GetBytes(ResumeIdentity(job));
        file.Write(bytes); file.Flush(true);
    }

    public static void RequireSuccessfulShutdown(UpdateJob job, int? exitCode)
    {
        if (job.ResumeToken.Length == 0) return; // Original updater protocol remains supported.
        if (exitCode.HasValue && exitCode != 0 || !File.Exists(ShutdownProof(job)) ||
            File.ReadAllText(ShutdownProof(job)) != ResumeIdentity(job))
            throw new IOException("Подключения NetCat не удалось безопасно остановить. Обновление отменено.");
    }

    public static string[] RestartArguments(UpdateJob job)
    {
        if (job.Smoke) return ["--smoke"];
        if (job.ResumeToken.Length == 0) return [];
        if (!ApplicationUpdateResumeStore.IsValidToken(job.ResumeToken))
            throw new InvalidDataException("Недопустимое состояние восстановления обновления.");
        return [ApplicationUpdateResumeStore.TokenArgument + job.ResumeToken,
            ApplicationUpdateResumeStore.JobArgument + ResumeIdentity(job)];
    }
    // Status reporting is diagnostic, not part of the update transaction.
    private static async Task TryWriteUpdateStatusAsync(
        string path,
        string message)
    {
        try
        {
            await File.WriteAllTextAsync(path, message);
        }
        catch(Exception ex) when (
            ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine(
                "UPDATE_STATUS_WRITE result=deferred reason=" +
                ex.GetType().Name);
        }
    }

    internal static async Task ApplyAuthenticatedJobAsync(UpdateJob job)
    {
        using var stageLease = new FileStream(
            Path.Combine(job.Stage, "active.lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None);

        var meta = Path.Combine(job.Root, "metadata");
        Directory.CreateDirectory(meta);

        using var updateLock = new FileStream(
            SafePath(job.Root, "metadata/update.lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None);

        Exception? failure = null;
        bool originalProcessGone = false;
        bool restartSafe = false;

        try
        {
            int? parentExitCode = null;
            try
            {
                using var parent =
                    Process.GetProcessById(job.ParentId);

                if (parent.StartTime.ToUniversalTime().Ticks ==
                    job.ParentStart)
                {
                    await parent.WaitForExitAsync()
                        .WaitAsync(TimeSpan.FromSeconds(90));
                    originalProcessGone = true;
                    parentExitCode = parent.ExitCode;
                }

                originalProcessGone = true;
            }
            catch(ArgumentException)
            {
                originalProcessGone = true;
            }
            catch(InvalidOperationException)
            {
                originalProcessGone = true;
            }
            catch(System.ComponentModel.Win32Exception ex)
                when (ex.NativeErrorCode is 6 or 87 or 1168)
            {
                // The original process exited during the lookup.
                // Access Denied (5) is deliberately NOT swallowed.
                originalProcessGone = true;
            }

            // The proof is required even when the process disappeared before lookup,
            // so an unobserved failed exit cannot authorize filesystem mutation.
            RequireSuccessfulShutdown(job, parentExitCode);

            using var deadline =
                new CancellationTokenSource(
                    TimeSpan.FromMinutes(10));

            var signed =
                await ReleaseTrust.VerifyStageAsync(
                    job,
                    deadline.Token);

            ReleaseTrust.RememberVersion(
                job.Root,
                signed);

            var payload = await ExtractForApplyAsync(
                job.Stage,
                job.ArchiveHash,
                deadline.Token);

            var manifest =
                await VerifyAsync(
                    payload,
                    deadline.Token);

            await ReleaseTrust.VerifyPayloadAsync(
                signed,
                payload,
                deadline.Token);

            // Recheck before the first durable mutation, not only after commit.
            PublisherTrust.RequireSamePublisher(Environment.ProcessPath!, SafePath(payload, "NetCat.exe"));

            using var updater =
                new ModuleUpdater(
                    Path.Combine(job.Root, "modules"));

            var plan =
                Plan(
                    manifest,
                    updater.InstalledVersion,
                    job.Pinned.ToHashSet());

            ApplyFiles(
                job.Root,
                payload,
                plan,
                manifest.Components.ToDictionary(
                    c => c.Key,
                    c => updater.InstalledVersion(c.Key)),
                stage: job.Stage);

            // ApplyFiles has returned after its durable commit.
            // Failure to write diagnostic text must not undo it.
            restartSafe = true;

            await TryWriteUpdateStatusAsync(
                Path.Combine(meta, "last-update.txt"),
                "Обновлено: " +
                string.Join(
                    ", ",
                    plan.Select(c => c.Key + " " + c.Version)));
        }
        catch(Exception error)
        {
            failure = error;

            // Safe restart after failed update:
            // never start NetCat from a partially applied transaction.
            // Recover may also finish cleanup of an already committed job.
            if (originalProcessGone)
            {
                try
                {
                    DurableUpdate.Recover(job.Root);
                    restartSafe = true;
                }
                catch(Exception recoveryError)
                {
                    failure = new AggregateException(
                        "Обновление не выполнено. Восстановление " +
                        "не завершено; автоматический запуск заблокирован.",
                        error,
                        recoveryError);
                }
            }

            await TryWriteUpdateStatusAsync(
                Path.Combine(meta, "last-update.txt"),
                "Обновление отменено: " +
                error.GetType().Name + ": " +
                error.Message);
        }
        finally
        {
            // The new/old EXE must not observe an active update lock.
            updateLock.Dispose();
        }

        if (restartSafe)
        {
            var restartPath =
                Path.Combine(job.Root, "NetCat.exe");

            try
            {
                // Verify the EXE before launching it.
                using var restartLease =
                    PublisherTrust.AcquireRestart(
                        Environment.ProcessPath!,
                        restartPath);

                var restart = new ProcessStartInfo(restartPath)
                {
                    UseShellExecute = false,
                    CreateNoWindow = job.Smoke,
                    WindowStyle = job.Smoke
                        ? ProcessWindowStyle.Hidden
                        : ProcessWindowStyle.Normal
                };

                foreach (var argument in RestartArguments(job)) restart.ArgumentList.Add(argument);

                using var restarted =
                    Process.Start(restart)
                    ?? throw new IOException(
                        "Не удалось перезапустить NetCat.");

                if (job.Smoke)
                {
                    await restarted.WaitForExitAsync()
                        .WaitAsync(TimeSpan.FromSeconds(40));

                    if (restarted.ExitCode != 0)
                        throw new IOException(
                            "Перезапущенный EXE не прошёл smoke-проверку.");
                }
            }
            catch(Exception restartError) when (failure != null)
            {
                throw new AggregateException(
                    "Обновление завершилось ошибкой. " +
                    "Восстановление выполнено, но перезапуск не удался.",
                    failure,
                    restartError);
            }
        }

        if (failure != null)
        {
            throw new InvalidOperationException(
                restartSafe
                    ? "Обновление отменено. NetCat восстановлен " +
                      "и его перезапуск выполнен."
                    : "Обновление отменено. Безопасность " +
                      "автоматического перезапуска не подтверждена.",
                failure);
        }
    }
    public static void ApplyFiles(string root,string payload,List<PackageComponent> plan,Dictionary<string,string> versions,
        Action<int,UpdatePhase>? afterMutation=null,string? stage=null)
    {
        DurableUpdate.Apply(root,payload,plan,versions,afterMutation,stage);
        // UPD-1b: the root metadata/release-manifest.json is the ownership fallback
        // source for DurableUpdate (the `previous` branch, UpdateJournal.cs:63-64),
        // but the automatic flow had no writer — only manual folder deployment wrote
        // it, and it aged forever. Refresh it from the payload manifest after the
        // durable commit. A failed write is deferred like other post-commit metadata:
        // the next update refreshes it.
        var source=SafePath(payload,ManifestPath);
        if(!File.Exists(source)) return;
        var target=SafePath(root,ManifestPath);
        var next=target+".netcat-new";
        try
        {
            File.Copy(source,next,true);
            using(var file=new FileStream(next,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)) file.Flush(true);
            File.Move(next,target,true);
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(next); } catch(IOException) { } catch(UnauthorizedAccessException) { }
            Trace.WriteLine("UPDATE_MANIFEST_REFRESH deferred reason=" + ex.GetType().Name);
        }
    }
}
