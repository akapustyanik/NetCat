param(
    [Parameter(Mandatory)][ValidateSet('Crash','Network','Soak','Updater','Graceful','Manual')][string]$Stage,
    [int]$SoakMinutes = 5,
    [string]$RunId = ([guid]::NewGuid().ToString()),
    [int]$PhysicalInterfaceIndex = 0,
    [string]$WorkDir = 'C:\NetCat-C26-acceptance\work',
    [string]$EvidenceDir = 'C:\NetCat-C26-acceptance\evidence'
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot\Measurements.ps1"
Assert-AcceptanceGuest
$work=$WorkDir; $out=$EvidenceDir
$exe=Join-Path $work 'NetCat.exe'; $runner=Join-Path $work 'runner\NetCat.VmAcceptance.exe'
$runtime=Join-Path $env:LOCALAPPDATA 'NetCat\runtime'; $log=Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
if ((Get-FileHash -LiteralPath $exe).Hash -ne $script:ReleaseHash) { throw 'Immutable release binary identity mismatch.' }
$siteFile=Join-Path (Split-Path $work -Parent) 'site-a.txt'
$siteA=if(Test-Path -LiteralPath $siteFile){(Get-Content -LiteralPath $siteFile -Raw).Trim()}else{''}
New-Item -ItemType Directory -Force $out | Out-Null
$start=[datetime]::UtcNow
$ownershipComplete=$true; $knownParents=@(); $routeKeys=@()
function Capture-State {
    $inventory=Get-OwnedProcesses $exe $runtime $script:knownParents
    $script:knownParents=@($script:knownParents + $inventory.Parents | Sort-Object Identity -Unique)
    $script:ownershipComplete=$script:ownershipComplete -and $inventory.Complete
    $currentKeys=@(Get-OwnedRouteKeys $runtime)
    $script:routeKeys=@($script:routeKeys + $currentKeys | Sort-Object -Unique)
    $text=Read-AppendedLog $log $script:offset
    $tun=@(Get-NetAdapter | Where-Object Name -eq 'NetCat-TUN')
    $ovpn=@($inventory.Owned | Where-Object Role -eq 'OpenVpn')
    $ready=(Test-OpenVpnReady $text $inventory) -and @(Get-NetAdapter | Where-Object Name -eq 'NetCat-OpenVPN').Count -eq 1
    return [pscustomobject]@{ Inventory=$inventory; Text=$text; TunPresent=($tun.Count -eq 1); TunObservation=(Get-TunObservation $text); TunHealthy=(Test-AuthoritativeTun $text); OpenVpnReady=$ready; CurrentKeys=$currentKeys; OwnedRouteCount=(Count-OwnedRoutes $currentKeys) }
}
function Exit-AcceptanceApp {
    $before=Get-OwnedProcesses $exe $runtime $script:knownParents
    $roots=@($before.Owned | Where-Object Role -eq 'NetCat')
    $cli=Start-Process -FilePath $exe -ArgumentList '--exit' -WindowStyle Hidden -PassThru
    if (-not $cli.WaitForExit(15000)) { throw 'Exit CLI timed out; no kill fallback.' }
    $deadline=[datetime]::UtcNow.AddSeconds(20)
    do {
        $after=Get-OwnedProcesses $exe $runtime $script:knownParents
        if (@($after.Owned).Count -eq 0) { break }
        Start-Sleep -Milliseconds 250
    } while([datetime]::UtcNow -lt $deadline)
    return [ordered]@{
        CliExitCode=$cli.ExitCode
        PrimaryProcessExited=(@($after.Owned | Where-Object Role -eq 'NetCat').Count -eq 0)
        ProcessKillUsed=$false # This function has no termination fallback.
        OwnedProcessesRemaining=@($after.Owned).Count
        NetCatTunRemoved=(@(Get-NetAdapter -IncludeHidden | Where-Object Name -eq 'NetCat-TUN').Count -eq 0)
        OpenVpnAdapterRemoved=(@(Get-NetAdapter -IncludeHidden | Where-Object Name -eq 'NetCat-OpenVPN').Count -eq 0)
        OwnedRoutesRemoved=((Count-OwnedRoutes $script:routeKeys) -eq 0)
        OwnershipComplete=($script:ownershipComplete -and $after.Complete)
    }
}

if ($Stage -eq 'Manual') {
    $target='C:\NetCat-C25-manual'
    # Verify an existing manually deployed release, never copy runner/profile files.
    $path=Join-Path $target 'NetCat.exe'; $exists=Test-Path -LiteralPath $path
    $hash=if($exists){(Get-FileHash -LiteralPath $path).Hash}else{''}
    $inputs=[ordered]@{ ExpectedPath=$path; DirectoryExists=(Test-Path -LiteralPath $target); NetCatExeExists=$exists; GuestHash=$hash; ReleaseHash=$script:ReleaseHash; CandidateIdentity=if($hash -eq $script:ReleaseHash){'Candidate25'}else{'Unknown'}; RunningExactPathInstances=@(Get-CimInstance Win32_Process | Where-Object ExecutablePath -eq $path).Count }
} elseif ($Stage -eq 'Updater') {
    $updaterStarted=[datetime]::UtcNow
    & $runner $out --check-updater (Join-Path $work 'modules') | Out-Null
    $raw=Get-Content -LiteralPath (Join-Path $out 'updater-matrix.json') -Raw | ConvertFrom-Json
    if(([datetime]$raw.StartTime).ToUniversalTime() -lt $updaterStarted.AddSeconds(-1)){throw 'Stale updater evidence; current invocation produced no result.'}
    $inputs=$raw.Inputs
} else {
    $initial=Get-OwnedProcesses $exe $runtime
    $knownParents=$initial.Parents
    $routeKeys=@(Get-OwnedRouteKeys $runtime)
    if (@($initial.Owned).Count) {
        $clean=Exit-AcceptanceApp
        if (-not $clean.PrimaryProcessExited -or $clean.OwnedProcessesRemaining -ne 0) { throw 'Existing acceptance app did not exit gracefully.' }
    }
    $mode=if($Stage -eq 'Crash'){'--prepare-crash-test'}else{'--enable-openvpn'}
    & $runner $out $mode | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Desired-state preparation failed.' }
    $script:offset=Get-LogOffset $log
    $primary=Start-Process -FilePath $exe -ArgumentList '--autostart' -WindowStyle Hidden -PassThru
    $deadline=[datetime]::UtcNow.AddSeconds(90)
    do { Start-Sleep -Seconds 1; $state=Capture-State; if($state.TunHealthy -and $state.OpenVpnReady){break} } while([datetime]::UtcNow -lt $deadline)
    $initialHealthy=$state.TunPresent -and $state.TunHealthy -and $state.OpenVpnReady
    if ($Stage -eq 'Graceful') {
        $inputs=Exit-AcceptanceApp
    } elseif ($Stage -eq 'Soak') {
        if ($SoakMinutes -lt 3 -or $SoakMinutes -gt 30) { throw 'Soak must be 3..30 minutes.' }
        $activeRoles=@($state.Inventory.Owned | ForEach-Object Role)
        $samples=@(); $deadline=[datetime]::UtcNow.AddMinutes($SoakMinutes)
        do {
            $state=Capture-State; $roles=[ordered]@{}; $ws=0L; $private=0L; $handles=0; $threads=0
            foreach($role in @('NetCat','MainSingBox','OpenVpnSidecar','Xray','OpenVpn','Zapret')) {
                $p=@($state.Inventory.Owned | Where-Object Role -eq $role)
                if($p.Count -gt 1){$script:ownershipComplete=$false}
                $r=[ordered]@{ Active=($role -in $activeRoles); Alive=($p.Count -eq 1); Pid=0; CreationTime='' }
                if($p.Count -eq 1) {
                    $r.Pid=$p[0].Pid; $r.CreationTime=$p[0].CreationTime
                    try { $native=Get-Process -Id $p[0].Pid -ErrorAction Stop; if([math]::Abs(($native.StartTime.ToUniversalTime()-([datetime]$p[0].CreationTime).ToUniversalTime()).Ticks) -gt 100){throw 'PID reused during measurement'}; $ws+=$native.WorkingSet64; $private+=$native.PrivateMemorySize64; $handles+=$native.HandleCount; $threads+=$native.Threads.Count }
                    catch { $r.Alive=$false }
                }
                $roles[$role]=$r
            }
            $site=Get-SiteAStatus $siteA
            $samples += [ordered]@{ Time=[datetime]::UtcNow.ToString('o'); WorkingSetMb=($ws/1MB); PrivateMemoryMb=($private/1MB); Handles=$handles; Threads=$threads; OwnedProcessCount=@($state.Inventory.Owned).Count; OwnedRouteCount=$state.OwnedRouteCount; TunHealthy=$state.TunHealthy; TunObservation=$state.TunObservation; OpenVpnReady=$state.OpenVpnReady; SiteAAvailable=($site.TlsCertificateValid -and $site.HttpStatus -eq 200); SiteA=$site; Roles=$roles }
            if([datetime]::UtcNow.AddSeconds(30) -lt $deadline){Start-Sleep -Seconds 30}else{break}
        } while([datetime]::UtcNow -lt $deadline)
        $inputs=[ordered]@{ Samples=$samples; OwnershipComplete=$script:ownershipComplete; LifecyclePolicy='No intentional restarts during soak; every identity loss/change is unexpected.' }
        $null=Exit-AcceptanceApp
    } elseif ($Stage -eq 'Crash') {
        $foreignBefore=@($state.Inventory.Foreign); $ledger=[Collections.Generic.List[object]]::new(); $engines=@()
        $activeRoles=@($state.Inventory.Owned | ForEach-Object Role)
        foreach($role in @('MainSingBox','OpenVpnSidecar','Xray','OpenVpn','Zapret')) {
            $state=Capture-State; $targets=@($state.Inventory.Owned | Where-Object Role -eq $role)
            if($targets.Count -gt 1){throw 'Ambiguous owned role.'}
            if($targets.Count -eq 0){
                if($role -in $activeRoles){
                    $engines += [ordered]@{Role=$role;Active=$true;TargetOwned=$false;KillIssued=$false;InitialPid=0;KilledPid=0;InitialIdentity='';RecoveredIdentity='';Recovered=$false;FinalHealthy=$false;RecoveryDurationSeconds=0;StartAttemptsDelta=0;StartAttemptsBefore=0;StartAttemptsAfter=0;OpenVpnProcessRestartCount=0;ExpectedPolicy='Previously active engine must remain available for injection'}
                }else{$engines += [ordered]@{Role=$role;Active=$false;Status='NotApplicable'}}
                continue
            }
            $target=$targets[0]; $crashOffset=Get-LogOffset $log; $crashAt=[datetime]::UtcNow
            $foreignBefore=@($foreignBefore + $state.Inventory.Foreign | Sort-Object Identity -Unique)
            $beforeCounts=Get-LifecycleCounts (Read-AppendedLog $log $script:offset)
            Write-Host ">>> [Crash] Injecting failure into $role (PID $($target.Pid))..."
            Stop-ExactOwnedProcess $target $exe $runtime $ledger
            $identities=[Collections.Generic.HashSet[string]]::new(); $replacement=$null; $healthy=$false
            $deadline=[datetime]::UtcNow.AddSeconds(90)
            do {
                Start-Sleep -Seconds 1; $state=Capture-State
                $p=@($state.Inventory.Owned | Where-Object { $_.Role -eq $role -and $_.Identity -ne $target.Identity })
                foreach($entry in $p){[void]$identities.Add($entry.Identity)}
                $replacement=if($p.Count -eq 1){$p[0]}else{$null}
                $healthy=(Test-AuthoritativeTun (Read-AppendedLog $log $crashOffset)) -and $state.TunPresent -and $state.OpenVpnReady
                if($replacement -and $healthy -and ([datetime]::UtcNow-$crashAt).TotalSeconds -ge 15){break}
            }while([datetime]::UtcNow -lt $deadline)
            Write-Host ">>> [Crash] $role recovered: $([bool]$replacement) (Replacement PID: $(if($replacement){$replacement.Pid}else{0}), Healthy: $healthy)"
            $counts=Get-LifecycleCounts (Read-AppendedLog $log $crashOffset)
            $attempts=if($role -eq 'Xray'){$identities.Count}else{[math]::Max($counts[$role],$identities.Count)}
            $engines += [ordered]@{Role=$role;Active=$true;InitialPid=$target.Pid;InitialIdentity=$target.Identity;Ownership=$target;TargetOwned=(@($ledger | Where-Object Identity -eq $target.Identity).Count -eq 1);KillIssued=(@($ledger | Where-Object Identity -eq $target.Identity).Count -eq 1);KilledPid=$target.Pid;ExpectedPolicy='Recover owned component; no unrelated process termination';Recovered=($null -ne $replacement);RecoveredPid=if($replacement){$replacement.Pid}else{0};RecoveredIdentity=if($replacement){$replacement.Identity}else{''};StartAttemptsBefore=if($role -eq 'Xray'){0}else{$beforeCounts[$role]};StartAttemptsAfter=if($role -eq 'Xray'){$attempts}else{$beforeCounts[$role]+$attempts};StartAttemptsDelta=$attempts;LifecycleStartEvents=if($role -eq 'Xray'){$null}else{$counts[$role]};ObservedNewProcessIdentities=@($identities);OpenVpnProcessRestartCount=if($role -eq 'OpenVpn'){$identities.Count}else{0};OpenVpnSessionReconnectCount=$counts.OpenVpnSessionReconnectCount;LogOffsetBeforeCrash=$crashOffset;RecoveryDurationSeconds=([datetime]::UtcNow-$crashAt).TotalSeconds;FinalHealthy=($healthy -and $null -ne $replacement)}
        }
        $foreignAfter=@((Get-OwnedProcesses $exe $runtime $knownParents).Foreign)
        $exit=Exit-AcceptanceApp
        $inputs=[ordered]@{ Engines=$engines; ForeignMatchingProcessesBefore=$foreignBefore; ForeignMatchingProcessesAfter=$foreignAfter; HarnessExplicitKillTargets=@($ledger.ToArray()); LeftoverOwnedProcessesAfterExit=$exit.OwnedProcessesRemaining; OwnershipComplete=($ownershipComplete -and $exit.OwnershipComplete) }
    } elseif ($Stage -eq 'Network') {
        if($PhysicalInterfaceIndex -le 0){throw 'Explicit disposable guest direct NIC ifIndex required; no first-adapter heuristic.'}
        $nic=@(Get-NetAdapter -IncludeHidden | Where-Object ifIndex -eq $PhysicalInterfaceIndex)
        if($nic.Count -ne 1){throw 'Explicit direct lab NIC not found.'}
        $nic=$nic[0]
        if($nic.Name -like 'NetCat*' -or $nic.InterfaceDescription -match 'Wintun|TAP|Loopback'){throw 'Not a direct lab uplink.'}
        $lossOffset=Get-LogOffset $log; $lossAt=[datetime]::UtcNow; $down=$false; $up=$false
        Write-Host ">>> [Network] Disabling NIC $PhysicalInterfaceIndex ($($nic.Name))..."
        try { $nic | Disable-NetAdapter -Confirm:$false; Start-Sleep -Seconds 7; $down=(Get-NetAdapter -IncludeHidden | Where-Object ifIndex -eq $PhysicalInterfaceIndex).Status -ne 'Up' }
        finally { Get-NetAdapter -IncludeHidden | Where-Object ifIndex -eq $PhysicalInterfaceIndex | Enable-NetAdapter -Confirm:$false }
        Write-Host ">>> [Network] NIC re-enabled (down observed: $down), waiting for recovery..."
        $deadline=[datetime]::UtcNow.AddSeconds(90); $site=$null
        do {
            Start-Sleep -Seconds 2; $state=Capture-State
            $up=(Get-NetAdapter -IncludeHidden | Where-Object ifIndex -eq $PhysicalInterfaceIndex).Status -eq 'Up'
            $site=Get-SiteAStatus $siteA
            if($up -and $state.TunHealthy -and $state.OpenVpnReady -and $site.HttpStatus -eq 200){break}
        } while([datetime]::UtcNow -lt $deadline)
        $text=Read-AppendedLog $log $lossOffset; $counts=Get-LifecycleCounts $text
        $retired=@($routeKeys | Where-Object {$_ -notin $state.CurrentKeys})
        $inputs=[ordered]@{LogOffsetBeforeLoss=$lossOffset;PhysicalLossObserved=($down -and $text -match 'PHYSICAL_NETWORK state=unavailable');PhysicalRecoveryObserved=$up;WaitForPhysicalNetworkObserved=($text -match 'WaitForPhysicalNetwork');RetryEventCount=$counts.RetryEventCount;StartMainRouterAttemptCount=$counts.MainSingBox;StartOpenVpnAttemptCount=$counts.OpenVpn;OpenVpnSidecarStartCount=$counts.OpenVpnSidecar;ReconcileCount=$counts.ReconcileCount;TunPresentAfterRecovery=$state.TunPresent;TunObservation=(Get-TunObservation $text);OpenVpnReadyAfterRecovery=$state.OpenVpnReady;SiteAHttpStatusAfterRecovery=$site.HttpStatus;SiteA=$site;StaleOwnedRouteCount=(Count-OwnedRoutes $retired);RecoveryDurationSeconds=([datetime]::UtcNow-$lossAt).TotalSeconds;OwnershipComplete=$ownershipComplete}
        $null=Exit-AcceptanceApp
    }
}
if($Stage -in @('Crash','Network','Soak','Graceful')){$inputs['InitialHealthy']=$initialHealthy}
$end=[datetime]::UtcNow
Write-AcceptanceEvidence $Stage $inputs $start $end $RunId $runner (Join-Path $out ($Stage.ToLowerInvariant()+'-25.1.json'))
