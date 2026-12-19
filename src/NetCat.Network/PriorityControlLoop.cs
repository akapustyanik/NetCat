using NetCat.Core;

namespace NetCat.Network;

/// <summary>
/// Granular PI control loop that sizes the background (bulk) <see cref="TokenBucket"/> from live
/// clash_api connection data (design §5/§12.8, plan Task 6 Part B). One <see cref="StepAsync"/>
/// call is one control tick; the caller paces the ticks (3–5 s per the rate-limit contract).
/// </summary>
/// <remarks>
/// Control law per design §5: error <c>e = protectedGuaranteeTotalMbit − priority_actual</c>
/// (guarantee slack; positive slack loosens the background toward its ceiling, negative slack —
/// priority bursting beyond its guarantee — tightens it). The actuator is clamped to
/// <c>[bulk_min, capacity − Σ protected guarantees − Σ capped ceilings − headroom]</c>, moved at
/// most 20% per tick, with a ±10% dead zone, integral anti-windup, and a cooldown between
/// tightening episodes (the <see cref="MediaStallWatchdog"/> gate/cooldown pattern).
/// <para>
/// Degradation (clash_api is experimental, sing-box pinned 1.14.3): the loop never throws from
/// steady state. A <c>null</c> source result (or any source failure) means "unavailable" — the
/// bucket keeps its current rate (<see cref="ClashApiAvailable"/> reflects the latest tick).
/// Caller-driven cancellation is shutdown, not unavailability: an <see cref="OperationCanceledException"/>
/// raised on <c>ct</c> fire propagates out of <see cref="StepAsync"/>.
/// <c>capacityBytes = 0</c> selects constant-budget mode (ruling r9): the loop holds the bucket's
/// current rate and never derives a rate from zero capacity (T5 sharp edge: capacity 0 ⇒ RX stalls).
/// </para>
/// <para>
/// Latency guard (design §5 signal 2): the <c>latency</c> seam, when injected, is probed each tick;
/// its EWMA baseline is captured only while priority is idle, and a measurement above
/// <c>baseline × (1 + dead zone)</c> vetoes LOOSENING (the background is already too aggressive —
/// the link is queueing). The brief's literal parameter type <c>ConnectionLatency?</c> cannot
/// compile (CS0721/CS0723: a static type is not usable as a parameter/field type), so the seam is
/// <c>Func&lt;CancellationToken, Task&lt;DelayResult&gt;&gt;</c> — the same idiom <c>RouterService</c> uses to wrap
/// <see cref="ConnectionLatency.MeasureAsync"/>: callers inject
/// <c>ct =&gt; ConnectionLatency.MeasureAsync(port, url, ct, timeout)</c>. With the seam null (the
/// only value the pinned tests pass) the guard stays silent and the demand signal alone carries
/// the error — the brief's "and/or" allows this. All guard constants are v1 defaults; design §11
/// defers control tuning to v2.
/// </para>
/// </remarks>
public sealed class PriorityControlLoop : IDisposable
{
    /// <summary>Dead zone: |e| within this fraction of the guarantee setpoint does not move the actuator.</summary>
    public const double DeadZoneFraction = 0.10;

    /// <summary>Rate limit: at most this fraction of the current rate may change per tick (3–5 s).</summary>
    public const double MaxStepFraction = 0.20;

    /// <summary>Headroom reserved below capacity for sudden bursts (design §5: ~15–20% of capacity).</summary>
    public const double HeadroomFraction = 0.15;

    /// <summary>bulk_min: background floor as a fraction of capacity (design §5 lower bound; keeps the rate &gt; 0).</summary>
    public const double BulkMinFraction = 0.10;

    /// <summary>Minimum gap between tightening episodes (MediaStallWatchdog cooldown pattern).</summary>
    public static readonly TimeSpan TightenCooldown = TimeSpan.FromSeconds(30);

    private const double ProportionalGain = 1.0;
    private const double IntegralGain = 0.05;
    private const double BaselineAlpha = 0.2; // EWMA weight of a new idle-latency sample (v1 default)

