param(
    [ValidateSet('custom','direct','bundled','auto','auto-warm','vpn-over-tor-germany','vpn-over-tor-finland','vpn-only-germany','off-baseline')][string]$Scenario='custom',
    [ValidatePattern('^[a-zA-Z0-9-]{1,70}$')][string]$Run='tor7-real-custom-first',
    [string]$Candidate='artifacts\NetCat-1.0.6-tor.9',
    [string]$GuestRoot='',
    [switch]$Deploy,
    [switch]$Interactive
)
$ErrorActionPreference='Stop'
$projectRoot=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$localCandidate=Join-Path $projectRoot $Candidate
$helper=Join-Path $projectRoot 'tests\NetCat.RealAppAcceptance\bin\Release\net8.0-windows'
$guestRoot=if($GuestRoot){$GuestRoot}elseif($Deploy){"C:\NetCat-Audit\20261125-$Run"}else{'C:\NetCat-Audit\20261125-tor8-real-app'}

$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml"
if (-not (Test-Path -LiteralPath $credPath)) { throw "VM11 credential missing: $credPath" }
$cred = Import-Clixml -LiteralPath $credPath

# F09: Pre-flight connectivity probe with bounded timeout (15s) to prevent host hang
$probeJob = Start-Job -ScriptBlock {
    param($c)
    Invoke-Command -VMName VM11 -Credential $c -ScriptBlock { $env:COMPUTERNAME }
} -ArgumentList $cred

if (-not (Wait-Job $probeJob -Timeout 15)) {
    Stop-Job $probeJob -ErrorAction SilentlyContinue
    Remove-Job $probeJob -Force -ErrorAction SilentlyContinue
    throw 'VM11 PowerShell Direct connectivity probe timed out after 15s.'
}
$vmName = Receive-Job $probeJob
Remove-Job $probeJob -Force -ErrorAction SilentlyContinue
if ($vmName -ne 'WIN-7I3AC7OTADD') { throw "Expected VM11 WIN-7I3AC7OTADD, got: $vmName" }

# V4-09: Pre-flight connectivity probe above bounded (15s); create live PSSession in current runspace
$session = New-PSSession -VMName VM11 -Credential $cred
if (-not $session -or $session.State -ne 'Opened') { throw "Failed to open PSSession to VM11. State: $($session.State)" }

