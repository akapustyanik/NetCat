using NetCat.Core;

namespace NetCat.Updater;
public partial class ModuleUpdater
{
    public event Action<UpdateProgress>? Progress;
    private readonly AsyncLocal<UpdateProgressSession?> updateProgress = new();
    private void ReportStage(UpdateProgressPhase phase, double percent, bool indeterminate = false) => updateProgress.Value?.Stage(phase, percent, indeterminate);
    private void ReportDownload(DownloadProgress sample) => updateProgress.Value?.Download(sample);
    public async Task InstallAsync(ModuleRelease release, AppSettings settings, CancellationToken ct,
        bool prepareOnly = false, bool selectedVersion = false, bool forceUnreviewed = false)
    {
        var previous = updateProgress.Value;
        var session = updateProgress.Value = new(release.Key, Progress, release.Version,
            selectedVersion ? ModuleUpdateKind.SelectedVersion : ModuleUpdateKind.Standard);
        try
        {
            session.Stage(UpdateProgressPhase.Preparing, 0, true);
            await InstallCoreAsync(release, settings, ct, prepareOnly, selectedVersion, forceUnreviewed);
            session.Stage(prepareOnly ? UpdateProgressPhase.Prepared : UpdateProgressPhase.Completed, prepareOnly ? 85 : 100);
        }
        catch (OperationCanceledException) { session.Stage(UpdateProgressPhase.Cancelled, 0); throw; }
        catch { session.Stage(UpdateProgressPhase.Failed, 0); throw; }
        finally { updateProgress.Value = previous; }
    }
    public async Task InstallPreparedAsync(ModuleRelease release, AppSettings settings, CancellationToken ct,
        Func<CancellationToken, Task>? postInstallHealth = null, Func<Task>? beforeRollback = null)
    {
        var previous = updateProgress.Value;
        var session = updateProgress.Value = new(release.Key, Progress, release.Version,
            PreparedIsSelectedVersion(release) ? ModuleUpdateKind.SelectedVersion : ModuleUpdateKind.Standard);
        try
        {
            session.Stage(UpdateProgressPhase.Installing, 85, true);
            await InstallPreparedCoreAsync(release, settings, ct, postInstallHealth, beforeRollback);
            session.Stage(UpdateProgressPhase.Completed, 100);
        }
        catch (OperationCanceledException) { session.Stage(UpdateProgressPhase.Cancelled, 0); throw; }
        catch { session.Stage(UpdateProgressPhase.Failed, 0); throw; }
        finally { updateProgress.Value = previous; }
    }

    public async Task RunRollbackWithProgressAsync(string key, Func<Action, Task> rollback)
    {
        var session = new UpdateProgressSession(key, Progress, PreviousVersion(key), ModuleUpdateKind.Rollback);
        try
        {
            session.Stage(UpdateProgressPhase.Installing, 15);
            await rollback(() => session.Stage(UpdateProgressPhase.Checking, 90));
            session.Stage(UpdateProgressPhase.Completed, 100);
        }
        catch (OperationCanceledException) { session.Stage(UpdateProgressPhase.Cancelled, 0); throw; }
        catch { session.Stage(UpdateProgressPhase.Failed, 0); throw; }
    }
}
