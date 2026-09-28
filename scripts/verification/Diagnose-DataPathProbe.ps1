$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    $res = Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
        
        # Check current routes
        $routes = Get-NetRoute -AddressFamily IPv4 | Where-Object { $_.DestinationPrefix -like '10.*' }
        
        # Probe 10.0.117.7:53 TCP
        $tcpDns = $null
        try {
            $client = [System.Net.Sockets.TcpClient]::new()
            $async = $client.BeginConnect('10.0.117.7', 53, $null, $null)
            $ok = $async.AsyncWaitHandle.WaitOne(3000, $true)
            if ($ok) {
                $client.EndConnect($async)
                $tcpDns = "Connected"
            } else {
                $client.Close()
                $tcpDns = "TimedOut"
            }
        } catch {
            $tcpDns = "Error: $($_.Exception.Message)"
        }

        # Probe 10.0.117.7:53 UDP (standard DNS query for vault.kravt-studio.com)
        $udpDns = $null
        try {
            $udp = [System.Net.Sockets.UdpClient]::new()
            $udp.Client.ReceiveTimeout = 3000
            $udp.Client.SendTimeout = 3000
            # Header: ID=0x1234, Flags=0x0100 (standard query, recursion desired), QDCOUNT=1
            # Question: vault.kravt-studio.com (5 vault 12 kravt-studio 3 com 0), Type=A (1), Class=IN (1)
            $q = [byte[]]@(
                0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x05, 0x76, 0x61, 0x75, 0x6c, 0x74,
                0x0c, 0x6b, 0x72, 0x61, 0x76, 0x74, 0x2d, 0x73, 0x74, 0x75, 0x64, 0x69, 0x6f,
                0x03, 0x63, 0x6f, 0x6d, 0x00,
                0x00, 0x01, 0x00, 0x01
            )
            $ep = [System.Net.IPEndPoint]::new([System.Net.IPAddress]::Parse('10.0.117.7'), 53)
            [void]$udp.Send($q, $q.Length, $ep)
            $recvEp = [System.Net.IPEndPoint]::new([System.Net.IPAddress]::Any, 0)
            $resp = $udp.Receive([ref]$recvEp)
            if ($resp.Length -gt 12) {
                $udpDns = "ResponseReceived (len=$($resp.Length))"
            } else {
                $udpDns = "ShortResponse (len=$($resp.Length))"
            }
        } catch {
            $udpDns = "Error: $($_.Exception.Message)"
        }

        # Probe Site-A (10.0.117.96:443) TCP
        $tcpSiteA = $null
        try {
            $client = [System.Net.Sockets.TcpClient]::new()
            $async = $client.BeginConnect('10.0.117.96', 443, $null, $null)
            $ok = $async.AsyncWaitHandle.WaitOne(3000, $true)
            if ($ok) {
                $client.EndConnect($async)
                $tcpSiteA = "Connected"
            } else {
                $client.Close()
                $tcpSiteA = "TimedOut"
            }
        } catch {
            $tcpSiteA = "Error: $($_.Exception.Message)"
        }

        [ordered]@{
            Routes10 = $routes | Select-Object ifIndex, DestinationPrefix, NextHop, RouteMetric
            TcpDns_Port53 = $tcpDns
            UdpDns_Port53 = $udpDns
            TcpSiteA_Port443 = $tcpSiteA
        }
    }

    $res | Format-List | Out-String | Write-Host

} finally {
    Remove-PSSession $s
}
