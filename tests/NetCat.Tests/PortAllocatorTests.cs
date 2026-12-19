using System.Net;
using System.Net.Sockets;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Phase 3 task 1 (design §7.1/§7.2): bindability probe + candidate generation.
// Seams: injected probe / injected rng — deterministic on a stock host.
public sealed class PortAllocatorTests
{
    [Fact]
    public void IsAvoided_CoversDiscordRangeInclusive()
    {
        Assert.True(PortAllocator.IsAvoided(50000));
        Assert.True(PortAllocator.IsAvoided(50100));
        Assert.True(PortAllocator.IsAvoided(50050));
        Assert.False(PortAllocator.IsAvoided(49999));
        Assert.False(PortAllocator.IsAvoided(50101));
    }

    [Fact]
    public void IsBindableTcp_FreePort_RealProbeTrue()
    {
        int port = TestSockets.SafePort();
        Assert.True(PortAllocator.IsBindableTcp(port));
    }

    [Fact]
    public void IsBindableTcp_SelfHeldPort_False()
    {
        // A listener we hold makes the port not-bindable — the probe is stricter than
        // ownership tables: an exclusive bind fails even though the port "has an owner".
        using var holder = TestSockets.CreateSafeListener();
        int port = ((IPEndPoint)holder.LocalEndpoint).Port;
        Assert.False(PortAllocator.IsBindableTcp(port));
    }

    [Fact]
    public void IsBindableTcp_InjectedForbidden_False()
    {
        Assert.False(PortAllocator.IsBindableTcp(12345, probe: _ => false));
    }

    [Fact]
    public void IsBindableTcp_InjectedUnexpectedThrow_FailOpenTrue()
    {
        // C9 fail-open: the lower safety net is the existing FATAL→WaitPortAsync→retry path;
        // fail-closed here would drive reallocations on false positives.
        Assert.True(PortAllocator.IsBindableTcp(12345, probe: _ => throw new InvalidOperationException("boom")));
    }

    [Theory]
    [InlineData(SocketError.NoBufferSpaceAvailable)]
    [InlineData(SocketError.TooManyOpenSockets)]
    public void IsBindableTcp_NeverReportsResourceExhaustionAsSuccess(SocketError code)
    {
        var failure = Assert.Throws<SocketResourceExhaustedException>(() =>
            PortAllocator.IsBindableTcp(12345, _ => throw new SocketException((int)code)));
        Assert.Equal(code, failure.SocketErrorCode);
        Assert.Equal(1, failure.Attempts);
    }

    [Fact]
    public void IsBindableTcp_ProbeReceivesPort()
    {
        int seen = -1;
        PortAllocator.IsBindableTcp(4242, probe: p => { seen = p; return true; });
        Assert.Equal(4242, seen);
    }

