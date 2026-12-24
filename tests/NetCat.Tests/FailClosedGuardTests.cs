using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

/// <summary>
/// RED→GREEN tests for the Fail Closed / Kill Switch mechanism.
///
/// RED (before FailClosedGuard existed): when a protected policy (Tor-only or
/// VPN-only) is active and the TUN/sing-box path becomes unavailable, user
/// traffic leaked to direct egress because no blocking mechanism existed.
///
/// GREEN (after FailClosedGuard): the guard activates Windows Firewall block
/// rules when protected policy is active and TUN is unhealthy, and removes them
/// when the TUN recovers or the policy is explicitly turned off.
/// </summary>
public sealed class FailClosedGuardTests
{
    private sealed record NetshCall(string Command);

    private static (FailClosedGuard guard, List<NetshCall> calls) CreateGuard(List<string>? logs = null)
    {
        var calls = new List<NetshCall>();
        var log = logs ?? new List<string>();
        var guard = new FailClosedGuard(
            log: line => log.Add(line),
            isWindows: () => true,
            runNetsh: cmd => { lock (calls) calls.Add(new NetshCall(cmd)); });
        return (guard, calls);
    }

    [Fact]
    public void RedTest_WithoutGuard_TrafficWouldLeak_WhenProtectedPolicyActiveAndTunDown()
    {
        // This test documents the defect: before FailClosedGuard, there was no
        // mechanism to block user traffic when the TUN disappeared under a
        // protected policy. The host observation (E32) confirmed IsTor:false
        // (direct egress) after tor.exe was killed and the cascade exhausted.
        //
        // With the guard, Evaluate(protected:true, tunHealthy:false) activates
        // blocking. Without it, nothing blocks — the defect.
        var (guard, calls) = CreateGuard();
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: false);
        Assert.Equal(FailClosedGuard.GuardState.Blocking, guard.State);
        Assert.True(guard.IsActive);
        // Verify a block rule was created.
        lock (calls) Assert.Contains(calls, c => c.Command.Contains("action=block"));
    }

    [Fact]
    public void GreenTest_GuardBlocksWhenProtectedPolicyActiveAndTunDown()
    {
        var (guard, calls) = CreateGuard();
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: false);
        Assert.Equal(FailClosedGuard.GuardState.Blocking, guard.State);
        lock (calls)
        {
            Assert.Contains(calls, c => c.Command.Contains("action=block") && c.Command.Contains("dir=out"));
            // Trusted service components are allowed (not global allow).
            Assert.Contains(calls, c => c.Command.Contains("action=allow") && c.Command.Contains("tor.exe"));
            Assert.Contains(calls, c => c.Command.Contains("action=allow") && c.Command.Contains("sing-box.exe"));
            // DNS is allowed for recovery.
            Assert.Contains(calls, c => c.Command.Contains("action=allow") && c.Command.Contains("localport=53"));
        }
    }

    [Fact]
    public void GuardStaysInactive_WhenTunHealthy()
    {
        var (guard, calls) = CreateGuard();
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: true);
        Assert.Equal(FailClosedGuard.GuardState.Inactive, guard.State);
        Assert.False(guard.IsActive);
        lock (calls) Assert.Empty(calls);
    }

    [Fact]
    public void GuardStaysInactive_WhenProtectedPolicyOff()
    {
        // User explicitly turned off the protected policy — no blocking,
        // even if TUN is down. This prevents permanent blocks after normal
        // shutdown of the protected mode.
        var (guard, calls) = CreateGuard();
        guard.Evaluate(protectedPolicyActive: false, tunHealthy: false);
        Assert.Equal(FailClosedGuard.GuardState.Inactive, guard.State);
        lock (calls) Assert.Empty(calls);
    }

    [Fact]
    public void GuardDeactivates_WhenTunRecovers()
    {
        var (guard, calls) = CreateGuard();
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: false);
        Assert.Equal(FailClosedGuard.GuardState.Blocking, guard.State);
        lock (calls) calls.Clear();

        guard.Evaluate(protectedPolicyActive: true, tunHealthy: true);
        Assert.Equal(FailClosedGuard.GuardState.Inactive, guard.State);
        // Verify delete rules were issued.
        lock (calls) Assert.Contains(calls, c => c.Command.Contains("delete rule"));
    }

    [Fact]
    public void GuardDeactivates_WhenPolicyTurnedOff()
    {
        var (guard, calls) = CreateGuard();
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: false);
        Assert.Equal(FailClosedGuard.GuardState.Blocking, guard.State);
        lock (calls) calls.Clear();

        guard.Evaluate(protectedPolicyActive: false, tunHealthy: false);
        Assert.Equal(FailClosedGuard.GuardState.Inactive, guard.State);
        lock (calls) Assert.Contains(calls, c => c.Command.Contains("delete rule"));
    }

    [Fact]
    public void GuardIsIdempotent_RepeatedEvaluateDoesNotDuplicateRules()
    {
        var (guard, calls) = CreateGuard();
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: false);
        var countAfterFirst = calls.Count;
        lock (calls) calls.Clear();

        // Second evaluate with same state — should be a no-op.
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: false);
        Assert.Equal(FailClosedGuard.GuardState.Blocking, guard.State);
        lock (calls) Assert.Empty(calls);
    }

    [Fact]
    public void GuardDispose_RemovesAllRules_NoPermanentBlocks()
    {
        var (guard, calls) = CreateGuard();
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: false);
        Assert.Equal(FailClosedGuard.GuardState.Blocking, guard.State);
        lock (calls) calls.Clear();

        guard.Dispose();
        Assert.Equal(FailClosedGuard.GuardState.Inactive, guard.State);
        // Verify delete rules were issued on dispose.
        lock (calls) Assert.Contains(calls, c => c.Command.Contains("delete rule"));
    }

    [Fact]
    public void GuardDoesNotBlockOnNonWindows()
    {
        var calls = new List<NetshCall>();
        var guard = new FailClosedGuard(
            log: null,
            isWindows: () => false,
            runNetsh: cmd => { lock (calls) calls.Add(new NetshCall(cmd)); });
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: false);
        // On non-Windows, the guard stays inactive (no firewall to manage).
        Assert.Equal(FailClosedGuard.GuardState.Inactive, guard.State);
        lock (calls) Assert.Empty(calls);
    }

    [Fact]
    public void GuardLogsActivationAndDeactivation()
    {
        var logs = new List<string>();
        var (guard, _) = CreateGuard(logs);
        guard.Evaluate(protectedPolicyActive: true, tunHealthy: false);
        Assert.Contains(logs, l => l.Contains("guard=blocking"));
        logs.Clear();

        guard.Evaluate(protectedPolicyActive: true, tunHealthy: true);
        Assert.Contains(logs, l => l.Contains("guard=inactive"));
    }
}