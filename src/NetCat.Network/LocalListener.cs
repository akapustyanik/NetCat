using System.ComponentModel;
using System.Runtime.InteropServices;

namespace NetCat.Network;
public static class LocalListener
{
    // Validate the client side of the connected loopback pair, not a PID supplied
    // by the caller over SOCKS. The peer must be the exact owned native sidecar.
    public static int ConnectedOwner(int localPort, int remotePort)
        => LookupOwner(false, localPort, remotePort);
    public static int UdpOwner(int localPort)
    {
        // A dual-stack socket receiving an IPv4 datagram is owned by the IPv6
        // table. Prefer an exact IPv4 owner; never skip the ownership check.
        int owner=LookupOwner(true,localPort,0);return owner!=0?owner:LookupOwner(true,localPort,0,ipv6:true);
    }
    private static int LookupOwner(bool udp, int localPort, int remotePort,bool ipv6=false)
    {
        int size=0;
        uint Query(nint p,ref int bytes)=>udp?GetExtendedUdpTable(p,ref bytes,false,ipv6?23:2,1,0):GetExtendedTcpTable(p,ref bytes,false,2,5,0);
        var code=Query(0,ref size);if(code is not (0 or 122))throw new Win32Exception((int)code);
        for(int attempt=0;attempt<5;attempt++)
        {
            if(size<4 || size>64*1024*1024)throw new IOException("Invalid socket table.");
            int allocated=size;var memory=Marshal.AllocHGlobal(allocated);
            try
            {
                code=Query(memory,ref size);if(code==122)continue;if(code!=0)throw new Win32Exception((int)code);
                int width=udp?(ipv6?28:12):24,count=Marshal.ReadInt32(memory);
                if(count<0 || count>(allocated-4)/width)throw new IOException("Invalid socket table.");
                for(int i=0;i<count;i++)
                {
                    var row=IntPtr.Add(memory,4+i*width);int portOffset=udp?(ipv6?20:4):8;
                    if(Marshal.ReadByte(row,portOffset)*256+Marshal.ReadByte(row,portOffset+1)!=localPort)continue;
                    if(!udp && (Marshal.ReadInt32(row)!=5 || Marshal.ReadByte(row,16)*256+Marshal.ReadByte(row,17)!=remotePort))continue;
                    return Marshal.ReadInt32(row,udp?(ipv6?24:8):20);
                }
                return 0;
            }
            finally{Marshal.FreeHGlobal(memory);}
        }
        throw new IOException("Socket ownership table changed repeatedly.");
    }
    public static int Owner(int port)
        => Owner(port, (nint table, ref int bytes) => GetExtendedTcpTable(table, ref bytes, false, 2, 3, 0));
    public delegate uint TableQuery(nint table, ref int bytes);
    public static int Owner(int port, TableQuery query)
    {
        int bytes = 0;
        var sized = query(IntPtr.Zero, ref bytes);
        if (sized is not (0 or 122)) throw new Win32Exception((int)sized);
        for (var attempt=0;attempt<5;attempt++)
        {
            if (bytes < 4 || bytes > 64 * 1024 * 1024) throw new IOException("Некорректный размер таблицы TCP.");
            var allocated=bytes;
            var memory = Marshal.AllocHGlobal(allocated);
            try
            {
            var code = query(memory, ref bytes);
            if (code == 122) continue; // Table grew between sizing and capture.
            if (code != 0) throw new Win32Exception((int)code);
            var count = Marshal.ReadInt32(memory);
            if (count < 0 || count > (allocated-4)/24) throw new IOException("Некорректная таблица TCP.");
            for (int i = 0; i < count; i++)
            {
                var row = IntPtr.Add(memory, 4 + i * 24);
                if (Marshal.ReadByte(row, 8) * 256 + Marshal.ReadByte(row, 9) == port)
                    return Marshal.ReadInt32(row, 20);
            }
            return 0;
            }
            finally { Marshal.FreeHGlobal(memory); }
        }
        throw new IOException("Таблица TCP продолжает изменяться; повторите проверку порта.");
    }
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, uint reserved);
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, uint reserved);
}
