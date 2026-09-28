param(
    [int]$PhysicalInterfaceIndex = 14,
    [uint32]$RaisedMetric = 20000
)
$ErrorActionPreference = 'Stop'

if ($env:COMPUTERNAME -ne 'WIN-FMC6ISGUK3D') {
    throw 'Disposable acceptance guest required.'
}

$csharp = @"
using System;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

public static class RouteLab
{
    [StructLayout(LayoutKind.Explicit, Size = 28)]
    public struct SOCKADDR_INET
    {
        [FieldOffset(0)] public ushort si_family;
        [FieldOffset(2)] public ushort Ipv4_sin_port;
        [FieldOffset(4)] public uint Ipv4_sin_addr;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_IPFORWARD_ROW2
    {
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
        public SOCKADDR_INET DestinationPrefix_Prefix;
        public byte DestinationPrefix_PrefixLength;
        public SOCKADDR_INET NextHop;
        public byte SitePrefixLength;
        public uint ValidLifetime;
        public uint PreferredLifetime;
        public uint Metric;
        public int Protocol;
        public byte Loopback;
        public byte AutoconfigureAddress;
        public byte Publish;
        public byte Immortal;
        public uint Age;
        public int Origin;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    public static extern int GetBestRoute2(
        IntPtr InterfaceLuid,
        uint InterfaceIndex,
        IntPtr SourceAddress,
        ref SOCKADDR_INET DestinationAddress,
        uint AddressSortOptions,
        ref MIB_IPFORWARD_ROW2 BestRoute,
        ref SOCKADDR_INET BestSourceAddress);

    public static string QueryRoute(uint ifIndexConstraint, string destIp)
    {
        var dest = new SOCKADDR_INET { si_family = 2 };
        var ip = IPAddress.Parse(destIp);
        dest.Ipv4_sin_addr = BitConverter.ToUInt32(ip.GetAddressBytes(), 0);

        var bestRoute = new MIB_IPFORWARD_ROW2();
        var bestSource = new SOCKADDR_INET();

        int err = GetBestRoute2(IntPtr.Zero, ifIndexConstraint, IntPtr.Zero, ref dest, 0, ref bestRoute, ref bestSource);
        if (err != 0) return "Error_" + err;

        var sourceIp = new IPAddress(BitConverter.GetBytes(bestSource.Ipv4_sin_addr));
        var nextHopIp = new IPAddress(BitConverter.GetBytes(bestRoute.NextHop.Ipv4_sin_addr));

        return string.Format("IfIndex={0}, NextHop={1}, PrefixLen={2}, Metric={3}, SourceIp={4}",
            bestRoute.InterfaceIndex, nextHopIp, bestRoute.DestinationPrefix_PrefixLength, bestRoute.Metric, sourceIp);
    }

    public class SocketResult
    {
        public string Mode { get; set; }
        public bool Connected { get; set; }
        public string ErrorType { get; set; }
        public string LocalEndpoint { get; set; }
    }

    public static SocketResult TestSocket(int mode, string targetIp, int targetPort, string sourceIpStr, uint ifIndex)
    {
        var res = new SocketResult();
        string[] modeNames = { "Unbound", "SourceBound", "IP_UNICAST_IF", "SourceBound_IP_UNICAST_IF" };
        res.Mode = modeNames[mode];

        Socket s = null;
        try
        {
            s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            s.ReceiveTimeout = 3000;
            s.SendTimeout = 3000;

            if (mode == 1 || mode == 3) // SourceBound
            {
                s.Bind(new IPEndPoint(IPAddress.Parse(sourceIpStr), 0));
            }

            if (mode == 2 || mode == 3) // IP_UNICAST_IF
            {
                uint netOrder = (uint)IPAddress.HostToNetworkOrder((int)ifIndex);
                s.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, BitConverter.GetBytes(netOrder));
            }

            var asyncResult = s.BeginConnect(IPAddress.Parse(targetIp), targetPort, null, null);
            bool success = asyncResult.AsyncWaitHandle.WaitOne(3000, true);
            if (success)
            {
                s.EndConnect(asyncResult);
                res.Connected = true;
                res.ErrorType = "None";
                res.LocalEndpoint = s.LocalEndPoint != null ? s.LocalEndPoint.ToString() : "Unknown";
            }
            else
            {
                s.Close();
                res.Connected = false;
                res.ErrorType = "Timeout";
                res.LocalEndpoint = "None";
            }
        }
        catch (SocketException ex)
        {
            res.Connected = false;
            res.ErrorType = ex.SocketErrorCode.ToString() + " (" + ex.NativeErrorCode + ")";
            res.LocalEndpoint = "None";
        }
        catch (Exception ex)
        {
            res.Connected = false;
            res.ErrorType = ex.GetType().Name + ": " + ex.Message;
            res.LocalEndpoint = "None";
        }
        finally
        {
            if (s != null)
            {
                try { s.Dispose(); } catch { }
            }
        }
        return res;
    }
}
"@
Add-Type -TypeDefinition $csharp -ErrorAction SilentlyContinue

$physIdx = $PhysicalInterfaceIndex
$ovpnNic = Get-NetAdapter -IncludeHidden | Where-Object Name -eq 'NetCat-OpenVPN'
if (-not $ovpnNic) { throw 'NetCat-OpenVPN adapter not found. Start NetCat first.' }
$ovpnIdx = $ovpnNic.ifIndex

$siteAFile = 'C:\NetCat-C25-acceptance\site-a.txt'
if (-not (Test-Path $siteAFile)) { throw 'site-a.txt not found' }
$siteA = (Get-Content $siteAFile -Raw).Trim()
$siteIp = ([Net.Dns]::GetHostAddresses($siteA) | Where-Object { $_.AddressFamily -eq 'InterNetwork' } | Select-Object -First 1).IPAddressToString

$openVpnIp = ((Get-NetIPAddress -InterfaceIndex $ovpnIdx -AddressFamily IPv4 -ErrorAction Stop) | Select-Object -First 1).IPAddress

$origPhys = Get-NetIPInterface -InterfaceIndex $physIdx -AddressFamily IPv4
$origRoutes = @(Get-NetRoute -InterfaceIndex $physIdx -DestinationPrefix '0.0.0.0/0' -PolicyStore ActiveStore)

function Probe-SiteAHttp {
    $r = [ordered]@{ Succeeded = $false; HttpStatus = 0; Error = 'None' }
    try {
        $tcp = [Net.Sockets.TcpClient]::new()
        if ($tcp.ConnectAsync($siteIp, 443).Wait(3000)) {
            $ssl = [Net.Security.SslStream]::new($tcp.GetStream(), $false)
            if ($ssl.AuthenticateAsClientAsync($siteA).Wait(3000)) {
                $req = [Text.Encoding]::ASCII.GetBytes("HEAD / HTTP/1.1`r`nHost: $siteA`r`nConnection: close`r`n`r`n")
                $ssl.Write($req, 0, $req.Length)
                $line = [Collections.Generic.List[byte]]::new()
                while ($line.Count -lt 128) {
                    $b = $ssl.ReadByte()
                    if ($b -lt 0 -or $b -eq 10) { break }
                    $line.Add([byte]$b)
                }
                $statusLine = [Text.Encoding]::ASCII.GetString($line.ToArray())
                if ($statusLine -match 'HTTP/\d(?:\.\d)?\s+(\d{3})') {
                    $r.HttpStatus = [int]$Matches[1]
                    $r.Succeeded = ($r.HttpStatus -ge 200 -and $r.HttpStatus -lt 400)
                }
            }
            $ssl.Dispose()
        }
        $tcp.Dispose()
    } catch {
        $r.Error = $_.Exception.Message
    }
    return $r
}

$evidence = [ordered]@{}

try {
    foreach ($ddr in @($false, $true)) {
        $ddrLabel = if ($ddr) { "DDR_ON" } else { "DDR_OFF" }
        $setting = if ($ddr) { "Enabled" } else { "Disabled" }
        Set-NetIPInterface -InterfaceIndex $ovpnIdx -AddressFamily IPv4 -IgnoreDefaultRoutes $setting

        # Verify exact P/Invoke value of MIB_IPINTERFACE_ROW.DisableDefaultRoutes
        $codeProbe = @"
using System;
using System.Runtime.InteropServices;
public static class ProbeDdr
{
    [DllImport("iphlpapi.dll")] public static extern void InitializeIpInterfaceEntry(IntPtr r);
    [DllImport("iphlpapi.dll")] public static extern int GetIpInterfaceEntry(IntPtr r);
    public static byte Check(uint ifIndex)
    {
        IntPtr p = Marshal.AllocHGlobal(256);
        try {
            for (int i=0; i<256; i++) Marshal.WriteByte(p, i, 0);
            InitializeIpInterfaceEntry(p);
            Marshal.WriteInt16(p, 0, 2);
            Marshal.WriteInt32(p, 16, (int)ifIndex);
            GetIpInterfaceEntry(p);
            return Marshal.ReadByte(p, 166);
        } finally { Marshal.FreeHGlobal(p); }
    }
}
"@
        Add-Type -TypeDefinition $codeProbe -ErrorAction SilentlyContinue
        $pInvokeDdrVal = [ProbeDdr]::Check($ovpnIdx)

        # ------------------------------------------------------------------
        # Condition 1: Baseline / Normal metrics
        # ------------------------------------------------------------------
        $condKey = "$ddrLabel|NormalMetrics"
        $s1 = [ordered]@{}
        $s1['DisableDefaultRoutes_PInvoke'] = ($pInvokeDdrVal -eq 1)
        $s1['IgnoreDefaultRoutes_WMI'] = (Get-NetIPInterface -InterfaceIndex $ovpnIdx -AddressFamily IPv4).IgnoreDefaultRoutes
        $s1['Route_Unbound_Public'] = [RouteLab]::QueryRoute(0, '1.1.1.1')
        $s1['Route_Physical_Public'] = [RouteLab]::QueryRoute($physIdx, '1.1.1.1')
        $s1['Route_OpenVpn_Public'] = [RouteLab]::QueryRoute($ovpnIdx, '1.1.1.1')
        $s1['Route_OpenVpn_SiteA'] = [RouteLab]::QueryRoute($ovpnIdx, $siteIp)
        $s1['SiteA_Http'] = Probe-SiteAHttp

        # Micro-test 4 modes to Site-A (inside PUSH)
        $microSiteA = [ordered]@{}
        for ($m = 0; $m -lt 4; $m++) {
            $r = [RouteLab]::TestSocket($m, $siteIp, 443, $openVpnIp, $ovpnIdx)
            $microSiteA[$r.Mode] = [ordered]@{ Connected = $r.Connected; Error = $r.ErrorType; Local = $r.LocalEndpoint }
        }
        $s1['SocketMicro_SiteA_InsidePush'] = $microSiteA

        # Micro-test 4 modes to Public 1.1.1.1 (outside PUSH)
        $microPublic = [ordered]@{}
        for ($m = 0; $m -lt 4; $m++) {
            $r = [RouteLab]::TestSocket($m, '1.1.1.1', 443, $openVpnIp, $ovpnIdx)
            $microPublic[$r.Mode] = [ordered]@{ Connected = $r.Connected; Error = $r.ErrorType; Local = $r.LocalEndpoint }
        }
        $s1['SocketMicro_Public_OutsidePush'] = $microPublic
        $evidence[$condKey] = $s1

        # ------------------------------------------------------------------
        # Condition 2: Raised Physical Metric (20000)
        # ------------------------------------------------------------------
        $condKey = "$ddrLabel|RaisedPhysicalMetric"
        try {
            Set-NetIPInterface -InterfaceIndex $physIdx -AddressFamily IPv4 -AutomaticMetric Disabled -InterfaceMetric $RaisedMetric
            $s2 = [ordered]@{}
            $s2['Route_Unbound_Public'] = [RouteLab]::QueryRoute(0, '1.1.1.1')
            $s2['Route_Physical_Public'] = [RouteLab]::QueryRoute($physIdx, '1.1.1.1')
            $s2['Route_OpenVpn_Public'] = [RouteLab]::QueryRoute($ovpnIdx, '1.1.1.1')
            $s2['Route_OpenVpn_SiteA'] = [RouteLab]::QueryRoute($ovpnIdx, $siteIp)
            $s2['SiteA_Http'] = Probe-SiteAHttp
            $microPublicRaised = [ordered]@{}
            for ($m = 0; $m -lt 4; $m++) {
                $r = [RouteLab]::TestSocket($m, '1.1.1.1', 443, $openVpnIp, $ovpnIdx)
                $microPublicRaised[$r.Mode] = [ordered]@{ Connected = $r.Connected; Error = $r.ErrorType; Local = $r.LocalEndpoint }
            }
            $s2['SocketMicro_Public_OutsidePush'] = $microPublicRaised
            $evidence[$condKey] = $s2
        } finally {
            Set-NetIPInterface -InterfaceIndex $physIdx -AddressFamily IPv4 -AutomaticMetric $origPhys.AutomaticMetric -InterfaceMetric $origPhys.InterfaceMetric
        }

        # ------------------------------------------------------------------
        # Condition 3: Physical Default Missing
        # ------------------------------------------------------------------
        $condKey = "$ddrLabel|PhysicalDefaultMissing"
        try {
            foreach ($r in $origRoutes) { $r | Remove-NetRoute -Confirm:$false }
            $s3 = [ordered]@{}
            $s3['Route_Unbound_Public'] = [RouteLab]::QueryRoute(0, '1.1.1.1')
            $s3['Route_Physical_Public'] = [RouteLab]::QueryRoute($physIdx, '1.1.1.1')
            $s3['Route_OpenVpn_Public'] = [RouteLab]::QueryRoute($ovpnIdx, '1.1.1.1')
            $s3['Route_OpenVpn_SiteA'] = [RouteLab]::QueryRoute($ovpnIdx, $siteIp)
            $s3['SiteA_Http'] = Probe-SiteAHttp
            $microPublicMissing = [ordered]@{}
            for ($m = 0; $m -lt 4; $m++) {
                $r = [RouteLab]::TestSocket($m, '1.1.1.1', 443, $openVpnIp, $ovpnIdx)
                $microPublicMissing[$r.Mode] = [ordered]@{ Connected = $r.Connected; Error = $r.ErrorType; Local = $r.LocalEndpoint }
            }
            $s3['SocketMicro_Public_OutsidePush'] = $microPublicMissing
            $evidence[$condKey] = $s3
        } finally {
            foreach ($r in $origRoutes) {
                New-NetRoute -InterfaceIndex $physIdx -DestinationPrefix '0.0.0.0/0' -NextHop $r.NextHop -RouteMetric $r.RouteMetric -PolicyStore ActiveStore -ErrorAction SilentlyContinue | Out-Null
            }
        }
    }
} finally {
    # Full restoration
    Set-NetIPInterface -InterfaceIndex $ovpnIdx -AddressFamily IPv4 -IgnoreDefaultRoutes Disabled -ErrorAction SilentlyContinue
    Set-NetIPInterface -InterfaceIndex $physIdx -AddressFamily IPv4 -AutomaticMetric $origPhys.AutomaticMetric -InterfaceMetric $origPhys.InterfaceMetric -ErrorAction SilentlyContinue
    foreach ($r in $origRoutes) {
        $exists = @(Get-NetRoute -InterfaceIndex $physIdx -DestinationPrefix '0.0.0.0/0' -PolicyStore ActiveStore | Where-Object NextHop -eq $r.NextHop)
        if (-not $exists.Count) {
            New-NetRoute -InterfaceIndex $physIdx -DestinationPrefix '0.0.0.0/0' -NextHop $r.NextHop -RouteMetric $r.RouteMetric -PolicyStore ActiveStore -ErrorAction SilentlyContinue | Out-Null
        }
    }
}

$evidenceJson = $evidence | ConvertTo-Json -Depth 6
$evidenceJson