try {
    Invoke-Command -Session $session -ScriptBlock {
        if($env:COMPUTERNAME -ne 'WIN-7I3AC7OTADD'){throw 'Wrong VM.'}
        if(@(Get-Process NetCat,testhost,tor,lyrebird,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue).Count){throw 'VM has active runtime/tests.'}
    }
    if($Deploy){
        $sig=Get-AuthenticodeSignature -LiteralPath (Join-Path $localCandidate 'NetCat.exe')
        if($sig.Status -ne 'Valid'){throw 'Candidate Authenticode invalid.'}
        Invoke-Command -Session $session -ScriptBlock {param($root)if(Test-Path -LiteralPath $root){throw 'Existing immutable deployment.'};New-Item -ItemType Directory -Path $root | Out-Null} -ArgumentList $guestRoot
        Copy-Item -LiteralPath $localCandidate -Destination "$guestRoot\candidate" -ToSession $session -Recurse
        Copy-Item -LiteralPath $helper -Destination "$guestRoot\helper" -ToSession $session -Recurse
        $hash=(Get-FileHash -LiteralPath (Join-Path $localCandidate 'NetCat.exe')).Hash
        Invoke-Command -Session $session -ScriptBlock {param($root,$expected)if((Get-FileHash -LiteralPath "$root\candidate\NetCat.exe").Hash -ne $expected){throw 'EXE copy hash mismatch.'}} -ArgumentList $guestRoot,$hash
    }
    $result=Invoke-Command -Session $session -ScriptBlock {
        param($root,$scenario,$run,$interactive)
        $output=Join-Path 'C:\ProgramData\NetCat-Audit-Private' ('launcher-'+$run)
        if(Test-Path -LiteralPath $output){throw 'Immutable launcher evidence already exists.'}
        New-Item -ItemType Directory -Path $output | Out-Null
        $args=@("$root\helper\NetCat.RealAppAcceptance.dll","$root\candidate\NetCat.exe",$scenario,$run)
        if($interactive){
            $user=(Get-CimInstance Win32_ComputerSystem).UserName
            if(-not $user){
                $explorer=Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" | Select-Object -First 1
                if($explorer){$owner=Invoke-CimMethod -InputObject $explorer -MethodName GetOwner;if($owner.ReturnValue -eq 0){$user=$owner.Domain+'\'+$owner.User}}
            }
            if(-not $user){throw 'No interactive VM user; refusing a session-0 UI test.'}
            $taskName='NetCat-Audit-RealApp-'+$run
            if(Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue){throw 'Existing task name.'}
            $wrapper=Join-Path $output 'launch.ps1'
            $script=@"
`$ErrorActionPreference='Stop'
try {
    & 'C:\NetCat-Audit\20261103\sdk\dotnet.exe' '$root\helper\NetCat.RealAppAcceptance.dll' '$root\candidate\NetCat.exe' '$scenario' '$run' 1> '$output\stdout-private.txt' 2> '$output\stderr-private.txt'
    `$code=`$LASTEXITCODE
} catch { `$_.Exception.ToString() | Set-Content -LiteralPath '$output\stderr-private.txt'; `$code=999 }
`$code | Set-Content -LiteralPath '$output\exit-code.txt'
exit `$code
"@
            $script | Set-Content -LiteralPath $wrapper -Encoding UTF8
            $action=New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-WindowStyle Hidden -NoProfile -ExecutionPolicy Bypass -File `"$wrapper`""
            $principal=New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
            # Audit 2026-12-23: the helper's internal scenario budget is now 20 minutes (the
            # retry envelope of TorService needs ~19 min for two cascade attempts + one retry
            # delay); the task/scheduler limits below must cover it, or the scheduler kills a
            # still-waiting helper. Non-interactive wait below is aligned to the same envelope.
            $settings=New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan -Minutes 23) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
            Register-ScheduledTask -TaskName $taskName -Action $action -Principal $principal -Settings $settings | Out-Null
            try {
                $startedAfter=(Get-Date).AddSeconds(-2)
                Start-ScheduledTask -TaskName $taskName
                $watch=[Diagnostics.Stopwatch]::StartNew()
                while($true){
                    $state=Get-ScheduledTask -TaskName $taskName
                    $info=Get-ScheduledTaskInfo -TaskName $taskName
                    if($info.LastRunTime -ge $startedAfter -and $state.State -ne 'Running' -and $info.LastTaskResult -ne 267009){break}
                    if($watch.Elapsed.TotalMinutes -gt 22){throw 'Interactive real-app deadline exceeded; evidence retained.'}
                    Start-Sleep -Milliseconds 250
                }
                if(Test-Path -LiteralPath "$output\exit-code.txt"){
                    $exit=[int](Get-Content -LiteralPath "$output\exit-code.txt" -Raw).Trim()
                } else {
                    $exit=$info.LastTaskResult
                    $exit | Set-Content -LiteralPath "$output\exit-code.txt"
                }
                return [pscustomobject]@{Run=$run;Scenario=$scenario;ExitCode=$exit;PrivateEvidence="C:\ProgramData\NetCat-Audit-Private\real-app-$run";StderrBytes=$null}
            } finally {
                # F09: Unconditionally remove the owned scheduled task identity
                try { Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue } catch {}
            }
        }
        $process=Start-Process -FilePath 'C:\NetCat-Audit\20261103\sdk\dotnet.exe' -ArgumentList $args -WindowStyle Hidden -PassThru -RedirectStandardOutput "$output\stdout-private.txt" -RedirectStandardError "$output\stderr-private.txt"
        $pinnedHandle=$process.Handle
        if(-not $process.WaitForExit(1380000)){throw 'Real application test exceeded deadline. Inspect owned process state; no broad process kill performed.'}
        $process.WaitForExit()
        [pscustomobject]@{Run=$run;Scenario=$scenario;ExitCode=$process.ExitCode;PrivateEvidence="C:\ProgramData\NetCat-Audit-Private\real-app-$run";StderrBytes=(Get-Item -LiteralPath "$output\stderr-private.txt").Length}
    } -ArgumentList $guestRoot,$Scenario,$Run,([bool]$Interactive)

    # Record evidence locally
    $evidenceDirs = @(
        (Join-Path $projectRoot 'artifacts\NETCAT_V4_FINAL\vm11-evidence'),
        (Join-Path $projectRoot 'artifacts\NETCAT_V3_FINAL\vm11-evidence'),
        (Join-Path $projectRoot 'artifacts\NETCAT_FINAL_INDEPENDENT_AUDIT\vm11-evidence'),
        (Join-Path $projectRoot 'artifacts\NETCAT_RESOURCE_P0_20261105')
    )
    foreach ($dir in $evidenceDirs) {
        if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
        $result | Select-Object Run,Scenario,ExitCode,PrivateEvidence,StderrBytes | ConvertTo-Json | Set-Content -LiteralPath "$dir\$Run.json" -Encoding UTF8
    }

    # Copy full result details from VM
    try {
        $guestJsonPath = "$($result.PrivateEvidence)\result-private.json"
        $rawResult = Invoke-Command -Session $session -ScriptBlock {
            param($p)
            if (Test-Path -LiteralPath $p) { Get-Content -Raw -LiteralPath $p }
        } -ArgumentList $guestJsonPath
        if ($rawResult) {
            foreach ($dir in $evidenceDirs) {
                Set-Content -LiteralPath "$dir\$Run-details.json" -Value $rawResult -Encoding UTF8
            }
        }
    } catch { }

    $result | Select-Object Run,Scenario,ExitCode,StderrBytes
    if($result.ExitCode -ne 0){throw "Real application acceptance failed with exit code $($result.ExitCode); private raw evidence preserved in VM."}
} finally {
    if ($session) { Remove-PSSession $session -ErrorAction SilentlyContinue }
}
