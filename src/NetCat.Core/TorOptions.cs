using System.Net;

namespace NetCat.Core;

public enum TorBridgeMode { None, BundledObfs4, Custom, Auto }
public sealed class TorOptions
{
    private static readonly HashSet<string> AllowedSnowflakeKeys = new(StringComparer.Ordinal)
        { "fingerprint", "url", "front", "fronts", "ice", "utls-imitate", "ampcache", "sqsqueue", "sqscreds" };
    private static readonly HashSet<string> AllowedMeekKeys = new(StringComparer.Ordinal)
        { "url", "front", "utls" };
    private static readonly HashSet<string> AllowedWebTunnelKeys = new(StringComparer.Ordinal)
        { "url", "ver" };

    public bool Enabled { get; set; }
    public bool AutoStart { get; set; } = true;
    public TorBridgeMode BridgeMode { get; set; } = TorBridgeMode.Auto;
    public string Bridges { get; set; } = "";

    public static string[] BridgeLines(TorOptions options)
    {
        if (!Enum.IsDefined(options.BridgeMode)) throw new FormatException("Неизвестный режим мостов Tor.");
        if (options.Bridges == null || options.Bridges.Length > 32768) throw new FormatException("Список мостов Tor слишком большой.");
        var lines = options.Bridges.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length > 64) throw new FormatException("Допускается не более 64 мостов Tor.");
        var normalized = new string[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].StartsWith("Bridge ", StringComparison.OrdinalIgnoreCase) ? lines[i][7..].TrimStart() : lines[i];
            ValidateBridgeLine(line);
            normalized[i] = line;
        }
        return normalized;
    }

    public static IReadOnlyList<string> ExtractPluggableTransportHosts(string line)
    {
        var stripped = line.StartsWith("Bridge ", StringComparison.OrdinalIgnoreCase) ? line[7..].TrimStart() : line;
        var tokens = stripped.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 3 || tokens[0] is not ("snowflake" or "meek_lite" or "webtunnel")) return [];
        var hosts = new List<string>();
        foreach (var token in tokens.Skip(2))
        {
            int eq = token.IndexOf('=');
            if (eq <= 0) continue;
            var key = token[..eq];
            var value = token[(eq + 1)..];
            if (key is "url" or "ampcache" && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && IsValidHostname(uri.DnsSafeHost))
                hosts.Add(uri.DnsSafeHost.ToLowerInvariant());
            else if (key == "front" && IsValidHostname(value))
                hosts.Add(value.TrimEnd('.').ToLowerInvariant());
            else if (key == "fronts")
            {
                foreach (var front in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    if (IsValidHostname(front)) hosts.Add(front.TrimEnd('.').ToLowerInvariant());
            }
            else if (key == "ice")
            {
                foreach (var item in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (TryParseStunEndpoint(item, out var host, out _) && !IPAddress.TryParse(host, out _))
                        hosts.Add(host.ToLowerInvariant());
                }
            }
        }
        return hosts;
    }

    private static void ValidateBridgeLine(string line)
    {
        if (line.Length == 0 || line.Length > 2048 || line.Any(c => c < 32 || c > 126) || line.Contains('"') || line.Contains('\\') || line.Contains('#'))
            throw new FormatException("Некорректная строка моста Tor.");
        var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var transport = tokens[0];
        if (transport is "webtunnel")
        {
            var endpoint=tokens.ElementAtOrDefault(1);
            if (endpoint is null || !IPEndPoint.TryParse(endpoint,out var webEndpoint)||webEndpoint.Port is <1 or >65535||
                IPAddress.IsLoopback(webEndpoint.Address)||webEndpoint.Address.Equals(IPAddress.Any)||webEndpoint.Address.Equals(IPAddress.IPv6Any))
                throw new FormatException("WebTunnel требует публичный адрес IP:порт.");
            if (tokens.Length < 4 || !IsHexFingerprint(tokens[2]))
                throw new FormatException("WebTunnel требует fingerprint и HTTPS URL.");
            ValidateSnowflakeOrMeekParameters(tokens.Skip(3), AllowedWebTunnelKeys, requireFrontOrAmp: false);
            return;
        }
        if (transport is "obfs4" or "snowflake" or "meek_lite")
        {
            ValidateEndpoint(tokens.ElementAtOrDefault(1));
            if (transport == "snowflake") ValidateSnowflakeOrMeekParameters(tokens.Skip(2), AllowedSnowflakeKeys, requireFrontOrAmp: true);
            else if (transport == "meek_lite") ValidateSnowflakeOrMeekParameters(tokens.Skip(2), AllowedMeekKeys, requireFrontOrAmp: true);
            return;
        }
        ValidateEndpoint(transport);
    }

    private static void ValidateEndpoint(string? endpoint)
    {
        if (endpoint == null || !IPEndPoint.TryParse(endpoint, out var address) || address.Port is < 1 or > 65535 ||
            IPAddress.IsLoopback(address.Address) || address.Address.Equals(IPAddress.Any) || address.Address.Equals(IPAddress.IPv6Any))
            throw new FormatException("Поддерживаются TCP-мосты с IP:порт, obfs4, snowflake, webtunnel и meek_lite.");
    }

    private static void ValidateSnowflakeOrMeekParameters(IEnumerable<string> parameters, HashSet<string> allowedKeys, bool requireFrontOrAmp)
    {
        bool hasUrl = false, hasFront = false, seenParams = false;
        foreach (var token in parameters)
        {
            int eq = token.IndexOf('=');
            if (eq < 0)
            {
                if (seenParams || !IsHexFingerprint(token))
                    throw new FormatException("Некорректные параметры моста Tor PT.");
                continue;
            }
            seenParams = true;
            var key = token[..eq];
            var value = token[(eq + 1)..];
            if (!allowedKeys.Contains(key) || string.IsNullOrWhiteSpace(value))
                throw new FormatException("Неподдерживаемый или пустой параметр моста Tor PT.");
            if (key == "fingerprint" && !IsHexFingerprint(value))
                throw new FormatException("Некорректный fingerprint моста Tor PT.");
            if (key is "url" or "ampcache")
            {
                if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !IsValidHostname(uri.DnsSafeHost))
                    throw new FormatException("URL моста Tor PT должен использовать корректный HTTPS-адрес.");
                if (key == "url") hasUrl = true;
                else hasFront = true;
            }
            if (key == "front")
            {
                if (!IsValidHostname(value)) throw new FormatException("Некорректный front-домен моста Tor PT.");
                hasFront = true;
            }
            if (key == "fronts")
            {
                var items = value.Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (items.Length == 0 || items.Any(f => !IsValidHostname(f)))
                    throw new FormatException("Некорректный список front-доменов Snowflake.");
                hasFront = true;
            }
            if (key == "ice")
            {
                var items = value.Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (items.Length == 0 || items.Any(i => !TryParseStunEndpoint(i, out _, out _)))
                    throw new FormatException("Некорректный ICE/STUN-адрес Snowflake.");
            }
        }
        if (!hasUrl || requireFrontOrAmp && !hasFront)
            throw new FormatException("Для мостов snowflake и meek_lite требуются параметры url=https://... и front/fronts.");
    }

    public static bool TryParseStunEndpoint(string entry, out string host, out int port)
    {
        host = ""; port = 0;
        if (!entry.StartsWith("stun:", StringComparison.OrdinalIgnoreCase)) return false;
        var rest = entry[5..];
        int colon = rest.LastIndexOf(':');
        if (colon <= 0 || colon == rest.Length - 1) return false;
        var rawHost = rest[..colon];
        if (!int.TryParse(rest[(colon + 1)..], out port) || port is < 1 or > 65535) return false;
        if (IPAddress.TryParse(rawHost, out var ip))
        {
            if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any))
                return false;
            host = ip.ToString();
            return true;
        }
        if (!IsValidHostname(rawHost)) return false;
        host = rawHost.TrimEnd('.');
        return true;
    }

    private static bool IsHexFingerprint(string value)
        => value.Length == 40 && value.All(Uri.IsHexDigit);

    private static bool IsValidHostname(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253) return false;
        var clean = host.TrimEnd('.');
        if (clean.Length == 0 || IPAddress.TryParse(clean, out _) || !clean.Contains('.')) return false;
        return Uri.CheckHostName(clean) == UriHostNameType.Dns;
    }
}
