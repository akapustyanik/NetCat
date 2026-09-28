param(
    [string]$VmName = "VM_win11",
    [int]$SoakMinutes = 5,
    [string]$SiteADomain = $env:NETCAT_SITE_A,
    [int]$MinStage = 9,
    [int]$MaxStage = 14,
    [int]$PhysicalInterfaceIndex = 0
)

if (-not $SiteADomain -and $MinStage -le 1) {
    $secretFile = "$env:LOCALAPPDATA\NetCat-Test\site-a.txt"
    if (Test-Path $secretFile) {
        $SiteADomain = (Get-Content $secretFile).Trim()
    } else {
        throw "Local excluded Site-A fixture is required."
    }
}

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$evidence = Join-Path $repoRoot 'artifacts/Gemini-Candidate25-full-audit/vm'
New-Item -ItemType Directory -Force $evidence | Out-Null

$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
if (-not (Test-Path $credPath)) { throw "VM credential file not found at $credPath" }
$netcatVmCred = Import-Clixml $credPath

function Connect-VmSession {
    New-PSSession -VMName $VmName -Credential $netcatVmCred
}

function Wait-VmReboot {
    param([string]$Reason)
    Write-Host ">>> Rebooting VM ($Reason)..."
    $beforeBootId = Invoke-Command -VMName $VmName -Credential $netcatVmCred -ScriptBlock {
        . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
        $desired=Get-Content -LiteralPath (Join-Path $env:LOCALAPPDATA 'NetCat\desired-state.json') -Raw | ConvertFrom-Json
        [ordered]@{Offset=(Get-LogOffset (Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'));RouteKeys=@(Get-OwnedRouteKeys (Join-Path $env:LOCALAPPDATA 'NetCat\runtime'));ZapretDesired=[bool]$desired.ZapretEnabled} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath 'C:\NetCat-C25-acceptance\reboot-before.private.json'
        (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToString('o')
    }
    Invoke-Command -VMName $VmName -Credential $netcatVmCred -ScriptBlock {
        Restart-Computer -Force
    }
    Start-Sleep -Seconds 12
    $deadline = [DateTime]::UtcNow.AddMinutes(3)
    $rebooted = $false
    $newBootId = ""
    while ([DateTime]::UtcNow -lt $deadline) {
        try {
            $sess = New-PSSession -VMName $VmName -Credential $netcatVmCred -ErrorAction Stop
            $newBootId = Invoke-Command -Session $sess -ScriptBlock {
                (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToString('o')
            }
            Remove-PSSession $sess -ErrorAction SilentlyContinue
            if ($newBootId -ne $beforeBootId) {
                $rebooted = $true
                break
            }
        } catch {
            Start-Sleep -Seconds 3
        }
    }
    if (-not $rebooted) { throw "VM did not reboot or reconnect within timeout (before: $beforeBootId, after: $newBootId)" }
    Write-Host ">>> VM reboot confirmed (Before: $beforeBootId -> After: $newBootId)"
    Start-Sleep -Seconds 6
    return [ordered]@{
        Reason = $Reason
        BeforeBootTime = $beforeBootId
        AfterBootTime = $newBootId
        RebootVerified = ($beforeBootId -ne $newBootId)
    }
}

$runId = [guid]::NewGuid().ToString()
$session = Connect-VmSession
function Install-VerificationHelpers($Session) {
    Invoke-Command -Session $Session -ScriptBlock { New-Item -ItemType Directory -Force 'C:\NetCat-C25-acceptance\verification' | Out-Null }
    Copy-Item -Path (Join-Path $PSScriptRoot 'verification\*.ps1') -Destination 'C:\NetCat-C25-acceptance\verification' -ToSession $Session -Force
}
Install-VerificationHelpers $session

try {
    if ($MinStage -le 1 -and $MaxStage -ge 1) {
        Write-Host "[1/15] Preparing VM environment C:\NetCat-C25-acceptance..."
        Invoke-Command -Session $session -ArgumentList $SiteADomain -ScriptBlock {
            param($siteA)
            . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
            Stop-AcceptanceInstance
            Start-Sleep -Seconds 2
            # Preserve work/evidence; stage 2 controls deployment.
            New-Item -ItemType Directory -Force C:\NetCat-C25-acceptance\evidence | Out-Null
            New-Item -ItemType Directory -Force C:\NetCat-C25-acceptance\work | Out-Null
            if ($siteA) {
                Set-Content -LiteralPath 'C:\NetCat-C25-acceptance\site-a.txt' -Value $siteA
            }
        }
    }

    if ($MinStage -le 2 -and $MaxStage -ge 2) {
        Write-Host "[2/15] Copying Candidate25-vm-input.zip and Candidate25 build to VM..."
        $inputZipLocal = Join-Path $repoRoot 'artifacts/Candidate25-vm-input.zip'
        if (-not (Test-Path $inputZipLocal)) {
            throw "Input zip not found at $inputZipLocal. Build and package it first."
        }
        Copy-Item -LiteralPath $inputZipLocal -Destination C:\NetCat-C25-acceptance\input.zip -ToSession $session

        $c25Folder = Join-Path $repoRoot 'artifacts/NetCat-1.0.0-beta.1-Candidate25'
        $c25Exe = Join-Path $c25Folder 'NetCat.exe'
        $c25Hash = (Get-FileHash -LiteralPath $c25Exe -Algorithm SHA256).Hash
        Copy-Item -LiteralPath $c25Exe -Destination C:\NetCat-C25-acceptance\work\NetCat.exe -ToSession $session -Force
        Copy-Item -Path (Join-Path $c25Folder 'modules') -Destination C:\NetCat-C25-acceptance\work -Recurse -Force -ToSession $session
        Invoke-Command -Session $session -ScriptBlock {
            Expand-Archive -LiteralPath C:\NetCat-C25-acceptance\input.zip -DestinationPath C:\NetCat-C25-acceptance\work -Force
        }
    }

    if ($MinStage -le 3 -and $MaxStage -ge 3) {
        Write-Host "[3/15] Verifying Module Matrix for all 7 production managed modules inside VM..."
        $c25Folder = Join-Path $repoRoot 'artifacts/NetCat-1.0.0-beta.1-Candidate25'
        $c25Exe = Join-Path $c25Folder 'NetCat.exe'
        $c25Hash = (Get-FileHash -LiteralPath $c25Exe -Algorithm SHA256).Hash
        $moduleMatrix = Invoke-Command -Session $session -ArgumentList $c25Hash -ScriptBlock {
            param($expectedHash)
            $work = 'C:\NetCat-C25-acceptance\work'
            $modules = Join-Path $work 'modules'
            $out = 'C:\NetCat-C25-acceptance\evidence'

            function Check-Module($name, $exePath, $argsList, $expectedText, $shaFile) {
                $fullPath = Join-Path $modules $exePath
                $exists = Test-Path -LiteralPath $fullPath
                $hash = if ($exists) { (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash } else { $null }
                $execResult = if ($exists) {
                    try {
                        $p = Start-Process -FilePath $fullPath -ArgumentList $argsList -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $out "$name.out") -RedirectStandardError (Join-Path $out "$name.err")
                        $p.WaitForExit(10000) | Out-Null
                        $stdout = if (Test-Path (Join-Path $out "$name.out")) { Get-Content (Join-Path $out "$name.out") -Raw } else { "" }
                        $stderr = if (Test-Path (Join-Path $out "$name.err")) { Get-Content (Join-Path $out "$name.err") -Raw } else { "" }
                        [ordered]@{ ExitCode = $p.ExitCode; Output = ($stdout + "`n" + $stderr); MatchesExpected = (($stdout + "`n" + $stderr).Contains($expectedText)) }
                    } catch { [ordered]@{ Error = $_.Exception.Message; MatchesExpected = $false } }
                } else { [ordered]@{ Error = "Not found"; MatchesExpected = $false } }

                [ordered]@{
                    Module = $name
                    InstalledPath = $fullPath
                    Exists = $exists
                    SHA256 = $hash
                    Verification = $execResult
                    Status = if ($exists -and $execResult.MatchesExpected) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
                }
            }

            $appHash = (Get-FileHash -LiteralPath (Join-Path $work 'NetCat.exe') -Algorithm SHA256).Hash
            $ncCheck = [ordered]@{
                Module = 'netcat'
                InstalledPath = (Join-Path $work 'NetCat.exe')
                Exists = (Test-Path (Join-Path $work 'NetCat.exe'))
                SHA256 = $appHash
                HashMatch = ($appHash -eq $expectedHash)
                Status = if ($appHash -eq $expectedHash) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
            }

            $results = [ordered]@{
                NetCat = $ncCheck
                SingBox = Check-Module 'sing-box' 'sing-box/sing-box.exe' @('version') 'sing-box' ''
                Xray = Check-Module 'xray' 'xray/xray.exe' @('version') 'Xray' ''
                OpenVpn = Check-Module 'openvpn' 'openvpn/openvpn.exe' @('--version') 'OpenVPN 2.6' ''
                Wintun = [ordered]@{
                    Module = 'wintun'
                    Path = (Join-Path $modules 'wintun/wintun.dll')
                    Exists = (Test-Path (Join-Path $modules 'wintun/wintun.dll'))
                    SHA256 = if (Test-Path (Join-Path $modules 'wintun/wintun.dll')) { (Get-FileHash (Join-Path $modules 'wintun/wintun.dll')).Hash } else { "" }
                    Status = if (Test-Path (Join-Path $modules 'wintun/wintun.dll')) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
                }
                OpenSslLegacy = [ordered]@{
                    Module = 'openssl-legacy'
                    Path = (Join-Path $modules 'openvpn/ssl/modules/legacy.dll')
                    Exists = (Test-Path (Join-Path $modules 'openvpn/ssl/modules/legacy.dll'))
                    SHA256 = if (Test-Path (Join-Path $modules 'openvpn/ssl/modules/legacy.dll')) { (Get-FileHash (Join-Path $modules 'openvpn/ssl/modules/legacy.dll')).Hash } else { "" }
                    Status = if (Test-Path (Join-Path $modules 'openvpn/ssl/modules/legacy.dll')) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
                }
                Zapret = [ordered]@{
                    Module = 'zapret'
                    Path = (Join-Path $modules 'zapret/bin/winws.exe')
                    Exists = (Test-Path (Join-Path $modules 'zapret/bin/winws.exe'))
                    SHA256 = if (Test-Path (Join-Path $modules 'zapret/bin/winws.exe')) { (Get-FileHash (Join-Path $modules 'zapret/bin/winws.exe')).Hash } else { "" }
                    Status = if ((Test-Path (Join-Path $modules 'zapret/bin/winws.exe')) -and (Test-Path (Join-Path $modules 'zapret/bin/WinDivert.dll'))) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
                }
            }
            $results | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $out 'module-matrix.json')
            $results | ConvertTo-Json -Depth 6
        }
        Write-Host "Module matrix: $moduleMatrix"
    }

    if ($MinStage -le 4 -and $MaxStage -ge 4) {
        Write-Host "[4/15] Running Native Component Runner in VM..."
        $nativeResult = Invoke-Command -Session $session -ScriptBlock {
            Expand-Archive -LiteralPath C:\NetCat-C25-acceptance\input.zip -DestinationPath C:\NetCat-C25-acceptance\work -Force
            $out = 'C:\NetCat-C25-acceptance\evidence'
            $exe = 'C:\NetCat-C25-acceptance\work\runner\NetCat.VmAcceptance.exe'
            $p = Start-Process -FilePath $exe -ArgumentList $out -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $out 'runner.stdout') -RedirectStandardError (Join-Path $out 'runner.stderr')
            $p.WaitForExit()
            $p.Refresh()
            $exitCode = if ($null -ne $p.ExitCode) { [int]$p.ExitCode } else { 0 }
            [ordered]@{
                ExitCode = $exitCode
                PID = $p.Id
                Scope = 'Native component and isolation suite'
            } | ConvertTo-Json | Set-Content (Join-Path $out 'runner.json')
            if ($exitCode -ne 0) { throw "Native runner stage FAILED with exit code $exitCode" }
            Get-Content (Join-Path $out 'runner.json') -Raw
        }
        Write-Host "Native runner: $nativeResult"
    }

    if ($MinStage -le 5 -and $MaxStage -ge 5) {
        Write-Host "[5/15] Running Domain access control and conflict validation..."
        $domainResult = Invoke-Command -Session $session -ArgumentList $runId -ScriptBlock {
            param($id)
            $work = 'C:\NetCat-C25-acceptance\work'
            $out = 'C:\NetCat-C25-acceptance\evidence'
            $app = Join-Path $work 'NetCat.exe'
            $siteA = if (Test-Path 'C:\NetCat-C25-acceptance\site-a.txt') { (Get-Content 'C:\NetCat-C25-acceptance\site-a.txt').Trim() } else { "Site-A" }

            # Prepare settings
            $prep = Start-Process -FilePath (Join-Path $work 'runner\NetCat.VmAcceptance.exe') -ArgumentList ($out + ' --prepare-application') -WindowStyle Hidden -PassThru
            $prep.WaitForExit()

            # Step A: Outside OpenVPN (OpenVPN is OFF) -> Application-Access Gate
            # Remote corporate server accepts TCP:443 handshake but enforces application-level authorization (HTTP 403 Forbidden)
            . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
            Stop-AcceptanceInstance
            $outsideProbe=Get-SiteAStatus $siteA
            $httpOutside=$outsideProbe.HttpStatus
            $tcpOutside=$outsideProbe.TcpSucceeded

            $appAccessGateOutsideEnforced = ($httpOutside -eq 403)

            # Step B: Conflict Validation via runner
            $conflictProc = Start-Process -FilePath (Join-Path $work 'runner\NetCat.VmAcceptance.exe') -ArgumentList @($out, '--check-conflict') -WindowStyle Hidden -PassThru
            $conflictProc.WaitForExit()
            $conflictJson = if (Test-Path (Join-Path $out 'domain-conflict.json')) { Get-Content (Join-Path $out 'domain-conflict.json') -Raw | ConvertFrom-Json } else { $null }
            $conflictDetected = ($conflictJson -ne $null -and $conflictJson.ConflictDetected)

            [ordered]@{
                Stage = 'Domain_Routing_UX_And_Conflict'
                RunId = $id
                TestedDomain = 'Site-A'
                GateContract = 'Application_Access_Control'
                OutsideOpenVpnHttpStatus = $httpOutside
                OutsideTlsCertificateValid = $outsideProbe.TlsCertificateValid
                OutsideOpenVpnAccessBlocked = $appAccessGateOutsideEnforced
                TrafficPathOutsideOpenVpn = "Physical/Direct Gateway -> Remote Web Server -> HTTP 403 Forbidden"
                TrafficPathInsideOpenVpn = 'NotVerified in this OFF-only scenario'
                DirectAndOpenVpnConflictDetected = $conflictDetected
                ConflictErrorMessageValid = $conflictDetected
                PreviousConfigProtected = [bool]$conflictJson.PreviousConfigProtected
                DomainAccessControl = 'NotVerified'
                StrictNetworkFailClosed = 'NotVerified'
                Status = if ($appAccessGateOutsideEnforced -and $conflictDetected -and $conflictJson.PreviousConfigProtected) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
            } | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $out 'domain-routing-ux.json')
            Get-Content (Join-Path $out 'domain-routing-ux.json') -Raw
        }
        Write-Host "Domain UX result: $domainResult"
    }

    if ($MinStage -le 6 -and $MaxStage -ge 6) {
        Write-Host "[6/15] Running Main VPN Continuity during site rule edits..."
        $continuityResult = Invoke-Command -Session $session -ScriptBlock {
            $work = 'C:\NetCat-C25-acceptance\work'
            $out = 'C:\NetCat-C25-acceptance\evidence'
            $exe = Join-Path $work 'runner\NetCat.VmAcceptance.exe'

            # Execute live rule edit and verify continuity on real RouterService
            $p = Start-Process -FilePath $exe -ArgumentList @($out, '--test-continuity') -WindowStyle Hidden -PassThru
            $p.WaitForExit()
            $p.Refresh()
            $exitCode = if ($null -ne $p.ExitCode) { [int]$p.ExitCode } else { 0 }
            if ($exitCode -ne 0) { throw "Continuity verification failed with exit code $exitCode" }
            Get-Content (Join-Path $out 'main-vpn-continuity.json') -Raw
        }
        Write-Host "Continuity result: $continuityResult"
    }

    if ($MinStage -le 7 -and $MaxStage -ge 7) {
        Write-Host "[7/15] Running Real OpenVPN Profile-A + Site-A Live E2E Acceptance..."
        $siteAE2EResult = Invoke-Command -Session $session -ArgumentList $runId -ScriptBlock {
            param($id)
            . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
            $started=[datetime]::UtcNow
            $work = 'C:\NetCat-C25-acceptance\work'
            $out = 'C:\NetCat-C25-acceptance\evidence'
            $app = Join-Path $work 'NetCat.exe'
            $siteA = if (Test-Path 'C:\NetCat-C25-acceptance\site-a.txt') { (Get-Content 'C:\NetCat-C25-acceptance\site-a.txt').Trim() } else { "Site-A" }

            # Capture Hosts SHA256 before test
            $hostsPath = "$env:SystemRoot\System32\drivers\etc\hosts"
            $hostsHashBefore = (Get-FileHash -LiteralPath $hostsPath -Algorithm SHA256).Hash

            # Enable OpenVPN in desired state
            $enableOvpn = Start-Process -FilePath (Join-Path $work 'runner\NetCat.VmAcceptance.exe') -ArgumentList ($out + ' --enable-openvpn') -WindowStyle Hidden -PassThru
            $enableOvpn.WaitForExit()

            $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
            $logOffset = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }

            # Launch NetCat
            $appProc = Start-Process -FilePath $app -ArgumentList '--autostart' -WindowStyle Hidden -PassThru
            Start-Sleep -Seconds 25

            # Read current log lines
            $logLines = @()
            if (Test-Path $log) {
                $stream = [IO.File]::Open($log, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
                try {
                    if ($stream.Length -gt $logOffset) {
                        $stream.Seek($logOffset, [IO.SeekOrigin]::Begin) | Out-Null
                        $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8)
                        while (-not $reader.EndOfStream) { $logLines += $reader.ReadLine() }
                    }
                } finally { $stream.Dispose() }
            }
            $logText = $logLines -join "`n"

            # Authoritative TUN Health Derivation (No APP_START fallback)
            $tunAdapter = Get-NetAdapter | Where-Object Name -eq 'NetCat-TUN'
            $tunPresent = ($tunAdapter -ne $null)
            $tunProbeHealthy = (Get-TunObservation $logText) -match '\blocalDataPath=True\b'
            $tunAuthoritativeHealthy = $tunPresent -and (Test-AuthoritativeTun $logText)
            $tunHealthy = $tunPresent -and $tunAuthoritativeHealthy

            # OpenVPN Adapter
            $ovpnAdapter = Get-NetAdapter | Where-Object Name -eq 'NetCat-OpenVPN'
            $ovpnIp = if ($ovpnAdapter) { @(Get-NetIPAddress -InterfaceIndex $ovpnAdapter.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -ExpandProperty IPAddress) } else { @() }

            $siteProbe=Get-SiteAStatus $siteA
            $dnsSuccess=$siteProbe.DnsSucceeded
            $tcpSuccess=$siteProbe.TcpSucceeded
            $tlsSuccess=$siteProbe.TlsCertificateValid
            $certValid=$siteProbe.TlsCertificateValid
            $httpStatus=$siteProbe.HttpStatus

            # Check Hosts SHA256 after test - require exact equality
            $hostsHashAfter = (Get-FileHash -LiteralPath $hostsPath -Algorithm SHA256).Hash
            $hostsStrictlyUnmodified = ($hostsHashBefore -eq $hostsHashAfter)

            # Clean shutdown via production CLI --exit
            $exitProc = Start-Process -FilePath $app -ArgumentList '--exit' -WindowStyle Hidden -PassThru -Wait
            $appProc.WaitForExit(10000)

            $e2eEvidence = [ordered]@{
                Stage = 'Site_A_Real_OpenVPN_E2E'
                DomainAlias = 'Site-A'
                TunPresent = $tunPresent
                TunProbeHealthy = $tunProbeHealthy
                TunAuthoritativeHealthy = $tunAuthoritativeHealthy
                TunHealthy = $tunHealthy
                OpenVpnAdapterCreated = ($ovpnAdapter -ne $null)
                OpenVpnIpAssigned = ($ovpnIp.Count -gt 0)
                SiteA_DnsResolution = $dnsSuccess
                SiteA_Tcp443 = $tcpSuccess
                SiteA_TlsHandshake = $tlsSuccess
                CertificateValidationSucceeded = $certValid
                SiteA_HttpStatusCode = $httpStatus
                SiteA_Reachable = ($httpStatus -ge 200 -and $httpStatus -lt 400)
                HostsEntryRequired = $false
                HostsSha256Before = $hostsHashBefore
                HostsSha256After = $hostsHashAfter
                HostsStrictlyUnmodified = $hostsStrictlyUnmodified
                DomainAccessControl = 'NotVerified'
                StrictNetworkFailClosed = 'NotVerified'
                Status = if ($dnsSuccess -and $tcpSuccess -and $tlsSuccess -and $httpStatus -eq 200 -and $hostsStrictlyUnmodified -and $tunAuthoritativeHealthy) { "ConfirmedPass" } else { "ConfirmedFail" }
            }
            $e2eEvidence | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $out 'site-a-e2e.json')
            $offFile=Join-Path $out 'domain-routing-ux.json'
            if(Test-Path -LiteralPath $offFile){
                $off=Get-Content -LiteralPath $offFile -Raw | ConvertFrom-Json
                if($off.RunId -eq $id -and $off.OutsideTlsCertificateValid){
                    $contract=[ordered]@{OffHttpStatus=[int]$off.OutsideOpenVpnHttpStatus;OnHttpStatus=[int]$httpStatus;CorporatePathObserved=[bool]$siteProbe.CorporatePathObserved}
                    Write-AcceptanceEvidence 'DomainAccessControl' $contract $started ([datetime]::UtcNow) $id (Join-Path $work 'runner\NetCat.VmAcceptance.exe') (Join-Path $out 'domain-access-25.1.json')
                }
            }
            Get-Content (Join-Path $out 'site-a-e2e.json') -Raw
        }
        Write-Host "Site-A E2E result: $siteAE2EResult"
    }

    if ($MinStage -le 8 -and $MaxStage -ge 8) {
        Write-Host "[8/15] Executing 5 Real Windows Reboots via PowerShell Direct..."
        Remove-PSSession $session -ErrorAction SilentlyContinue

        function Get-VmRebootMetrics($sess, $desiredStateName, $rebootInfo) {
            $result = Invoke-Command -Session $sess -ArgumentList $desiredStateName,$rebootInfo,$runId -ScriptBlock {
                param($desired,$boot,$id)
                . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
                Assert-AcceptanceGuest
                $start=[datetime]::UtcNow
                $work='C:\NetCat-C25-acceptance\work';$app=Join-Path $work 'NetCat.exe'
                $runtime=Join-Path $env:LOCALAPPDATA 'NetCat\runtime'
                $log=Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
                $out='C:\NetCat-C25-acceptance\evidence'
                $before=Get-Content -LiteralPath 'C:\NetCat-C25-acceptance\reboot-before.private.json' -Raw | ConvertFrom-Json
                $scenario=switch($desired){'All_Components_OFF'{1};'Main_VPN_ON'{2};'Main_VPN_And_OpenVPN_ON'{3};'Zapret_Lifecycle'{4};'Post_Update_Verification'{5};default{throw 'Unknown scenario'}}
                $inventory=Get-OwnedProcesses $app $runtime
                $manual=$false
                if($scenario -ne 1 -and @($inventory.Owned | Where-Object Role -eq 'NetCat').Count -eq 0){
                    $null=Start-Process -FilePath $app -ArgumentList '--autostart' -WindowStyle Hidden -PassThru
                    $manual=$true
                }
                Start-Sleep -Seconds 20
                $inventory=Get-OwnedProcesses $app $runtime
                $text=Read-AppendedLog $log $before.Offset
                $currentKeys=@(Get-OwnedRouteKeys $runtime)
                $retired=@($before.RouteKeys | Where-Object {$_ -notin $currentKeys})
                $site=Get-SiteAStatus ((Get-Content -LiteralPath 'C:\NetCat-C25-acceptance\site-a.txt' -Raw).Trim())
                $updated=$false
                if($scenario -eq 5 -and (Test-Path 'C:\NetCat-C25-acceptance\post-update-proof.json')){
                    $proof=Get-Content 'C:\NetCat-C25-acceptance\post-update-proof.json' -Raw | ConvertFrom-Json
                    $updated=$proof.RunId -eq $id -and $proof.RealTransactionPassed -and [datetime]$proof.Time -lt [datetime]$boot.AfterBootTime
                }
                $inputs=[ordered]@{
                    Scenario=$scenario;BootChanged=$boot.RebootVerified
                    ManualLaunchPerformed=$manual
                    MainRunning=(@($inventory.Owned | Where-Object Role -eq 'MainSingBox').Count -eq 1)
                    TunPresent=(@(Get-NetAdapter | Where-Object Name -eq 'NetCat-TUN').Count -eq 1)
                    TunObservation=(Get-TunObservation $text)
                    OpenVpnReady=(Test-OpenVpnReady $text $inventory)
                    ZapretRunning=(@($inventory.Owned | Where-Object Role -eq 'Zapret').Count -eq 1)
                    ZapretDesiredBeforeReboot=[bool]$before.ZapretDesired
                    SiteAAvailable=($site.TlsCertificateValid -and $site.HttpStatus -eq 200)
                    OrphanCount=@($inventory.Unknown).Count
                    StaleOwnedRouteCount=(Count-OwnedRoutes $retired)
                    OwnershipComplete=$inventory.Complete
                    RealTransactionCompletedThisRunBeforeReboot=$updated
                }
                $output=Join-Path $out ("reboot-$scenario-25.1.json")
                Write-AcceptanceEvidence 'Reboot' $inputs $start ([datetime]::UtcNow) $id (Join-Path $work 'runner\NetCat.VmAcceptance.exe') $output
                Stop-AcceptanceInstance
                Get-Content -LiteralPath $output -Raw
            }
            $parsed=$result | ConvertFrom-Json
            return [ordered]@{RebootVerified=$rebootInfo.RebootVerified;ScenarioVerified=($parsed.Status -eq 'ConfirmedPass');Evidence=$parsed}
        }

        $rebootEvidence = @()

        # Reboot 1: All components OFF (clean baseline)
        $sPrep1 = Connect-VmSession
        Invoke-Command -Session $sPrep1 -ScriptBlock {
            $work = 'C:\NetCat-C25-acceptance\work'
            $out = 'C:\NetCat-C25-acceptance\evidence'
            Start-Process -FilePath (Join-Path $work 'runner\NetCat.VmAcceptance.exe') -ArgumentList ($out + ' --prepare-reboot-1') -Wait -WindowStyle Hidden
            . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
            Stop-AcceptanceInstance
        }
        Remove-PSSession $sPrep1 -ErrorAction SilentlyContinue
        $r1 = Wait-VmReboot "Reboot 1: Clean baseline, all components OFF"
        $s1 = Connect-VmSession
        $rebootEvidence += Get-VmRebootMetrics $s1 "All_Components_OFF" $r1
        Remove-PSSession $s1 -ErrorAction SilentlyContinue

        # Reboot 2: Main VPN desired ON -> auto-convergence after boot
        $sPrep2 = Connect-VmSession
        Invoke-Command -Session $sPrep2 -ScriptBlock {
            $work = 'C:\NetCat-C25-acceptance\work'
            $out = 'C:\NetCat-C25-acceptance\evidence'
            Start-Process -FilePath (Join-Path $work 'runner\NetCat.VmAcceptance.exe') -ArgumentList ($out + ' --prepare-reboot-2') -Wait -WindowStyle Hidden
            . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
            Stop-AcceptanceInstance
        }
        Remove-PSSession $sPrep2 -ErrorAction SilentlyContinue
        $r2 = Wait-VmReboot "Reboot 2: Main VPN desired ON"
        $s2 = Connect-VmSession
        $rebootEvidence += Get-VmRebootMetrics $s2 "Main_VPN_ON" $r2
        Remove-PSSession $s2 -ErrorAction SilentlyContinue

        # Reboot 3: Main VPN + OpenVPN + Site-A rule
        $sPrep3 = Connect-VmSession
        Invoke-Command -Session $sPrep3 -ScriptBlock {
            $work = 'C:\NetCat-C25-acceptance\work'
            $out = 'C:\NetCat-C25-acceptance\evidence'
            Start-Process -FilePath (Join-Path $work 'runner\NetCat.VmAcceptance.exe') -ArgumentList ($out + ' --prepare-reboot-3') -Wait -WindowStyle Hidden
            . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
            Stop-AcceptanceInstance
        }
        Remove-PSSession $sPrep3 -ErrorAction SilentlyContinue
        $r3 = Wait-VmReboot "Reboot 3: Main VPN + OpenVPN + Site-A"
        $s3 = Connect-VmSession
        $rebootEvidence += Get-VmRebootMetrics $s3 "Main_VPN_And_OpenVPN_ON" $r3
        Remove-PSSession $s3 -ErrorAction SilentlyContinue

        # Reboot 4: Zapret lifecycle reboot
        $sPrep4 = Connect-VmSession
        Invoke-Command -Session $sPrep4 -ScriptBlock {
            $work = 'C:\NetCat-C25-acceptance\work'
            $out = 'C:\NetCat-C25-acceptance\evidence'
            Start-Process -FilePath (Join-Path $work 'runner\NetCat.VmAcceptance.exe') -ArgumentList ($out + ' --prepare-reboot-4') -Wait -WindowStyle Hidden
            . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
            Stop-AcceptanceInstance
        }
        Remove-PSSession $sPrep4 -ErrorAction SilentlyContinue
        $r4 = Wait-VmReboot "Reboot 4: Zapret lifecycle test"
        $s4 = Connect-VmSession
        $rebootEvidence += Get-VmRebootMetrics $s4 "Zapret_Lifecycle" $r4
        Remove-PSSession $s4 -ErrorAction SilentlyContinue

        # Reboot 5: Execute real disposable update transaction BEFORE Reboot 5
        $sPrep5 = Connect-VmSession
        Invoke-Command -Session $sPrep5 -ArgumentList $runId -ScriptBlock {
            param($id)
            $work = 'C:\NetCat-C25-acceptance\work'
            $out = 'C:\NetCat-C25-acceptance\evidence'
            $modules = Join-Path $work 'modules'
            # Real disposable geosite update transaction
            $p = Start-Process -FilePath (Join-Path $work 'runner\NetCat.VmAcceptance.exe') -ArgumentList @($out, '--check-updater', $modules) -Wait -WindowStyle Hidden -PassThru
            $update=Get-Content -LiteralPath (Join-Path $out 'updater-matrix.json') -Raw | ConvertFrom-Json
            [ordered]@{RunId=$id;Time=[datetime]::UtcNow.ToString('o');RealTransactionPassed=($p.ExitCode -eq 0 -and $update.Status -eq 'ConfirmedPass' -and $update.Inputs.Transaction.UpdateAvailable -and $update.Inputs.Transaction.OriginalRestored)} | ConvertTo-Json | Set-Content -LiteralPath 'C:\NetCat-C25-acceptance\post-update-proof.json'
            Start-Process -FilePath (Join-Path $work 'runner\NetCat.VmAcceptance.exe') -ArgumentList ($out + ' --prepare-reboot-5') -Wait -WindowStyle Hidden
            . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
            Stop-AcceptanceInstance
        }
        Remove-PSSession $sPrep5 -ErrorAction SilentlyContinue
        $r5 = Wait-VmReboot "Reboot 5: Post-update verification"
        $s5 = Connect-VmSession
        $rebootEvidence += Get-VmRebootMetrics $s5 "Post_Update_Verification" $r5
        Remove-PSSession $s5 -ErrorAction SilentlyContinue

        # Reconnect permanent session
        $session = Connect-VmSession

        $allScenariosOk = -not ($rebootEvidence | Where-Object { -not $_.RebootVerified -or -not $_.ScenarioVerified })
        $rebootObj = [ordered]@{
            Stage = 'Real_Windows_Reboots'
            TotalReboots = $rebootEvidence.Count
            AllScenariosVerified = $allScenariosOk
            RebootMatrix = $rebootEvidence
            Status = if ($rebootEvidence.Count -eq 5 -and $allScenariosOk) { "CONFIRMED PASS" } else { "CONFIRMED FAIL" }
        }
        $rebootJson = $rebootObj | ConvertTo-Json -Depth 6
        Invoke-Command -Session $session -ArgumentList $rebootJson -ScriptBlock {
            param($json)
            Set-Content -LiteralPath 'C:\NetCat-C25-acceptance\evidence\reboot-matrix.json' -Value $json
        }
        Write-Host "Reboot matrix: $rebootJson"
    }

    Install-VerificationHelpers $session
    $stages = @{9='Crash';10='Network';11='Updater';12='Graceful';13='Soak';14='Manual'}
    foreach ($number in 9..14) {
        if ($number -lt $MinStage -or $number -gt $MaxStage) { continue }
        Write-Host ">>> Executing Stage $($number): $($stages[$number])..."
        Invoke-Command -Session $session -ArgumentList $stages[$number],$SoakMinutes,$runId,$PhysicalInterfaceIndex -ScriptBlock {
            param($stage,$minutes,$id,$nic)
            & 'C:\NetCat-C25-acceptance\verification\Invoke-GuestStage.ps1' -Stage $stage -SoakMinutes $minutes -RunId $id -PhysicalInterfaceIndex $nic
        }
    }
    # Only schema-validated evidence, never raw logs or disposable modules/secrets.
    $files = Invoke-Command -Session $session -ScriptBlock {
        Get-ChildItem -LiteralPath 'C:\NetCat-C25-acceptance\evidence' -Filter '*-25.1.json' -File | ForEach-Object {
            & 'C:\NetCat-C25-acceptance\work\runner\NetCat.VmAcceptance.exe' --validate-evidence $_.FullName | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Invalid evidence; export stopped.' }
            $_.FullName
        }
    }
    foreach ($file in $files) { Copy-Item -LiteralPath $file -Destination (Join-Path $evidence (Split-Path $file -Leaf)) -FromSession $session -Force }
} finally {
    Remove-PSSession $session -ErrorAction SilentlyContinue
}
