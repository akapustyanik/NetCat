using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NetCat.Engine;

namespace NetCat.Network;

// Opt-in troubleshooting only. Never enqueue verbose core traffic in the UI log.
public sealed class RoutingTraceCapture : IDisposable
{
    public const int MaximumBytes = 256 * 1024;
    private readonly object gate = new();
    private readonly Func<DateTimeOffset> now;
    private readonly DateTimeOffset deadline;
    private readonly FileStream file;
    private readonly Timer timer;
    private bool closed;
    public string Path { get; }

    public RoutingTraceCapture(string directory, Func<DateTimeOffset>? clock = null)
    {
        now = clock ?? (() => DateTimeOffset.UtcNow);
        deadline = now().AddMinutes(1);
        Directory.CreateDirectory(directory);
        Path = System.IO.Path.Combine(directory, "routing-trace-" + Guid.NewGuid().ToString("N") + ".log");
        OpenVpnRouteJournal.CheckPath(Path);
        file = new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        timer = new Timer(_ => Dispose(), null, TimeSpan.FromMinutes(1), Timeout.InfiniteTimeSpan);
    }

    public void Configure(JsonObject config)
    {
        lock (gate)
            if (!closed && now() < deadline)
                config["log"]!["level"] = "info";
    }

    public bool Capture(string line)
    {
        var plain = Regex.Replace(line, @"\x1B\[[0-?]*[ -/]*[@-~]", "");
        var level = Regex.Match(plain, @"(?:^|\s)(TRACE|DEBUG|INFO|WARN|ERROR|FATAL|PANIC)(?=\s|\[)").Groups[1].Value;
        var informational = level is "TRACE" or "DEBUG" or "INFO";
        var clean = ProcessHost.Redact(plain);
        lock (gate)
        {
            if (closed) return informational;
            if (now() >= deadline) { Dispose(); return informational; }
            var bytes = Encoding.UTF8.GetBytes((clean.Length > 4096 ? clean[..4096] : clean) + "\n");
            if (file.Position + bytes.Length > MaximumBytes) { Dispose(); return informational; }
            try { file.Write(bytes); file.Flush(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Dispose(); }
        }
        return informational;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
            timer.Dispose();
            try { file.Dispose(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }
}
