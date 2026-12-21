using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using NetCat.Core;
using Xunit;

namespace NetCat.Tests;

public sealed partial class Candidate21DomainTests
{
    private static int GetNextSafePressurePort() => TestSockets.SafePort();

    // A real SOCKS UDP relay can share one bound UDP port across associations,
    // as native Xray does. Preserve per-source payload/peer identity without
    // spending a test-only UDP listener for every retained association.
    private sealed class PressureVpnEndpoint : IDisposable
    {
        private readonly TcpListener listener;
        private readonly UdpClient relay;
        private readonly CancellationTokenSource stop = new();
        public readonly ConcurrentQueue<string> Targets = new();
        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        public PressureVpnEndpoint()
        {
            listener = TestSockets.CreateSafeListener();
            relay = TestSockets.CreateSafeUdpClient();
            relay.Client.ReceiveBufferSize = 1024 * 1024;
            relay.Client.SendBufferSize = 1024 * 1024;
            Task.Run(Accept);
            Task.Run(Relay);
        }
        private async Task Accept()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var client = await listener.AcceptTcpClientAsync(stop.Token);
                    _ = Serve(client);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
        }
        private async Task Relay()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var packet = await relay.ReceiveAsync(stop.Token);
                    if (packet.Buffer.Length < 5 || packet.Buffer[3] != 3) continue;
                    Targets.Enqueue(Encoding.ASCII.GetString(packet.Buffer, 5, packet.Buffer[4]));
                    await relay.SendAsync(packet.Buffer, packet.RemoteEndPoint, stop.Token);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
        }
        private async Task Serve(TcpClient client)
        {
            using (client) try
            {
                var s = client.GetStream(); var greeting = new byte[3]; await s.ReadExactlyAsync(greeting, stop.Token);
                await s.WriteAsync(new byte[] { 5, 0 }, stop.Token); var h = new byte[4]; await s.ReadExactlyAsync(h, stop.Token);
                int count = h[3] == 1 ? 4 : h[3] == 4 ? 16 : s.ReadByte();
                var address = new byte[count]; await s.ReadExactlyAsync(address, stop.Token); await s.ReadExactlyAsync(new byte[2], stop.Token);
                int port = h[1] == 3 ? ((IPEndPoint)relay.Client.LocalEndPoint!).Port : 0;
                await s.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, (byte)(port >> 8), (byte)port }, stop.Token);
                if (h[1] == 3) { await s.ReadAsync(new byte[1], stop.Token); return; }
                Targets.Enqueue(h[3] == 3 ? Encoding.ASCII.GetString(address) : new IPAddress(address).ToString());
                var buffer = new byte[1024]; int read; while ((read = await s.ReadAsync(buffer, stop.Token)) > 0) await s.WriteAsync(buffer.AsMemory(0, read), stop.Token);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        }
        public void Dispose() { stop.Cancel(); listener.Stop(); relay.Dispose(); }
    }

    private sealed record HeldUdp(TcpClient Control, UdpClient Socket) : IDisposable
    { public void Dispose() { Socket.Dispose(); Control.Dispose(); } }

    private static TcpClient SafeTcp() => new TcpClient();

    private static UdpClient SafeUdp()
    {
        var u = TestSockets.CreateSafeUdpClient();
        try { u.Client.IOControl((IOControlCode)(-1744830452), new byte[] { 0, 0, 0, 0 }, null); } catch { }
        u.Client.ReceiveBufferSize = 256 * 1024;
        u.Client.SendBufferSize = 256 * 1024;
        return u;
    }

    private static async Task<HeldUdp> OpenHeldUdp(int port, int index, CancellationToken ct)
    { 
        // 120 associate attempts: during the 256-session concurrent burst the core can
        // sustain resets under full-suite load (full10 flaked after 50 consecutive).
        for (int associateAttempt = 0; associateAttempt < 120; associateAttempt++)
        {
            UdpClient? udp = null;
            TcpClient? control = null;
            try
            {
                control = await TestSockets.ConnectSafeAsync(IPAddress.Loopback, port, ct);
                var stream = control.GetStream();
                await stream.WriteAsync(new byte[] { 5, 1, 0 }, ct);
                var method = new byte[2];
                await stream.ReadExactlyAsync(method, ct);
                if (method[0] != 5 || method[1] != 0)
                {
                    control.Dispose();
                    await Task.Delay(RandomNumberGenerator.GetInt32(50, 300), ct);
                    continue;
                }
                await stream.WriteAsync(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, ct);
                var reply = new byte[10];
                await stream.ReadExactlyAsync(reply, ct);
                if (reply[1] != 0)
                {
                    control.Dispose();
                    if (associateAttempt < 119)
                    {
                        await Task.Delay(RandomNumberGenerator.GetInt32(50, 300), ct);
                        continue;
                    }
                    Assert.Equal(0, reply[1]);
                }
                udp = SafeUdp();
                udp.Connect(IPAddress.Loopback, reply[8] * 256 + reply[9]);
                const string host = "public.example.test";
                var payload = new byte[] { 0, 0, 0, 3, (byte)host.Length }
                    .Concat(Encoding.ASCII.GetBytes(host)).Concat(new byte[] { 0, 80 })
                    .Concat(BitConverter.GetBytes(index)).Concat(new byte[64]).ToArray();
                
                byte[]? received = null;
                for (int attempt = 0; attempt < 10 && received == null; attempt++)
                {
                    await udp.SendAsync(payload, ct);
                    using var responseDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    responseDeadline.CancelAfter(TimeSpan.FromMilliseconds(2000));
                    try
                    {
                        var res = await udp.ReceiveAsync(responseDeadline.Token);
                        received = res.Buffer;
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested && attempt < 9 && ex is OperationCanceledException or SocketException)
                    {
                        await Task.Delay(RandomNumberGenerator.GetInt32(20, 100), ct);
                    }
                }
                Assert.Equal(payload, received);
                return new(control!, udp!);
            }
            catch (Exception ex) when ((ex is IOException or SocketException or OperationCanceledException) && associateAttempt < 119 && !ct.IsCancellationRequested)
            {
                control?.Dispose();
                udp?.Dispose();
                await Task.Delay(RandomNumberGenerator.GetInt32(50, 400), ct);
            }
            catch
            {
                control?.Dispose();
                udp?.Dispose();
                throw;
            }
        }
        throw new InvalidOperationException("Failed to open held UDP session after retries.");
    }

    private static void ConfigurePressureVpn(Candidate21PortTests.Fixture f, PressureVpnEndpoint endpoint)
    {
        var p = f.Settings.Profiles.Single(); p.Port = endpoint.Port;
        p.OutboundJson = new JsonObject { ["type"] = "socks", ["server"] = "127.0.0.1", ["server_port"] = endpoint.Port }.ToJsonString();
        f.Settings.Mode = RoutingMode.Global;
    }

    [Fact]
    public async Task GuardedVpnUdpPressureDoesNotStarveTcpOrBypassCorporateOwnership()
    {
        using var endpoint = new PressureVpnEndpoint(); using var f = new Candidate21PortTests.Fixture();
        ConfigurePressureVpn(f, endpoint); await f.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(300));
        var held = new List<HeldUdp>();
        try
        {
            for (int i = 0; i < 512; i++) held.Add(await OpenHeldUdp(f.Router.ListenPort, i, timeout.Token));
            Assert.True(await Request(f.Router.ListenPort, "public.example.test"), "Held UDP must not exhaust TCP admission.");
            f.Settings.OpenVpnDomains = "corp.test"; f.Router.PrepareDomainOwnership(f.Settings);
            Assert.False(await Request(f.Router.ListenPort, "fresh.corp.test"));
            Assert.DoesNotContain("fresh.corp.test", endpoint.Targets);
            Assert.True(await Request(f.Router.ListenPort, "another.public.example.test"));
        }
        finally { foreach (var session in held) session.Dispose(); TestSockets.DrainEphemeralExclusion(); }
    }

    [Fact]
    public async Task GuardedVpnRetainedSequentialUdpAnd256ConcurrentSessionsAllTransferData()
    {
        using var endpoint = new PressureVpnEndpoint(); using var f = new Candidate21PortTests.Fixture();
        ConfigurePressureVpn(f, endpoint); await f.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(300));
        var held = new ConcurrentBag<HeldUdp>();
        try
        {
            for (int i = 0; i < 310; i++) held.Add(await OpenHeldUdp(f.Router.ListenPort, i, timeout.Token));
            await Task.WhenAll(Enumerable.Range(310, 256).Select(async i => held.Add(await OpenHeldUdp(f.Router.ListenPort, i, timeout.Token))));
            Assert.Equal(566, held.Count);
            Assert.True(await Request(f.Router.ListenPort, "public.example.test"));
            Assert.True(endpoint.Targets.Count(t => t == "public.example.test") >= 566);
        }
        finally { foreach (var session in held) session.Dispose(); TestSockets.DrainEphemeralExclusion(); }
    }
}
