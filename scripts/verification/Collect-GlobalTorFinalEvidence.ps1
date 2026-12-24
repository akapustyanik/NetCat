param(
    [string]$VmName='VM11',
    [string]$CredentialPath="$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml"
)
$ErrorActionPreference='Stop'
$projectRoot=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$evidence=Join-Path $projectRoot 'artifacts\NETCAT_20261105'
$guestRoot='C:\NetCat-Audit\20261103'
$session=New-PSSession -VMName $VmName -Credential (Import-Clixml -LiteralPath $CredentialPath)
try {
    $result=Invoke-Command -Session $session -ScriptBlock {
        param($root)
        $busy=@(Get-Process NetCat,testhost,dotnet,tor,lyrebird,conjure,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue)
        if($busy.Count){throw 'Final evidence requires an idle VM; no processes will be stopped.'}
        $artifacts=Join-Path $root 'baseline\artifacts'
        $switch=Get-ChildItem -LiteralPath $artifacts -Filter 'builtin-tor-vpn-switch-*.json' | Sort-Object LastWriteTime -Descending | Where-Object {
            @((Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json).Switches).Count -eq 100
        } | Select-Object -First 1
        if(-not $switch){throw 'No complete 100-switch result exists.'}
        $stress=Get-Content -LiteralPath $switch.FullName -Raw | ConvertFrom-Json
        if(@($stress.Switches | Where-Object {-not $_.PayloadConfirmed -or -not $_.TorProcessPreserved}).Count){throw 'A switch failed payload or Tor process preservation.'}
        if(-not $stress.PhysicalInterfaceConfirmed){throw 'No physical Tor egress evidence.'}
        $both=Get-ChildItem -LiteralPath $artifacts -Filter 'builtin-tor-vpn-both-*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if(-not $both){throw 'No both-server payload result exists.'}
        $payload=Get-Content -LiteralPath $both.FullName -Raw | ConvertFrom-Json
        if(@($payload.Results).Count -ne 2 -or @($payload.Results | Where-Object {-not $_.Success -or -not $_.UploadSuccess}).Count){throw 'Both-server payload result did not pass.'}
        $destination=Join-Path $root 'incident-targeted'
        Copy-Item -LiteralPath $switch.FullName -Destination "$destination\final-100-switches.json" -Force
        Copy-Item -LiteralPath $both.FullName -Destination "$destination\final-both-vpn-payload.json" -Force
        $status=& curl.exe -q --noproxy '*' --silent --output NUL --write-out '%{http_code}' --max-time 15 'https://www.gstatic.com/generate_204'
        $curlExit=$LASTEXITCODE
        [pscustomobject]@{
            Time=(Get-Date).ToString('o')
            ComputerName=$env:COMPUTERNAME
            RemainingRuntimeCount=$busy.Count
            DirectHttpExit=$curlExit
            DirectHttpStatus="$status"
            ActiveAdapters=@(Get-NetAdapter | Where-Object Status -eq Up | Select-Object Name,ifIndex,InterfaceDescription)
            NetCatAdapters=@(Get-NetAdapter -IncludeHidden | Where-Object Name -like 'NetCat*' | Select-Object Name,Status,ifIndex)
            UdpListeners=@(Get-NetUDPEndpoint).Count
            StressCount=@($stress.Switches).Count
            StressSource=$switch.Name
            PayloadSource=$both.Name
            PhysicalTorInterfaceConfirmed=[bool]$stress.PhysicalInterfaceConfirmed
        }
    } -ArgumentList $guestRoot
    foreach($name in 'final-100-switches.json','final-both-vpn-payload.json'){
        Copy-Item -LiteralPath "$guestRoot\incident-targeted\$name" -Destination "$evidence\$name" -FromSession $session -Force
    }
    foreach($name in 'global-tor-native-matrix.json','global-ui-responsiveness.json','update-progress-ui.png'){
        Copy-Item -LiteralPath "$guestRoot\baseline\artifacts\$name" -Destination "$evidence\$name" -FromSession $session -Force
    }
    Copy-Item -LiteralPath "$guestRoot\baseline\artifacts\global-tor-ui" -Destination $evidence -FromSession $session -Recurse -Force
    $hostExe=Join-Path 'C:\NetCat' 'NetCat.exe'
    $hostHash=(Get-FileHash -LiteralPath $hostExe).Hash
    $expectedHostHash='8DF1C0E18A24D39E42BCB87A59A5FEDF03A3459D2E75F40D306657D551088ED1'
    $result | Add-Member -NotePropertyName InstalledHostExeUnchanged -NotePropertyValue ($hostHash -eq $expectedHostHash)
    $result | Select-Object Time,ComputerName,RemainingRuntimeCount,DirectHttpExit,DirectHttpStatus,ActiveAdapters,NetCatAdapters,UdpListeners,StressCount,StressSource,PayloadSource,PhysicalTorInterfaceConfirmed,InstalledHostExeUnchanged | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$evidence\final-vm-state.json" -Encoding UTF8
    if($result.DirectHttpExit -ne 0 -or $result.DirectHttpStatus -ne '204' -or $hostHash -ne $expectedHostHash){throw 'Final direct control or unchanged host EXE verification failed.'}
    $result | Select-Object RemainingRuntimeCount,DirectHttpStatus,UdpListeners,StressCount,PhysicalTorInterfaceConfirmed,InstalledHostExeUnchanged
} finally {Remove-PSSession $session}
