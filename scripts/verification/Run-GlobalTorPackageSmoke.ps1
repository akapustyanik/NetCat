param(
    [string]$VmName='VM11',
    [string]$CredentialPath="$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml"
)
$ErrorActionPreference='Stop'
$projectRoot=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$package=Join-Path $projectRoot 'artifacts\NetCat-GlobalTor-TestPackage-20261105-final'
$archive=Join-Path $package 'NetCat-v1.0.6-tor.6-win-x64.zip'
$localExe=Join-Path $projectRoot 'artifacts\NetCat-GlobalTor-20261105-final\NetCat.exe'
$localSignature=Get-AuthenticodeSignature -LiteralPath $localExe
if($localSignature.Status -ne 'Valid'){throw 'Source EXE Authenticode verification failed.'}
$expectedExeHash=(Get-FileHash -LiteralPath $localExe).Hash
$expectedSigner=$localSignature.SignerCertificate.Thumbprint
$guestReviewName='global-review-'+(Get-Date -Format 'yyyyMMdd-HHmmss')
$guestRoot='C:\NetCat-Audit\20261103'
$session=New-PSSession -VMName $VmName -Credential (Import-Clixml -LiteralPath $CredentialPath)
try {
    Invoke-Command -Session $session -ScriptBlock {
        param($root,$reviewName)
        if(@(Get-Process NetCat,testhost,dotnet,tor,lyrebird,conjure,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue).Count){throw 'Guest has active runtime/test processes.'}
        if(Test-Path -LiteralPath "$root\$reviewName"){throw 'Review directory already exists; refusing replacement.'}
        New-Item -ItemType Directory -Path "$root\global-package" -Force | Out-Null
    } -ArgumentList $guestRoot,$guestReviewName
    $hashes=@()
    foreach($name in 'NetCat-v1.0.6-tor.6-win-x64.zip','release-manifest.json','release-manifest.sig') {
        $file=Join-Path $package $name
        Copy-Item -LiteralPath $file -Destination "$guestRoot\global-package\$name" -ToSession $session -Force
        $hashes += [pscustomobject]@{Name=$name;Sha256=(Get-FileHash -LiteralPath $file).Hash}
    }
    $result=Invoke-Command -Session $session -ScriptBlock {
        param($root,$hashes,$reviewName,$expectedHash,$expectedSigner)
        foreach($file in $hashes){if((Get-FileHash -LiteralPath "$root\global-package\$($file.Name)").Hash -ne $file.Sha256){throw 'Copied package hash mismatch.'}}
        $folder="$root\$reviewName"
        Expand-Archive -LiteralPath "$root\global-package\NetCat-v1.0.6-tor.6-win-x64.zip" -DestinationPath $folder
        $exe=Join-Path $folder 'NetCat.exe'
        $signature=Get-AuthenticodeSignature -LiteralPath $exe
        if((Get-FileHash -LiteralPath $exe).Hash -ne $expectedHash -or $signature.SignerCertificate.Thumbprint -ne $expectedSigner){throw 'Extracted EXE differs from the source with verified Authenticode.'}
        # This is an ordinary EXE launch, not an updater trust-installation test.
        # Exact bytes were verified above against the valid source signature;
        # preserve the clean guest certificate stores and report its trust state.
        $out="$root\incident-targeted\global-package-smoke.out.txt"
        $err="$root\incident-targeted\global-package-smoke.err.txt"
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $process=Start-Process -FilePath $exe -ArgumentList '--smoke' -WorkingDirectory $folder -WindowStyle Hidden -PassThru -RedirectStandardOutput $out -RedirectStandardError $err
        $handle=$process.Handle
        if(-not $process.WaitForExit(45000)){& taskkill.exe /PID $process.Id /T /F | Out-Null;throw 'Owned smoke process exceeded 45 seconds.'}
        $process.WaitForExit()
        [pscustomobject]@{
            ExitCode=$process.ExitCode
            Seconds=$watch.Elapsed.TotalSeconds
            PackageHashesMatched=$true
            Authenticode=$signature.Status.ToString()
            AuthenticodeSource='Valid; exact extracted EXE hash and signer matched'
            ExeSha256=(Get-FileHash -LiteralPath $exe).Hash
            Files=@(Get-ChildItem -LiteralPath $folder -File -Recurse).Count
            StderrBytes=(Get-Item -LiteralPath $err).Length
            RemainingRuntimeCount=@(Get-Process NetCat,testhost,dotnet,tor,lyrebird,conjure,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue).Count
            GuestReviewFolder=$folder
            Mode='Self-contained ZIP --smoke; no network owner or connection restoration'
        }
    } -ArgumentList $guestRoot,$hashes,$guestReviewName,$expectedExeHash,$expectedSigner
    $evidence=Join-Path $projectRoot 'artifacts\NETCAT_20261103'
    $result | Select-Object ExitCode,Seconds,PackageHashesMatched,Authenticode,AuthenticodeSource,ExeSha256,Files,StderrBytes,RemainingRuntimeCount,GuestReviewFolder,Mode | ConvertTo-Json | Set-Content -LiteralPath "$evidence\global-package-smoke.json" -Encoding UTF8
    Copy-Item -LiteralPath "$guestRoot\baseline\artifacts\update-progress-ui.png" -Destination "$evidence\update-progress-ui.png" -FromSession $session -Force
    Invoke-Command -Session $session -ScriptBlock {
        param($root)
        Get-ChildItem -LiteralPath "$root\baseline\artifacts" -Filter 'builtin-tor-vpn-switch-*.json' | Sort-Object LastWriteTime -Descending | Select-Object -First 1 | Copy-Item -Destination "$root\incident-targeted\tor-four-switches-result.json"
    } -ArgumentList $guestRoot
    Copy-Item -LiteralPath "$guestRoot\incident-targeted\tor-four-switches-result.json" -Destination "$evidence\tor-four-switches-result.json" -FromSession $session -Force
    $result | Select-Object ExitCode,Seconds,PackageHashesMatched,Authenticode,Files,StderrBytes,RemainingRuntimeCount,GuestReviewFolder
    if($result.ExitCode -ne 0 -or $result.StderrBytes -ne 0 -or $result.RemainingRuntimeCount -ne 0){throw 'Standalone package smoke failed.'}
} finally {Remove-PSSession $session}