    private readonly TokenBucket _bucket;
    private readonly PriorityClassifier _classifier;
    private readonly IConnectionsSource _connections;
    private readonly double _protectedGuaranteeBytes;
    private readonly double _limitedCeilingBytes;
    private readonly Func<CancellationToken, Task<DelayResult>>? _latency;
    private readonly TimeProvider _time;
    private readonly double _capacityBytes;

    private readonly object _gate = new();
    private bool _clashApiAvailable;
    private bool _disposed;
    private long? _lastTickAt;      // timestamp of the last DATA tick (null ticks keep the old baseline: the next delta measures across the gap)
    private Dictionary<(string? Host, string? Process, string? Id), long>? _priorityCounters; // last-seen cumulative counters of priority connections (null = no baseline yet)
    private double _integral;       // integrator state (anti-windup clamped; see StepAsync)
    private long? _lastTightenAt;   // cooldown anchor for tightening episodes
    private double _latencyBaselineMs; // EWMA idle-latency baseline (0 = not captured yet)

    /// <summary>
    /// Initializes a new instance of the <see cref="PriorityControlLoop"/> class.
    /// </summary>
    /// <param name="bucket">The background token bucket to resize (owned by the caller).</param>
    /// <param name="classifier">Classifies connections as priority (protected entries only).</param>
    /// <param name="connections">Live-connections source; <c>null</c> results mean "unavailable" (hold constant budget).</param>
    /// <param name="protectedGuaranteeTotalMbit">Σ of protected entries' guarantees (design §12.8 floors), Mbit/s.</param>
    /// <param name="limitedTotalMbit">Σ of capped entries' ceilings (design §12.8), Mbit/s.</param>
    /// <param name="latency">
    /// Latency-probe seam for the congestion guard: a self-contained probe (capture the SOCKS port,
    /// test URL and timeout in the closure — the <see cref="RouterService"/> idiom around
    /// <see cref="ConnectionLatency.MeasureAsync"/>), or <c>null</c> for no latency signal. The brief's
    /// literal <c>ConnectionLatency?</c> type cannot compile (static class ⇒ CS0721/CS0723).
    /// </param>
    /// <param name="time">Time provider for tick pacing and cooldowns; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="capacityBytes">
    /// Link capacity in bytes/s (ruling r9, LAST optional parameter). <c>0</c> ⇒ constant-budget mode:
    /// the loop holds the bucket's current rate and never derives a rate from zero capacity.
    /// </param>
    /// <exception cref="ArgumentNullException">Any of <paramref name="bucket"/>, <paramref name="classifier"/>, <paramref name="connections"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A negative Mbit total or negative <paramref name="capacityBytes"/> (TokenBucket-style fail-fast on garbage config).</exception>
    public PriorityControlLoop(TokenBucket bucket, PriorityClassifier classifier, IConnectionsSource connections,
        double protectedGuaranteeTotalMbit = 0, double limitedTotalMbit = 0,
        Func<CancellationToken, Task<DelayResult>>? latency = null, TimeProvider? time = null, double capacityBytes = 0)
    {
        _bucket = bucket ?? throw new ArgumentNullException(nameof(bucket));
        _classifier = classifier ?? throw new ArgumentNullException(nameof(classifier));
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        if (protectedGuaranteeTotalMbit < 0) throw new ArgumentOutOfRangeException(nameof(protectedGuaranteeTotalMbit));
        if (limitedTotalMbit < 0) throw new ArgumentOutOfRangeException(nameof(limitedTotalMbit));
        if (capacityBytes < 0) throw new ArgumentOutOfRangeException(nameof(capacityBytes));
        _protectedGuaranteeBytes = protectedGuaranteeTotalMbit * 1_000_000 / 8; // Mbit/s → bytes/s (brief's formula)
        _limitedCeilingBytes = limitedTotalMbit * 1_000_000 / 8;
        _latency = latency;
        _time = time ?? TimeProvider.System;
        _capacityBytes = capacityBytes;
    }

    /// <summary>
    /// True when the latest tick received a non-<c>null</c> connections list (API up — an EMPTY list
    /// counts as up with zero connections); false when the source was unavailable or failed.
    /// Keys off <c>null</c>, per the Part A contract.
    /// </summary>
    public bool ClashApiAvailable { get { lock (_gate) return _clashApiAvailable; } }

