using System.Diagnostics;

namespace NetCat.Updater;

public enum UpdateProgressPhase { Preparing, Downloading, Verifying, Prepared, Installing, Checking, Completed, Failed, Cancelled }
public enum ModuleUpdateKind { Standard, SelectedVersion, Rollback }
public sealed record DownloadProgress(long Bytes, long? TotalBytes, double BytesPerSecond);
public sealed record UpdateProgress(string Key, long Operation, long Sequence, UpdateProgressPhase Phase,
    double Percent, bool Indeterminate = false, long Bytes = 0, long? TotalBytes = null, double BytesPerSecond = 0, string Version = "",
    ModuleUpdateKind Kind = ModuleUpdateKind.Standard)
{
    public bool Active => Phase is not (UpdateProgressPhase.Completed or UpdateProgressPhase.Failed or UpdateProgressPhase.Cancelled or UpdateProgressPhase.Prepared);
    public string Status => Phase switch
    {
        UpdateProgressPhase.Preparing => "Подготавливаю загрузку…", UpdateProgressPhase.Downloading => "Скачивание…",
        UpdateProgressPhase.Verifying => "Проверка и распаковка…", UpdateProgressPhase.Prepared => "Проверено · готово к установке",
        UpdateProgressPhase.Installing => Kind == ModuleUpdateKind.Rollback ? "Откат…" : "Установка…",
        UpdateProgressPhase.Checking => "Проверка установленного модуля…",
        UpdateProgressPhase.Completed => Kind == ModuleUpdateKind.Rollback ? "Откат выполнен" : "Установлено",
        UpdateProgressPhase.Cancelled => Kind == ModuleUpdateKind.Rollback ? "Откат отменён" : "Обновление отменено",
        _ => Kind == ModuleUpdateKind.Rollback ? "Откат не выполнен" : "Обновление не выполнено"
    };
}

// Bounded transfer notifications: no per-buffer dispatcher work, wall-clock
// changes cannot affect the rate. Unknown sizes never produce a fake percent.
internal sealed class DownloadMeter(Action<DownloadProgress> report, long? expected, Func<double>? seconds = null)
{
    private readonly Func<double> clock = seconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    private double last = (seconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency))();
    private long previous;
    public void Sample(long bytes, bool force = false)
    {
        var now = clock(); var elapsed = now - last;
        if (!force && elapsed < .25) return;
        report(new(bytes, expected, elapsed > 0 ? Math.Max(0, bytes - previous) / elapsed : 0));
        previous = bytes; last = now;
    }
}

internal sealed class UpdateProgressSession(string key, Action<UpdateProgress>? report, string version = "",
    ModuleUpdateKind kind = ModuleUpdateKind.Standard)
{
    private static long next;
    private readonly long operation = Interlocked.Increment(ref next);
    private long sequence;
    private double percent;
    public void Stage(UpdateProgressPhase phase, double value, bool indeterminate = false)
    {
        percent = Math.Max(percent, Math.Clamp(value, 0, 100));
        Publish(new(key, operation, ++sequence, phase, percent, indeterminate && percent == 0));
    }
    public void Download(DownloadProgress sample)
    {
        percent = Math.Max(percent, sample.TotalBytes is > 0 ? Math.Min(80, 80d * sample.Bytes / sample.TotalBytes.Value) : 0);
        Publish(new(key, operation, ++sequence, UpdateProgressPhase.Downloading, percent,
            sample.TotalBytes is null or <= 0, sample.Bytes, sample.TotalBytes, sample.BytesPerSecond));
    }
    private void Publish(UpdateProgress value)
    {
        // Presentation observers cannot abort a verified update transaction.
        if (report == null) return;
        foreach (Action<UpdateProgress> observer in report.GetInvocationList())
            try { observer(value with { Version = version, Kind = kind }); } catch { }
    }
}
