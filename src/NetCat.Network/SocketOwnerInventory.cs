using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NetCat.Network;

public sealed record OwnedProcessMeasurement(int Pid,DateTimeOffset CreatedUtc,string Name,int Handles,long PrivateBytes,long WorkingBytes);
public sealed record SocketOwnerCount(int Pid,string Name,int Tcp,int Udp);
public sealed record SocketResourceSnapshot(DateTimeOffset Time,int Tcp,int Udp,int OwnedTcp,int OwnedUdp,
    IReadOnlyDictionary<string,int> TcpStates,IReadOnlyList<string> OwnedPorts,IReadOnlyList<OwnedProcessMeasurement> OwnedProcesses,IReadOnlyList<SocketOwnerCount> TopUdpOwners,
    int OwnedListeningTcp=0,int OwnedActiveTcp=0,int OwnedTimeWaitTcp=0);

public static class SocketOwnerInventory
{
    private sealed record Row(int Pid,string Protocol,int Port,string State);
    public static SocketResourceSnapshot Capture(IEnumerable<int> ownedPids, IReadOnlyDictionary<int, DateTimeOffset>? expectedStartTimes = null)
    {
        var rawOwners = ownedPids.Append(Environment.ProcessId).ToHashSet();
        var owners = new HashSet<int>();
        var processes = new List<OwnedProcessMeasurement>();
        foreach (int pid in rawOwners)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                var start = p.StartTime.ToUniversalTime();
                if (expectedStartTimes != null && pid != Environment.ProcessId)
                {
                    if (!expectedStartTimes.TryGetValue(pid, out var expected) || Math.Abs((start - expected).TotalSeconds) > 2)
                    {
                        continue; // Unverified creation time or PID reused by an unrelated process
                    }
                }
                owners.Add(pid);
                processes.Add(new(pid, start, p.ProcessName, p.HandleCount, p.PrivateMemorySize64, p.WorkingSet64));
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { }
        }

        var rows = new List<Row>();
        foreach (bool udp in new[] { false, true }) foreach (bool ipv6 in new[] { false, true }) rows.AddRange(Read(udp, ipv6));
        var mine = rows.Where(r => owners.Contains(r.Pid)).ToArray();

        var top = rows.GroupBy(r => r.Pid).OrderByDescending(g => g.Count(r => r.Protocol.StartsWith("UDP", StringComparison.Ordinal))).Take(10)
            .Select(g => new SocketOwnerCount(g.Key, Name(g.Key), g.Count(r => r.Protocol.StartsWith("TCP", StringComparison.Ordinal)), g.Count(r => r.Protocol.StartsWith("UDP", StringComparison.Ordinal)))).ToArray();

        int ownedListening = mine.Count(r => r.Protocol.StartsWith("TCP", StringComparison.Ordinal) && r.State is "Listen" or "Listening");
        int ownedTimeWait = mine.Count(r => r.Protocol.StartsWith("TCP", StringComparison.Ordinal) && r.State == "TimeWait");
        int ownedActive = mine.Count(r => r.Protocol.StartsWith("TCP", StringComparison.Ordinal) && r.State != "TimeWait" && r.State is not ("Listen" or "Listening"));

        return new(DateTimeOffset.UtcNow, rows.Count(r => r.Protocol.StartsWith("TCP", StringComparison.Ordinal)), rows.Count(r => r.Protocol.StartsWith("UDP", StringComparison.Ordinal)),
            mine.Count(r => r.Protocol.StartsWith("TCP", StringComparison.Ordinal)), mine.Count(r => r.Protocol.StartsWith("UDP", StringComparison.Ordinal)),
            rows.Where(r => r.Protocol.StartsWith("TCP", StringComparison.Ordinal)).GroupBy(r => r.State).ToDictionary(g => g.Key, g => g.Count()),
            mine.Select(r => r.Protocol + ":" + r.Port).Distinct().Order().ToArray(), processes, top,
            ownedListening, ownedActive, ownedTimeWait);
    }
    private static string Name(int pid){try{using var p=Process.GetProcessById(pid);return p.ProcessName;}catch{return "unavailable";}}
    private static Row[] Read(bool udp,bool ipv6)
    {
        int bytes=0;
        uint Query(nint p,ref int count)=>udp?GetExtendedUdpTable(p,ref count,false,ipv6?23:2,1,0):GetExtendedTcpTable(p,ref count,false,ipv6?23:2,5,0);
        uint code=Query(0,ref bytes);if(code is not (0 or 122))throw new Win32Exception((int)code);
        for(int attempt=0;attempt<5;attempt++)
        {
            if(bytes<4||bytes>64*1024*1024)throw new IOException("Invalid socket ownership table size.");
            int allocated=bytes,width=udp?(ipv6?28:12):(ipv6?56:24);var data=Marshal.AllocHGlobal(allocated);
            try
            {
                code=Query(data,ref bytes);if(code==122)continue;if(code!=0)throw new Win32Exception((int)code);
                int count=Marshal.ReadInt32(data);if(count<0||count>(allocated-4)/width)throw new IOException("Invalid socket ownership table count.");
                var rows=new Row[count];
                for(int i=0;i<count;i++)
                {
                    var row=data+4+i*width;int port=udp?(ipv6?20:4):(ipv6?20:8),pid=udp?(ipv6?24:8):(ipv6?52:20);
                    string state=udp?"":((System.Net.NetworkInformation.TcpState)Marshal.ReadInt32(row,ipv6?48:0)).ToString();
                    rows[i]=new(Marshal.ReadInt32(row,pid),(udp?"UDP":"TCP")+(ipv6?"6":"4"),Marshal.ReadByte(row,port)*256+Marshal.ReadByte(row,port+1),state);
                }
                return rows;
            }
            finally{Marshal.FreeHGlobal(data);}
        }
        throw new IOException("Socket ownership changed repeatedly during capture.");
    }
    [DllImport("iphlpapi.dll")]private static extern uint GetExtendedTcpTable(nint table,ref int bytes,bool order,int family,int cls,uint reserved);
    [DllImport("iphlpapi.dll")]private static extern uint GetExtendedUdpTable(nint table,ref int bytes,bool order,int family,int cls,uint reserved);
}
