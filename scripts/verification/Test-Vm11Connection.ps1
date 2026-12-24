$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml"
if (-not (Test-Path -LiteralPath $credPath)) {
    Write-Host "Credential file missing: $credPath"
    exit 1
}
$cred = Import-Clixml -LiteralPath $credPath
$job = Start-Job -ScriptBlock {
    param($c)
    Invoke-Command -VMName VM11 -Credential $c -ScriptBlock {
        [pscustomobject]@{
            Hostname = $env:COMPUTERNAME
            User = $env:USERNAME
            LeftoverProcesses = @(Get-Process NetCat,tor,lyrebird,sing-box,openvpn,winws -ErrorAction SilentlyContinue).Count
            PrivateFolderExists = Test-Path -LiteralPath 'C:\ProgramData\NetCat-Audit-Private'
        }
    }
} -ArgumentList $cred

if (Wait-Job $job -Timeout 15) {
    $info = Receive-Job $job
    Remove-Job $job -Force
    $info | Format-List
} else {
    Stop-Job $job -ErrorAction SilentlyContinue
    Remove-Job $job -Force -ErrorAction SilentlyContinue
    Write-Host "Timeout connecting to VM11"
    exit 2
}
