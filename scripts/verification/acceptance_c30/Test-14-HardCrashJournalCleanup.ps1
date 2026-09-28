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
        $evidence = 'C:\NetCat-C30-acceptance\evidence'
        $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        $runtime = Join-Path $env:LOCALAPPDATA 'NetCat\runtime'
        $journalFile = Join-Path $runtime 'openvpn\openvpn-route.json'
        if (-not (Test-Path $journalFile)) {
            $journalFile = Join-Path $runtime 'openvpn-route.json'
        }

        # Step 1: Baseline check
        if (-not (Test-Path $journalFile)) {
            throw "Journal file openvpn-route.json does not exist before crash test."
        }
        $journalBefore = Get-Content $journalFile -Raw | ConvertFrom-Json
        $ownerBefore = $journalBefore.RouteOwnerId
        $genBefore = $journalBefore.Generation

        # Step 2: Hard kill all NetCat processes
        Write-Host ">>> Simulating hard crash: stopping NetCat and child processes..."
        Get-Process -Name NetCat, sing-box, openvpn, xray, winws, TgWsProxy_windows -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2

        # Step 3: Verify journal survived the crash
        $journalSurvived = Test-Path $journalFile

        # Step 4: Record log offset and restart NetCat
        $offset = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }
        Write-Host ">>> Restarting NetCat to test crash recovery..."
        $proc = Start-Process -FilePath $exe -ArgumentList '--autostart' -WindowStyle Hidden -PassThru

        # Wait for recovery and convergence
        $deadline = [datetime]::UtcNow.AddSeconds(45)
        $reachedConverged = $false
        do {
            Start-Sleep -Seconds 1
            if (Test-Path $log) {
                $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
                $stream.Seek($offset, [IO.SeekOrigin]::Begin) | Out-Null
                $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
                $slice = $reader.ReadToEnd()
                $reader.Dispose()
                $stream.Dispose()

                if ($slice -match 'ACTION FinalizeRouting result=ok' -and $slice -match 'phase=Converged') {
                    $reachedConverged = $true
                    break
                }
            }
        } while ([datetime]::UtcNow -lt $deadline)

        # Check journal after restart
        $ownerAfter = ""
        $genAfter = 0
        if (Test-Path $journalFile) {
            $journalAfter = Get-Content $journalFile -Raw | ConvertFrom-Json
            $ownerAfter = $journalAfter.RouteOwnerId
            $genAfter = $journalAfter.Generation
        }

        # Check corporate route
        $ovpnIf = Get-NetIPInterface -InterfaceAlias "NetCat-OpenVPN" -ErrorAction SilentlyContinue
        $routes = if ($ovpnIf) { Get-NetRoute -InterfaceIndex $ovpnIf.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue } else { @() }
        $corpRoute = $routes | Where-Object { $_.DestinationPrefix -eq '10.0.117.0/24' }
        $routesInstalled = ($null -ne $corpRoute)

        $generationIsNew = ($ownerAfter -ne $ownerBefore -and $ownerAfter -ne "")
        $pass = $journalSurvived -and $reachedConverged -and $generationIsNew -and $routesInstalled

        $result = [ordered]@{
            Test = "TEST_14_HARD_CRASH_JOURNAL_CLEANUP"
            JournalSurvivedCrash = $journalSurvived
            ReachedConverged = $reachedConverged
            GenerationIsNew = $generationIsNew
            JournalOwnerBefore = $ownerBefore
            JournalOwnerAfter = $ownerAfter
            JournalGenerationBefore = $genBefore
            JournalGenerationAfter = $genAfter
            RoutesInstalled = $routesInstalled
            CorporateRoute = if ($corpRoute) { "$($corpRoute.DestinationPrefix) via $($corpRoute.NextHop) metric $($corpRoute.RouteMetric)" } else { "NONE" }
            Pass = $pass
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-14-hard-crash-journal-cleanup.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 14 RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\test-14-hard-crash-journal-cleanup.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\test-14-hard-crash-journal-cleanup.json') -Force

} finally {
    Remove-PSSession $s
}