    /// <summary>True when a latency-probe seam was injected (the congestion guard is armed).</summary>
    public bool LatencyGuardArmed => _latency != null;

    /// <summary>
    /// Performs one control tick: fetches connections (never throwing from steady state — source
    /// failures degrade to "unavailable" for this tick), measures priority demand from counter
    /// deltas, and resizes the bucket within the design §12.8 bounds under the dead zone, anti-windup,
    /// ≤20%-per-tick rate limit, latency veto, and tightening cooldown.
    /// </summary>
    /// <param name="ct">Caller token; cancellation is shutdown — <see cref="OperationCanceledException"/> propagates.</param>
    /// <exception cref="OperationCanceledException">The caller cancelled (entry check, source-driven, or probe-driven).</exception>
    /// <exception cref="ObjectDisposedException">The loop was disposed.</exception>
    public async Task StepAsync(CancellationToken ct)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(PriorityControlLoop));
        ct.ThrowIfCancellationRequested(); // shutdown: do not spend an API call on a dead caller

        IReadOnlyList<PriorityConnection>? connections;
        try
        {
            connections = await _connections.GetConnectionsAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // caller shutdown — propagate (Part A contract: OCE on ct fire is NOT "unavailable")
        }
        catch (OperationCanceledException)
        {
            connections = null; // source-internal deadline fired while the caller is alive: degrade, do not kill the tick loop
        }
        catch (Exception)
        {
            connections = null; // steady state never throws: any source failure is "unavailable" for this tick
        }

        // Latency probe (design §5 signal 2): only when the loop can actually act (API up, not constant-budget mode).
        DelayResult? probe = null;
        if (_latency != null && connections != null && _capacityBytes > 0)
        {
            try { probe = await _latency(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; } // shutdown
            catch (Exception) { probe = null; } // no signal this tick — the guard stays silent, the tick proceeds
        }

        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(PriorityControlLoop));
            var now = _time.GetTimestamp();

            if (connections == null)
            {
                _clashApiAvailable = false;
                return; // hold constant budget; the measurement baseline survives the gap so the next data tick measures across it
            }

            _clashApiAvailable = true;

            if (_capacityBytes <= 0)
                return; // r9: constant-budget mode — never derive a rate from zero capacity (T5: capacity 0 ⇒ RX stalls)

            // 1. Priority demand = windowed deltas of priority connections' cumulative counters (design §5 signal 1).
            var snapshot = BuildSnapshot(connections);
            double priorityActual;
            double integralDt;
            if (_priorityCounters == null)
            {
                priorityActual = 0; // first data tick: baseline only — nothing measured yet; the bounds still reserve the full guarantee
                integralDt = 0;
            }
            else
            {
                integralDt = (now - _lastTickAt!.Value) / (double)_time.TimestampFrequency;
                if (integralDt <= 0) return; // degenerate: two ticks at the same timestamp — hold, keep the baseline
                priorityActual = SumWindowedDeltas(snapshot, _priorityCounters) / integralDt;
            }
            _priorityCounters = snapshot;
            _lastTickAt = now;

            // 2. Latency guard: congestion = a trusted probe above baseline × (1 + dead zone). The baseline
            //    is the EWMA captured ONLY while priority is idle and the link is not congested (design §5:
            //    "baseline captured when priority is silent"; a congested tick must not raise the baseline,
            //    or the veto would chase its own tail).
            bool congested = false;
            if (probe is { Success: true, Inconclusive: false })
            {
                congested = _latencyBaselineMs > 0 && probe.Milliseconds > _latencyBaselineMs * (1 + DeadZoneFraction);
                if (!congested && priorityActual <= 0)
                    _latencyBaselineMs = _latencyBaselineMs > 0
                        ? BaselineAlpha * probe.Milliseconds + (1 - BaselineAlpha) * _latencyBaselineMs
                        : probe.Milliseconds;
            }

            // 3. Error = guarantee slack (design §5: e = guarantee − priority_actual; the latency signal
            //    enters as the loosening veto below — v1 keeps it unit-free instead of inventing a ms→bytes/s gain).
            double error = _protectedGuaranteeBytes - priorityActual;

            // 4. Dead zone ±10% around the setpoint: small errors do not move the actuator.
            if (Math.Abs(error) <= DeadZoneFraction * _protectedGuaranteeBytes) return;

            // 5. Drop a stale opposite-sign integral so it cannot delay the new episode's reaction.
            if (error * _integral < 0) _integral = 0;

            // 6. PI correction; a congested link vetoes loosening (the background is already too aggressive).
            double rate = _bucket.CurrentRate;
            double correction = ProportionalGain * error + _integral;
            if (congested && correction > 0) return;

            // 7. Design §12.8 bounds, then the ≤20% step cap applied to the BOUNDED movement: the bound is
            //    a hard ceiling/floor (never exceeded once inside) while the approach from below stays gradual.
            double target = rate + correction;
            double bulkMin = BulkMinFraction * _capacityBytes;
            double bulkMax = _capacityBytes * (1 - HeadroomFraction) - _protectedGuaranteeBytes - _limitedCeilingBytes;
            if (bulkMax < bulkMin) bulkMax = bulkMin; // over-subscribed config: the floor wins (rate stays > 0, r9 spirit)
            double clamped = Math.Clamp(target, bulkMin, bulkMax);
            double newRate = rate > 0
                ? rate + Math.Clamp(clamped - rate, -MaxStepFraction * rate, MaxStepFraction * rate)
                : clamped; // degenerate zero rate: a percentage step cap cannot move it — jump to the bounds-clamped target

            // 8. Cooldown between tightening episodes (MediaStallWatchdog pattern): loosening is never gated.
            bool tightening = newRate < rate;
            if (tightening && !CooldownPassed(now)) return;

            // 9. Commit the actuator move.
            _bucket.Resize(newRate);
            if (tightening) _lastTightenAt = now;

            // 10. Anti-windup (design §5: "clamp интегратора при насыщении актуатора"): at a bound the integral
            //     holds only the residual needed to sit exactly at the bound; otherwise it accumulates the small
            //     integral-gain term (step-cap truncation is corrected by the bound rewind and the sign-flip drop).
            if (clamped != target) _integral = clamped - rate - ProportionalGain * error;
            else _integral += IntegralGain * error * integralDt;
        }
    }

    /// <summary>
    /// Cumulative download+upload counters of the PRIORITY-classified connections, keyed by
    /// (host, process, connection id). Older API snapshots without an id use the aggregate.
    /// Negative counters (API glitch) clamp to zero.
    /// </summary>
    private Dictionary<(string? Host, string? Process, string? Id), long> BuildSnapshot(IReadOnlyList<PriorityConnection> connections)
    {
        var snapshot = new Dictionary<(string?, string?, string?), long>();
        foreach (var connection in connections)
        {
            if (!_classifier.IsPriority(connection.Host, connection.Process)) continue;
            var key = (connection.Host, connection.Process, connection.Id);
            snapshot.TryGetValue(key, out var total);
            snapshot[key] = total + Math.Max(0, connection.DownloadBytes) + Math.Max(0, connection.UploadBytes);
        }
        return snapshot;
    }

    /// <summary>
    /// Bytes moved by priority connections within the current window: per key, the counter delta when
    /// the key existed in the previous snapshot (clamped at zero — same-key churn can lower a sum), or the
    /// FULL counter for newly seen keys (the connection started within this window, so its counter IS the
    /// bytes moved in this window). Keys that disappeared contributed nothing and are simply gone.
    /// </summary>
    private static double SumWindowedDeltas(
        Dictionary<(string? Host, string? Process, string? Id), long> current,
        Dictionary<(string? Host, string? Process, string? Id), long> previous)
    {
        double total = 0;
        foreach (var (key, value) in current)
        {
            previous.TryGetValue(key, out var old);
            total += Math.Max(0, value - old);
        }
        return total;
    }

    private bool CooldownPassed(long now) => _lastTightenAt is not long last || _time.GetElapsedTime(last) >= TightenCooldown;

    /// <summary>Marks the loop disposed; idempotent. Injected collaborators (bucket, classifier, source) are caller-owned.</summary>
    public void Dispose()
    {
        lock (_gate) _disposed = true;
    }
}
