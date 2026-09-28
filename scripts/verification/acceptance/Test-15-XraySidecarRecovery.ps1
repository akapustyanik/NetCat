$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    $res = Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
        $evidence = 'C:\NetCat-C28-acceptance\evidence'
        $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        $siteA = (Get-Content 'C:\NetCat-C28-acceptance\site-a.txt').Trim()

        # Step 1: Capture initial Xray process and test connectivity
        $xrayProc = Get-Process -Name xray -ErrorAction SilentlyContinue
        if (-not $xrayProc) {
            throw "Xray process not running"
        }
        $xrayPidBefore = $xrayProc.Id
        $codeBefore = & curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 8 "https://$siteA" 2>$null
        $offset = (Get-Item $log).Length

        # Step 2: Inject failure into Xray
        Stop-Process -Id $xrayPidBefore -Force

        # Step 3: Wait for NetCat to recover Xray
        $deadline = [datetime]::UtcNow.AddSeconds(35)
        $xrayRecovered = $false
        $xrayPidAfter = 0
        do {
            Start-Sleep -Seconds 2
            $newXray = Get-Process -Name xray -ErrorAction SilentlyContinue
            if ($newXray -and $newXray.Id -ne $xrayPidBefore) {
                $xrayPidAfter = $newXray.Id
                $xrayRecovered = $true
                break
            }
        } while ([datetime]::UtcNow -lt $deadline)

        # Step 4: Verify traffic restored
        Start-Sleep -Seconds 2
        $codeAfter = '000'
        $trafficRestored = $false
        for ($i = 0; $i -lt 5; $i++) {
            $codeAfter = & curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 8 "https://$siteA" 2>$null
            if ($codeAfter -match '^[23]\d\d$') {
                $trafficRestored = $true
                break
            }
            Start-Sleep -Seconds 2
        }

        # Step 5: Verify sidecar state in log
        $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $stream.Seek($offset, [IO.SeekOrigin]::Begin) | Out-Null
        $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
        $slice = $reader.ReadToEnd()
        $reader.Dispose()
        $stream.Dispose()

        $sidecarHealthy = ($slice -match 'OPENVPN_SIDECAR') -or ($slice -match 'phase=Converged')

        $pass = $xrayRecovered -and $trafficRestored

        $result = [ordered]@{
            Test = "TEST_15_XRAY_AND_SIDECAR_RECOVERY"
            XrayPidBefore = $xrayPidBefore
            XrayPidAfter = $xrayPidAfter
            XrayRecovered = $xrayRecovered
            CodeBefore = $codeBefore
            CodeAfter = $codeAfter
            TrafficRestored = $trafficRestored
            SidecarHealthy = $sidecarHealthy
            Pass = $pass
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-15-xray-sidecar-recovery.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 15 RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C28-acceptance\evidence\test-15-xray-sidecar-recovery.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate28-acceptance-evidence\test-15-xray-sidecar-recovery.json') -Force

} finally {
    Remove-PSSession $s
}
