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

        # Step 1: Baseline check
        $ovpnProc = Get-Process -Name openvpn -ErrorAction SilentlyContinue
        if (-not $ovpnProc) {
            throw "OpenVPN process not running"
        }
        $pidBefore = $ovpnProc.Id
        $ovpnIfIndex = (Get-NetIPInterface -InterfaceAlias "NetCat-OpenVPN").InterfaceIndex

        # Check target route
        $destPrefix = "10.0.117.0/24"
        $initialRoute = Get-NetRoute -InterfaceIndex $ovpnIfIndex -DestinationPrefix $destPrefix -AddressFamily IPv4 -ErrorAction SilentlyContinue
        $runner = 'C:\NetCat-C30-acceptance\work\runner\NetCat.VmAcceptance.exe'
        if (-not $initialRoute) {
            # Maybe it wasn't restored from prior step or was deleted; let's trigger a reconcile first to ensure it's there
            & $runner $evidence "--enable-openvpn"
            Start-Sleep -Seconds 4
            $initialRoute = Get-NetRoute -InterfaceIndex $ovpnIfIndex -DestinationPrefix $destPrefix -AddressFamily IPv4 -ErrorAction SilentlyContinue
        }

        # Step 2: Manually remove the route
        Remove-NetRoute -InterfaceIndex $ovpnIfIndex -DestinationPrefix $destPrefix -Confirm:$false -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 1

        # Verify it was removed
        $removed = -not (Get-NetRoute -InterfaceIndex $ovpnIfIndex -DestinationPrefix $destPrefix -AddressFamily IPv4 -ErrorAction SilentlyContinue)

        # Step 3: Trigger Reconcile to repair routes in same generation
        & $runner $evidence "--enable-openvpn"

        # Wait for NetCat reconcile to detect and repair the route
        $deadline = [datetime]::UtcNow.AddSeconds(15)
        $restored = $false
        do {
            Start-Sleep -Seconds 1
            $checkRoute = Get-NetRoute -InterfaceIndex $ovpnIfIndex -DestinationPrefix $destPrefix -AddressFamily IPv4 -ErrorAction SilentlyContinue
            if ($checkRoute) {
                $restored = $true
                break
            }
        } while ([datetime]::UtcNow -lt $deadline)

        # Step 4: Check if OpenVPN PID changed
        $procAfter = Get-Process -Name openvpn -ErrorAction SilentlyContinue
        $pidAfter = if ($procAfter) { $procAfter.Id } else { 0 }
        $pidPreserved = ($pidBefore -eq $pidAfter)

        $pass = $removed -and $restored -and $pidPreserved

        $result = [ordered]@{
            Test = "TEST_10_SAME_GENERATION_ROUTE_REPAIR"
            TargetRoute = $destPrefix
            RouteRemoved = $removed
            RouteRestored = $restored
            PidBefore = $pidBefore
            PidAfter = $pidAfter
            PidPreserved = $pidPreserved
            Pass = $pass
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-10-same-generation-repair.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 10 RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\test-10-same-generation-repair.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\test-10-same-generation-repair.json') -Force

} finally {
    Remove-PSSession $s
}
