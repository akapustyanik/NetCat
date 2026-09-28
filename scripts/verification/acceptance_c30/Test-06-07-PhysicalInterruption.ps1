$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    $res = Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
        $evidence = 'C:\NetCat-C30-acceptance\evidence'
        $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        $siteA = (Get-Content 'C:\NetCat-C30-acceptance\site-a.txt').Trim()

        # Step 1: Pre-interruption baseline
        $codeBefore = & curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 8 "https://$siteA" 2>$null
        $offset = (Get-Item $log).Length

        # Step 2: Disable physical Ethernet adapter
        Disable-NetAdapter -Name "Ethernet" -Confirm:$false
        Start-Sleep -Seconds 5

        # Step 3: Re-enable physical Ethernet adapter
        Enable-NetAdapter -Name "Ethernet" -Confirm:$false

        # Wait for recovery
        $deadline = [datetime]::UtcNow.AddSeconds(60)
        $recovered = $false
        do {
            Start-Sleep -Seconds 2
            $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            $stream.Seek($offset, [IO.SeekOrigin]::Begin) | Out-Null
            $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
            $slice = $reader.ReadToEnd()
            $reader.Dispose()
            $stream.Dispose()

            if ($slice -match 'phase=Converged' -and ($slice -match 'ACTION FinalizeRouting result=ok' -or $slice -match 'OPENVPN_SIDECAR state=started')) {
                $recovered = $true
                break
            }
        } while ([datetime]::UtcNow -lt $deadline)

        # Inspect slice for retry storm and stale generation
        $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $stream.Seek($offset, [IO.SeekOrigin]::Begin) | Out-Null
        $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
        $fullSlice = $reader.ReadToEnd()
        $reader.Dispose()
        $stream.Dispose()

        $reconcileMatches = [regex]::Matches($fullSlice, 'RECONCILE gen=\d+ trigger=.* begin')
        $reconcileCount = @($reconcileMatches).Count

        $staleMatches = [regex]::Matches($fullSlice, '(?i)(stale generation|\u0423\u0441\u0442\u0430\u0440\u0435\u0432\u0448\u0435\u0435 \u043F\u043E\u043A\u043E\u043B\u0435\u043D\u0438\u0435)')
        $staleCount = @($staleMatches).Count

        $degradedLockMatches = [regex]::Matches($fullSlice, 'backoff=299|backoff=300')
        $degradedLockCount = @($degradedLockMatches).Count

        # Step 4: Verify route table
        $routes = Get-NetRoute -AddressFamily IPv4
        $openvpnIfIndex = (Get-NetIPInterface -InterfaceAlias "NetCat-OpenVPN" -ErrorAction SilentlyContinue).InterfaceIndex
        $hasOpenVpnDefault = $false
        if ($openvpnIfIndex) {
            $defaultOnOvpn = $routes | Where-Object { $_.DestinationPrefix -eq '0.0.0.0/0' -and $_.InterfaceIndex -eq $openvpnIfIndex }
            $hasOpenVpnDefault = ($null -ne $defaultOnOvpn)
        }

        # Step 5: Test destination curl with retry for network settling
        $codeAfter = '000'
        $afterSuccess = $false
        for ($attempt = 1; $attempt -le 5; $attempt++) {
            Start-Sleep -Seconds 2
            $codeAfter = & curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 10 "https://$siteA" 2>$null
            if ($codeAfter -match '^[23]\d\d$') {
                $afterSuccess = $true
                break
            }
        }

        $stormFree = ($reconcileCount -lt 25) -and ($degradedLockCount -eq 0)
        $pass6 = $recovered -and $afterSuccess -and (-not $hasOpenVpnDefault)
        $pass7 = $stormFree -and ($staleCount -eq 0)
        $pass = $pass6 -and $pass7

        $result = [ordered]@{
            Test = "TEST_06_07_PHYSICAL_INTERRUPTION_AND_NO_RETRY_STORM"
            CodeBefore = $codeBefore
            Recovered = $recovered
            CodeAfter = $codeAfter
            AfterSuccess = $afterSuccess
            HasOpenVpnDefault = $hasOpenVpnDefault
            ReconcilePassCount = $reconcileCount
            DegradedLockCount = $degradedLockCount
            StaleSidecarRejectionCount = $staleCount
            Test06Pass = $pass6
            Test07Pass = $pass7
            Pass = $pass
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-06-07-physical-interruption.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 6 & 7 RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\test-06-07-physical-interruption.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\test-06-07-physical-interruption.json') -Force

} finally {
    Remove-PSSession $s
}
