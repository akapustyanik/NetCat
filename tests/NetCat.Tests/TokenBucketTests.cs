using NetCat.Network;
using Xunit;
using System;

namespace NetCat.Tests;

public sealed class TokenBucketTests
{
    private sealed class ManualTime : TimeProvider
    {
        private long _ticks;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan t) => _ticks += t.Ticks;
    }

    [Fact]
    public void TryConsume_DrainsThenRefuses_UntilRefill()
    {
        var time = new ManualTime();
        var b = new TokenBucket(bytesPerSecond: 1000, capacityBytes: 1000, time);
        Assert.True(b.TryConsume(1000));     // exactly capacity
        Assert.False(b.TryConsume(1));       // empty
        time.Advance(TimeSpan.FromSeconds(1)); // +1000 bytes
        Assert.True(b.TryConsume(1000));
    }

    [Fact]
    public void Resize_ChangesRate_WithoutRestart()
    {
        var b = new TokenBucket(1000, 1000);
        b.Resize(5000);
        Assert.Equal(5000, b.CurrentRate, 3);
    }
}
