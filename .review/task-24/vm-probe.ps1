# T24 Step 4 - VM11 guest probe (ASCII only; PS 5.1 on guest)
$ErrorActionPreference = 'Continue'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml"
if ((Test-Path -LiteralPath $credPath)) {
    $cred = Import-Clixml -LiteralPath $credPath
    $j0 = Start-Job { param($c) try { $s = New-PSSession -VMName VM11 -Credential $c -ErrorAction Stop; Remove-PSSession $s; 'OK' } catch { 'FAIL' } } -ArgumentList $cred
    $ok = if (Wait-Job $j0 -Timeout 20) { Receive-Job $j0 } else { 'TIMEOUT' }
    Remove-Job $j0 -Force -ErrorAction SilentlyContinue
    if ("$ok".Trim() -ne 'OK') { $cred = $null }
}
if (-not $cred) {
    Write-Host 'CLIXML credential stale/failed - using fresh astra credential'
    $sp = ConvertTo-SecureString '<VM11_PASSWORD>' -AsPlainText -Force
    $cred = New-Object System.Management.Automation.PSCredential('astra', $sp)
}
$job = Start-Job -ScriptBlock {
    param($c)
    Invoke-Command -VMName VM11 -Credential $c -ScriptBlock {
        $r = @{}
        $r.ComputerName = $env:COMPUTERNAME
        $r.User = $env:USERNAME
        $r.CertsCurrentUserMy = @(Get-ChildItem Cert:\CurrentUser\My -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Subject) | priv=$($_.HasPrivateKey) | $($_.Thumbprint) | $($_.NotAfter)" })
        $r.CertsLocalMachineMy = @(Get-ChildItem Cert:\LocalMachine\My -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Subject) | priv=$($_.HasPrivateKey) | $($_.Thumbprint)" })
        $r.Signtool = @(Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue | Select-Object -First 3 -ExpandProperty FullName)
        $br = 'C:\MyNetCat_v1.0\scripts\Build-Release.ps1'
        $r.RepoExists = Test-Path 'C:\MyNetCat_v1.0'
        if (Test-Path -LiteralPath $br) {
            $r.BuildReleaseMtime = (Get-Item -LiteralPath $br).LastWriteTime.ToString('yyyy-MM-dd HH:mm')
            $r.BuildReleaseHasSignRelease = [bool](Select-String -Path $br -Pattern 'Sign-Release' -Quiet -ErrorAction SilentlyContinue)
        }
        foreach ($p in @('C:\Program Files\dotnet\dotnet.exe','C:\NetCat-Audit\20261103\sdk\dotnet.exe','C:\dotnet\dotnet.exe')) {
            $r["dotnet:$p"] = Test-Path -LiteralPath $p
        }
        $r.DotnetVersion = (& 'C:\NetCat-Audit\20261103\sdk\dotnet.exe' --version 2>$null)
        if (-not $r.DotnetVersion) { $r.DotnetVersion = (& 'C:\Program Files\dotnet\dotnet.exe' --version 2>$null) }
        $r.ArtifactsDirs = @(Get-ChildItem 'C:\MyNetCat_v1.0\artifacts' -Directory -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
        $r.NetCatAuditDirs = @(Get-ChildItem 'C:\NetCat-Audit' -Directory -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
        $r.RuntimeProcesses = @(Get-Process NetCat,tor,lyrebird,sing-box,xray,openvpn,winws,testhost -ErrorAction SilentlyContinue | ForEach-Object { "$($_.ProcessName):$($_.Id)" })
        $r.PrivateAudit = Test-Path 'C:\ProgramData\NetCat-Audit-Private'
        $r
    }
} -ArgumentList $cred
if (Wait-Job $job -Timeout 90) {
    Receive-Job $job | Format-List
} else {
    Write-Host 'VM11 PROBE TIMEOUT (90s)'
    Stop-Job $job -ErrorAction SilentlyContinue
}
Remove-Job $job -Force -ErrorAction SilentlyContinue
