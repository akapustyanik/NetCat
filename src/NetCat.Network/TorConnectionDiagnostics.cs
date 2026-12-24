using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NetCat.Network;

internal static class TorConnectionDiagnostics
{
    // Return fixed categories only. Native messages can contain bridge addresses and credentials.
    public static string NativeWarning(string line)
    {
        if (ResourcePressure(line)) return "socket_resources";
        if (line.Contains("broker failure EOF", StringComparison.OrdinalIgnoreCase)) return "snowflake_broker_eof";
        if (line.Contains("Managed proxy", StringComparison.OrdinalIgnoreCase) &&
            line.Contains("Failed to connect", StringComparison.OrdinalIgnoreCase) &&
            line.Contains("using front", StringComparison.OrdinalIgnoreCase) && line.Contains("EOF", StringComparison.Ordinal)) return "meek_front_eof";
        if (line.Contains("Path for ", StringComparison.Ordinal) && line.Contains("is relative", StringComparison.Ordinal)) return "configuration_path";
        if (line.Contains("clock", StringComparison.OrdinalIgnoreCase)) return "clock";
        if (line.Contains("illegal parameter", StringComparison.OrdinalIgnoreCase)) return "tls_illegal_parameter";
        if (line.Contains("TLS", StringComparison.OrdinalIgnoreCase)) return "tls";
        if (line.Contains("Proxy Client", StringComparison.OrdinalIgnoreCase)) return "proxy_or_bridge";
        if (line.Contains("transport", StringComparison.OrdinalIgnoreCase)) return "pluggable_transport";
        if (line.Contains("bootstrapp", StringComparison.OrdinalIgnoreCase)) return "bootstrap";
        if (line.Contains("circuit", StringComparison.OrdinalIgnoreCase)) return "circuit";
        return "native_warning";
    }

    public static string ControlEvent(string line)
    {
        var reason=Regex.Match(line,@"\bREASON=([A-Z_]{1,40})\b");
        if(!reason.Success||!line.Contains(" FAILED",StringComparison.Ordinal))return "";
        string scope=line.StartsWith("650 CIRC ",StringComparison.Ordinal)?"Цепь Tor":
            line.StartsWith("650 ORCONN ",StringComparison.Ordinal)?"Канал Tor к узлу":
            line.StartsWith("650 STREAM ",StringComparison.Ordinal)?"Поток Tor":"Событие Tor";
        return scope+": "+reason.Groups[1].Value+(reason.Groups[1].Value=="CHANNEL_CLOSED"?" (закрыт канал к узлу; это не означает закрытие ControlPort или падение процесса)":"");
    }

    public static bool ResourcePressure(string text)=>NetCat.Core.SocketPressureClassifier.IsPressure(text);
    public static bool IsPublicTorExitIp(IPAddress ip) => TorExitProbe.IsPublicTorExitIp(ip);

    public static string Country(IEnumerable<string> response,IPAddress ip)
    {
        var prefix="ip-to-country/"+ip+"=";
        var value=response.FirstOrDefault(s=>s.StartsWith(prefix,StringComparison.Ordinal))?[prefix.Length..]??"";
        return Regex.IsMatch(value,"^[a-zA-Z]{2}$")&&value!="??"?value.ToUpperInvariant():"";
    }

    public static (string StreamCircuit, string BuiltCircuits) ActiveExitCircuits(IEnumerable<string> response)
    {
        var lines = response as string[] ?? response.ToArray();
        var builtGeneral = new Dictionary<string, string>(StringComparer.Ordinal);
        bool inCircuits = false, inStreams = false;
        var streamCandidates = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line == "circuit-status=") { inCircuits = true; inStreams = false; continue; }
            if (line == "stream-status=") { inStreams = true; inCircuits = false; continue; }
            if (line.StartsWith("circuit-status=", StringComparison.Ordinal)) { inCircuits = true; inStreams = false; line = line["circuit-status=".Length..].Trim(); if (line.Length == 0) continue; }
            else if (line.StartsWith("stream-status=", StringComparison.Ordinal)) { inStreams = true; inCircuits = false; line = line["stream-status=".Length..].Trim(); if (line.Length == 0) continue; }
            else if (line is "." or "OK") { inCircuits = inStreams = false; continue; }
            else if (Regex.IsMatch(line, @"^[a-z][a-z0-9/-]*=")) { inCircuits = inStreams = false; continue; }

            if (inCircuits)
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 4 || parts[1] != "BUILT") continue;
                bool isGeneral = parts.Any(p => p == "PURPOSE=GENERAL");
                bool isInternal = parts.Any(p => p.StartsWith("BUILD_FLAGS=", StringComparison.Ordinal) && p.Contains("IS_INTERNAL", StringComparison.Ordinal));
                if (!isGeneral || isInternal) continue;
                var hops = parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (hops.Length < 3) continue;
                var exitHop = hops[^1];
                int tilde = exitHop.IndexOf('~');
                if (tilde > 0) exitHop = exitHop[..tilde];
                builtGeneral[parts[0]] = parts[0] + ":" + exitHop;
            }
            else if (inStreams)
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3 && parts[1] is "SUCCEEDED" or "SENTCONNECT" && builtGeneral.TryGetValue(parts[2], out var signature))
                    streamCandidates.Add(signature);
            }
        }
        var streamSig = streamCandidates.Count > 0 ? streamCandidates[^1] : "";
        var builtSig = builtGeneral.Count == 0
            ? ""
            : string.Join("|", builtGeneral.OrderBy(k => long.TryParse(k.Key, out var n) ? n : 0).ThenBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Value));
        return (streamSig, builtSig);
    }
}

