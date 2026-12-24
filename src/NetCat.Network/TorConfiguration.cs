using System.Net;
using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;

namespace NetCat.Network;

public sealed record TorRuntimeFiles(string Root,string Data,string Configuration,string Cookie,string ControlPortFile);
internal sealed record TorPhysicalProxy(int Port,string Username,string Password);
public static class TorConfiguration
{
    private static string Quote(string path)
    {
        if(path.Any(char.IsControl)||path.Contains('"'))throw new IOException("Недопустимый путь Tor.");
        return "\""+Path.GetFullPath(path).Replace('\\','/')+"\"";
    }
    public static string Build(string module,TorRuntimeFiles files,TorOptions options,NetworkSnapshot physical,int socksPort=0,bool disableNetwork=false,int controlPort=0)
        => BuildManaged(module,files,options,physical,socksPort,disableNetwork,null,controlPort);
    internal static string BuildManaged(string module,TorRuntimeFiles files,TorOptions options,NetworkSnapshot physical,int socksPort,bool disableNetwork,TorPhysicalProxy? egress,int controlPort=0)
    {
        ModuleIntegrity.CheckPath(module);ModuleIntegrity.CheckPath(files.Root);
        if(!IPAddress.TryParse(physical.Address,out var source)||source.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork||IPAddress.IsLoopback(source))
            throw new IOException("Для встроенного Tor требуется подтверждённый физический IPv4-интерфейс.");
        if(socksPort is <0 or >65535)throw new ArgumentOutOfRangeException(nameof(socksPort));
        string[] lines=["ClientOnly 1","RunAsDaemon 0","AvoidDiskWrites 0","SafeLogging 1","Log notice stdout",
            "KeepalivePeriod 60",
            "DataDirectory "+Quote(files.Data),"GeoIPFile "+Quote(Path.Combine(module,"data","geoip")),
            "GeoIPv6File "+Quote(Path.Combine(module,"data","geoip6")),
            "SocksPort "+(socksPort==0?"auto":"127.0.0.1:"+socksPort)+" IsolateSOCKSAuth",
            "ControlPort "+(controlPort==0?"auto":"127.0.0.1:"+controlPort),"ControlPortWriteToFile "+Quote(files.ControlPortFile),"CookieAuthentication 1",
            "CookieAuthFile "+Quote(files.Cookie),"CookieAuthFileGroupReadable 0","ORPort 0","DirPort 0","ExitRelay 0",
            "ClientUseIPv6 "+(physical.HasIpv6DefaultRoute?"1":"0"),"OutboundBindAddress "+source,
            "DisableNetwork "+(disableNetwork?"1":"0")];
        var output=new List<string>(lines);
        if(egress!=null)
        {
            if(egress.Port is <1 or >65535||egress.Username.Length is <1 or >255||egress.Password.Length is <1 or >255||
                (egress.Username+egress.Password).Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='-'))throw new IOException("Некорректный внутренний физический канал Tor.");
            // Tor passes this proxy to managed transports as TOR_PT_PROXY.
            // Both plain Tor and PT traffic use the same owned physical socket
            // carrier, independent of restarting the main sing-box/TUN.
            output.Add("Socks5Proxy 127.0.0.1:"+egress.Port);
            output.Add("Socks5ProxyUsername "+egress.Username);
            output.Add("Socks5ProxyPassword "+egress.Password);
        }
        var custom=TorOptions.BridgeLines(options);
        if(options.BridgeMode is not (TorBridgeMode.None or TorBridgeMode.Auto))
        {
            output.Add("UseBridges 1");
            var bridges=options.BridgeMode==TorBridgeMode.BundledObfs4
                ? BundledBridges(module,"obfs4")
                : custom;
            if(bridges.Length==0)throw new FormatException("Укажите хотя бы один мост Tor.");
            var neededTransports=bridges
                .Select(b=>b.Split(' ',StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??"")
                .Where(t=>t is "obfs4" or "meek_lite" or "snowflake" or "webtunnel")
                .Distinct(StringComparer.Ordinal)
                .OrderBy(t=>t,StringComparer.Ordinal)
                .ToArray();
            foreach(var transport in neededTransports)
            {
                var plugin=transport=="webtunnel"?"webtunnel-client.exe":"lyrebird.exe";
                output.Add("ClientTransportPlugin "+transport+" exec ./pluggable_transports/"+plugin);
            }
            // Bundled bridge strings are covered by the signed archive inventory.
            foreach(var bridge in bridges)output.Add("Bridge "+bridge);
        }
        else output.Add("UseBridges 0");
        return string.Join("\n",output)+"\n";
    }
    internal static string[] BundledBridges(string module,string transportKey)
    {
        var path=Path.Combine(module,"pluggable_transports","pt_config.json");
        if(!File.Exists(path))return [];
        var node=JsonNode.Parse(File.ReadAllText(path))?["bridges"]?[transportKey]?.AsArray();
        if(node==null||node.Count==0)return [];
        var lines=node.Select(n=>n?.GetValue<string>()??"").Where(s=>!string.IsNullOrWhiteSpace(s)).ToArray();
        return lines.Length==0?[]:TorOptions.BridgeLines(new(){BridgeMode=TorBridgeMode.Custom,Bridges=string.Join("\n",lines)});
    }
    // NET-6: the bundled meek bridge carries utls=HelloRandomizedALPN, but the
    // regional CDN front rejects that ClientHello during the TLS handshake
    // ("remote error: tls: illegal parameter"), stalling bootstrap at 20%
    // (onehop_create). Reachability testing on the target network confirmed meek
    // bootstraps to 100% without the option, so strip it and let lyrebird use its
    // default ClientHello. Revisit if pt_config.json ever ships a meek utls value
    // the front accepts. url/front are required and preserved, so the sanitized
    // line stays valid.
    internal static string[] BundledMeekBridges(string module)
    {
        return BundledBridges(module,"meek")
            .Select(line=>string.Join(' ',line.Split(' ',StringSplitOptions.RemoveEmptyEntries)
                .Where(token=>!token.StartsWith("utls=",StringComparison.Ordinal))))
            .Where(line=>line.Length>0)
            .ToArray();
    }
    // WebTunnel bridges from the bundled pt_config.json. The transport plugin is
    // webtunnel-client.exe (already present in pluggable_transports/), but the
    // current pt_config.json has no "webtunnel" bridge list. This method returns
    // an empty array for now; external bridge sources will populate it later.
    internal static string[] BundledWebTunnelBridges(string module)
    {
        return BundledBridges(module,"webtunnel");
    }
    internal static IReadOnlySet<string> AllowedPtHosts(string module,IEnumerable<string>? activeBridgeLines=null)
    {
        var hosts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var key in new[]{"obfs4","snowflake","meek","webtunnel"})
        {
            try
            {
                foreach(var line in BundledBridges(module,key))
                foreach(var host in TorOptions.ExtractPluggableTransportHosts(line))
                    hosts.Add(host);
            }
            catch(Exception error)when(error is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException){}
        }
        if(activeBridgeLines!=null)
        {
            foreach(var line in activeBridgeLines)
            foreach(var host in TorOptions.ExtractPluggableTransportHosts(line))
                hosts.Add(host);
        }
        return hosts;
    }
    // lyrebird 0.9.0 with TOR_PT_PROXY resolves STUN hosts cleanly through its SOCKS5
    // resolver; rewriting ice=stun:<host> to raw IP literals triggers NXDOMAIN in pion/stun.
    public static int ReadControlPort(string file)
    {
        ModuleIntegrity.CheckPath(file);
        var value=File.ReadAllText(file);if(value.Length>256)throw new IOException("Некорректный файл ControlPort.");
        var match=System.Text.RegularExpressions.Regex.Match(value,@"^PORT=127\.0\.0\.1:([0-9]{1,5})\s*$");
        if(!match.Success||!int.TryParse(match.Groups[1].Value,out int port)||port is <1 or >65535)throw new IOException("ControlPort Tor должен быть loopback.");
        return port;
    }
    public static int SocksPort(IEnumerable<string> response)
    {
        var value=response.SingleOrDefault(s=>s.StartsWith("net/listeners/socks=",StringComparison.Ordinal))??"";
        var match=System.Text.RegularExpressions.Regex.Match(value,@"^net/listeners/socks=""127\.0\.0\.1:([0-9]{1,5})""$");
        if(!match.Success||!int.TryParse(match.Groups[1].Value,out int port)||port is <1 or >65535)throw new IOException("Не подтверждён собственный loopback SOCKS Tor.");
        return port;
    }
    public static string Version(IEnumerable<string> response)
    {
        var value=response.SingleOrDefault(line=>line.StartsWith("version=",StringComparison.Ordinal))??"";
        var match=System.Text.RegularExpressions.Regex.Match(value,@"^version=([0-9]+(?:\.[0-9]+){3})(?: \(git-[0-9a-fA-F]+\))?$");
        if(!match.Success)throw new IOException("Tor не сообщил корректную версию через Control Protocol.");
        return match.Groups[1].Value;
    }
    public static int Bootstrap(IEnumerable<string> response)
    {
        var value=response.SingleOrDefault(s=>s.StartsWith("status/bootstrap-phase=",StringComparison.Ordinal))??"";
        var match=System.Text.RegularExpressions.Regex.Match(value,@"\bPROGRESS=([0-9]{1,3})\b");
        if(!match.Success||!int.TryParse(match.Groups[1].Value,out int progress)||progress is <0 or >100)throw new IOException("Tor не сообщил корректный bootstrap через Control Protocol.");
        return progress;
    }
}
