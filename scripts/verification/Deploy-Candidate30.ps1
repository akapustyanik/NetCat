$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$c30Dir = Join-Path $repoRoot 'artifacts\NetCat-1.0.0-beta.1-Candidate30'
$c30Exe = Join-Path $c30Dir 'NetCat.exe'
$expectedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $c30Exe).Hash
Write-Host "Expected Candidate30 SHA256: $expectedHash"

$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        # Terminate any running acceptance NetCat processes first
        Get-Process -Name "NetCat", "sing-box", "openvpn", "xray", "winws", "TgWsProxy_windows" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2

        $targetDir = 'C:\NetCat-C30-acceptance'
        $workDir = Join-Path $targetDir 'work'
        $evidenceDir = Join-Path $targetDir 'evidence'
        New-Item -ItemType Directory -Force $workDir | Out-Null
        New-Item -ItemType Directory -Force $evidenceDir | Out-Null
        
        # Check if site-a exists in older acceptance folder
        $oldSiteA = 'C:\NetCat-C28-acceptance\site-a.txt'
        if (-not (Test-Path $oldSiteA)) { $oldSiteA = 'C:\NetCat-C27-acceptance\site-a.txt' }
        if (-not (Test-Path $oldSiteA)) { $oldSiteA = 'C:\NetCat-C26-acceptance\site-a.txt' }
        if (-not (Test-Path $oldSiteA)) { $oldSiteA = 'C:\NetCat-C25-acceptance\site-a.txt' }
        $newSiteA = Join-Path $targetDir 'site-a.txt'
        if ((Test-Path $oldSiteA) -and -not (Test-Path $newSiteA)) {
            Copy-Item $oldSiteA $newSiteA -Force
        }

        # Copy runner if available from C28
        $runnerSrc = 'C:\NetCat-C28-acceptance\work\runner'
        $runnerDst = Join-Path $workDir 'runner'
        if ((Test-Path $runnerSrc) -and -not (Test-Path $runnerDst)) {
            Copy-Item -Path $runnerSrc -Destination $runnerDst -Recurse -Force
        }
    }

    Write-Host "Copying NetCat.exe to guest..."
    Copy-Item -LiteralPath $c30Exe -Destination 'C:\NetCat-C30-acceptance\work\NetCat.exe' -ToSession $s -Force

    Write-Host "Copying modules directory to guest..."
    Copy-Item -Path (Join-Path $c30Dir 'modules') -Destination 'C:\NetCat-C30-acceptance\work' -Recurse -Force -ToSession $s

    # Verify guest hash
    $guestResult = Invoke-Command -Session $s -ScriptBlock {
        $exe = 'C:\NetCat-C30-acceptance\work\NetCat.exe'
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash
        $verInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
        [ordered]@{
            GuestExe = $exe
            GuestHash = $hash
            ProductVersion = $verInfo.ProductVersion
            FileVersion = $verInfo.FileVersion
            ModulesCount = (Get-ChildItem -Path 'C:\NetCat-C30-acceptance\work\modules' -Recurse -File).Count
            SiteAExists = Test-Path 'C:\NetCat-C30-acceptance\site-a.txt'
            RunnerExists = Test-Path 'C:\NetCat-C30-acceptance\work\runner\NetCat.VmAcceptance.exe'
        }
    }

    Write-Host "`n=== GUEST DEPLOYMENT RESULT ==="
    $guestResult | Format-Table -Auto | Out-String | Write-Host

    if ($guestResult.GuestHash -ne $expectedHash) {
        throw "Guest hash mismatch! Expected: $expectedHash, Got: $($guestResult.GuestHash)"
    }
    Write-Host "SUCCESS: Candidate30 deployed and verified on VM_win11."

} finally {
    Remove-PSSession $s
}
