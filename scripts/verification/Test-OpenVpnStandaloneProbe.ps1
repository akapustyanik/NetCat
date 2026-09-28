$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    $res = Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force

        # Stop any existing NetCat
        Get-Process NetCat, sing-box, openvpn, xray, zapret -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2

        $work = 'C:\NetCat-C26-acceptance\work'
        $openvpnExe = Join-Path $work 'modules\openvpn\openvpn.exe'
        $conf = 'C:\NetCat-C26-acceptance\saved-openvpn.conf'
        $ovpnLog = 'C:\NetCat-C26-acceptance\standalone-ovpn.log'
        
        # Start openvpn directly
        Write-Host "Starting OpenVPN standalone..."
        $proc = Start-Process -FilePath $openvpnExe -ArgumentList @(
            '--config', $conf,
            '--dev-node', 'NetCat-OpenVPN',
            '--route-noexec',
            '--verb', '3'
        ) -RedirectStandardOutput $ovpnLog -RedirectStandardError ($ovpnLog + '.err') -PassThru

        # Wait for Initialization Sequence Completed
        $deadline = [datetime]::UtcNow.AddSeconds(20)
        $initialized = $false
        do {
            Start-Sleep -Milliseconds 500
            if (Test-Path $ovpnLog) {
                $content = Get-Content $ovpnLog -Raw
                if ($content -match 'Initialization Sequence Completed') {
                    $initialized = $true
                    break
                }
            }
        } while ([datetime]::UtcNow -lt $deadline)

        Write-Host "OpenVPN Initialized: $initialized"

        # Find NetCat-OpenVPN interface
        $nic = Get-NetAdapter -IncludeHidden | Where-Object Name -eq 'NetCat-OpenVPN'
        $ip = (Get-NetIPAddress -InterfaceIndex $nic.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue).IPAddress

        # Manually install the corporate route 10.0.117.0/24 via OpenVPN gateway 10.10.11.1
        $routeInstalled = $false
        try {
            New-NetRoute -InterfaceIndex $nic.ifIndex -DestinationPrefix '10.0.117.0/24' -NextHop '10.10.11.1' -RouteMetric 7777 -PolicyStore ActiveStore -ErrorAction Stop | Out-Null
            $routeInstalled = $true
        } catch {
            Write-Host "Route install failed: $_"
        }

        # Check BestRoute for 10.0.117.7 and 10.0.117.96
        $bestDns = Find-NetRoute -RemoteIPAddress '10.0.117.7' -ErrorAction SilentlyContinue
        $bestSiteA = Find-NetRoute -RemoteIPAddress '10.0.117.96' -ErrorAction SilentlyContinue

        # TEST 1: Ping / ICMP to gateway and DNS
        $pingGateway = Test-Connection -ComputerName '10.10.11.1' -Count 2 -Quiet
        $pingDns = Test-Connection -ComputerName '10.0.117.7' -Count 2 -Quiet
        $pingSiteA = Test-Connection -ComputerName '10.0.117.96' -Count 2 -Quiet

        # TEST 2: TCP connection to DNS 10.0.117.7:53
        $tcpDnsResult = $null
        try {
            $tcp = [System.Net.Sockets.TcpClient]::new()
            $tcp.Client.Bind([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Parse($ip), 0))
            $netOrder = [uint32][System.Net.IPAddress]::HostToNetworkOrder([int]$nic.ifIndex)
            $tcp.Client.SetSocketOption([System.Net.Sockets.SocketOptionLevel]::IP, [System.Net.Sockets.SocketOptionName]31, [BitConverter]::GetBytes($netOrder))
            $async = $tcp.BeginConnect('10.0.117.7', 53, $null, $null)
            if ($async.AsyncWaitHandle.WaitOne(3000, $true)) {
                $tcp.EndConnect($async)
                $tcpDnsResult = "Connected"
            } else {
                $tcpDnsResult = "TimedOut"
            }
            $tcp.Dispose()
        } catch {
            $tcpDnsResult = "Error: $($_.Exception.Message)"
        }

        # TEST 3: UDP query to DNS 10.0.117.7:53
        $udpDnsResult = $null
        try {
            $udp = [System.Net.Sockets.UdpClient]::new()
            $udp.Client.Bind([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Parse($ip), 0))
            $netOrder = [uint32][System.Net.IPAddress]::HostToNetworkOrder([int]$nic.ifIndex)
            $udp.Client.SetSocketOption([System.Net.Sockets.SocketOptionLevel]::IP, [System.Net.Sockets.SocketOptionName]31, [BitConverter]::GetBytes($netOrder))
            $udp.Client.ReceiveTimeout = 3000
            $udp.Client.SendTimeout = 3000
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
            $udpDnsResult = "Success (received $($resp.Length) bytes)"
            $udp.Dispose()
        } catch {
            $udpDnsResult = "Error: $($_.Exception.Message)"
        }

        # TEST 4: TCP connection to Site-A (10.0.117.96:443)
        $tcpSiteAResult = $null
        try {
            $tcp = [System.Net.Sockets.TcpClient]::new()
            $tcp.Client.Bind([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Parse($ip), 0))
            $netOrder = [uint32][System.Net.IPAddress]::HostToNetworkOrder([int]$nic.ifIndex)
            $tcp.Client.SetSocketOption([System.Net.Sockets.SocketOptionLevel]::IP, [System.Net.Sockets.SocketOptionName]31, [BitConverter]::GetBytes($netOrder))
            $async = $tcp.BeginConnect('10.0.117.96', 443, $null, $null)
            if ($async.AsyncWaitHandle.WaitOne(3000, $true)) {
                $tcp.EndConnect($async)
                $tcpSiteAResult = "Connected"
            } else {
                $tcpSiteAResult = "TimedOut"
            }
            $tcp.Dispose()
        } catch {
            $tcpSiteAResult = "Error: $($_.Exception.Message)"
        }

        # Cleanup
        try { Remove-NetRoute -InterfaceIndex $nic.ifIndex -DestinationPrefix '10.0.117.0/24' -Confirm:$false -ErrorAction SilentlyContinue } catch {}
        $proc | Stop-Process -Force -ErrorAction SilentlyContinue

        [ordered]@{
            Initialized = $initialized
            NicIndex = $nic.ifIndex
            NicIp = $ip
            RouteInstalled = $routeInstalled
            BestDnsInterface = $bestDns.InterfaceIndex
            BestSiteAInterface = $bestSiteA.InterfaceIndex
            PingGateway = $pingGateway
            PingDns = $pingDns
            PingSiteA = $pingSiteA
            TcpDns_Port53 = $tcpDnsResult
            UdpDns_Port53 = $udpDnsResult
            TcpSiteA_Port443 = $tcpSiteAResult
        }
    }

    $res | Format-List | Out-String | Write-Host

} finally {
    Remove-PSSession $s
}
