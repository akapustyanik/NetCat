using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace NetCat.Network;

// Stable authenticated front for the owned Tor generation. A dead/replaced Tor
// cannot redirect native clients to an unrelated process reusing its old port.
internal sealed class ManagedTorGateway:IDisposable
{
    private readonly Func<TorSnapshot> snapshot;
    private readonly TcpListener listener;
    private readonly Func<TcpListener, CancellationToken, ValueTask<TcpClient>>? acceptTcp;
    private readonly CancellationTokenSource lifetime=new();
    private readonly LocalSocksAdmission admission=new();
    private readonly ConcurrentDictionary<long,TcpClient> clients=new();
    private long sequence;
    public string Username {get;}="netcat-builtin-tor";
    public string Password {get;}=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public int Port=>((IPEndPoint)listener.LocalEndpoint).Port;
    // NET-3c: supervisory output — accept-loop restarts and serve faults with
    // their reasons. Wired by TorService into the shared diagnostic log; null
    // keeps the gateway quiet (pattern CorporateDnsGuard.Log, NET-2a).
    public Action<string>? Log { get; set; }

    public ManagedTorGateway(Func<TorSnapshot> snapshot, Func<TcpListener, CancellationToken, ValueTask<TcpClient>>? acceptTcp = null)
    {
        this.snapshot=snapshot;this.acceptTcp=acceptTcp;listener=PortStartup.BindTcp();
        // NET-3c/NET-5d: the accept loop is supervised — a crash is logged with
        // its reason and restarted instead of leaving the bound port deaf.
        _ = LoopSupervisor.SuperviseAsync("tor-accept", lifetime.Token, line => Log?.Invoke(line), Accept);
    }
    private async Task Accept()
    {
        try{while(!lifetime.IsCancellationRequested){var c=await TcpListenerRecovery.AcceptAsync(listener,lifetime.Token,acceptTcp);var lease=admission.TryAccept();if(lease==null){c.Dispose();continue;}LoopSupervisor.Observe(Serve(c,lease),Log);}}
        catch(Exception e)when(e is SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // NET-3c/NET-5d: this family ends the loop on shutdown; anything
            // else is rethrown so the supervisor logs the reason and restarts
            // the loop instead of leaving the bound port deaf forever.
            if(!lifetime.IsCancellationRequested)throw;
        }
    }
    private static async Task<byte[]> Read(Stream stream,int count,CancellationToken ct){var b=new byte[count];await stream.ReadExactlyAsync(b,ct);return b;}
    private static async Task<byte[]> Address(Stream stream,byte type,CancellationToken ct)
    {
        var prefix=new List<byte>{type};int length=type switch{1=>4,4=>16,3=>(await Read(stream,1,ct))[0],_=>throw new IOException("SOCKS address")};
        if(length==0)throw new IOException("Empty SOCKS address");if(type==3)prefix.Add((byte)length);
        prefix.AddRange(await Read(stream,length+2,ct));return prefix.ToArray();
    }
    private async Task Serve(TcpClient client,LocalSocksAdmission.Lease lease)
    {
        long id=Interlocked.Increment(ref sequence);clients[id]=client;
        using(client)using(lease)using(var stop=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
        try
        {
            stop.CancelAfter(TimeSpan.FromSeconds(30));var ct=stop.Token;var local=client.GetStream();
            var hello=await Read(local,2,ct);if(hello[0]!=5||!(await Read(local,hello[1],ct)).Contains((byte)2))throw new IOException("SOCKS auth required");
            await local.WriteAsync(new byte[]{5,2},ct);
            var auth=await Read(local,2,ct);if(auth[0]!=1)throw new IOException("SOCKS auth version");
            var user=await Read(local,auth[1],ct);var password=await Read(local,(await Read(local,1,ct))[0],ct);
            if(!CryptographicOperations.FixedTimeEquals(user,Encoding.ASCII.GetBytes(Username))||!CryptographicOperations.FixedTimeEquals(password,Encoding.ASCII.GetBytes(Password)))throw new IOException("SOCKS authentication failed");
            await local.WriteAsync(new byte[]{1,0},ct);
            var request=await Read(local,4,ct);var target=await Address(local,request[3],ct);
            if(request[0]!=5||request[1]!=1||request[2]!=0||!lease.Promote(false))throw new IOException("Only bounded TCP CONNECT is supported");
            var current=snapshot();
            int owner = 0;
            for (int i = 0; i < 5 && owner == 0; i++)
            {
                owner = LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, current.SocksPort));
                if (owner == 0 && i < 4) await Task.Delay(25, ct);
            }
            if(!current.IsReady||owner!=current.ProcessId)throw new IOException("Owned Tor unavailable");
            using(var tor=await PortStartup.ConnectLoopbackAsync(new IPEndPoint(IPAddress.Loopback,current.SocksPort),ct).ConfigureAwait(false))
            {
                var after=snapshot();
            int afterOwner = 0;
            for (int i = 0; i < 5 && afterOwner == 0; i++)
            {
                afterOwner = LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, current.SocksPort));
                if (afterOwner == 0 && i < 4) await Task.Delay(25, ct);
            }
            if(!after.IsReady||after.Generation!=current.Generation||after.ProcessId!=current.ProcessId||
                afterOwner!=current.ProcessId)throw new IOException("Tor generation changed");
            var remote=tor.GetStream();await remote.WriteAsync(new byte[]{5,1,0},ct);
            var accepted=await Read(remote,2,ct);if(accepted[0]!=5||accepted[1]!=0)throw new IOException("Owned Tor SOCKS authentication unavailable");
            await remote.WriteAsync(new byte[]{5,1,0}.Concat(target).ToArray(),ct);
            var reply=await Read(remote,4,ct);if(reply[0]!=5||reply[1]!=0||reply[2]!=0)throw new IOException("Tor did not connect the VPN endpoint");
            var bound=await Address(remote,reply[3],ct);
            await local.WriteAsync(reply.Take(3).Concat(bound).ToArray(),ct);
            stop.CancelAfter(Timeout.InfiniteTimeSpan);await TcpRelay.CopyAsync(client,tor,ct);
            }
        }
        catch(Exception e)when(e is IOException or SocketException or OperationCanceledException or ObjectDisposedException){}
        finally{clients.TryRemove(id,out _);}
    }
    public void Invalidate(){foreach(var client in clients.Values)client.Dispose();}
    public void Dispose(){lifetime.Cancel();listener.Stop();Invalidate();}
}
