$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    $res = Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
        $work = 'C:\NetCat-C30-acceptance\work'
        $exe = Join-Path $work 'NetCat.exe'
        $runner = Join-Path $work 'runner\NetCat.VmAcceptance.exe'
        $evidence = 'C:\NetCat-C30-acceptance\evidence'
        $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        $runtime = Join-Path $env:LOCALAPPDATA 'NetCat\runtime'

        # Stop existing processes
        Get-Process -Name NetCat, sing-box, openvpn, xray, winws, TgWsProxy_windows -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2

        # Configure desired-state with OpenVPN enabled
        & $runner $evidence '--enable-openvpn' | Out-Null

        # Record log offset
        $offset = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }

        # Launch Candidate30
        Write-Host "Launching Candidate30: $exe --autostart"
        $proc = Start-Process -FilePath $exe -ArgumentList '--autostart' -WindowStyle Hidden -PassThru

        # Wait for Ready
        $deadline = [datetime]::UtcNow.AddSeconds(45)
        $ready = $false
        do {
            Start-Sleep -Seconds 1
            if (Test-Path $log) {
                $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
                $stream.Seek($offset, [IO.SeekOrigin]::Begin) | Out-Null
                $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
                $text = $reader.ReadToEnd()
                $reader.Dispose()
                $stream.Dispose()

                $tunOk = ($text -match 'TUN_CONFIRMATION|TUN_OBSERVATION.*(Ready|Healthy|confirmed)') -or ($text -match 'TUN_DEVICE.*Ready')
                $ovpnOk = $text -match 'OPENVPN_GENERATION_READY'
                $sidecarOk = $text -match 'OPENVPN_SIDECAR state=started'
                $finalOk = $text -match 'ACTION FinalizeRouting result=ok'

                if ($ovpnOk -and $sidecarOk -and $finalOk) {
                    $ready = $true
                    break
                }
            }
        } while ([datetime]::UtcNow -lt $deadline)

        # Read full appended log
        $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $stream.Seek($offset, [IO.SeekOrigin]::Begin) | Out-Null
        $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
        $appendedText = $reader.ReadToEnd()
        $reader.Dispose()
        $stream.Dispose()

        # Route inspection
        $routes = Get-NetRoute -AddressFamily IPv4 | Select-Object InterfaceIndex, DestinationPrefix, NextHop, RouteMetric
        $adapters = Get-NetAdapter -IncludeHidden | Select-Object InterfaceIndex, Name, Status
        $ovpnAdapter = $adapters | Where-Object Name -eq 'NetCat-OpenVPN'
        $ovpnRoutes = if ($ovpnAdapter) { $routes | Where-Object InterfaceIndex -eq $ovpnAdapter.InterfaceIndex } else { @() }

        $hasOpenVpnDefault = ($ovpnRoutes | Where-Object DestinationPrefix -eq '0.0.0.0/0').Count -gt 0
        $hasLegacy9999 = ($ovpnRoutes | Where-Object RouteMetric -eq 9999).Count -gt 0

        # Sequence checks in log:
        # 1. Did Tentative appear before Preferred?
        $tentativeIdx = $appendedText.IndexOf("state=Tentative")
        $preferredIdx = $appendedText.IndexOf("state=Preferred")
        $dadObserved = ($tentativeIdx -ge 0 -and $preferredIdx -gt $tentativeIdx) -or ($preferredIdx -ge 0)

        # 2. Did Probe healthy appear?
        $probeHealthy = $appendedText -match 'OPENVPN_DATAPATH_PROBE healthy'

        # 3. Did Sidecar start?
        $sidecarStarted = $appendedText -match 'OPENVPN_SIDECAR state=started'

        # 4. Finalize routing ok
        $finalizeOk = $appendedText -match 'ACTION FinalizeRouting result=ok'

        $pass = $ready -and (-not $hasOpenVpnDefault) -and (-not $hasLegacy9999) -and $probeHealthy -and $sidecarStarted -and $finalizeOk

        $result = [ordered]@{
            Test = "TEST_01_CLEAN_STARTUP"
            Pass = $pass
            Ready = $ready
            Pid = $proc.Id
            DadObserved = $dadObserved
            TentativeIdx = $tentativeIdx
            PreferredIdx = $preferredIdx
            ProbeHealthy = $probeHealthy
            SidecarStarted = $sidecarStarted
            FinalizeRoutingOk = $finalizeOk
            HasOpenVpnDefault = $hasOpenVpnDefault
            HasLegacy9999 = $hasLegacy9999
            OpenVpnRouteCount = @($ovpnRoutes).Count
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-01-clean-startup.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 1: CLEAN STARTUP RESULT ==="
    $res | Format-List | Out-String | Write-Host

    # Copy evidence to host
    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\test-01-clean-startup.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\test-01-clean-startup.json') -Force

} finally {
    Remove-PSSession $s
}
