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

        # Step 1: Connect in G1
        $codeG1 = & curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 8 "https://$siteA" 2>$null
        $g1Success = ($codeG1 -match '^[23]\d\d$')

        # Record log offset
        $offset = (Get-Item $log).Length

        # Step 2: Crash OpenVPN to transition to G2
        $ovpnProc = Get-Process -Name openvpn -ErrorAction SilentlyContinue
        if ($ovpnProc) {
            Stop-Process -Id $ovpnProc.Id -Force
        }

        # Wait for recovery
        $deadline = [datetime]::UtcNow.AddSeconds(45)
        $recovered = $false
        do {
            Start-Sleep -Seconds 1
            $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            $stream.Seek($offset, [IO.SeekOrigin]::Begin) | Out-Null
            $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
            $slice = $reader.ReadToEnd()
            $reader.Dispose()
            $stream.Dispose()

            if ($slice -match 'ACTION FinalizeRouting result=ok' -and $slice -match 'phase=Converged') {
                $recovered = $true
                break
            }
        } while ([datetime]::UtcNow -lt $deadline)

        # Step 3: Connect to the same destination in G2
        Start-Sleep -Seconds 2
        $codeG2 = & curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 8 "https://$siteA" 2>$null
        $g2Success = ($codeG2 -match '^[23]\d\d$')

        $pass = $g1Success -and $recovered -and $g2Success

        $result = [ordered]@{
            Test = "TEST_05_SAME_DESTINATION_ACROSS_OWNERS"
            Destination = $siteA
            G1HttpCode = $codeG1
            G1Success = $g1Success
            RecoveredToG2 = $recovered
            G2HttpCode = $codeG2
            G2Success = $g2Success
            Pass = $pass
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-05-same-destination.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 5: SAME DESTINATION ACROSS OWNERS RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\test-05-same-destination.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\test-05-same-destination.json') -Force

} finally {
    Remove-PSSession $s
}
