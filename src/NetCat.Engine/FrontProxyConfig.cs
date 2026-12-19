using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using NetCat.Core;

namespace NetCat.Engine;

public static class FrontProxyConfig
{
    public const string Tag = "front-proxy";
    public static JsonObject SingBox(Profile profile, NetworkSnapshot physical)
    {
        FrontProxySettings.Validate(profile);
        var proxy = profile.FrontProxy;
        var output = new JsonObject { ["type"] = proxy.IsSocks ? "socks" : "http",
            ["tag"] = Tag, ["server"] = proxy.DialHost, ["server_port"] = proxy.DialPort,
            ["domain_resolver"] = "dns-bootstrap", ["connect_timeout"] = proxy.IsBuiltInTor?"30s":"8s" };
        if (proxy.IsSocks) { output["version"] = "5"; output["network"] = "tcp"; }
        if (proxy.DialUsername.Length > 0) { output["username"] = proxy.DialUsername; output["password"] = proxy.DialPassword; }
        if (!proxy.IsLoopback)
        {
            if (physical.Name.Length > 0) output["bind_interface"] = physical.Name;
            if (physical.Address.Length > 0) output["inet4_bind_address"] = physical.Address;
            if (physical.HasIpv6DefaultRoute && physical.Ipv6Address.Length > 0) output["inet6_bind_address"] = physical.Ipv6Address;
        }
        return output;
    }

    public static JsonObject Xray(Profile profile, NetworkSnapshot physical)
    {
        FrontProxySettings.Validate(profile);
        var proxy = profile.FrontProxy;
        var server = new JsonObject { ["address"] = proxy.DialHost, ["port"] = proxy.DialPort };
        if (proxy.DialUsername.Length > 0) server["users"] = new JsonArray(new JsonObject { ["user"] = proxy.DialUsername, ["pass"] = proxy.DialPassword });
        var source = proxy.IsLoopback ? (IPAddress.Parse(proxy.ServerHost).AddressFamily == AddressFamily.InterNetworkV6 ? "::1" : "127.0.0.1") : physical.Address;
        if (!proxy.IsLoopback && IPAddress.TryParse(proxy.ServerHost, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
            source = physical.HasIpv6DefaultRoute && physical.Ipv6Address.Length > 0 ? physical.Ipv6Address : throw new FormatException("Для IPv6-прокси нет физического IPv6-маршрута.");
        var output = new JsonObject { ["tag"] = Tag, ["protocol"] = proxy.IsSocks ? "socks" : "http",
            ["settings"] = new JsonObject { ["servers"] = new JsonArray(server) },
            ["streamSettings"] = new JsonObject { ["sockopt"] = new JsonObject { ["domainStrategy"] =
                IPAddress.TryParse(proxy.DialHost,out var dialIp) && dialIp.AddressFamily == AddressFamily.InterNetworkV6 ? "ForceIPv6" : "ForceIPv4" } } };
        if (source.Length > 0) output["sendThrough"] = source;
        return output;
    }
}
