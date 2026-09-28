$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    $res = Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
        Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
        
        $work = 'C:\NetCat-C30-acceptance\work'
        $evidence = 'C:\NetCat-C30-acceptance\evidence'
        $exe = Join-Path $work 'NetCat.exe'
        $runtime = Join-Path $env:LOCALAPPDATA 'NetCat\runtime'
        $journal = Join-Path $runtime 'openvpn\openvpn-route.json'

        $expectedHash = '756C4B4ED212D4D513E60B8F15B5A68B65711D03FC166A8A9FD7B300C1EB6206'
        $actualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash
        if ($actualHash -ne $expectedHash) { throw "Wrong artifact hash: $actualHash" }

        # Stop existing instances first
        Get-Process -Name NetCat, sing-box, openvpn, xray, winws, TgWsProxy_windows -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2

        $result = [ordered]@{
            Test = 'Candidate30RealUiActions'
            Completed = $false
        }

        function Button($win, $name) {
            $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $name))
        }

        function InvokeButton($btn) {
            if (!$btn) { throw 'Required UI control unavailable' }
            $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        }

        try {
            $p = Start-Process $exe -WindowStyle Hidden -PassThru
            Start-Sleep -Seconds 2
            
            # Signal UI to show via named pipe
            $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', 'NetCat.Show.' + $p.SessionId, [IO.Pipes.PipeDirection]::InOut)
            try {
                $pipe.Connect(10000)
                $pipe.WriteByte(1)
                $buf = [byte[]]::new(1)
                if (!$pipe.ReadAsync($buf, 0, 1).Wait(10000)) { throw 'SHOW timeout' }
            } finally {
                $pipe.Dispose()
            }

            # Find main window
            $deadline = [datetime]::UtcNow.AddSeconds(45)
            $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)
            $window = $null
            $apply = $null
            do {
                $window = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $condition)
                $apply = if ($window) { Button $window ([regex]::Unescape('\u041F\u0440\u0438\u043C\u0435\u043D\u0438\u0442\u044C \u043C\u0430\u0440\u0448\u0440\u0443\u0442\u044B')) }
                if ($apply -and (Test-Path $journal) -and (Get-Process openvpn -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 500
            } while ([datetime]::UtcNow -lt $deadline)

            if (!$apply) { throw 'Apply UI unavailable' }
            $result.RealUiFound = $true

            # Step 1: Same-generation route repair test
            $j = Get-Content $journal -Raw | ConvertFrom-Json
            $prefix = @($j.Prefixes)[0]
            $route = Get-NetRoute -InterfaceIndex $j.InterfaceIndex -DestinationPrefix $prefix -NextHop $j.Gateway -ErrorAction Stop | Where-Object RouteMetric -eq $j.Metric
            if (@($route).Count -ne 1) { throw 'No unambiguous owned route' }

            $beforePid = (Get-Process openvpn).Id
            try {
                # Remove owned route from OS table
                $route | Remove-NetRoute -Confirm:$false -ErrorAction Stop
                Start-Sleep -Seconds 1
                
                # Click Apply button via real UI
                InvokeButton $apply

                # Verify route restored without PID or owner change
                $repairDeadline = [datetime]::UtcNow.AddSeconds(20)
                $restored = $null
                do {
                    Start-Sleep -Milliseconds 500
                    $restored = Get-NetRoute -InterfaceIndex $j.InterfaceIndex -DestinationPrefix $prefix -NextHop $j.Gateway -ErrorAction SilentlyContinue | Where-Object RouteMetric -eq $j.Metric
                    if ($restored) { break }
                } while ([datetime]::UtcNow -lt $repairDeadline)

                $after = Get-Content $journal -Raw | ConvertFrom-Json
                $result.RouteRepair = [bool]$restored
                $result.OpenVpnPidPreserved = ($beforePid -eq (Get-Process openvpn).Id)
                $result.RouteOwnerPreserved = ($j.RouteOwnerId -eq $after.RouteOwnerId)
                $result.ControlRevisionPreserved = ($j.Generation -eq $after.Generation)
            } finally {
                if (!(Get-NetRoute -InterfaceIndex $j.InterfaceIndex -DestinationPrefix $prefix -NextHop $j.Gateway -ErrorAction SilentlyContinue | Where-Object RouteMetric -eq $j.Metric)) {
                    New-NetRoute -InterfaceIndex $j.InterfaceIndex -DestinationPrefix $prefix -NextHop $j.Gateway -RouteMetric $j.Metric -PolicyStore ActiveStore | Out-Null
                }
            }

            # Step 2: OFF during crash recovery
            $beforePid = (Get-Process openvpn).Id
            $turnOff = Button $window ([regex]::Unescape('\u041E\u0442\u043A\u043B\u044E\u0447\u0438\u0442\u044C OpenVPN'))
            if (!$turnOff) { throw 'OpenVPN OFF UI unavailable' }
            
            Stop-Process -Id $beforePid -Force
            InvokeButton $turnOff
            Start-Sleep -Seconds 5

            $result.OffDuringRecoveryLeavesNoProcess = (@(Get-Process openvpn -ErrorAction SilentlyContinue).Count -eq 0)
            $result.OffDuringRecoveryRemovesJournal = !(Test-Path $journal)

            # Step 3: Turn back ON
            $turnOn = Button $window ([regex]::Unescape('\u041F\u043E\u0434\u043A\u043B\u044E\u0447\u0438\u0442\u044C OpenVPN'))
            InvokeButton $turnOn
            $restoreDeadline = [datetime]::UtcNow.AddSeconds(45)
            do {
                Start-Sleep -Seconds 1
                if (Test-Path $journal) { break }
            } while ([datetime]::UtcNow -lt $restoreDeadline)

            $result.OpenVpnRestored = Test-Path $journal
            $result.Pass = $result.RouteRepair -and $result.OpenVpnPidPreserved -and $result.RouteOwnerPreserved -and $result.OffDuringRecoveryLeavesNoProcess -and $result.OpenVpnRestored
            $result.Completed = $true
            $result.Status = if ($result.Pass) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        } catch {
            $result.ErrorType = $_.Exception.GetType().Name
            $result.ErrorMessage = $_.Exception.Message
        } finally {
            $resultJson = $result | ConvertTo-Json -Depth 5
            Set-Content -LiteralPath (Join-Path $evidence 'ui-result.json') -Value $resultJson -Encoding UTF8
        }
        return $result
    }

    Write-Host "=== REAL UI ACCEPTANCE RESULT ==="
    $res | Format-List | Out-String | Write-Host

    Copy-Item -FromSession $s -Path 'C:\NetCat-C30-acceptance\evidence\ui-result.json' -Destination (Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence\ui-result.json') -Force

} finally {
    Remove-PSSession $s
}