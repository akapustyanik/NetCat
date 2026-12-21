using System.Net;
using System.Net.Sockets;
using System.Text;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class NovemberCircuitTests
{
    private sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
        public Task Delay(TimeSpan delay, CancellationToken ct) => throw new NotSupportedException();
        public void Advance(TimeSpan delay) => UtcNow += delay;
    }
    private static void Open(VpnEndpointCircuit circuit)
    { for (int i = 0; i < 3; i++) circuit.RecordNativeFailure("synthetic-endpoint-timeout"); }

    [Fact]
    public void TwoHourOutageHasBoundedRecoveryProbesAndNoTimersOrRetryTasks()
    {
        var clock = new Clock(); var circuit = new VpnEndpointCircuit(clock);
        int messages = 0, permits = 0; circuit.Log = _ => messages++;
        Open(circuit);
        for (int i = 0; i < 72000; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            using var attempt = circuit.TryAcquire();
            if (attempt != null) { Assert.True(attempt.IsProbe); permits++; }
        }
        Assert.InRange(permits, 100, 130);
        Assert.InRange(messages, 100, 131);
        Assert.True(circuit.IsOpen);
    }

    [Fact]
    public async Task ExactlyOneRecoveryAttemptCanRunAndAProtectedSuccessClosesTheCircuit()
    {
        var clock = new Clock(); var circuit = new VpnEndpointCircuit(clock); Open(circuit);
        Assert.Null(circuit.TryAcquire()); clock.Advance(TimeSpan.FromSeconds(5));
        var attempts = await Task.WhenAll(Enumerable.Range(0, 1000).Select(_ => Task.Run(circuit.TryAcquire)));
        var permitted = Assert.Single(attempts, a => a != null);
        Assert.True(permitted!.IsProbe); permitted.Success(); permitted.Dispose();
        Assert.False(circuit.IsOpen);
        using var healthy = circuit.TryAcquire(); Assert.NotNull(healthy); Assert.False(healthy.IsProbe);
    }

    [Fact]
    public void OldGenerationCannotClearANewProfilesFailures()
    {
        var clock = new Clock(); var circuit = new VpnEndpointCircuit(clock); Open(circuit);
        clock.Advance(TimeSpan.FromSeconds(5)); using var stale = circuit.TryAcquire(); Assert.NotNull(stale);
        circuit.Reset(); Open(circuit); stale.Success();
        Assert.True(circuit.IsOpen); Assert.Null(circuit.TryAcquire());
    }

    [Fact]
    public void BrokenLogObserverCannotBreakAdmissionOrRecovery()
    {
        var circuit = new VpnEndpointCircuit { Log = _ => throw new InvalidOperationException("observer") };
        Open(circuit); Assert.True(circuit.IsOpen); Assert.Null(circuit.TryAcquire());
        circuit.Reset(); using var healthy = circuit.TryAcquire(); Assert.NotNull(healthy);
    }

    [Fact]
    public void NativeFailureDoesNotReleaseAnUndrainedRecoveryAttempt()
    {
        var clock = new Clock(); var circuit = new VpnEndpointCircuit(clock); Open(circuit);
        clock.Advance(TimeSpan.FromSeconds(5)); using var pending = circuit.TryAcquire(); Assert.NotNull(pending);
        circuit.RecordNativeFailure("native-timeout-during-probe");
        clock.Advance(TimeSpan.FromSeconds(10));
        // Cancellation/continuation scheduling can be delayed under resource
        // pressure. Do not admit another recovery task before this one drains.
        Assert.Null(circuit.TryAcquire());
    }

    [Fact]
    public void AProbeFromBeforeARecoveryCannotClearANewerFailureEpoch()
    {
        var clock = new Clock(); var circuit = new VpnEndpointCircuit(clock);
        using var earlier = circuit.TryAcquire(); Assert.NotNull(earlier);
        Open(circuit); clock.Advance(TimeSpan.FromSeconds(5));
        using var oldProbe = circuit.TryAcquire(); Assert.NotNull(oldProbe);
        earlier.Success(); Assert.False(circuit.IsOpen);
        Open(circuit); oldProbe.Success();
        Assert.True(circuit.IsOpen);
    }

    [Theory]
    [InlineData((byte)1)]
    [InlineData((byte)3)]
    public async Task OpenCircuitRejectsTcpAndUdpWithoutOpeningTheNativeReturn(byte command)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4)); var ct = timeout.Token;
        using var returnListener = TestSockets.CreateSafeListener();
        var circuit = new VpnEndpointCircuit(); Open(circuit);
        using var gateway = new GuardedVpnGateway(new(), circuit);
        gateway.Start(((IPEndPoint)returnListener.LocalEndpoint).Port);
        using var client = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, gateway.Port, ct);
        var stream = client.GetStream(); await stream.WriteAsync(new byte[] { 5, 1, 2 }, ct);
        var result = new byte[2]; await stream.ReadExactlyAsync(result, ct); Assert.Equal(new byte[] { 5, 2 }, result);
        var user = Encoding.ASCII.GetBytes(gateway.Username); var password = Encoding.ASCII.GetBytes(gateway.Password);
        await stream.WriteAsync(new byte[] { 1, (byte)user.Length }.Concat(user).Concat(new[] { (byte)password.Length }).Concat(password).ToArray(), ct);
        await stream.ReadExactlyAsync(result, ct); Assert.Equal(new byte[] { 1, 0 }, result);
        await stream.WriteAsync(new byte[] { 5, command, 0, 1, 192, 0, 2, 1, 1, 187 }, ct);
        var reply = new byte[10]; await stream.ReadExactlyAsync(reply, ct);
        Assert.Equal(5, reply[0]); Assert.NotEqual(0, reply[1]);
        Assert.False(returnListener.Pending());
    }
}
