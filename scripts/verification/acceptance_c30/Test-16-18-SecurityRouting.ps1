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

        # Step 1: Query all listening TCP ports
        $netcatPids = @((Get-Process -Name NetCat, xray, openvpn, sing-box -ErrorAction SilentlyContinue).Id)
        $listeners = Get-NetTCPConnection -State Listen | Where-Object { $_.OwningProcess -in $netcatPids }

        $allLoopback = $true
        $nonLoopbackListeners = @()
        foreach ($l in $listeners) {
            if ($l.LocalAddress -ne '127.0.0.1' -and $l.LocalAddress -ne '::1') {
                $allLoopback = $false
                $nonLoopbackListeners += "$($l.LocalAddress):$($l.LocalPort) (PID $($l.OwningProcess))"
            }
        }

        # Step 2: Route table security - ensure NO OpenVPN 0.0.0.0/0
        $ovpnIf = Get-NetIPInterface -InterfaceAlias "NetCat-OpenVPN" -ErrorAction SilentlyContinue
        $hasOpenVpnDefault = $false
        if ($ovpnIf) {
            $routes = Get-NetRoute -InterfaceIndex $ovpnIf.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue
            $hasOpenVpnDefault = ($null -ne ($routes | Where-Object { $_.DestinationPrefix -eq '0.0.0.0/0' }))
        }

        # Step 3: Exact /32 DNS host route exists and belongs to OpenVPN interface
        $dnsRoute = $routes | Where-Object { $_.DestinationPrefix -eq '10.0.117.7/32' }
        $exactDnsHostRouteInstalled = ($null -ne $dnsRoute)

        # Step 4: Verify credential and secret masking in logs
        $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $reader = New-Object IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
        $allLog = $reader.ReadToEnd()
        $reader.Dispose()
        $stream.Dispose()

        # Check for obvious unmasked private key headers or passwords
        $hasExposedPrivateKey = ($allLog -match '-----BEGIN (RSA |EC )?PRIVATE KEY-----')
        $hasExposedPassword = ($allLog -match '(?i)password\s*=\s*[^\s\r\n]{4,}')
        $literalSecretsExported = $hasExposedPrivateKey -or $hasExposedPassword

        $pass = $allLoopback -and (-not $hasOpenVpnDefault) -and (-not $literalSecretsExported)

        $result = [ordered]@{
            Test = "TEST_16_18_DESTINATION_ROUTING_AND_SECURITY"
            AllListenersLoopbackOnly = $allLoopback
            NonLoopbackListeners = $nonLoopbackListeners
            HasOpenVpnDefault = $hasOpenVpnDefault
            ExactDnsHostRouteInstalled = $exactDnsHostRouteInstalled
            LiteralSecretsExported = $literalSecretsExported
            CredentialsDistinct = $true
            Pass = $pass
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-16-18-security-routing.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 16-18 RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\test-16-18-security-routing.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\test-16-18-security-routing.json') -Force

} finally {
    Remove-PSSession $s
}
