using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class PriorityControlLoopTests
{
    private sealed class UnavailableSource : IConnectionsSource
    {
        public Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<PriorityConnection>?>(null); // null = unavailable
    }

    private sealed class FixedSource : IConnectionsSource
    {
        private readonly IReadOnlyList<PriorityConnection> _items;
        public FixedSource(IReadOnlyList<PriorityConnection> items) => _items = items;
        public Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<PriorityConnection>?>(_items);
    }

    private sealed class ThrowingSource : IConnectionsSource
    {
        public Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct)
            => throw new OperationCanceledException(ct);
    }

    [Fact]
    public async Task NoClashApi_HoldsConstantBudget_NoException()
    {
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new UnavailableSource(), latency: null);
        await loop.StepAsync(CancellationToken.None); // must not throw
        Assert.False(loop.ClashApiAvailable);
        Assert.True(bucket.CurrentRate > 0);          // constant budget retained
    }

    [Fact]
    public async Task RateLimit_LargeError_ResizesByAtMost20Percent()
    {
        // High priority demand => large error => one tick must move the rate ≤20%.
        // (Test sets capacity/guarantee so the error exceeds the ±10% dead zone;
        //  the ≤20%-per-tick contract is the assertion, setup is the implementer's.)
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        var rate0 = bucket.CurrentRate;
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new FixedSource(new List<PriorityConnection> {
                new PriorityConnection("youtube.com", null, 50_000_000, 0) }),
            protectedGuaranteeTotalMbit: 100, // r10: large guarantee ⇒ error 12.5 MB/s ≫ ±10% dead zone ⇒ the ≤20% clamp is what binds
            latency: null,
            capacityBytes: 100_000_000); // r10: large capacity so one tick WOULD move the rate
        await loop.StepAsync(CancellationToken.None);
        Assert.InRange(bucket.CurrentRate / rate0, 0.8, 1.2); // ≤20% change per tick
    }

    [Fact]
    public async Task CapacityZero_DegradedMode_RetainsPositiveRate()
    {
        // r9: capacityBytes = 0 ⇒ constant-budget mode; rate must stay > 0,
        // NEVER derived from zero capacity (T5 sharp edge: capacity 0 ⇒ RX stalls).
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        var rate0 = bucket.CurrentRate;
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new FixedSource(new List<PriorityConnection> {
                new PriorityConnection("youtube.com", null, 50_000_000, 0) }),
            latency: null,
            capacityBytes: 0);
        await loop.StepAsync(CancellationToken.None);
        Assert.True(bucket.CurrentRate > 0);
        Assert.Equal(rate0, bucket.CurrentRate); // constant budget retained
    }

    [Fact]
    public async Task CancelledToken_PropagatesOperationCanceledException()
    {
        // Part A contract: OCE from the source is SHUTDOWN, not "unavailable" — the loop must let it flow through.
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new ThrowingSource(), latency: null);
        await Assert.ThrowsAsync<OperationCanceledException>(() => loop.StepAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task EmptyConnectionList_ApiUpWithZeroConnections_NoThrow()
    {
        // Part A contract: empty list = API up, zero connections (distinct from null).
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new FixedSource(new List<PriorityConnection>()), latency: null);
        await loop.StepAsync(CancellationToken.None); // must not throw
        Assert.True(loop.ClashApiAvailable);
    }

    // ---- Latency-guard tests (fix round 1, I-2; controller-authorized beyond the brief's 5) ----
    // Deterministic time (no TimeProvider.Testing package): the guard's congestion/veto/baseline logic
    // is tick-driven; the fake clock only keeps the loop's integralDt > 0 gate off the degenerate path.

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => 1_000_000; // microseconds per unit
        public override long GetTimestamp() => _timestamp;
        public void Advance(long microseconds) => _timestamp += microseconds;
    }

    private static DelayResult ProbeOk(int milliseconds) => new(true, milliseconds);

    [Fact]
    public async Task LatencyGuard_Congestion_VetoesLoosening_ControlTickResizes()
    {
        // (a) Armed loop, priority idle (empty list), large guarantee ⇒ error > 0 ⇒ loosening wanted.
        // Tick 1: probe 50 ms = first sample ⇒ baseline captured, NOT congested ⇒ loosening proceeds.
        // Tick 2: probe 200 ms ≫ baseline·1.1 ⇒ congested ⇒ veto: the rate must not move.
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        var probes = new Queue<DelayResult>(new[] { ProbeOk(50), ProbeOk(200) });
        var time = new ManualTimeProvider();
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new FixedSource(new List<PriorityConnection>()), // API up, zero connections — priority idle
            protectedGuaranteeTotalMbit: 100, // 12.5 MB/s slack ⇒ far outside the dead zone, loosening wanted
            latency: ct => Task.FromResult(probes.Count > 0 ? probes.Dequeue() : ProbeOk(50)),
            time: time,
            capacityBytes: 100_000_000);

        await loop.StepAsync(CancellationToken.None);
        Assert.Equal(1_200_000.0, bucket.CurrentRate); // non-congested control tick resizes (+20% step cap)

        time.Advance(4_000_000); // 4 s — a normal tick interval
        await loop.StepAsync(CancellationToken.None);
        Assert.Equal(1_200_000.0, bucket.CurrentRate); // congestion veto: no movement
    }

    [Fact]
    public async Task LatencyGuard_CongestedProbe_DoesNotRaiseBaseline_LoeseningResumesWhenNormal()
    {
        // (b) A congested tick must NOT raise the EWMA baseline (else the veto chases its own tail):
        // tick 3's probe (60 ms) is above the true baseline threshold (50·1.1 ≈ 55) but would look
        // "normal" against a baseline wrongly raised to 0.2·200 + 0.8·50 = 80 — the veto must persist.
        // Tick 4 returns to a genuinely normal probe ⇒ loosening resumes (veto is not permanent).
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        var probes = new Queue<DelayResult>(new[] { ProbeOk(50), ProbeOk(200), ProbeOk(60), ProbeOk(50) });
        var time = new ManualTimeProvider();
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new FixedSource(new List<PriorityConnection>()),
            protectedGuaranteeTotalMbit: 100,
            latency: ct => Task.FromResult(probes.Count > 0 ? probes.Dequeue() : ProbeOk(50)),
            time: time,
            capacityBytes: 100_000_000);

        await loop.StepAsync(CancellationToken.None); // tick 1: baseline = 50; loosening
        Assert.Equal(1_200_000.0, bucket.CurrentRate);

        time.Advance(4_000_000);
        await loop.StepAsync(CancellationToken.None); // tick 2: 200 ms ⇒ congested ⇒ veto (baseline must stay 50)
        Assert.Equal(1_200_000.0, bucket.CurrentRate);

        time.Advance(4_000_000);
        await loop.StepAsync(CancellationToken.None); // tick 3: 60 ms — still above 50·1.1 ⇒ veto persists
        Assert.Equal(1_200_000.0, bucket.CurrentRate); // a baseline raised to 80 by tick 2 would make 60 look normal ⇒ would have loosened

        time.Advance(4_000_000);
        await loop.StepAsync(CancellationToken.None); // tick 4: 50 ms ⇒ normal ⇒ loosening resumes
        Assert.Equal(1_440_000.0, bucket.CurrentRate); // +20% step cap on 1.2 MB/s
    }

    // ---- Degradation-contract + cooldown pins (fix wave round 1: T6 M-2, T6 M-5, T8 M2) ----

    [Fact]
    public async Task SourceOce_WhileCallerAlive_Degrades_HoldsBudget()
    {
        // T6 M-2: OCE from the source while the caller is ALIVE = degrade (connections=null,
        // PriorityControlLoop.cs:150-153), NOT shutdown — the tick completes, the API is marked
        // unavailable, and the constant budget is held. (Contrast: CancelledToken_* — OCE on ct
        // fire is a SHUTDOWN and must propagate.)
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new ThrowingSource(), latency: null);
        await loop.StepAsync(CancellationToken.None); // must not throw
        Assert.False(loop.ClashApiAvailable);
        Assert.Equal(1_000_000.0, bucket.CurrentRate); // rate held
    }

    private sealed class ThrowingGenericSource : IConnectionsSource
    {
        public Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct)
            => throw new InvalidOperationException("boom"); // non-OCE; the real client never throws this (ClashApiConnectionsClient.cs:80), but the catch (:154-157) is live code
    }

    [Fact]
    public async Task SourceGenericException_Degrades_HoldsBudget()
    {
        // T6 M-5: any non-OCE source failure = "unavailable" for this tick — same degrade contract.
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new ThrowingGenericSource(), latency: null);
        await loop.StepAsync(CancellationToken.None); // must not throw
        Assert.False(loop.ClashApiAvailable);
        Assert.Equal(1_000_000.0, bucket.CurrentRate); // rate held
    }

    [Fact]
    public async Task TighteningCooldown_HoldsSecondEpisode_ResumesAfterCooldown()
    {
        // T6 M-5 + T8 M2: the MediaStallWatchdog cooldown between TIGHTENING episodes
        // (PriorityControlLoop.cs:242-248, CooldownPassed :295) — first coverage of
        // GetElapsedTime in the suite (ManualTimeProvider does not override it; the
        // non-virtual base reads the fake clock via the virtual GetTimestamp/TimestampFrequency).
        // Hand-traced, all intermediates exactly representable (the 20% step cap binds):
        // bulkMax = 12_500_000·0.85 − 1_000_000 = 9_625_000; bulkMin = 1_250_000;
        // error = +1_000_000 > dead zone 100_000 on every tick (priority idle).
        var bucket = new TokenBucket(50_000_000, 65_536); // starts ABOVE bulkMax: every tick wants to tighten
        var time = new ManualTimeProvider();
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new FixedSource(new List<PriorityConnection>()), // API up, priority idle
            protectedGuaranteeTotalMbit: 8,
            latency: null,
            time: time,
            capacityBytes: 12_500_000);

        await loop.StepAsync(CancellationToken.None); // tick 1: 50e6 − 20%·50e6; episode #1 starts the cooldown
        Assert.True(loop.ClashApiAvailable);
        Assert.Equal(40_000_000.0, bucket.CurrentRate);

        time.Advance(4_000_000); // 4 s < 30 s TightenCooldown
        await loop.StepAsync(CancellationToken.None); // tick 2: cooldown blocks the second tightening
        Assert.Equal(40_000_000.0, bucket.CurrentRate);

        time.Advance(27_000_000); // 31 s total ≥ TightenCooldown
        await loop.StepAsync(CancellationToken.None); // tick 3: cooldown expired — tightening resumes
        Assert.Equal(32_000_000.0, bucket.CurrentRate); // 40e6 − 20%·40e6
    }
}