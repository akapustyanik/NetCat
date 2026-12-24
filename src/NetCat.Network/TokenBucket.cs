namespace NetCat.Network;

/// <summary>
/// A simple token bucket pace‑d controller.
/// </summary>
public sealed class TokenBucket
{
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly double _capacity;
    private double _bytesPerSecond;
    private double _tokens;
    private long _lastTimestamp;

    public TokenBucket(double bytesPerSecond, double capacityBytes, TimeProvider? time = null)
    {
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond < 0) throw new ArgumentOutOfRangeException(nameof(bytesPerSecond));
        if (!double.IsFinite(capacityBytes) || capacityBytes < 0) throw new ArgumentOutOfRangeException(nameof(capacityBytes));
        _bytesPerSecond = bytesPerSecond;
        _capacity = capacityBytes;
        _tokens = capacityBytes;
        _time = time ?? TimeProvider.System;
        _lastTimestamp = _time.GetTimestamp();
    }

    /// <summary>
    /// Current sending rate in bytes per second.
    /// </summary>
    public double CurrentRate { get { lock (_gate) return _bytesPerSecond; } }

    /// <summary>
    /// Update token count based on elapsed time since last operation.
    /// </summary>
    private void Refill()
    {
        var now = _time.GetTimestamp();
        var elapsed = now - _lastTimestamp;
        if (elapsed > 0)
        {
            var added = elapsed * _bytesPerSecond / _time.TimestampFrequency;
            _tokens += added;
            if (_tokens > _capacity) _tokens = _capacity;
            _lastTimestamp = now;
        }
    }

    /// <summary>
    /// Attempt to consume the specified number of bytes from the bucket.
    /// </summary>
    /// <returns>True if enough tokens were available; false otherwise.</returns>
    public bool TryConsume(int bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        lock (_gate)
        {
            Refill();
            if (_tokens >= bytes)
            {
                _tokens -= bytes;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Computes the delay before the specified number of bytes can be consumed.
    /// </summary>
    public TimeSpan DelayFor(int bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        lock (_gate)
        {
            Refill();
            if (_tokens >= bytes) return TimeSpan.Zero;
            var need = bytes - _tokens;
            // TimeSpan ticks are independent of the monotonic clock frequency.
            if (_bytesPerSecond == 0) return TimeSpan.MaxValue;
            var ticks = Math.Ceiling(need * TimeSpan.TicksPerSecond / _bytesPerSecond);
            return ticks >= long.MaxValue ? TimeSpan.MaxValue : TimeSpan.FromTicks((long)ticks);
        }
    }

    /// <summary>
    /// Resize the rate in bytes per second.  Does not alter the current token count.
    /// </summary>
    public void Resize(double bytesPerSecond)
    {
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond < 0) throw new ArgumentOutOfRangeException(nameof(bytesPerSecond));
        lock (_gate)
        {
            Refill(); // Settle the elapsed interval at the old rate.
            _bytesPerSecond = bytesPerSecond;
        }
    }
}
