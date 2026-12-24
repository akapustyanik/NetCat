$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    $res = Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
        . 'C:\NetCat-C26-acceptance\verification\Measurements.ps1'
        Assert-AcceptanceGuest

        $work = 'C:\NetCat-C26-acceptance\work'
        $exe = Join-Path $work 'NetCat.exe'
        $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        $runtime = Join-Path $env:LOCALAPPDATA 'NetCat\runtime'

        # Ensure no previous instance
        # UPD-4r: winws/tor/lyrebird/TgWsProxy_windows переживали прежний список имён.
        Get-Process -Name NetCat, sing-box, openvpn, xray, zapret, winws, tor, lyrebird, TgWsProxy_windows -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2

        $offset = Get-LogOffset $log

        # Launch Candidate26
        Write-Host "Launching Candidate26: $exe --autostart"
        $proc = Start-Process -FilePath $exe -ArgumentList '--autostart' -WindowStyle Hidden -PassThru

        # Wait for Ready (up to 45 seconds)
        $deadline = [datetime]::UtcNow.AddSeconds(45)
        $ready = $false
        $state = $null
        do {
            Start-Sleep -Seconds 1
            $inv = Get-OwnedProcesses $exe $runtime
            $text = Read-AppendedLog $log $offset
            $tun = @(Get-NetAdapter -IncludeHidden | Where-Object Name -eq 'NetCat-TUN')
            $ovpn = @(Get-NetAdapter -IncludeHidden | Where-Object Name -eq 'NetCat-OpenVPN')
            $ovpnProc = @($inv.Owned | Where-Object Role -eq 'OpenVpn')
            $ovpnReady = (Test-OpenVpnReady $text $inv) -and ($ovpn.Count -eq 1)
            $tunHealthy = Test-AuthoritativeTun $text

            if ($tunHealthy -and $ovpnReady) {
                $ready = $true
                break
            }
        } while ([datetime]::UtcNow -lt $deadline)

        $invFinal = Get-OwnedProcesses $exe $runtime
        $textFinal = Read-AppendedLog $log $offset
        $routes = Get-NetRoute -AddressFamily IPv4 | Sort-Object DestinationPrefix,RouteMetric | Select-Object ifIndex,DestinationPrefix,NextHop,RouteMetric,InterfaceMetric,PolicyStore
        $adapters = Get-NetAdapter -IncludeHidden | Select-Object ifIndex,Name,Status,LinkSpeed,InterfaceDescription

        $ovpnAdapter = $adapters | Where-Object Name -eq 'NetCat-OpenVPN'
        $ovpnRoutes = if ($ovpnAdapter) { $routes | Where-Object ifIndex -eq $ovpnAdapter.ifIndex } else { @() }

        # CRITICAL CHECK FOR TEST A: ANY 0.0.0.0/0 on NetCat-OpenVPN?
        $hasOpenVpnDefault = ($ovpnRoutes | Where-Object DestinationPrefix -eq '0.0.0.0/0').Count -gt 0
        $hasLegacy9999 = ($ovpnRoutes | Where-Object { $_.DestinationPrefix -eq '0.0.0.0/0' -and $_.RouteMetric -eq 9999 }).Count -gt 0

        # Journal inspect
        # UPD-4i: журнал маршрутов пишет production как openvpn-route.json (OpenVpnService.cs:356).
        $journalFile = Join-Path $runtime 'openvpn-route.json'
        $journal = if (Test-Path $journalFile) { Get-Content $journalFile -Raw | ConvertFrom-Json } else { $null }

        [ordered]@{
            ProcessId = $proc.Id
            Ready = $ready
            TunHealthy = Test-AuthoritativeTun $textFinal
            OpenVpnReady = $ovpnReady # UPD-4q: специфичное состояние OpenVPN, а не конъюнкция Ready
            OwnedProcesses = $invFinal.Owned
            Adapters = $adapters
            OpenVpnRoutes = $ovpnRoutes
            AllRoutes = $routes
            TestA_NoOpenVpnDefault = (-not $hasOpenVpnDefault)
            TestA_NoLegacy9999 = (-not $hasLegacy9999)
            HasOpenVpnDefault = $hasOpenVpnDefault
            HasLegacy9999 = $hasLegacy9999
            Journal = $journal
            LogSnippet = ($textFinal -split "`n" | Where-Object { $_ -match 'OPENVPN|TUN|RECONCILE|ROUTER|GATEWAY|LEASE' } | Select-Object -Last 35)
        }
    }

    # Save evidence
    $evidenceDir = Join-Path $repoRoot 'artifacts\Candidate26-acceptance-evidence'
    $resPath = Join-Path $evidenceDir 'startup-test-a.json'
    $res | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resPath -Encoding UTF8
    Write-Host "Startup evidence saved to: $resPath"

    Write-Host "`n=== CANDIDATE26 STARTUP & TEST A RESULT ==="
    Write-Host "Ready: $($res.Ready)"
    Write-Host "TunHealthy: $($res.TunHealthy)"
    Write-Host "OpenVpnReady: $($res.OpenVpnReady)"
    Write-Host "Test A PASS (No OpenVPN 0.0.0.0/0): $($res.TestA_NoOpenVpnDefault)"
    Write-Host "Test A PASS (No Legacy 9999): $($res.TestA_NoLegacy9999)"

    Write-Host "`n=== OPENVPN ROUTES ==="
    $res.OpenVpnRoutes | Format-Table -Auto | Out-String | Write-Host

    Write-Host "=== OPENVPN ROUTE JOURNAL ==="
    $res.Journal | Format-List | Out-String | Write-Host

    Write-Host "=== LOG SNIPPET ==="
    $res.LogSnippet | Out-String | Write-Host

} finally {
    Remove-PSSession $s
}
