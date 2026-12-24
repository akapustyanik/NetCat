using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NetCat.Network;

// One bounded request reader also drains asynchronous control events. SAFECOOKIE
// authenticates both peers; the raw cookie never appears on the TCP stream/log.
public sealed class TorControlClient : IDisposable
{
    private readonly TcpClient client;
    private readonly NetworkStream stream;
    private readonly SemaphoreSlim requests=new(1);
    private readonly byte[] readBuffer=new byte[8192];
    private int readOffset,readCount;
    public event Action<string>? StatusEvent;
    private TorControlClient(TcpClient client){this.client=client;stream=client.GetStream();}
    public static async Task<TorControlClient> ConnectAsync(int port,int ownedPid,string cookieFile,CancellationToken ct)
    {
        var endpoint=new IPEndPoint(IPAddress.Loopback,port);
        if(ownedPid<=0||LocalListener.Owner(endpoint)!=ownedPid)throw new IOException("ControlPort Tor не принадлежит ожидаемому процессу.");
        NetCat.Engine.ModuleIntegrity.CheckPath(cookieFile);
        var cookie=await File.ReadAllBytesAsync(cookieFile,ct);var nonce=RandomNumberGenerator.GetBytes(32);
        TorControlClient? control=null;
        TcpClient? tcp=null;
        try
        {
            if(cookie.Length!=32)throw new IOException("Некорректный cookie Tor.");
            tcp=await PortStartup.ConnectLoopbackAsync(endpoint,ct).ConfigureAwait(false);
            control=new(tcp);
            var challenge=await control.CommandAsync("AUTHCHALLENGE SAFECOOKIE "+Convert.ToHexString(nonce),ct);
            string Value(string key)=>Regex.Match(string.Join(" ",challenge),$@"\b{key}=([0-9A-Fa-f]{{64}})\b").Groups[1].Value;
            var serverNonce=Convert.FromHexString(Value("SERVERNONCE"));var serverHash=Convert.FromHexString(Value("SERVERHASH"));
            if(serverNonce.Length!=32||serverHash.Length!=32||!CryptographicOperations.FixedTimeEquals(serverHash,SafeCookieHash(true,cookie,nonce,serverNonce)))
                throw new IOException("SAFECOOKIE не подтвердил подлинность Tor ControlPort.");
            if(LocalListener.Owner(endpoint)!=ownedPid)throw new IOException("Владелец ControlPort Tor изменился.");
            await control.CommandAsync("AUTHENTICATE "+Convert.ToHexString(SafeCookieHash(false,cookie,nonce,serverNonce)),ct);
            return control;
        }
        catch{control?.Dispose();tcp?.Dispose();throw;}
        finally{CryptographicOperations.ZeroMemory(cookie);CryptographicOperations.ZeroMemory(nonce);}
    }
    internal static byte[] SafeCookieHash(bool server,byte[] cookie,byte[] clientNonce,byte[] serverNonce)
    {
        var key=Encoding.ASCII.GetBytes(server?"Tor safe cookie authentication server-to-controller hash":"Tor safe cookie authentication controller-to-server hash");
        return HMACSHA256.HashData(key,cookie.Concat(clientNonce).Concat(serverNonce).ToArray());
    }
    public async Task<string[]> CommandAsync(string command,CancellationToken ct)
    {
        if(command.Length>4096||command.Contains('\r')||command.Contains('\n'))throw new ArgumentException("Invalid control command");
        await requests.WaitAsync(ct);
        try
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(command+"\r\n"),ct);
            var response=new List<string>();int size=0;
            while(true)
            {
                var line=await Line(ct);if((size+=line.Length)>1024*1024)throw new IOException("Tor control response too large");
                if(line.StartsWith("650")){try{StatusEvent?.Invoke(line);}catch{}continue;}
                if(line.Length<4||!int.TryParse(line[..3],out int status))throw new IOException("Invalid Tor control response");
                if(status!=250)throw new IOException("Tor control command rejected ("+status+")");
                response.Add(line[4..]);
                if(line[3]=='+')
                {
                    while(true){var data=await Line(ct);if(data==".")break;if((size+=data.Length)>1024*1024)throw new IOException("Tor control data too large");response.Add(data.StartsWith("..")?data[1..]:data);}
                }
                else if(line[3]==' ')return response.ToArray();
                else if(line[3]!='-')throw new IOException("Invalid control continuation");
            }
        }
        catch{client.Dispose();throw;}
        finally{requests.Release();}
    }
    private async Task<string> Line(CancellationToken ct)
    {
        var bytes=new List<byte>(128);
        while(bytes.Count<16384)
        {
            if(readOffset==readCount){readCount=await stream.ReadAsync(readBuffer,ct).ConfigureAwait(false);readOffset=0;if(readCount==0)throw new EndOfStreamException("Tor control connection closed");}
            byte value=readBuffer[readOffset++];bytes.Add(value);
            if(value==10){if(bytes.Count<2||bytes[^2]!=13)throw new IOException("Invalid control framing");return Encoding.UTF8.GetString(bytes.ToArray(),0,bytes.Count-2);}
        }
        throw new IOException("Tor control line too large");
    }
    public void Dispose()=>client.Dispose();
}
