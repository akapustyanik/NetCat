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

        $ethIf = Get-NetIPInterface -InterfaceAlias "Ethernet" -AddressFamily IPv4
        $origEthMetric = $ethIf.InterfaceMetric
        $origAutomaticMetric = $ethIf.AutomaticMetric
        $ovpnIfIndex = (Get-NetIPInterface -InterfaceAlias "NetCat-OpenVPN" -ErrorAction SilentlyContinue).InterfaceIndex

        # ----------------------------------------------------
        # Scenario A: High Physical Metric
        # ----------------------------------------------------
        $scenarioAPass = $false
        $routesDuringHighMetric = $null
        try {
            # Set high metric on physical interface
            Set-NetIPInterface -InterfaceAlias "Ethernet" -InterfaceMetric 20000

            Start-Sleep -Seconds 3

            # Query default routes
            $defRoutesA = Get-NetRoute -DestinationPrefix "0.0.0.0/0" -AddressFamily IPv4 -ErrorAction SilentlyContinue
            $routesDuringHighMetric = $defRoutesA | ForEach-Object { "$($_.InterfaceAlias):$($_.RouteMetric)" }

            $ovpnHasDefaultA = $false
            if ($ovpnIfIndex) {
                $ovpnDefA = $defRoutesA | Where-Object { $_.InterfaceIndex -eq $ovpnIfIndex }
                $ovpnHasDefaultA = ($null -ne $ovpnDefA)
            }

            # Scenario A passes if OpenVPN did NOT install 0.0.0.0/0
            $scenarioAPass = (-not $ovpnHasDefaultA)
        }
        finally {
            # Restore original metric
            if ($origAutomaticMetric -eq 'Enabled') {
                Set-NetIPInterface -InterfaceAlias "Ethernet" -AutomaticMetric Enabled
            } else {
                Set-NetIPInterface -InterfaceAlias "Ethernet" -InterfaceMetric $origEthMetric
            }
            Start-Sleep -Seconds 2
        }

        # ----------------------------------------------------
        # Scenario B: Physical Default Disappearance
        # ----------------------------------------------------
        $scenarioBPass = $false
        $routesDuringDisappearance = $null
        $origDefault = Get-NetRoute -DestinationPrefix "0.0.0.0/0" -InterfaceAlias "Ethernet" -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -First 1

        if ($origDefault) {
            try {
                # Temporarily remove default route
                Remove-NetRoute -DestinationPrefix "0.0.0.0/0" -InterfaceIndex $origDefault.InterfaceIndex -Confirm:$false

                Start-Sleep -Seconds 3

                # Query default routes
                $defRoutesB = Get-NetRoute -DestinationPrefix "0.0.0.0/0" -AddressFamily IPv4 -ErrorAction SilentlyContinue
                $routesDuringDisappearance = if ($defRoutesB) { $defRoutesB | ForEach-Object { "$($_.InterfaceAlias):$($_.RouteMetric)" } } else { @("NONE") }

                $ovpnHasDefaultB = $false
                if ($ovpnIfIndex) {
                    $ovpnDefB = $defRoutesB | Where-Object { $_.InterfaceIndex -eq $ovpnIfIndex }
                    $ovpnHasDefaultB = ($null -ne $ovpnDefB)
                }

                # Scenario B passes if OpenVPN did NOT become system default
                $scenarioBPass = (-not $ovpnHasDefaultB)
            }
            finally {
                # Restore physical default route
                New-NetRoute -DestinationPrefix "0.0.0.0/0" -InterfaceIndex $origDefault.InterfaceIndex -NextHop $origDefault.NextHop -RouteMetric $origDefault.RouteMetric -Confirm:$false -ErrorAction SilentlyContinue
                Start-Sleep -Seconds 2
            }
        } else {
            $scenarioBPass = $true
            $routesDuringDisappearance = @("NO_ETH_DEFAULT_AT_START")
        }

        # Verify restoration
        $restoredDefault = Get-NetRoute -DestinationPrefix "0.0.0.0/0" -InterfaceAlias "Ethernet" -AddressFamily IPv4 -ErrorAction SilentlyContinue

        $pass = $scenarioAPass -and $scenarioBPass -and ($null -ne $restoredDefault)

        $result = [ordered]@{
            Test = "TEST_13_DEFAULT_ROUTE_REGRESSIONS"
            ScenarioAPass = $scenarioAPass
            RoutesDuringHighMetric = $routesDuringHighMetric
            ScenarioBPass = $scenarioBPass
            RoutesDuringDisappearance = $routesDuringDisappearance
            PhysicalDefaultRestored = ($null -ne $restoredDefault)
            Pass = $pass
            Status = if ($pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }

        $resultJson = $result | ConvertTo-Json -Depth 5
        Set-Content -LiteralPath (Join-Path $evidence 'test-13-default-route-regressions.json') -Value $resultJson -Encoding UTF8
        return $result
    }

    Write-Host "=== TEST 13 RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\test-13-default-route-regressions.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\test-13-default-route-regressions.json') -Force

} finally {
    Remove-PSSession $s
}
