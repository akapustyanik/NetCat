param(
    [string]$VmName='VM11',
    [string]$CredentialPath="$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml"
)
$ErrorActionPreference='Stop'
$projectRoot=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$source=Join-Path $projectRoot 'src\NetCat.UI\bin\Release\net8.0-windows'
$guestRoot='C:\NetCat-Audit\20261103'
$application="$guestRoot\baseline\src\NetCat.UI\bin\Release\net8.0-windows"
$session=New-PSSession -VMName $VmName -Credential (Import-Clixml -LiteralPath $CredentialPath)
try {
    Invoke-Command -Session $session -ScriptBlock {
        param($folder)
        if(@(Get-Process NetCat,testhost,dotnet,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue).Count){throw 'Guest has active runtime/test processes.'}
        New-Item -ItemType Directory -Path $folder -Force | Out-Null
    } -ArgumentList $application
    $manifest=@()
    foreach($file in Get-ChildItem -LiteralPath $source -File | Where-Object Extension -in '.exe','.dll','.json') {
        Copy-Item -LiteralPath $file.FullName -Destination "$application\$($file.Name)" -ToSession $session -Force
        $manifest+= [pscustomobject]@{Name=$file.Name;Sha256=(Get-FileHash -LiteralPath $file.FullName).Hash}
    }
    $result=Invoke-Command -Session $session -ScriptBlock {
        param($root,$folder,$files)
        foreach($file in $files){if((Get-FileHash -LiteralPath "$folder\$($file.Name)").Hash -ne $file.Sha256){throw 'Guest application differs from the built candidate.'}}
        $env:DOTNET_ROOT="$root\sdk"
        $out="$root\incident-targeted\exe-smoke.out.txt";$err="$root\incident-targeted\exe-smoke.err.txt"
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $process=Start-Process -FilePath "$folder\NetCat.exe" -ArgumentList '--smoke' -WorkingDirectory $folder -WindowStyle Hidden -PassThru -RedirectStandardOutput $out -RedirectStandardError $err
        $handle=$process.Handle
        if(-not $process.WaitForExit(45000)){& taskkill.exe /PID $process.Id /T /F | Out-Null;throw 'Owned smoke application did not exit in 45 seconds.'}
        $process.WaitForExit()
        [pscustomobject]@{ExitCode=$process.ExitCode;Seconds=$watch.Elapsed.TotalSeconds;ApplicationHashesMatched=$true;Mode='isolated --smoke; no network owner or connection restoration';StderrBytes=(Get-Item -LiteralPath $err).Length;RemainingOwnedRuntimeCount=@(Get-Process NetCat,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue).Count}
    } -ArgumentList $guestRoot,$application,$manifest
    $result | Select-Object ExitCode,Seconds,ApplicationHashesMatched,Mode,StderrBytes,RemainingOwnedRuntimeCount | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $projectRoot 'artifacts\NETCAT_20261103\exe-smoke.json') -Encoding UTF8
    $result | Select-Object ExitCode,Seconds,ApplicationHashesMatched,StderrBytes,RemainingOwnedRuntimeCount
    if($result.ExitCode -ne 0 -or $result.RemainingOwnedRuntimeCount -ne 0){throw 'Guest EXE smoke did not pass.'}
} finally {Remove-PSSession $session}
