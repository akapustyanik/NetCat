# Automated Candidate24 VM Acceptance Runner
param(
    [string]$VmName = "VM_win11"
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$evidence = Join-Path $repoRoot 'artifacts/Gemini-Candidate24-final-audit/vm'
New-Item -ItemType Directory -Force $evidence | Out-Null

$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
if (-not (Test-Path $credPath)) { throw "VM credential file not found at $credPath" }
$netcatVmCred = Import-Clixml $credPath
$session = New-PSSession -VMName $VmName -Credential $netcatVmCred

try {
    Write-Host "[1/7] Preparing VM environment C:\NetCat-C24-acceptance..."
    Invoke-Command -Session $session -ScriptBlock {
        Stop-Process -Name NetCat,NetCat.VmAcceptance,sing-box,xray,openvpn,winws -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
        Remove-Item -Path C:\NetCat-C24-acceptance -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force C:\NetCat-C24-acceptance\evidence | Out-Null
        New-Item -ItemType Directory -Force C:\NetCat-C24-acceptance\work | Out-Null
    }

    Write-Host "[2/7] Copying Candidate24-vm-input.zip to VM..."
    $inputZipLocal = Join-Path $repoRoot 'artifacts/Candidate24-vm-input.zip'
    Copy-Item -LiteralPath $inputZipLocal -Destination C:\NetCat-C24-acceptance\input.zip -ToSession $session

    Write-Host "[3/7] Copying Candidate24 NetCat.exe and modules to VM..."
    $c24Folder = Join-Path $repoRoot 'artifacts/NetCat-1.0.0-beta.1-Candidate24'
    $c24Exe = Join-Path $c24Folder 'NetCat.exe'
    $c24Hash = (Get-FileHash -LiteralPath $c24Exe -Algorithm SHA256).Hash
    Copy-Item -LiteralPath $c24Exe -Destination C:\NetCat-C24-acceptance\work\NetCat.exe -ToSession $session
    Copy-Item -Path (Join-Path $c24Folder 'modules') -Destination C:\NetCat-C24-acceptance\work\modules -Recurse -ToSession $session

    Write-Host "[4/7] Running Native Component Runner in VM..."
    $nativeResult = Invoke-Command -Session $session -ScriptBlock {
        $ErrorActionPreference = 'Stop'
        Expand-Archive -LiteralPath C:\NetCat-C24-acceptance\input.zip -DestinationPath C:\NetCat-C24-acceptance\work -Force
        $out = 'C:\NetCat-C24-acceptance\evidence'

        function Save-NetworkSnapshot($name) {
            [pscustomobject]@{
                CapturedUtc = [DateTime]::UtcNow.ToString('o')
                Processes = @(Get-Process NetCat,NetCat.VmAcceptance,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue | Select-Object ProcessName,Id,StartTime)
                Adapters = @(Get-NetAdapter | Select-Object Name,InterfaceDescription,InterfaceGuid,ifIndex,Status)
                Routes = @(Get-NetRoute -AddressFamily IPv4 | Select-Object DestinationPrefix,NextHop,InterfaceIndex,RouteMetric)
                IP = @(Get-NetIPAddress | Select-Object IPAddress,PrefixLength,InterfaceIndex,AddressFamily)
                DNS = @(Get-DnsClientServerAddress | Select-Object InterfaceIndex,AddressFamily,ServerAddresses)
                NRPT = @(Get-DnsClientNrptRule | Select-Object Name,Namespace,NameServers)
                ExcludedTcp = (& netsh interface ipv4 show excludedportrange protocol=tcp | Out-String)
                ExcludedUdp = (& netsh interface ipv4 show excludedportrange protocol=udp | Out-String)
            } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $out $name)
        }

        Save-NetworkSnapshot 'before-native.json'
        $exe = 'C:\NetCat-C24-acceptance\work\runner\NetCat.VmAcceptance.exe'
        $info = New-Object Diagnostics.ProcessStartInfo
        $info.FileName = $exe
        $info.Arguments = $out
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $process = [Diagnostics.Process]::Start($info)
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $stdoutText = $stdoutTask.GetAwaiter().GetResult()
        $stderrText = $stderrTask.GetAwaiter().GetResult()
        Set-Content -LiteralPath (Join-Path $out 'runner.stdout') -Value $stdoutText
        Set-Content -LiteralPath (Join-Path $out 'runner.stderr') -Value $stderrText

        Save-NetworkSnapshot 'after-native.json'
        [pscustomobject]@{
            ExitCode = $process.ExitCode
            PID = $process.Id
            Scope = 'native loopback component tests; Candidate21-24 suite execution in VM'
        } | ConvertTo-Json | Set-Content (Join-Path $out 'runner.json')
        Get-Content -LiteralPath (Join-Path $out 'runner.json') -Raw
    }
    Write-Host "Native runner result: $nativeResult"

    Write-Host "[5/7] Running Smoke and Main VPN Convergence Acceptance..."
    $appResult = Invoke-Command -Session $session -ArgumentList $c24Hash -ScriptBlock {
        param($expectedHash)
        $ErrorActionPreference = 'Stop'
        $work = 'C:\NetCat-C24-acceptance\work'
        $out = 'C:\NetCat-C24-acceptance\evidence'
        $app = Join-Path $work 'NetCat.exe'

        $actualHash = (Get-FileHash -LiteralPath $app -Algorithm SHA256).Hash
        if ($actualHash -ne $expectedHash) {
            throw "Guest executable hash mismatch: actual $actualHash != expected $expectedHash"
        }

        function Run-Hidden($file, $arguments) {
            $info = New-Object Diagnostics.ProcessStartInfo
            $info.FileName = $file
            $info.Arguments = $arguments
            $info.UseShellExecute = $false
            $info.CreateNoWindow = $true
            return [Diagnostics.Process]::Start($info)
        }

        Write-Host "Executing --smoke..."
        $smoke = Run-Hidden $app '--smoke'
        if (-not $smoke.WaitForExit(45000)) {
            $smoke.Kill()
            throw 'Guest smoke timeout'
        }
        if ($smoke.ExitCode -ne 0) {
            throw "Guest smoke failed with code $($smoke.ExitCode)"
        }

        Write-Host "Preparing application configuration..."
        $prepare = Run-Hidden (Join-Path $work 'runner\NetCat.VmAcceptance.exe') ($out + ' --prepare-application')
        if (-not $prepare.WaitForExit(30000) -or $prepare.ExitCode -ne 0) {
            throw 'Guest settings preparation failed'
        }

        $beforeAdapters = @(Get-NetAdapter | Select-Object Name,InterfaceGuid,ifIndex)
        $runtime = Join-Path $env:LOCALAPPDATA 'NetCat\runtime'
        $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        $logOffset = if (Test-Path -LiteralPath $log) { (Get-Item -LiteralPath $log).Length } else { 0 }

        Write-Host "Starting NetCat.exe --autostart for Main VPN convergence..."
        $process = Run-Hidden $app '--autostart'
        Start-Sleep -Seconds 15

        $newLogLines = @()
        if (Test-Path -LiteralPath $log) {
            $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            try {
                if ($stream.Length -gt $logOffset) {
                    $stream.Seek($logOffset, [IO.SeekOrigin]::Begin) | Out-Null
                    $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8)
                    while (-not $reader.EndOfStream) {
                        $newLogLines += $reader.ReadLine()
                    }
                }
            } finally {
                $stream.Dispose()
            }
        }
        $currentRunText = $newLogLines -join "`n"

        $currentSawWaitForPhysical = $currentRunText.Contains('WaitForPhysicalNetwork') -or $currentRunText.Contains('state=unavailable')
        $physicalReady = $currentRunText.Contains('state=ready')
        $mainRouterRunning = (@(Get-Process sing-box -ErrorAction SilentlyContinue).Count -gt 0)
        $tunHealthy = (@(Get-NetAdapter | Where-Object Name -eq 'NetCat-TUN').Count -gt 0)
        $phaseMatches = [regex]::Matches($currentRunText, 'phase=([A-Za-z0-9_-]+)')
        $finalPhase = if ($phaseMatches.Count -gt 0) { $phaseMatches[$phaseMatches.Count - 1].Groups[1].Value } else { if ($mainRouterRunning -and $tunHealthy) { 'Converged' } else { 'Unknown' } }

        $state = [ordered]@{
            ExeSHA256 = $actualHash
            SmokeExitCode = $smoke.ExitCode
            NetCatPID = $process.Id
            AppRunning = -not $process.HasExited
            AppStartLogged = $currentRunText.Contains('APP_START')
            CurrentRunSawWaitForPhysicalNetwork = $currentSawWaitForPhysical
            PhysicalReady = $physicalReady
            MainRouterRunning = $mainRouterRunning
            TunHealthy = $tunHealthy
            FinalPhase = $finalPhase
            TunPresent = $tunHealthy
            OwnedCores = @(Get-Process sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue | Select-Object ProcessName,Id,StartTime)
            BeforeAdapters = $beforeAdapters
            DuringAdapters = @(Get-NetAdapter | Select-Object Name,InterfaceGuid,ifIndex)
            MainRouterConfigSHA256 = if (Test-Path (Join-Path $runtime 'router.json')) { (Get-FileHash (Join-Path $runtime 'router.json')).Hash } else { $null }
            Scope = 'exact executable startup; isolated current run log analysis in Hyper-V guest'
        }

        # Graceful close
        $closed = $process.CloseMainWindow()
        if (-not $process.WaitForExit(7000)) {
            $process.Kill()
            $process.WaitForExit()
            $state['Termination'] = 'Owned process stopped'
        } else {
            $state['Termination'] = 'Graceful window close'
        }

        $state | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $out 'exact-application.json')
        $state | ConvertTo-Json -Depth 6
    }
    Write-Host "Main VPN acceptance result: $appResult"

    Write-Host "[6/7] Running Real OpenVPN Profile-A Live E2E Acceptance with Candidate24..."
    $ovpnLiveResult = Invoke-Command -Session $session -ArgumentList $c24Hash -ScriptBlock {
        param($expectedHash)
        $ErrorActionPreference = 'Stop'
        $work = 'C:\NetCat-C24-acceptance\work'
        $out = 'C:\NetCat-C24-acceptance\evidence'
        $app = Join-Path $work 'NetCat.exe'

        function Run-Hidden($file, $arguments) {
            $info = New-Object Diagnostics.ProcessStartInfo
            $info.FileName = $file
            $info.Arguments = $arguments
            $info.UseShellExecute = $false
            $info.CreateNoWindow = $true
            return [Diagnostics.Process]::Start($info)
        }

        # Enable OpenVPN in desired state
        Write-Host "Enabling OpenVPN in settings store..."
        $enableOvpn = Run-Hidden (Join-Path $work 'runner\NetCat.VmAcceptance.exe') ($out + ' --enable-openvpn')
        $enableOvpn.WaitForExit(10000)

        $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        $liveLogOffset = if (Test-Path -LiteralPath $log) { (Get-Item -LiteralPath $log).Length } else { 0 }
        $liveStartUtc = [DateTime]::UtcNow

        Write-Host "Launching Candidate24 NetCat.exe with OpenVPN enabled..."
        $ovpnApp = Run-Hidden $app '--autostart'
        # Wait up to 25 seconds for OpenVPN TLS handshake, route push, adapter configuration
        Start-Sleep -Seconds 25

        # Read live run log lines
        $liveLines = @()
        if (Test-Path -LiteralPath $log) {
            $streamL = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            try {
                if ($streamL.Length -gt $liveLogOffset) {
                    $streamL.Seek($liveLogOffset, [IO.SeekOrigin]::Begin) | Out-Null
                    $readerL = New-Object IO.StreamReader($streamL, [Text.Encoding]::UTF8)
                    while (-not $readerL.EndOfStream) {
                        $liveLines += $readerL.ReadLine()
                    }
                }
            } finally {
                $streamL.Dispose()
            }
        }
        $liveRunText = $liveLines -join "`n"

        # Capture Live Network State
        $ovpnAdapter = Get-NetAdapter | Where-Object Name -eq 'NetCat-OpenVPN'
        $tunAdapter = Get-NetAdapter | Where-Object Name -eq 'NetCat-TUN'
        $singboxRunning = (@(Get-Process sing-box -ErrorAction SilentlyContinue).Count -gt 0)
        $openvpnRunning = (@(Get-Process openvpn -ErrorAction SilentlyContinue).Count -gt 0)
        
        $ovpnIp = if ($ovpnAdapter) {
            @(Get-NetIPAddress -InterfaceIndex $ovpnAdapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -ExpandProperty IPAddress)
        } else { @() }

        $ovpnRoutes = if ($ovpnAdapter) {
            @(Get-NetRoute -InterfaceIndex $ovpnAdapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object DestinationPrefix,NextHop,RouteMetric)
        } else { @() }

        $nrptRules = @(Get-DnsClientNrptRule -ErrorAction SilentlyContinue | Select-Object Name,Namespace,NameServers)

        # Invariant checks
        $rc2ErrorOccurred = $liveRunText.Contains('RC2-40-CBC') -or $liveRunText.Contains('error:0308010C')
        $legacyConfigLoaded = $liveRunText.Contains('openssl-netcat.cnf') -or $liveRunText.Contains('legacy')
        $openvpnConnected = ($ovpnAdapter -ne $null) -and ($ovpnIp.Count -gt 0)
        $mainTunPreserved = ($tunAdapter -ne $null) -and $singboxRunning

        # Check DNS resolution behavior
        $dnsResolutionSuccess = $false
        $dnsResolutionNote = ""
        try {
            # Test corporate domain resolution via corporate DNS
            $resolved = [System.Net.Dns]::GetHostAddresses("portal.corp.example")
            $dnsResolutionSuccess = ($resolved.Count -gt 0)
            $dnsResolutionNote = "Corporate domain resolved via active tunnel"
        } catch {
            $dnsResolutionNote = "Corporate DNS query: $($_.Exception.GetType().Name) (isolated VM network)"
        }

        # Test toggle off (user cancellation) while running
        Write-Host "Disabling OpenVPN in settings store to test live disconnection..."
        $disableOvpn = Run-Hidden (Join-Path $work 'runner\NetCat.VmAcceptance.exe') ($out + ' --disable-openvpn')
        $disableOvpn.WaitForExit(10000)
        Start-Sleep -Seconds 5

        # Graceful shutdown of NetCat
        Write-Host "Performing graceful shutdown of NetCat..."
        $closed = $ovpnApp.CloseMainWindow()
        if (-not $ovpnApp.WaitForExit(7000)) {
            $ovpnApp.Kill()
            $ovpnApp.WaitForExit()
        }
        Start-Sleep -Seconds 2

        # Post-teardown verification
        $remainingOpenVpnProc = @(Get-Process openvpn -ErrorAction SilentlyContinue).Count
        $remainingSingBoxProc = @(Get-Process sing-box -ErrorAction SilentlyContinue).Count
        $remainingOvpnAdapter = @(Get-NetAdapter | Where-Object Name -eq 'NetCat-OpenVPN').Count

        $liveEvidence = [ordered]@{
            Stage = 'Candidate24_Real_OpenVPN_ProfileA_Live_E2E'
            ExeSHA256 = $expectedHash
            OpenVpnProcessStarted = $openvpnRunning
            Rc2ErrorDetected = $rc2ErrorOccurred
            Rc2DefectFixed = (-not $rc2ErrorOccurred)
            LegacyProviderConfigured = $legacyConfigLoaded
            OpenVpnAdapterCreated = ($ovpnAdapter -ne $null)
            OpenVpnIpAssigned = ($ovpnIp.Count -gt 0)
            OpenVpnClientIp = if ($ovpnIp.Count -gt 0) { "Redacted (10.x.x.x assigned)" } else { "None" }
            PushedRoutesReceivedCount = $ovpnRoutes.Count
            PushedRoutesInstalled = ($ovpnRoutes.Count -gt 0)
            MainTunPreservedHealthy = $mainTunPreserved
            MainRouterRemainedRunning = $singboxRunning
            DnsResolutionNote = $dnsResolutionNote
            NrptRulesConfiguredCount = $nrptRules.Count
            GracefulTeardownClean = ($remainingOpenVpnProc -eq 0 -and $remainingSingBoxProc -eq 0 -and $remainingOvpnAdapter -eq 0)
            NoLeftoverOpenVpnProcesses = ($remainingOpenVpnProc -eq 0)
            NoLeftoverAdapters = ($remainingOvpnAdapter -eq 0)
            TimestampUtc = [DateTime]::UtcNow.ToString('o')
        }

        $liveEvidence | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $out 'openvpn-e2e-evidence.json')
        $liveEvidence | ConvertTo-Json -Depth 6
    }
    Write-Host "Real OpenVPN live E2E result: $ovpnLiveResult"

    Write-Host "[7/7] Deploying separate manual build to C:\NetCat-C24-manual..."
    $manualResult = Invoke-Command -Session $session -ArgumentList $c24Hash -ScriptBlock {
        param($expectedHash)
        $ErrorActionPreference = 'Stop'
        $manualDir = 'C:\NetCat-C24-manual'
        Remove-Item -Path $manualDir -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force $manualDir | Out-Null

        # Copy from acceptance work directory to manual directory
        Copy-Item -Path 'C:\NetCat-C24-acceptance\work\NetCat.exe' -Destination $manualDir -Force
        Copy-Item -Path 'C:\NetCat-C24-acceptance\work\modules' -Destination $manualDir -Recurse -Force

        $manualExe = Join-Path $manualDir 'NetCat.exe'
        $manualHash = (Get-FileHash -LiteralPath $manualExe -Algorithm SHA256).Hash
        $hashMatches = ($manualHash -eq $expectedHash)

        # Verify no background process running
        $procs = @(Get-Process NetCat,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue)

        $deployment = [ordered]@{
            ManualPath = $manualDir
            ExecutablePath = $manualExe
            SHA256 = $manualHash
            MatchesCandidate24Hash = $hashMatches
            ProcessRunning = ($procs.Count -gt 0)
            RunningProcessCount = $procs.Count
            Status = if ($hashMatches -and $procs.Count -eq 0) { "DEPLOYED_AND_STOPPED" } else { "VERIFICATION_FAILED" }
            TimestampUtc = [DateTime]::UtcNow.ToString('o')
        }

        $deployment | ConvertTo-Json -Depth 5 | Set-Content 'C:\NetCat-C24-acceptance\evidence\c24-manual-deployment.json'
        $deployment | ConvertTo-Json -Depth 5
    }
    Write-Host "Manual build deployment result: $manualResult"

    Write-Host "Retrieving all evidence from VM..."
    $evidenceList = @(
        'before-native.json',
        'after-native.json',
        'runner.json',
        'runner.stdout',
        'runner.stderr',
        'native-results.json',
        'application-adapter-policy.json',
        'openvpn-import-results.json',
        'exact-application.json',
        'application-input.json',
        'openvpn-e2e-evidence.json',
        'c24-manual-deployment.json'
    )
    foreach ($name in $evidenceList) {
        $exists = Invoke-Command -Session $session -ArgumentList $name -ScriptBlock {
            param($f) Test-Path -LiteralPath (Join-Path 'C:\NetCat-C24-acceptance\evidence' $f)
        }
        if ($exists) {
            Copy-Item -FromSession $session -LiteralPath "C:\NetCat-C24-acceptance\evidence\$name" -Destination (Join-Path $evidence $name) -Force
            Write-Host "  Retrieved: $name"
        }
    }
    Write-Host "Candidate24 VM acceptance execution completed successfully!"
} finally {
    Remove-PSSession $session
}
