using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class DirectDiagnosticRoutingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UserConnectionReusingDiagnosticPortStillUsesItsDirectRule(bool traceRouting)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        var physical = PhysicalNetwork.Capture();
        using var destination = TestSockets.CreateSafeListener(IPAddress.Parse(physical.Address));
        var target = (IPEndPoint)destination.LocalEndpoint;
        // Keep the actual client socket bound: no free-port allocation race.
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        TestSockets.BindSafe(client, IPAddress.Loopback);
        var reusedPort = ((IPEndPoint)client.LocalEndPoint!).Port;
        var local = TestSockets.SafePort();
        var settings = new AppSettings { Mode = RoutingMode.Global, Rules =
            [new() { Kind = RuleKind.IpCidr, Value = physical.Address + "/32", Target = RouteTarget.Direct }] };
        var config = SingBoxConfig.Build(settings, physical,
            ProfileImporter.ParseLink("socks://127.0.0.1:9#unavailable"), null, true,
            port: local, healthSourcePort: reusedPort);
        // Exercise the production TUN-tag rules through an isolated local SOCKS
        // inbound. Never create a TUN or change Windows routes in this test.
        config["inbounds"] = new JsonArray(new JsonObject {
            ["type"] = "mixed", ["tag"] = "tun", ["listen"] = "127.0.0.1", ["listen_port"] = local });
        foreach (var rule in config["route"]!["rules"]!.AsArray())
            if (rule?["source_ip_cidr"] != null)
                rule["source_ip_cidr"] = SingBoxConfig.Array(["127.0.0.1/32"]);
        var folder = RoutingTests.TestArtifacts("direct-diagnostic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        using var trace = traceRouting ? new RoutingTraceCapture(folder) : null;
        trace?.Configure(config);
        var path = Path.Combine(folder, "router.json");
        await File.WriteAllTextAsync(path, config.ToJsonString(), ct);
        var serving = Task.Run(async () => {
            using var peer = await destination.AcceptTcpClientAsync(ct);
            using var stream = peer.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(ct))) { }
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Length: 15\r\nConnection: close\r\n\r\ndirect-response"), ct);
        }, ct);
        using var core = new ProcessHost();
        core.Line += line => trace?.Capture(line);
        try
        {
            core.Start(Path.Combine(RoutingTests.ModuleRoot, "sing-box", "sing-box.exe"), ["run", "-c", path]);
            await RouterService.WaitPortAsync(local, core, ct);
            await client.ConnectAsync(new IPEndPoint(IPAddress.Loopback, local), ct);
            using var stream = new NetworkStream(client, ownsSocket: false);
            await stream.WriteAsync(new byte[] { 5, 1, 0 }, ct);
            var greeting = new byte[2]; await stream.ReadExactlyAsync(greeting, ct);
            Assert.Equal(new byte[] { 5, 0 }, greeting);
            var request = new byte[10]; request[0] = 5; request[1] = 1; request[3] = 1;
            target.Address.GetAddressBytes().CopyTo(request, 4);
            request[8] = (byte)(target.Port >> 8); request[9] = (byte)target.Port;
            await stream.WriteAsync(request, ct);
            var reply = new byte[10]; await stream.ReadExactlyAsync(reply, ct);
            Assert.Equal(0, reply[1]);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: direct.example\r\nConnection: close\r\n\r\n"), ct);
            using var response = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var text = await response.ReadToEndAsync(ct);
            Assert.Contains("direct-response", text);
            await serving;
        }
        finally
        {
            await core.StopAsync();
            timeout.Cancel(); destination.Stop();
            try { await serving; } catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        }
        if (trace != null) { trace.Dispose(); Assert.Contains("outbound/direct", File.ReadAllText(trace.Path)); }
    }
}