internal sealed record TorExitObservation(string Address,bool TorProjectConfirmed,DateTimeOffset VerifiedUtc);
internal static class TorExitProbe
{
    public static async Task<TorExitObservation> QueryAsync(int port,int pid,CancellationToken ct)
    {
        if(LocalListener.Owner(new IPEndPoint(IPAddress.Loopback,port))!=pid)throw new IOException("Не подтверждён владелец SOCKS Tor.");
        // Explicit proxy with no direct fallback. Every request uses fresh TCP.
        using var handler=new SocketsHttpHandler{UseProxy=true,Proxy=new WebProxy("socks5://127.0.0.1:"+port),AllowAutoRedirect=false,PooledConnectionLifetime=TimeSpan.Zero,MaxResponseHeadersLength=16};
        using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(15)};
        try
        {
            var body=await ReadAsync(http,"https://check.torproject.org/api/ip",ct).ConfigureAwait(false);
            return ParseProject(body);
        }
        catch(Exception error)when(!ct.IsCancellationRequested&&error is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            // The Tor Project endpoint is not universally reachable. This is
            // only the last IP observed through the owned Tor SOCKS, never an
            // independent Tor Project attestation.
            var body=await ReadAsync(http,"https://1.1.1.1/cdn-cgi/trace",ct).ConfigureAwait(false);
            var value=body.Split('\n').SingleOrDefault(s=>s.StartsWith("ip=",StringComparison.Ordinal))?[3..].Trim()??"";
            return new(ValidIp(value).ToString(),false,DateTimeOffset.UtcNow);
        }
    }
    internal static TorExitObservation ParseProject(string body)
    {
        using var json=JsonDocument.Parse(body,new JsonDocumentOptions{MaxDepth=4});
        if(!json.RootElement.TryGetProperty("IsTor",out var tor)||tor.ValueKind!=JsonValueKind.True)
            throw new TorExitRejectedException("Tor Project не подтвердил выход из сети Tor.");
        return new(ValidIp(json.RootElement.GetProperty("IP").GetString()??"").ToString(),true,DateTimeOffset.UtcNow);
    }
    internal static bool IsPublicTorExitIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] == 0) return false; // 0.0.0.0/8
            if (b[0] == 10) return false; // 10.0.0.0/8
            if (b[0] == 100 && (b[1] & 0xC0) == 64) return false; // 100.64.0.0/10 (CGNAT)
            if (b[0] == 127) return false; // 127.0.0.0/8
            if (b[0] == 169 && b[1] == 254) return false; // 169.254.0.0/16
            if (b[0] == 172 && b[1] is >= 16 and <= 31) return false; // 172.16.0.0/12
            if (b[0] == 192 && b[1] == 0 && b[2] == 0) return false; // 192.0.0.0/24 (IETF Protocol Assignments)
            if (b[0] == 192 && b[1] == 0 && b[2] == 2) return false; // 192.0.2.0/24 (TEST-NET-1)
            if (b[0] == 192 && b[1] == 88 && b[2] == 99) return false; // 192.88.99.0/24 (6to4 Relay)
            if (b[0] == 192 && b[1] == 168) return false; // 192.168.0.0/16
            if (b[0] == 198 && (b[1] & 0xFE) == 18) return false; // 198.18.0.0/15 (Benchmarking)
            if (b[0] == 198 && b[1] == 51 && b[2] == 100) return false; // 198.51.100.0/24 (TEST-NET-2)
            if (b[0] == 203 && b[1] == 0 && b[2] == 113) return false; // 203.0.113.0/24 (TEST-NET-3)
            if (b[0] >= 224) return false; // Multicast (224.0.0.0/4) and Reserved (240.0.0.0/4)
            return true;
        }
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal) return false;
            var b = ip.GetAddressBytes();
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8) return false; // 2001:db8::/32 (Doc)
            if (b[0] == 0x01 && b[1] == 0x00 && b[2] == 0 && b[3] == 0 && b[4] == 0 && b[5] == 0 && b[6] == 0 && b[7] == 0) return false; // 100::/64 (Discard)
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] <= 0x07) return false; // 2001:2::/48 (BMWG)
            return true;
        }
        return false;
    }
    private static IPAddress ValidIp(string value)
    {
        if(!IPAddress.TryParse(value,out var ip)||!IsPublicTorExitIp(ip))
            throw new InvalidDataException("Сервис не вернул публичный маршрутизируемый Tor Exit IP.");
        return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
    }
    private static async Task<string> ReadAsync(HttpClient http,string url,CancellationToken ct)
    {
        using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);response.EnsureSuccessStatusCode();
        await using var stream=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);using var output=new MemoryStream();var bytes=new byte[2048];int read;
        while((read=await stream.ReadAsync(bytes,ct).ConfigureAwait(false))>0){if(output.Length+read>8192)throw new InvalidDataException("Слишком большой ответ проверки Tor IP.");output.Write(bytes,0,read);}
        return System.Text.Encoding.UTF8.GetString(output.ToArray());
    }
}

internal sealed class TorBootstrapUnavailableException(string message):IOException(message);
internal sealed class TorExitRejectedException(string message):InvalidOperationException(message);
