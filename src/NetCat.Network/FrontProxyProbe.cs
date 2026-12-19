using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetCat.Core;

namespace NetCat.Network;

public enum FrontProxyHealth { NotUsed, Unknown, EndpointReady, TunnelReady, Unavailable, AuthenticationFailed, Rejected, RecursionRejected }
public sealed record FrontProxyCheck(FrontProxyHealth State, bool TcpReachable, bool VpnTcpReachable, string Detail, int Milliseconds = 0)
{
    public bool Success => State is FrontProxyHealth.NotUsed or FrontProxyHealth.EndpointReady or FrontProxyHealth.TunnelReady;
    public string ResolvedAddress { get; init; } = "";
    public static FrontProxyCheck Direct { get; } = new(FrontProxyHealth.NotUsed, false, false, "Промежуточный прокси не используется");
}

public sealed class FrontProxyUnavailableException(FrontProxyCheck result) : IOException(result.Detail)
{ public FrontProxyCheck Result { get; } = result; }

public static class FrontProxyProbe
{
    private sealed class Rejected(FrontProxyHealth state) : IOException
    { public FrontProxyHealth State { get; } = state; }

    public static async Task<FrontProxyCheck> CheckAsync(Profile profile, NetworkSnapshot physical, string directDns,
        CancellationToken ct, bool connectVpnEndpoint = false,
        Func<string,CancellationToken,Task<IPAddress[]>>? resolver = null)
    {
        FrontProxySettings.Validate(profile);
        var proxy = profile.FrontProxy; if (!proxy.Enabled) return FrontProxyCheck.Direct;
        if (string.IsNullOrWhiteSpace(profile.Host) || Uri.CheckHostName(profile.Host) == UriHostNameType.Unknown || profile.Port is < 1 or > 65535)
            throw new FormatException("Некорректный адрес или порт VPN-узла для проверки прокси.");
        var watch = Stopwatch.StartNew(); bool connected = false; string resolved = "";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(proxy.IsBuiltInTor?30:15));
        try
        {
            IPAddress[] addresses;
            if (IPAddress.TryParse(proxy.DialHost, out var literal)) addresses = [literal];
            else if (resolver != null) addresses = await resolver(proxy.ServerHost, timeout.Token).ConfigureAwait(false);
            else
            {
                // Reuse the strict DNS wire codec, but bind to the physical
                // interface and its DNS. Never bootstrap the outer proxy via VPN.
                var link = new OpenVpnLink(physical.Name, physical.Index, physical.Address, "0.0.0.0",
                    directDns.Length > 0 ? directDns : physical.Dns);
                addresses = (await OpenVpnDestinationDns.ResolveAsync(proxy.ServerHost, link, () => true, timeout.Token).ConfigureAwait(false)).Select(a => a.Address).ToArray();
            }
            if (addresses.Length == 0) throw new IOException("Proxy DNS returned no usable address");
            using var socket = new Socket(addresses[0].AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            var address = addresses[0]; resolved = address.ToString();
            if (!IPAddress.IsLoopback(address))
            {
                if (address.AddressFamily == AddressFamily.InterNetwork)
                {
                    socket.Bind(new IPEndPoint(IPAddress.Parse(physical.Address), 0));
                    socket.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, IPAddress.HostToNetworkOrder(physical.Index));
                }
                else
                {
                    if (!physical.HasIpv6DefaultRoute) throw new IOException("Physical IPv6 route unavailable");
                    socket.Bind(new IPEndPoint(IPAddress.Parse(physical.Ipv6Address), 0));
                    socket.SetSocketOption(SocketOptionLevel.IPv6, (SocketOptionName)31, physical.Index);
                }
            }
            await socket.ConnectAsync(address, proxy.DialPort, timeout.Token).ConfigureAwait(false); connected = true;
            using var stream = new NetworkStream(socket, ownsSocket: false);
            if (proxy.IsSocks) await SocksAsync(stream, proxy, profile, connectVpnEndpoint, timeout.Token).ConfigureAwait(false);
            else if (connectVpnEndpoint) await HttpConnectAsync(stream, proxy, profile, timeout.Token).ConfigureAwait(false);
            return new(connectVpnEndpoint ? FrontProxyHealth.TunnelReady : FrontProxyHealth.EndpointReady, true, connectVpnEndpoint,
                connectVpnEndpoint ? "Прокси установил TCP-канал до VPN-узла. Передача VPN ещё не проверена." : proxy.Mode == FrontProxyMode.HttpConnect ? "TCP-вход прокси доступен. HTTP CONNECT, авторизация и передача VPN ещё не проверены." : "SOCKS5-прокси отвечает. Соединение с VPN-узлом и передача VPN ещё не проверены.",
                (int)watch.ElapsedMilliseconds) { ResolvedAddress = resolved };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Rejected rejection)
        {
            return new(rejection.State, connected, false,
                rejection.State == FrontProxyHealth.AuthenticationFailed ? "Промежуточный прокси отклонил авторизацию. Проверьте логин и пароль." : "Промежуточный прокси не подтвердил TCP-канал до VPN-узла. Прямой обход не выполняется.",
                (int)watch.ElapsedMilliseconds);
        }
        catch (Exception error) when (error is SocketException or IOException or OperationCanceledException or FormatException or ArgumentException)
        {
            return new(FrontProxyHealth.Unavailable, connected, false,
                "Промежуточный прокси недоступен или не отвечает по выбранному протоколу. VPN не переводится на прямое подключение.", (int)watch.ElapsedMilliseconds);
        }
    }

    private static async Task<byte[]> Read(Stream stream, int length, CancellationToken ct)
    { var bytes = new byte[length]; await stream.ReadExactlyAsync(bytes, ct).ConfigureAwait(false); return bytes; }

    private static async Task SocksAsync(Stream stream, FrontProxySettings proxy, Profile profile, bool connect, CancellationToken ct)
    {
        bool auth = proxy.DialUsername.Length > 0;
        await stream.WriteAsync(new byte[] { 5, 1, auth ? (byte)2 : (byte)0 }, ct).ConfigureAwait(false);
        var method = await Read(stream, 2, ct).ConfigureAwait(false);
        if (method[0] != 5) throw new IOException("Not a SOCKS5 response");
        if (method[1] != (auth ? 2 : 0)) throw new Rejected(FrontProxyHealth.AuthenticationFailed);
        if (auth)
        {
            var user = Encoding.UTF8.GetBytes(proxy.DialUsername); var password = Encoding.UTF8.GetBytes(proxy.DialPassword);
            await stream.WriteAsync(new byte[] { 1, (byte)user.Length }.Concat(user).Concat(new[] { (byte)password.Length }).Concat(password).ToArray(), ct).ConfigureAwait(false);
            var accepted = await Read(stream, 2, ct).ConfigureAwait(false);
            if (accepted[0] != 1 || accepted[1] != 0) throw new Rejected(FrontProxyHealth.AuthenticationFailed);
        }
        if (!connect) return;
        using var request = new MemoryStream(); request.Write(new byte[] { 5, 1, 0 });
        if (IPAddress.TryParse(profile.Host, out var ip)) { request.WriteByte(ip.AddressFamily == AddressFamily.InterNetwork ? (byte)1 : (byte)4); request.Write(ip.GetAddressBytes()); }
        else
        {
            var name = Encoding.ASCII.GetBytes(new IdnMapping().GetAscii(profile.Host));
            if (name.Length is 0 or >255) throw new IOException("Invalid endpoint name");
            request.WriteByte(3); request.WriteByte((byte)name.Length); request.Write(name);
        }
        request.WriteByte((byte)(profile.Port >> 8)); request.WriteByte((byte)profile.Port);
        await stream.WriteAsync(request.ToArray(), ct).ConfigureAwait(false);
        var reply = await Read(stream, 4, ct).ConfigureAwait(false);
        if (reply[0] != 5 || reply[1] != 0 || reply[2] != 0) throw new Rejected(FrontProxyHealth.Rejected);
        int length = reply[3] switch { 1 => 4, 4 => 16, 3 => (await Read(stream, 1, ct).ConfigureAwait(false))[0], _ => throw new IOException("Invalid SOCKS address") };
        if (length == 0) throw new IOException("Empty SOCKS reply address");
        await Read(stream, length + 2, ct).ConfigureAwait(false);
    }

    private static async Task HttpConnectAsync(Stream stream, FrontProxySettings proxy, Profile profile, CancellationToken ct)
    {
        var host = IPAddress.TryParse(profile.Host, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + ip + "]" : new IdnMapping().GetAscii(profile.Host);
        var authority = host + ":" + profile.Port;
        var request = $"CONNECT {authority} HTTP/1.1\r\nHost: {authority}\r\n";
        if (proxy.Username.Length > 0) request += "Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(proxy.Username + ":" + proxy.Password)) + "\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request + "\r\n"), ct).ConfigureAwait(false);
        var header = new List<byte>();
        while (header.Count < 16384)
        {
            header.Add((await Read(stream, 1, ct).ConfigureAwait(false))[0]);
            if (header.Count >= 4 && header[^4] == 13 && header[^3] == 10 && header[^2] == 13 && header[^1] == 10) break;
        }
        if (header.Count >= 16384) throw new IOException("Proxy response header too large");
        var status = Encoding.ASCII.GetString(header.ToArray()).Split('\r', 2)[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (status.Length < 2 || status[0] is not ("HTTP/1.0" or "HTTP/1.1") || !int.TryParse(status[1], out int code)) throw new IOException("Invalid HTTP proxy response");
        if (code == 407) throw new Rejected(FrontProxyHealth.AuthenticationFailed);
        if (code != 200) throw new Rejected(FrontProxyHealth.Rejected);
    }
}
