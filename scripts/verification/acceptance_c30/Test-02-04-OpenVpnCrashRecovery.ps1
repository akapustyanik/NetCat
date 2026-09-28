$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    $res = Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
        $work = 'C:\NetCat-C30-acceptance\work'
        $evidence = 'C:\NetCat-C30-acceptance\evidence'
        $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        $runtime = Join-Path $env:LOCALAPPDATA 'NetCat\runtime'

        # Verify OpenVPN is currently running and healthy (G1)
        $ovpnProcBefore = Get-Process -Name openvpn -ErrorAction SilentlyContinue
        if (-not $ovpnProcBefore) {
            throw "OpenVPN process not running before crash test."
        }
        $oldPid = $ovpnProcBefore.Id

        # Record log offset before crash
        $offsetBeforeCrash = (Get-Item $log).Length

        # Read last lines before crash to identify old generation and RouteOwnerId
        $streamPre = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $readerPre = New-Object IO.StreamReader($streamPre, [System.Text.Encoding]::UTF8)
        $preText = $readerPre.ReadToEnd()
        $readerPre.Dispose()
        $streamPre.Dispose()

        $oldGenMatches = @([regex]::Matches($preText, 'OPENVPN_GENERATION_READY\s+pid=(\d+)\s+generation=(\d+)'))
        $oldGen = if ($oldGenMatches.Count -gt 0) { [int]$oldGenMatches[-1].Groups[2].Value } else { 1 }

        $sidecarMatches = @([regex]::Matches($preText, 'OPENVPN_SIDECAR\s+state=started\s+pid=(\d+)'))
        $oldSidecarPid = if ($sidecarMatches.Count -gt 0) { [int]$sidecarMatches[-1].Groups[1].Value } else { 0 }

        Write-Host ">>> Healthy G1 before crash: OpenVPN PID=$oldPid, Generation=$oldGen, Sidecar PID=$oldSidecarPid"

        # Capture journal before crash if available
        $journalFile = Join-Path $runtime 'openvpn-route.json'
        $journalBefore = if (Test-Path $journalFile) { Get-Content $journalFile -Raw } else { "" }

        # KILL OPENVPN.EXE
        Write-Host ">>> Killing openvpn.exe (PID $oldPid)..."
        Stop-Process -Id $oldPid -Force
        
        # Wait for recovery (up to 45 seconds)
        $deadline = [datetime]::UtcNow.AddSeconds(45)
        $recovered = $false
        $newPid = 0
        $newGen = 0

        do {
            Start-Sleep -Seconds 1
            $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            $stream.Seek($offsetBeforeCrash, [IO.SeekOrigin]::Begin) | Out-Null
            $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
            $sliceText = $reader.ReadToEnd()
            $reader.Dispose()
            $stream.Dispose()

            $newMatches = @([regex]::Matches($sliceText, 'OPENVPN_GENERATION_READY\s+pid=(\d+)\s+generation=(\d+)'))
            if ($newMatches.Count -gt 0) {
                $m = $newMatches[-1]
                $newPid = [int]$m.Groups[1].Value
                $newGen = [int]$m.Groups[2].Value

                # Also verify sidecar and final routing ok
                if ($sliceText -match 'ACTION FinalizeRouting result=ok' -and $sliceText -match 'phase=Converged') {
                    $recovered = $true
                    break
                }
            }
        } while ([datetime]::UtcNow -lt $deadline)

        # Read the full slice text after recovery
        $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $stream.Seek($offsetBeforeCrash, [IO.SeekOrigin]::Begin) | Out-Null
        $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
        $recoverySlice = $reader.ReadToEnd()
        $reader.Dispose()
        $stream.Dispose()

        # TEST 3: Verify Sidecar Fix (count stale rejection errors)
        $staleRejectionCount = ([regex]::Matches($recoverySlice, 'result=failed error=[^\r\n]*OpenVPN')).Count
        $obsoleteActionCount = ([regex]::Matches($recoverySlice, 'ACTION FinalizeRouting result=failed error=[^\r\n]*OpenVPN')).Count

        # Check journal after recovery
        $journalAfter = if (Test-Path $journalFile) { Get-Content $journalFile -Raw } else { "" }

        # TEST 4: Routes after recovery
        $routes = Get-NetRoute -AddressFamily IPv4 | Select-Object InterfaceIndex, DestinationPrefix, NextHop, RouteMetric
        $adapters = Get-NetAdapter -IncludeHidden | Select-Object InterfaceIndex, Name, Status
        $ovpnAdapter = $adapters | Where-Object Name -eq 'NetCat-OpenVPN'
        $ovpnRoutes = if ($ovpnAdapter) { $routes | Where-Object InterfaceIndex -eq $ovpnAdapter.InterfaceIndex } else { @() }
        $hasOpenVpnDefault = ($ovpnRoutes | Where-Object DestinationPrefix -eq '0.0.0.0/0').Count -gt 0

        # Monotonicity check: new generation MUST be strictly greater than old generation!
        $generationIsMonotonic = ($newGen -gt $oldGen)
        $pidChanged = ($newPid -ne $oldPid -and $newPid -gt 0)

        # Reconcile passes during recovery:
        $reconcilePasses = ([regex]::Matches($recoverySlice, 'RECONCILE gen=(\d+)')).Count

        # Sidecar accepted:
        $sidecarAccepted = ($staleRejectionCount -eq 0 -and $recoverySlice -match 'ACTION FinalizeRouting result=ok')

        $passTest2 = $recovered -and $pidChanged -and $generationIsMonotonic
        $passTest3 = ($staleRejectionCount -eq 0 -and $obsoleteActionCount -eq 0 -and $sidecarAccepted)
        $passTest4 = (@($ovpnRoutes).Count -gt 0 -and (-not $hasOpenVpnDefault))

        $result = [ordered]@{
            Test2_OpenVpnProcessCrash = if ($passTest2) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
            Test3_SidecarFix = if ($passTest3) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
            Test4_RoutesAfterRecovery = if ($passTest4) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
            OverallPass = ($passTest2 -and $passTest3 -and $passTest4)
            OldPid = $oldPid
            NewPid = $newPid
            OldGeneration = $oldGen
            NewGeneration = $newGen
            GenerationIsMonotonic = $generationIsMonotonic
            StaleRejectionCount = $staleRejectionCount
            ObsoleteActionCount = $obsoleteActionCount
            ReconcilePassesDuringRecovery = $reconcilePasses
            HasOpenVpnDefault = $hasOpenVpnDefault
            OpenVpnRouteCount = @($ovpnRoutes).Count
            JournalBeforeLength = $journalBefore.Length
            JournalAfterLength = $journalAfter.Length
            LogSliceLines = ($recoverySlice -split "`n" | Where-Object { $_ -match 'OPENVPN|RECONCILE|SIDECAR|FinalizeRouting|ADDRESS' } | Select-Object -First 30)
        }

        $resultJson = $result | ConvertTo-Json -Depth 6
        Set-Content -LiteralPath (Join-Path $evidence 'test-02-04-openvpn-crash.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 2-4: OPENVPN CRASH AND RECOVERY RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\test-02-04-openvpn-crash.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\test-02-04-openvpn-crash.json') -Force

} finally {
    Remove-PSSession $s
}
