namespace NetCat.Network;

// Only the automatic VPN channel consults this gate. It never redirects a
// request to Direct. Native endpoint/bootstrap failures provide the evidence;
// a failed user destination alone cannot open the circuit for the whole VPN.
internal sealed class VpnEndpointCircuit(IClock? clock = null)
{
    private readonly IClock time = clock ?? SystemClock.Instance;
    private readonly object gate = new();
    private int failures, backoff;
    private long generation;
    private bool probe, probeNativeFailure;
    private DateTimeOffset retryAt;
    public Action<string>? Log { get; set; }
    public bool IsOpen { get { lock (gate) return failures >= 3; } }

    public Lease? TryAcquire()
    {
        lock (gate)
        {
            if (failures >= 3)
            {
                if (time.UtcNow < retryAt || probe) return null;
                probe = true;
                probeNativeFailure = false;
                return new(this, generation, true);
            }
            return new(this, generation, false);
        }
    }

    public void RecordNativeFailure(string reason)
    {
        lock (gate)
        {
            if (failures >= 3 && time.UtcNow < retryAt) return;
            failures = Math.Min(failures + 1, 3);
            if (probe) probeNativeFailure = true;
            if (failures >= 3) Open(reason);
        }
    }

    private void Open(string reason)
    {
        // A native log callback is not completion of the outstanding task.
        // Its lease keeps admission closed until that task actually drains.
        var seconds = Math.Min(60, 5 * (1 << Math.Min(backoff, 4)));
        backoff = Math.Min(backoff + 1, 5);
        retryAt = time.UtcNow.AddSeconds(seconds);
        Diagnostic($"VPN_ENDPOINT_CIRCUIT state=open retrySeconds={seconds} reason={reason} fallback=reject");
    }

    public void Reset()
    {
        lock (gate) { generation++; failures = backoff = 0; probe = probeNativeFailure = false; retryAt = default; }
    }

    private void Complete(long version, bool isProbe, bool success)
    {
        lock (gate)
        {
            if (version != generation) return;
            if (success)
            {
                bool recovered = failures >= 3;
                if (recovered) generation++;
                failures = backoff = 0; probe = probeNativeFailure = false; retryAt = default;
                if (recovered) Diagnostic("VPN_ENDPOINT_CIRCUIT state=closed reason=protected-path-response");
            }
            else if (isProbe && probe)
            {
                probe = false;
                if (!probeNativeFailure) Open("recovery-probe-unconfirmed");
                probeNativeFailure = false;
            }
        }
    }
    private void Diagnostic(string line) { try { Log?.Invoke(line); } catch { /* Logging does not own network admission. */ } }

    internal sealed class Lease(VpnEndpointCircuit owner, long version, bool isProbe) : IDisposable
    {
        private int completed;
        public bool IsProbe => isProbe;
        public void Success() { if (Interlocked.Exchange(ref completed, 1) == 0) owner.Complete(version, isProbe, true); }
        public void Dispose() { if (Interlocked.Exchange(ref completed, 1) == 0) owner.Complete(version, isProbe, false); }
    }
}
