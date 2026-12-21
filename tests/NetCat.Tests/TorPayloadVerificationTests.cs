using System.Net;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class TorPayloadVerificationTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(reply(request));
    }

    [Fact]
    public async Task VerifyPayload_RejectsHttp200_DoesNotInvokeOnHttpsConfirmed()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-tor-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var service = new TorService("tor.exe", tempRoot)
            {
                HttpHandlerFactory = _ => new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Captive Portal HTML") })
            };

            bool confirmedCalled = false;
            await service.TestVerifyPayloadAsync(1, 0, 9999, () => confirmedCalled = true, default);

            Assert.False(confirmedCalled, "HTTP 200 must be rejected for generate_204 endpoint.");
            Assert.False(service.Snapshot.NetworkVerified);
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    [Fact]
    public async Task VerifyPayload_RejectsTorProjectConfirmedFalse_DoesNotInvokeOnHttpsConfirmed()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-tor-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            int currentPid = Environment.ProcessId;

            var service = new TorService("tor.exe", tempRoot)
            {
                HttpHandlerFactory = _ => new Handler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)),
                ExitProbe = (_, _, _) => Task.FromResult(new TorExitObservation("198.51.100.1", false, DateTimeOffset.UtcNow))
            };

            var field = typeof(TorService).GetField("snapshot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            field?.SetValue(service, new TorSnapshot(TorState.Ready, 100, currentPid, port, 1, "1.0", "Ready",
                ControlReady: true, SocksReady: true, CircuitEstablished: true));

            bool confirmedCalled = false;
            await service.TestVerifyPayloadAsync(1, currentPid, port, () => confirmedCalled = true, default);

            Assert.False(confirmedCalled, "Cache save must NOT be invoked when TorProjectConfirmed is false.");
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    [Fact]
    public async Task VerifyPayload_AcceptsHttp204AndTorConfirmed_InvokesOnHttpsConfirmed()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-tor-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            int currentPid = Environment.ProcessId;

            var service = new TorService("tor.exe", tempRoot)
            {
                HttpHandlerFactory = _ => new Handler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)),
                ExitProbe = (_, _, _) => Task.FromResult(new TorExitObservation("198.51.100.5", true, DateTimeOffset.UtcNow))
            };

            var field = typeof(TorService).GetField("snapshot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            field?.SetValue(service, new TorSnapshot(TorState.Ready, 100, currentPid, port, 1, "1.0", "Ready",
                ControlReady: true, SocksReady: true, CircuitEstablished: true));

            bool confirmedCalled = false;
            await service.TestVerifyPayloadAsync(1, currentPid, port, () => confirmedCalled = true, default);

            Assert.True(confirmedCalled, "Cache save MUST be invoked when HTTP 204 and TorProjectConfirmed are both true.");
            Assert.Equal("198.51.100.5", service.ObservedExit?.Address);
            Assert.True(service.ObservedExit?.TorProjectConfirmed);
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    [Fact]
    public async Task VerifyPayload_MismatchedGeneration_Ignored()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-tor-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var listener = TestSockets.CreateSafeListener(IPAddress.Loopback);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            int currentPid = Environment.ProcessId;

            var service = new TorService("tor.exe", tempRoot)
            {
                HttpHandlerFactory = _ => new Handler(_ => new HttpResponseMessage(HttpStatusCode.NoContent)),
                ExitProbe = (_, _, _) => Task.FromResult(new TorExitObservation("198.51.100.5", true, DateTimeOffset.UtcNow))
            };

            var field = typeof(TorService).GetField("snapshot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            field?.SetValue(service, new TorSnapshot(TorState.Ready, 100, currentPid, port, 2, "1.0", "Ready",
                ControlReady: true, SocksReady: true, CircuitEstablished: true));

            bool confirmedCalled = false;
            await service.TestVerifyPayloadAsync(1, currentPid, port, () => confirmedCalled = true, default);

            Assert.False(confirmedCalled, "Mismatched generation must NOT invoke onHttpsConfirmed.");
            Assert.False(service.Snapshot.NetworkVerified);
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
