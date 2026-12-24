using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 8: degradation acceptance. sing-box is pinned to 1.14.3 and its
// experimental.clash_api is experimental, so every consumer must survive the API
// being absent. Client-level degradation (refused connect, non-success status,
// timeout, malformed JSON => null, never throws) is covered by
// ClashApiConnectionsClientTests; relay pacing mechanics by BulkRelayTests and
// TokenBucketTests. This file pins the two degradation properties the task brief
// asks for: local pacing that never depends on a server tunnel, and the control
// loop holding a constant background budget when the source reports "unavailable".
public sealed class PriorityDegradationTests
{
    [Fact]
    public void Relay_DoesNotDependOnServerTunnel_StillPacesLocally()
    {
        // BulkRelay's only dependency on the prioritization system is the local
        // TokenBucket it paces through (its upstream is always the loopback
        // bulk-return inbound — never a server tunnel). With no tunnel present,
        // that local pacing still works: a drained bucket refuses immediately and
        // offers a finite wait — drop/pause, never hang.
        //
        // The brief's literal 500 + 500 consumes from a full 1000-byte bucket
        // cannot express "empty" against the real TokenBucket: Refill only ever
        // ADDS tokens between calls and TryConsume's comparison is inclusive, so
        // the second 500-byte consume would always be affordable. Draining the
        // full capacity and refusing one more byte preserves the intended
        // semantics. The frozen clock keeps the assertion deterministic (refill
        // adds exactly zero); the same pattern TokenBucketTests uses.
        var bucket = new TokenBucket(1000, 1000, new FrozenTime());
        Assert.True(bucket.TryConsume(1000));             // drain the full capacity
        Assert.False(bucket.TryConsume(1));               // empty => refused at once, not hung
        Assert.True(bucket.DelayFor(1) > TimeSpan.Zero);  // empty => finite pause for the RX loop to sleep on
    }

    [Fact]
    public async Task ClashApiDown_IntegratedLoop_HoldsConstantBudget()
    {
        // Integrated mirror of PriorityControlLoopTests.NoClashApi_HoldsConstantBudget_NoException:
        // a source reporting "unavailable" (null — the documented IConnectionsSource contract,
        // which ClashApiConnectionsClient degrades to on every failure mode) must leave
        // StepAsync silent — no throw — and the background budget exactly as it was
        // (constant-budget degradation, ruling r9).
        var bucket = new TokenBucket(1_000_000, 1_000_000);
        using var loop = new PriorityControlLoop(bucket,
            new PriorityClassifier(new List<PriorityItem>()),
            new UnavailableConnections(), latency: null);
        await loop.StepAsync(CancellationToken.None); // must not throw
        Assert.False(loop.ClashApiAvailable);
        Assert.Equal(1_000_000.0, bucket.CurrentRate); // constant budget retained, byte for byte
    }

    private sealed class FrozenTime : TimeProvider
    {
        public override long TimestampFrequency => 1_000_000; // microseconds per unit
        public override long GetTimestamp() => 0;             // frozen: refill adds exactly zero
    }

    private sealed class UnavailableConnections : IConnectionsSource
    {
        public Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<PriorityConnection>?>(null); // null = unavailable
    }
}
