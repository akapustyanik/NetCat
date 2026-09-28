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

        # Step 1: Capture process baseline
        $pidsBefore = [ordered]@{
            NetCat = (Get-Process -Name NetCat -ErrorAction SilentlyContinue).Id
            Xray = (Get-Process -Name xray -ErrorAction SilentlyContinue).Id
            OpenVpn = (Get-Process -Name openvpn -ErrorAction SilentlyContinue).Id
        }

        $codeBefore = & curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 8 "https://$siteA" 2>$null
        $offset = (Get-Item $log).Length

        # Step 2: Trigger repeated apply with identical desired state
        # In NetCat, saving the desired state via SettingsStore triggers Reconcile
        $runner = 'C:\NetCat-C28-acceptance\work\runner\NetCat.VmAcceptance.exe'
        & $runner $evidence "--enable-openvpn"

        # Wait for reconcile pass to process
        Start-Sleep -Seconds 6

        # Step 3: Check processes
        $pidsAfter = [ordered]@{
            NetCat = (Get-Process -Name NetCat -ErrorAction SilentlyContinue).Id
            Xray = (Get-Process -Name xray -ErrorAction SilentlyContinue).Id
            OpenVpn = (Get-Process -Name openvpn -ErrorAction SilentlyContinue).Id
        }

        $pidsPreserved = ($pidsBefore.NetCat -eq $pidsAfter.NetCat) -and `
                          ($pidsBefore.Xray -eq $pidsAfter.Xray) -and `
                          ($pidsBefore.OpenVpn -eq $pidsAfter.OpenVpn)

        # Step 4: Verify connectivity during/after apply
        $codeAfter = & curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 8 "https://$siteA" 2>$null
        $connectivityPreserved = ($codeAfter -match '^[23]\d\d$')

        # Step 5: Check routes not duplicated
        $ovpnIfIndex = (Get-NetIPInterface -InterfaceAlias "NetCat-OpenVPN").InterfaceIndex
        $routes = Get-NetRoute -InterfaceIndex $ovpnIfIndex -AddressFamily IPv4
        $duplicatePrefixes = ($routes | Group-Object DestinationPrefix | Where-Object { $_.Count -gt 1 }).Count

        $pass = $pidsPreserved -and $connectivityPreserved -and ($duplicatePrefixes -eq 0)

        $result = [ordered]@{
            Test = "TEST_11_REPEATED_APPLY"
            PidsBefore = $pidsBefore
            PidsAfter = $pidsAfter
            PidsPreserved = $pidsPreserved
            CodeBefore = $codeBefore
            CodeAfter = $codeAfter
            ConnectivityPreserved = $connectivityPreserved
            DuplicatePrefixes = $duplicatePrefixes
            Pass = $pass
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-11-repeated-apply.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 11 RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C28-acceptance\evidence\test-11-repeated-apply.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate28-acceptance-evidence\test-11-repeated-apply.json') -Force

} finally {
    Remove-PSSession $s
}
