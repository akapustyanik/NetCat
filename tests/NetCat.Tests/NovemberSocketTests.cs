using System.Net;
using System.Net.Sockets;
using Microsoft.Win32.SafeHandles;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

[Collection("Candidate18 native resources")]
public sealed class NovemberSocketTests
{
    [Theory]
    [InlineData(SocketError.NoBufferSpaceAvailable)]
    [InlineData(SocketError.TooManyOpenSockets)]
    [InlineData(SocketError.AccessDenied)]
    [InlineData(SocketError.AddressNotAvailable)]
    public void FailedUdpSetupImmediatelyReleasesItsSocket(SocketError error)
    {
        for (int i = 0; i < 32; i++)
        {
            SafeSocketHandle? handle = null; IPEndPoint? endpoint = null;
            var failure = Assert.Throws<SocketException>(() => SocketStartup.CreateUdp(AddressFamily.InterNetwork, client =>
            {
                client.Client.ExclusiveAddressUse = true;
                TestSockets.BindSafe(client.Client, IPAddress.Loopback);
                endpoint = (IPEndPoint)client.Client.LocalEndPoint!;
                handle = client.Client.SafeHandle;
                throw new SocketException((int)error);
            }));
            Assert.Equal(error, failure.SocketErrorCode);
            Assert.True(handle!.IsClosed);
            using var replacement = new UdpClient(AddressFamily.InterNetwork);
            replacement.Client.ExclusiveAddressUse = true;
            replacement.Client.Bind(endpoint!);
        }
    }

    [Theory]
    [InlineData(SocketError.NoBufferSpaceAvailable)]
    [InlineData(SocketError.TooManyOpenSockets)]
    public async Task ExhaustionIsTypedAndNeverRetriedAsCollision(SocketError error)
    {
        int attempts = 0; SafeSocketHandle? allocated = null;
        var failure = await Assert.ThrowsAsync<SocketResourceExhaustedException>(() =>
            PortStartup.RetryAsync(_ =>
            {
                var pair = PortStartup.BindTcpUdpCore(() => {
                    for (int i = 0; i < 50; i++) {
                        int p = TestSockets.SafePort();
                        try {
                            using var probeUdp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                            probeUdp.Bind(new IPEndPoint(IPAddress.Loopback, p));
                            using var probeTcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                            probeTcp.Bind(new IPEndPoint(IPAddress.Loopback, p));
                            return p;
                        }
                        catch (SocketException) {}
                    }
                    return TestSockets.SafePort();
                },
                    (udp, endpoint) => { udp.Client.Bind(endpoint); allocated = udp.Client.SafeHandle; },
                    _ => { attempts++; throw new SocketException((int)error); });
                pair.Tcp.Stop(); pair.Udp.Dispose(); return Task.FromResult(true);
            }, CancellationToken.None));
        Assert.Equal(1, attempts);
        Assert.Equal(1, failure.Attempts);
        Assert.Equal(error, failure.SocketErrorCode);
        Assert.Equal((int)error, failure.NativeErrorCode);
        Assert.Equal("TCP bind", failure.Operation);
        Assert.True(allocated!.IsClosed);
    }

    [Fact]
    public void CollisionRetriesKeepExactlyOneOwnedPair()
    {
        int attempts = 0; var rejected = new List<SafeSocketHandle>();
        var pair = PortStartup.BindTcpUdpCore(() => {
                    for (int i = 0; i < 50; i++) {
                        int p = TestSockets.SafePort();
                        try {
                            using var probeUdp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                            probeUdp.Bind(new IPEndPoint(IPAddress.Loopback, p));
                            using var probeTcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                            probeTcp.Bind(new IPEndPoint(IPAddress.Loopback, p));
                            return p;
                        }
                        catch (SocketException) {}
                    }
                    return TestSockets.SafePort();
                },
            (udp, endpoint) => { udp.Client.Bind(endpoint); if (attempts < 3) rejected.Add(udp.Client.SafeHandle); },
            tcp => { if (++attempts <= 3) throw new SocketException((int)SocketError.AddressAlreadyInUse); tcp.Start(); });
        try
        {
            Assert.Equal(4, attempts);
            Assert.All(rejected, h => Assert.True(h.IsClosed));
            Assert.Equal(pair.Tcp.LocalEndpoint, pair.Udp.Client.LocalEndPoint);
            using var other = new UdpClient(AddressFamily.InterNetwork);
            other.Client.ExclusiveAddressUse = true;
            Assert.Throws<SocketException>(() => other.Client.Bind(pair.Udp.Client.LocalEndPoint!));
        }
        finally { pair.Tcp.Stop(); pair.Udp.Dispose(); }
    }

    [Fact]
    public void AccessRestrictionsHaveABoundedBudgetAndRetainNativeCode()
    {
        int attempts = 0;
        var failure = Assert.Throws<PortCollisionException>(() => PortStartup.BindTcpUdpCore(null,
            (udp, endpoint) => TestSockets.BindSafe(udp.Client, endpoint.Address),
            _ => { attempts++; throw new SocketException((int)SocketError.AccessDenied); }));
        Assert.Equal(100, attempts);
        Assert.Equal(100, failure.Attempts);
        Assert.Equal(SocketError.AccessDenied, failure.LastSocketError);
        Assert.Equal(10013, failure.NativeErrorCode);
    }
}
