namespace NetCat.Network;

// Скользящее 60-секундное окно по строкам диалов sing-box'а «bind forbidden»
// для GuardedVpn-порта (план 2026-12-12-stuck-dial-watchdog, задача 1).
// Без таймеров: вся оценка ЛЕНИВАЯ — на входах Observe/CountInWindow.
public sealed class StuckDialDetector
{
    public const int WindowSeconds = 60;
    public const int Threshold = 40;
    private readonly List<long> marks = [];
    private readonly TimeProvider time;
    private int port;
    public StuckDialDetector(int guardedPort, TimeProvider? time = null) { port = guardedPort; this.time = time ?? TimeProvider.System; }
    public int Port => port;
    public static bool Matches(string line, int guardedPort)
        => line.Contains($"dial tcp 127.0.0.1:{guardedPort}", StringComparison.OrdinalIgnoreCase)
            && line.Contains("bind", StringComparison.OrdinalIgnoreCase)
            && line.Contains("forbidden", StringComparison.OrdinalIgnoreCase);
    public void Observe(string line) { if (Matches(line, port)) marks.Add(time.GetTimestamp()); }
    public int CountInWindow
    {
        get
        {
            var cutoff = TimeSpan.FromSeconds(WindowSeconds);
            var drop = 0;
            while (drop < marks.Count && time.GetElapsedTime(marks[drop]) > cutoff) drop++;// prune pattern: OpenVpnGatewayLease.ExpireIdle
            if (drop > 0) marks.RemoveRange(0, drop);
            return marks.Count;
        }
    }
    public void SetPort(int guardedPort) { port = guardedPort; marks.Clear(); }
}
