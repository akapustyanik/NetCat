namespace NetCat.Network;

internal sealed class StateObservationLog(TimeSpan heartbeat)
{
    private readonly object gate = new();
    private string? previous;
    private DateTimeOffset last;
    private long suppressed;

    public bool ShouldWrite(string state, DateTimeOffset now, out long repeated)
    {
        lock (gate)
        {
            repeated = 0;
            if (previous == state && now >= last && now - last < heartbeat)
            { if (suppressed < long.MaxValue) suppressed++; return false; }
            repeated = suppressed; suppressed = 0; previous = state; last = now;
            return true;
        }
    }
}
