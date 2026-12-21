using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace NetCat.Core;

public enum FrontProxyMode { Direct, Socks5, HttpConnect, BuiltInTor }

// A local preference, separate from the subscribed VPN outbound. Credentials
// use the existing DPAPI settings container and protected runtime config files.
public sealed class FrontProxySettings
{
    public FrontProxyMode Mode { get; set; }
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 9050;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string ProcessPath { get; set; } = "";
    [JsonIgnore] public string RuntimeProcessPath { get; set; } = "";
    [JsonIgnore] public string RuntimeServerAddress { get; set; } = "";
    [JsonIgnore] public int RuntimePort {get;set;}
    [JsonIgnore] public string RuntimeUsername {get;set;}="";
    [JsonIgnore] public string RuntimePassword {get;set;}="";
    [JsonIgnore] public bool IsBuiltInTor=>Mode==FrontProxyMode.BuiltInTor;
    [JsonIgnore] public bool IsSocks=>Mode is FrontProxyMode.Socks5 or FrontProxyMode.BuiltInTor;
    [JsonIgnore] public int DialPort=>IsBuiltInTor?RuntimePort:Port;
    [JsonIgnore] public string DialUsername=>IsBuiltInTor?RuntimeUsername:Username;
    [JsonIgnore] public string DialPassword=>IsBuiltInTor?RuntimePassword:Password;
    [JsonIgnore] public bool Enabled => Mode != FrontProxyMode.Direct;
    [JsonIgnore] public string EffectiveProcessPath => IsBuiltInTor?RuntimeProcessPath:!string.IsNullOrEmpty(ProcessPath) ? ProcessPath : RuntimeProcessPath ?? "";
    [JsonIgnore] public string ServerHost => IsBuiltInTor?"127.0.0.1":(Host ?? "").Trim().Equals("localhost", StringComparison.OrdinalIgnoreCase) ? "127.0.0.1" : (Host ?? "").Trim().Trim('[', ']');
    [JsonIgnore] public string DialHost => !string.IsNullOrEmpty(RuntimeServerAddress) ? RuntimeServerAddress : ServerHost;
    [JsonIgnore] public bool IsLoopback => IPAddress.TryParse(ServerHost, out var address) && IPAddress.IsLoopback(address);

    public static bool Same(FrontProxySettings? a, FrontProxySettings? b)
    {
        a ??= new(); b ??= new();
        return a.Mode == b.Mode && (!a.Enabled || a.IsBuiltInTor ||
            a.ServerHost.Equals(b.ServerHost, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port &&
            a.Username == b.Username && a.Password == b.Password && string.Equals(a.ProcessPath,b.ProcessPath,StringComparison.OrdinalIgnoreCase));
    }

    public static void Validate(Profile profile, int localSocksPort = 0)
    {
        var proxy = profile.FrontProxy ?? throw new FormatException("Отсутствуют настройки промежуточного прокси.");
        if (!Enum.IsDefined(proxy.Mode)) throw new FormatException("Неизвестный режим промежуточного прокси.");
        if (!proxy.Enabled) return;
        if (proxy.Username == null || proxy.Password == null || proxy.ProcessPath == null)
            throw new FormatException("Некорректные поля промежуточного прокси.");
        if (profile.IsOpenVpn || profile.Protocol is not ("vless" or "vmess" or "trojan"))
            throw new FormatException("Промежуточный SOCKS5/HTTP CONNECT поддерживает TCP-транспорт VLESS, VMess и Trojan. TUIC/Hysteria2 требуют UDP и не направляются через TCP-прокси.");
        if (!proxy.IsBuiltInTor && (string.IsNullOrWhiteSpace(proxy.Host) || proxy.Host.Length > 255 || Uri.CheckHostName(proxy.ServerHost) == UriHostNameType.Unknown))
            throw new FormatException("Укажите имя или IP промежуточного прокси отдельно от порта, без URL.");
        if (!proxy.IsBuiltInTor && proxy.Port is < 1 or > 65535) throw new FormatException("Порт промежуточного прокси должен быть от 1 до 65535.");
        if (!proxy.IsBuiltInTor && proxy.IsLoopback && proxy.Port == localSocksPort)
            throw new FormatException("Промежуточный прокси не должен указывать на SOCKS-вход самого NetCat.");
        if (!proxy.IsBuiltInTor && (proxy.Username.Any(char.IsControl) || proxy.Password.Any(char.IsControl) ||
            Encoding.UTF8.GetByteCount(proxy.Username) > 255 || Encoding.UTF8.GetByteCount(proxy.Password) > 255 ||
            proxy.Mode == FrontProxyMode.HttpConnect && proxy.Username.Contains(':')))
            throw new FormatException("Недопустимые учётные данные промежуточного прокси (управляющие символы или длина более 255 байт).");
        if (!proxy.IsBuiltInTor && proxy.Password.Length > 0 && proxy.Username.Length == 0)
            throw new FormatException("Для пароля промежуточного прокси требуется имя пользователя.");
        if (!proxy.IsBuiltInTor && proxy.ProcessPath.Length > 0 && (!Path.IsPathFullyQualified(proxy.ProcessPath) || !proxy.ProcessPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            throw new FormatException("Для программы внешнего прокси нужен полный путь к EXE.");
        if (!proxy.IsBuiltInTor && !proxy.IsLoopback && proxy.ProcessPath.Length > 0)
            throw new FormatException("Исключение программы требуется только для локального промежуточного прокси.");
        var outbound = JsonNode.Parse(profile.OutboundJson);
        var transport = outbound?["transport"]?["type"]?.ToString() ?? outbound?["streamSettings"]?["network"]?.ToString() ?? "tcp";
        if (transport is "quic" or "kcp" or "mkcp")
            throw new FormatException("Выбранный транспорт требует UDP; TCP-прокси для него не применяется.");
    }
}
