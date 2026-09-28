param([string]$VmName='VM_win11',[int]$TimeoutSeconds=180)
$ErrorActionPreference='Stop'
$credential=Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$session=New-PSSession -VMName $VmName -Credential $credential
$runId=[guid]::NewGuid().ToString();$start=[datetime]::UtcNow
$prepared=$false
try {
    Invoke-Command -Session $session -ScriptBlock {New-Item -ItemType Directory -Force 'C:\NetCat-C25-acceptance\verification' | Out-Null}
    Copy-Item -LiteralPath "$PSScriptRoot\verification\Measurements.ps1" -Destination 'C:\NetCat-C25-acceptance\verification\Measurements.ps1' -ToSession $session -Force
    $before=Invoke-Command -Session $session -ScriptBlock {
        . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'; Assert-AcceptanceGuest
        Stop-AcceptanceInstance
        $runner='C:\NetCat-C25-acceptance\work\runner\NetCat.VmAcceptance.exe'
        & $runner 'C:\NetCat-C25-acceptance\evidence' --autostart-prepare | Out-Null
        if($LASTEXITCODE -ne 0){throw 'Autostart preparation blocked.'}
        [pscustomobject]@{Boot=(Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToString('o');Offset=(Get-LogOffset (Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'))}
    }
    $prepared=$true
    Invoke-Command -Session $session -ScriptBlock {Restart-Computer -Force}
    Remove-PSSession $session;$session=$null
    $deadline=[datetime]::UtcNow.AddSeconds($TimeoutSeconds)
    $observed=$null
    do {
        Start-Sleep -Seconds 3
        try {
            if(-not $session){$session=New-PSSession -VMName $VmName -Credential $credential}
            $observed=Invoke-Command -Session $session -ArgumentList $before.Offset -ScriptBlock {
                param($offset)
                . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1';Assert-AcceptanceGuest
                $app='C:\NetCat-C25-acceptance\work\NetCat.exe';$out='C:\NetCat-C25-acceptance\evidence'
                $runner='C:\NetCat-C25-acceptance\work\runner\NetCat.VmAcceptance.exe'
                & $runner $out --autostart-inspect | Out-Null
                $saved=Get-Content -LiteralPath (Join-Path $out 'autostart-state.json') -Raw | ConvertFrom-Json
                $inventory=Get-OwnedProcesses $app (Join-Path $env:LOCALAPPDATA 'NetCat\runtime')
                $roots=@(Get-CimInstance Win32_Process | Where-Object ExecutablePath -eq $app)
                $text=Read-AppendedLog (Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log') $offset
                $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
                $interactive=@(Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" | Where-Object {
                    (Invoke-CimMethod -InputObject $_ -MethodName GetOwnerSid).Sid -eq $sid
                }).Count -gt 0
                [ordered]@{Boot=(Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToString('o');AutostartFeatureSupported=$saved.AutostartFeatureSupported;AutostartConfigured=$saved.AutostartConfigured;ManualLaunchPerformed=$false;NetCatAutoStarted=($roots.Count -gt 0);ExecutablePathMatches=($roots.Count -eq 1);CandidateIdentityMatches=((Get-FileHash -LiteralPath $app).Hash -eq $script:ReleaseHash);DuplicateCount=$roots.Count;DesiredStateRecovered=$saved.DesiredStateRecovered;TunHealthy=(Test-AuthoritativeTun $text);TunObservation=(Get-TunObservation $text);OpenVpnReady=(Test-OpenVpnReady $text $inventory);InteractiveLogonObserved=$interactive}
            }
            if($observed.Boot -ne $before.Boot -and $observed.TunHealthy -and $observed.OpenVpnReady){break}
        } catch { if($session){Remove-PSSession $session -ErrorAction SilentlyContinue};$session=$null }
    }while([datetime]::UtcNow -lt $deadline)
    if(-not $observed){throw 'VM unreachable; autostart NOT VERIFIED. Restore registration via --autostart-restore when accessible.'}
    $observed=$observed | ConvertTo-Json -Depth 10 | ConvertFrom-Json
    $observed | Add-Member -NotePropertyName BootBefore -NotePropertyValue $before.Boot -Force
    $observed | Add-Member -NotePropertyName BootChanged -NotePropertyValue ($observed.Boot -ne $before.Boot) -Force
} finally {
    if($prepared){
        if(-not $session){$session=New-PSSession -VMName $VmName -Credential $credential}
        $restored=Invoke-Command -Session $session -ScriptBlock {
            . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
            try { Stop-AcceptanceInstance } finally {
                & 'C:\NetCat-C25-acceptance\work\runner\NetCat.VmAcceptance.exe' 'C:\NetCat-C25-acceptance\evidence' --autostart-restore | Out-Null
            }
            if($LASTEXITCODE -ne 0){return $false}
            (Get-Content -LiteralPath 'C:\NetCat-C25-acceptance\evidence\autostart-restoration.json' -Raw | ConvertFrom-Json).OriginalSettingRestored
        }
        if($observed){
            $cleanInputs = [ordered]@{}
            foreach ($p in $observed.PSObject.Properties) {
                if ($p.Name -in @('PSComputerName', 'RunspaceId', 'PSShowComputerName')) { continue }
                $cleanInputs[$p.Name] = $p.Value
            }
            $cleanInputs['OriginalSettingRestored'] = [bool](if ($restored -is [bool]) { $restored } else { $restored.value })
            Invoke-Command -Session $session -ArgumentList $cleanInputs,$start,([datetime]::UtcNow),$runId -ScriptBlock {
                param($inputs,$started,$ended,$id)
                . 'C:\NetCat-C25-acceptance\verification\Measurements.ps1'
                Write-AcceptanceEvidence 'Autostart' $inputs $started $ended $id 'C:\NetCat-C25-acceptance\work\runner\NetCat.VmAcceptance.exe' 'C:\NetCat-C25-acceptance\evidence\autostart-25.1.json'
            }
            $destination=Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts\Gemini-Candidate25-full-audit\vm'
            New-Item -ItemType Directory -Force $destination | Out-Null
            Copy-Item -LiteralPath 'C:\NetCat-C25-acceptance\evidence\autostart-25.1.json' -Destination $destination -FromSession $session -Force
        }
    }
    if($session){Remove-PSSession $session}
}
