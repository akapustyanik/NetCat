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

        # Step 1: Capture initial PIDs
        $pidsBefore = [ordered]@{
            NetCat = (Get-Process -Name NetCat -ErrorAction SilentlyContinue).Id
            xray = (Get-Process -Name xray -ErrorAction SilentlyContinue).Id
            openvpn = (Get-Process -Name openvpn -ErrorAction SilentlyContinue).Id
        }

        $offset = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }
        $trafficResults = @()
        $allTrafficOk = $true

        # Step 2: 4 intervals of 30 seconds (2 minutes total soak)
        for ($i = 0; $i -lt 4; $i++) {
            $code = & curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 8 "https://$siteA" 2>$null
            $ok = ($code -match '^[23]\d\d$')
            if (-not $ok) { $allTrafficOk = $false }
            $trafficResults += [ordered]@{
                Iteration = $i
                Time = (Get-Date).ToString("HH:mm:ss")
                StatusCode = [int]$code
            }
            if ($i -lt 3) {
                Start-Sleep -Seconds 30
            }
        }

        # Step 3: Check PIDs preserved
        $pidsAfter = [ordered]@{
            NetCat = (Get-Process -Name NetCat -ErrorAction SilentlyContinue).Id
            xray = (Get-Process -Name xray -ErrorAction SilentlyContinue).Id
            openvpn = (Get-Process -Name openvpn -ErrorAction SilentlyContinue).Id
        }

        $pidsPreserved = [ordered]@{
            NetCat = ($pidsBefore.NetCat -eq $pidsAfter.NetCat -and $pidsBefore.NetCat -gt 0)
            xray = ($pidsBefore.xray -eq $pidsAfter.xray -and $pidsBefore.xray -gt 0)
            openvpn = ($pidsBefore.openvpn -eq $pidsAfter.openvpn -and $pidsBefore.openvpn -gt 0)
        }

        # Step 4: Check for degraded events during soak
        $degradedCount = 0
        if (Test-Path $log) {
            $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            $stream.Seek($offset, [IO.SeekOrigin]::Begin) | Out-Null
            $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
            $soakSlice = $reader.ReadToEnd()
            $reader.Dispose()
            $stream.Dispose()

            $degradedCount = ([regex]::Matches($soakSlice, 'phase=Degraded')).Count
        }

        # Check corporate route
        $ovpnIf = Get-NetIPInterface -InterfaceAlias "NetCat-OpenVPN" -ErrorAction SilentlyContinue
        $routes = if ($ovpnIf) { Get-NetRoute -InterfaceIndex $ovpnIf.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue } else { @() }
        $corpRoute = $routes | Where-Object { $_.DestinationPrefix -eq '10.0.117.0/24' }

        $pass = $allTrafficOk -and $pidsPreserved.NetCat -and $pidsPreserved.xray -and $pidsPreserved.openvpn -and ($degradedCount -eq 0)

        $result = [ordered]@{
            Test = "TEST_19_SHORT_SOAK"
            Duration = "2 minutes (4 x 30s intervals)"
            TrafficResults = $trafficResults
            AllTrafficOk = $allTrafficOk
            PidsPreserved = $pidsPreserved
            DegradedCount = $degradedCount
            CorporateRoutePresent = ($null -ne $corpRoute)
            Pass = $pass
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-19-short-soak.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 19 RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\test-19-short-soak.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\test-19-short-soak.json') -Force

} finally {
    Remove-PSSession $s
}
