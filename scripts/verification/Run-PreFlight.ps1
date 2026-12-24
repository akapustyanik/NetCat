$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$c26Exe = Join-Path $repoRoot 'artifacts\NetCat-1.0.0-beta.1-Candidate26\NetCat.exe'
if (-not (Test-Path $c26Exe)) { throw "Candidate26 exe not found at $c26Exe" }
$c26Hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $c26Exe).Hash
Write-Host "Candidate26 Host Exe: $c26Exe"
Write-Host "Candidate26 Host SHA256: $c26Hash"

$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    # 1. Stop previous NetCat
    Invoke-Command -Session $s -ScriptBlock {
        Write-Host "--- Stopping existing NetCat processes ---"
        # UPD-4r: winws/tor/lyrebird/TgWsProxy_windows переживали прежний список — и
        # "Remaining processes: 0" печаталось при живом winws (тот же список и у $remaining).
        Get-Process -Name NetCat, sing-box, openvpn, xray, zapret, winws, tor, lyrebird, TgWsProxy_windows -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
        $remaining = Get-Process -Name NetCat, sing-box, openvpn, xray, zapret, winws, tor, lyrebird, TgWsProxy_windows -ErrorAction SilentlyContinue
        Write-Host "Remaining processes: $(@($remaining).Count)"
    }

    # 2. Check stale NetCat-owned OpenVPN routes and adapters
    Invoke-Command -Session $s -ScriptBlock {
        Write-Host "--- Checking stale adapters and routes ---"
        $ovpnAdapter = Get-NetAdapter -IncludeHidden | Where-Object Name -match 'NetCat|OpenVPN'
        Write-Host "Stale NetCat/OpenVPN adapters: $(@($ovpnAdapter).Count)"
        $tunAdapter = Get-NetAdapter -IncludeHidden | Where-Object Name -match 'NetCat-TUN'
        Write-Host "Stale NetCat-TUN adapters: $(@($tunAdapter).Count)"
    }

    # 3. Capture baseline
    $baseline = Invoke-Command -Session $s -ScriptBlock {
        $routes = Get-NetRoute -AddressFamily IPv4 | Sort-Object DestinationPrefix,RouteMetric | Select-Object ifIndex,DestinationPrefix,NextHop,RouteMetric,InterfaceMetric,PolicyStore
        $interfaces = Get-NetIPInterface -AddressFamily IPv4 | Sort-Object InterfaceMetric | Select-Object ifIndex,InterfaceAlias,ConnectionState,NlMtu,InterfaceMetric,AutomaticMetric,IgnoreDefaultRoutes
        $addresses = Get-NetIPAddress -AddressFamily IPv4 | Select-Object InterfaceAlias,InterfaceIndex,IPAddress,PrefixLength

        $physAdapter = Get-NetAdapter | Where-Object { $_.Status -eq 'Up' -and $_.Name -notmatch 'vEthernet|Loopback|NetCat' } | Select-Object -First 1
        $physDefault = Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' | Where-Object { $_.InterfaceIndex -eq $physAdapter.ifIndex } | Select-Object -First 1
        $physIntf = Get-NetIPInterface -AddressFamily IPv4 -InterfaceIndex $physAdapter.ifIndex

        [ordered]@{
            Routes = $routes
            Interfaces = $interfaces
            Addresses = $addresses
            PhysicalAdapter = [ordered]@{
                Name = $physAdapter.Name
                InterfaceDescription = $physAdapter.InterfaceDescription
                ifIndex = $physAdapter.ifIndex
                Status = $physAdapter.Status
                MacAddress = $physAdapter.MacAddress
                InterfaceMetric = $physIntf.InterfaceMetric
                AutomaticMetric = $physIntf.AutomaticMetric
            }
            PhysicalDefaultRoute = if ($physDefault) {
                [ordered]@{
                    DestinationPrefix = $physDefault.DestinationPrefix
                    NextHop = $physDefault.NextHop
                    RouteMetric = $physDefault.RouteMetric
                    InterfaceIndex = $physDefault.InterfaceIndex
                }
            } else { $null }
            NetCatOpenVpnPresent = [bool](Get-NetAdapter -IncludeHidden | Where-Object Name -eq 'NetCat-OpenVPN')
            NetCatTunPresent = [bool](Get-NetAdapter -IncludeHidden | Where-Object Name -eq 'NetCat-TUN')
        }
    }

    # Save baseline to artifacts
    $evidenceDir = Join-Path $repoRoot 'artifacts\Candidate26-acceptance-evidence'
    New-Item -ItemType Directory -Force $evidenceDir | Out-Null
    $baselinePath = Join-Path $evidenceDir 'preflight-baseline.json'
    $baseline | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $baselinePath -Encoding UTF8
    Write-Host "Baseline saved to: $baselinePath"

    # Print formatted baseline for immediate review
    Write-Host "`n=== PHYSICAL ADAPTER ==="
    $baseline.PhysicalAdapter | Format-Table -Auto | Out-String | Write-Host
    Write-Host "=== PHYSICAL DEFAULT ROUTE ==="
    $baseline.PhysicalDefaultRoute | Format-Table -Auto | Out-String | Write-Host
    Write-Host "NetCat-OpenVPN adapter present: $($baseline.NetCatOpenVpnPresent)"
    Write-Host "NetCat-TUN adapter present: $($baseline.NetCatTunPresent)"

    Write-Host "`n=== IPv4 ROUTES ==="
    $baseline.Routes | Format-Table -Auto | Out-String | Write-Host
    Write-Host "=== IPv4 INTERFACES ==="
    $baseline.Interfaces | Format-Table -Auto | Out-String | Write-Host
    Write-Host "=== IPv4 ADDRESSES ==="
    $baseline.Addresses | Format-Table -Auto | Out-String | Write-Host

} finally {
    Remove-PSSession $s
}