    [Fact]
    public void NextCandidate_ResamplesAvoidedDraws_DeterministicSeam()
    {
        int calls = 0;
        int result = PortAllocator.NextCandidate(() => { calls++; return calls == 1 ? 50050 : 60000; });
        Assert.Equal(60000, result);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void NextCandidate_200Draws_NeverAvoided_InHighRange()
    {
        for (int i = 0; i < 200; i++)
        {
            int p = PortAllocator.NextCandidate();
            Assert.False(PortAllocator.IsAvoided(p));
            Assert.InRange(p, 49152, 65535);
        }
    }

    [Fact]
    public void NextCandidateInRange_WideRange_NotAvoided()
    {
        // Tier-3 space: [1024,49152) — disjoint from the avoided range today, the check
        // keeps the separation invariant if AvoidedRanges ever grows downward.
        for (int i = 0; i < 50; i++)
        {
            int p = PortAllocator.NextCandidateInRange(1024, 49152);
            Assert.InRange(p, 1024, 49151);
            Assert.False(PortAllocator.IsAvoided(p));
        }
    }

    // ─── BindTcpUdpStagedCore (design §5.2, §7.3; Review Focus #3/#4) ───
    // Seams: injected tier candidate sources + bindUdp/startTcp actions with source counters.

    [Fact]
    public void StagedCore_Tier1Success_Tier2AndTier3NeverCalled()
    {
        int tier2SourceCalls = 0, tier3SourceCalls = 0;
        var (tcp, udp) = PortAllocator.BindTcpUdpStagedCore(
            () => TestSockets.SafePort(),
            () => { tier2SourceCalls++; return TestSockets.SafePort(); },
            () => { tier3SourceCalls++; return TestSockets.SafePort(); },
            (client, endpoint) => client.Client.Bind(endpoint),
            listener => listener.Start());
        using (tcp) using (udp)
        {
            Assert.Equal(0, tier2SourceCalls);
            Assert.Equal(0, tier3SourceCalls);
            // TCP+UDP same-number pair semantics (Core's contract).
            Assert.Equal(((IPEndPoint)udp.Client.LocalEndPoint!).Port, ((IPEndPoint)tcp.LocalEndpoint!).Port);
        }
    }

    [Fact]
    public void StagedCore_Tier1Exhausted_FallsToTier2()
    {
        int tier = 0, tier1SourceCalls = 0, tier3SourceCalls = 0;
        int freePort = TestSockets.SafePort();
        var (tcp, udp) = PortAllocator.BindTcpUdpStagedCore(
            () => { tier = 1; tier1SourceCalls++; return freePort; },
            () => { tier = 2; return freePort; },
            () => { tier = 3; tier3SourceCalls++; return freePort; },
            (client, endpoint) =>
            {
                if (tier == 1) throw new SocketException((int)SocketError.AddressAlreadyInUse); // simulated reservation
                client.Client.Bind(endpoint);
            },
            listener => listener.Start());
        using (tcp) using (udp)
        {
            Assert.Equal(100, tier1SourceCalls);   // Core's built-in budget exhausted at tier 1
            Assert.Equal(2, tier);                 // fell through to tier 2 (only tier transition)
            Assert.Equal(0, tier3SourceCalls);     // tier 3 not needed
            // LocalEndpoint (not .Server — a .NET 8 getter quirk throws on started listeners).
            Assert.Equal(((IPEndPoint)udp.Client.LocalEndPoint!).Port, ((IPEndPoint)tcp.LocalEndpoint!).Port);
        }
    }

    [Fact]
    public void StagedCore_Tier2Exhausted_FallsToTier3()
    {
        int tier = 0, tier3SourceCalls = 0;
        int freePort = TestSockets.SafePort();
        var (tcp, udp) = PortAllocator.BindTcpUdpStagedCore(
            () => { tier = 1; return freePort; },
            () => { tier = 2; return freePort; },
            () => { tier = 3; tier3SourceCalls++; return freePort; },
            (client, endpoint) =>
            {
                if (tier <= 2) throw new SocketException((int)SocketError.AddressAlreadyInUse);
                client.Client.Bind(endpoint);
            },
            listener => listener.Start());
        using (tcp) using (udp)
        {
            Assert.True(tier3SourceCalls > 0);
            Assert.Equal(3, tier);
        }
    }

    [Fact]
    public void StagedCore_AllTiersExhausted_ThrowsPortCollisionWithTierBudgets()
    {
        int[] sourceCalls = [0, 0, 0];
        var ex = Assert.Throws<PortCollisionException>(() => PortAllocator.BindTcpUdpStagedCore(
            () => { sourceCalls[0]++; return 49200; },
            () => { sourceCalls[1]++; return 0; },
            () => { sourceCalls[2]++; return 2000; },
            (_, _) => throw new SocketException((int)SocketError.AddressAlreadyInUse),
            _ => { }));
        // Diagnostics-consistency: the message interpolates the tier budget CONSTANTS
        // (changing a constant changes the message), never a separate hardcoded text.
        Assert.Contains("100", ex.Message);
        Assert.Contains("300", ex.Message);
        Assert.Contains("netsh", ex.Message); // actionable hint without a subprocess (C10)
        Assert.Equal(500, ex.Attempts);       // суммарно: 100 + 100 + 300
        Assert.Equal(100, sourceCalls[0]);
        Assert.Equal(100, sourceCalls[1]);
        Assert.Equal(300, sourceCalls[2]);    // 3 rounds × Core's built-in 100 (Core not parameterized)
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void StagedCore_ResourceExhausted_AtAnyTier_PropagatesImmediately(int exhaustedTier)
    {
        // Review Focus #3: SocketResourceExhausted (NoBufferSpace/TooManyOpenSockets) on ANY
        // tier propagates immediately — binds of later tiers must NOT happen (each extra bind
        // only makes exhaustion worse). Tier transitions occur ONLY on PortCollisionException.
        int tier = 0;
        int[] sourceCalls = [0, 0, 0];
        var ex = Assert.Throws<SocketResourceExhaustedException>(() => PortAllocator.BindTcpUdpStagedCore(
            () => { tier = 1; sourceCalls[0]++; return 49200; },
            () => { tier = 2; sourceCalls[1]++; return 0; },
            () => { tier = 3; sourceCalls[2]++; return 2000; },
            (_, _) =>
            {
                if (tier < exhaustedTier) throw new SocketException((int)SocketError.AddressAlreadyInUse);
                if (tier == exhaustedTier) throw new SocketException((int)SocketError.NoBufferSpaceAvailable);
                throw new InvalidOperationException("later tier must not bind");
            },
            _ => { }));
        Assert.Equal(exhaustedTier, tier);
        for (int t = exhaustedTier; t < 3; t++) Assert.Equal(0, sourceCalls[t]);
    }

    // ─── BindTcpPickerFallback (design §5.4/§7.4 — twin of BindLoopbackUdpFallbackCore) ───

    [Fact]
    public void PickerFallback_TwoFailuresThenSuccess()
    {
        int binds = 0;
        var listener = PortAllocator.BindTcpPickerFallbackCore(
            () => new TcpListener(IPAddress.Loopback, 0),
            l => { if (++binds <= 2) throw new SocketException((int)SocketError.AccessDenied); l.Start(); },
            attempts: 10);
        using (listener)
        {
            Assert.Equal(3, binds);   // success on the third attempt
            Assert.NotEqual(0, ((IPEndPoint)listener.LocalEndpoint!).Port);
        }
    }

    [Fact]
    public void PickerFallback_AllFail_ThrowsLastAccessDenied()
    {
        // Twin semantics: the LAST denial propagates (like BindLoopbackUdpFallbackCore),
        // and the attempts budget is respected (no unbounded retry).
        int binds = 0;
        var ex = Assert.Throws<SocketException>(() => PortAllocator.BindTcpPickerFallbackCore(
            () => new TcpListener(IPAddress.Loopback, 0),
            _ => { binds++; throw new SocketException((int)SocketError.AccessDenied); },
            attempts: 3));
        Assert.Equal(SocketError.AccessDenied, ex.SocketErrorCode);
        Assert.Equal(3, binds);
    }

    [Fact]
    public void PickerFallback_Public_DefaultBudget_ReturnsStartedListener()
    {
        using var listener = PortAllocator.BindTcpPickerFallback();
        Assert.NotEqual(0, ((IPEndPoint)listener.LocalEndpoint!).Port);
    }
}