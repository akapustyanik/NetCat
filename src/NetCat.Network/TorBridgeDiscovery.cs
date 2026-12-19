using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using NetCat.Core;

namespace NetCat.Network;

public sealed class TorBridgeDiscoveryException(string stage,string message,Exception? inner=null):IOException(message,inner)
{public string Stage {get;}=stage;}

// Fixed official HTTPS API, with DNS and TCP explicitly bound to the captured
// physical NIC. Bootstrap never depends on the VPN that Tor must establish.
public static class TorBridgeDiscovery
{
    private const string Host="bridges.torproject.org";
    public static async Task<string[]> FetchAsync(NetworkSnapshot physical,CancellationToken ct)
    {
        if(physical.Index<=0||!IPAddress.TryParse(physical.Address,out var source)||source.AddressFamily!=AddressFamily.InterNetwork||
           !IPAddress.TryParse(physical.Dns,out var dns)||dns.AddressFamily!=AddressFamily.InterNetwork)
            throw new IOException("Для запроса мостов не подтверждены физический интерфейс и его DNS.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var link=new OpenVpnLink(physical.Name,physical.Index,physical.Address,"0.0.0.0",physical.Dns);
        using var handler=new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,ConnectTimeout=TimeSpan.FromSeconds(4),ConnectCallback=async(context,token)=>
        {
            if(!context.DnsEndPoint.Host.Equals(Host,StringComparison.OrdinalIgnoreCase)||context.DnsEndPoint.Port!=443)
                throw new IOException("Неожиданный адрес службы мостов.");
            IReadOnlyList<OpenVpnResolvedAddress> addresses;
            try { addresses=await OpenVpnDestinationDns.ResolveAsync(Host,link,()=>true,token).ConfigureAwait(false); }
            catch(Exception error)when(error is IOException or SocketException or OperationCanceledException)
            {throw new TorBridgeDiscoveryException("DNS","Moat: физический DNS не разрешил официальный адрес.",error);}
            foreach(var entry in addresses)
            {
                var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
                try
                {
                    OpenVpnDestinationDns.Bind(socket,link);
                    await socket.ConnectAsync(entry.Address,443,token).ConfigureAwait(false);
                    return new NetworkStream(socket,true);
                }
                catch(SocketException error)when(error.SocketErrorCode is SocketError.NoBufferSpaceAvailable or SocketError.TooManyOpenSockets)
                {socket.Dispose();throw new SocketResourceExhaustedException(error,"Moat TCP",1);}
                catch(SocketException){socket.Dispose();}
                catch{socket.Dispose();throw;}
            }
            throw new TorBridgeDiscoveryException("TCP","Moat: TCP443 через физический интерфейс недоступен.");
        }};
        using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(6)};
        foreach(var endpoint in new[]{"settings","defaults"})
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,$"https://{Host}/moat/circumvention/{endpoint}")
                {Content=JsonContent.Create(new{transports=new[]{"obfs4"}})};
            HttpResponseMessage received;
            try { received=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false); }
            catch(HttpRequestException error)
            {
                var inner=error.InnerException;while(inner!=null){if(inner is TorBridgeDiscoveryException typed)throw typed;if(inner is SocketResourceExhaustedException pressure)throw pressure;inner=inner.InnerException;}
                throw new TorBridgeDiscoveryException(error.HttpRequestError==HttpRequestError.SecureConnectionError?"TLS":"TCP/TLS","Moat: HTTPS не установлен ("+error.HttpRequestError+").",error);
            }
            catch(OperationCanceledException error)when(!ct.IsCancellationRequested)
            {throw new TorBridgeDiscoveryException("Deadline","Moat: достигнут общий лимит DNS/TCP/TLS/HTTP12с.",error);}
            using var response=received;
            if(!response.IsSuccessStatusCode)throw new TorBridgeDiscoveryException("HTTP","Moat: ответ HTTP"+(int)response.StatusCode+".");
            await using var input=await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var output=new MemoryStream();var buffer=new byte[4096];int read;
            while((read=await input.ReadAsync(buffer,timeout.Token).ConfigureAwait(false))>0)
            {if(output.Length+read>32768)throw new InvalidDataException("Слишком большой ответ службы мостов.");output.Write(buffer,0,read);}
            var bridges=Parse(output.ToArray());if(bridges.Length>0)return bridges;
        }
        throw new IOException("Официальная служба не предоставила TCP-мосты obfs4.");
    }

    public static async Task<string[]> FetchThroughSocksAsync(int socksPort,int expectedPid,CancellationToken ct)
    {
        if(LocalListener.Owner(new IPEndPoint(IPAddress.Loopback,socksPort))!=expectedPid)
            throw new IOException("Не подтверждён владелец SOCKS Tor для запроса мостов.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var handler=new SocketsHttpHandler{UseProxy=true,Proxy=new WebProxy("socks5://127.0.0.1:"+socksPort),AllowAutoRedirect=false};
        using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(10)};
        foreach(var endpoint in new[]{"settings","defaults"})
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,$"https://{Host}/moat/circumvention/{endpoint}")
                {Content=JsonContent.Create(new{transports=new[]{"obfs4"}})};
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false);
            if(!response.IsSuccessStatusCode)throw new TorBridgeDiscoveryException("HTTP","Moat: ответ HTTP"+(int)response.StatusCode+".");
            await using var input=await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var output=new MemoryStream();var buffer=new byte[4096];int read;
            while((read=await input.ReadAsync(buffer,timeout.Token).ConfigureAwait(false))>0)
            {if(output.Length+read>32768)throw new InvalidDataException("Слишком большой ответ службы мостов.");output.Write(buffer,0,read);}
            var bridges=Parse(output.ToArray());if(bridges.Length>0)return bridges;
        }
        return [];
    }
    internal static string[] Parse(byte[] bytes)
    {
        if(bytes.Length>32768)throw new InvalidDataException("Слишком большой ответ службы мостов.");
        using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=12});
        if(!document.RootElement.TryGetProperty("settings",out var settings)||settings.ValueKind==JsonValueKind.Null)return [];
        if(settings.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("Некорректный список настроек мостов.");
        var lines=new List<string>();
        foreach(var setting in settings.EnumerateArray())
        {
            if(!setting.TryGetProperty("bridges",out var bridges)||!bridges.TryGetProperty("type",out var type)||type.GetString()!="obfs4")continue;
            if(!bridges.TryGetProperty("bridge_strings",out var values)||values.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("Нет списка obfs4-мостов.");
            foreach(var line in values.EnumerateArray())
            {
                var value=line.GetString()??throw new InvalidDataException("Пустая строка моста.");
                if(!value.StartsWith("obfs4 ",StringComparison.Ordinal)||value.Contains('\n')||value.Contains('\r'))throw new InvalidDataException("Неожиданный транспорт или команда torrc в ответе.");
                lines.Add(value);if(lines.Count>64)throw new InvalidDataException("Слишком много мостов.");
            }
        }
        return TorOptions.BridgeLines(new(){BridgeMode=TorBridgeMode.Custom,Bridges=string.Join("\n",lines.Distinct(StringComparer.Ordinal))});
    }
}
