param(
    [string]$Run = "tor7-custom-final"
)

$cred = Import-Clixml -LiteralPath "$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml"
Invoke-Command -VMName VM11 -Credential $cred -ScriptBlock {
    param($r)
    $dir = "C:\ProgramData\NetCat-Audit-Private\real-app-$r"
    Write-Host "Directory: $dir"
    if (Test-Path $dir) {
        Get-ChildItem -Path $dir | Select-Object Name, Length | Format-Table
        $failPath = Join-Path $dir "failure-private.txt"
        if (Test-Path $failPath) {
            Write-Host "=== FAILURE-PRIVATE.TXT ==="
            Get-Content $failPath
        }
        $resPath = Join-Path $dir "result-private.json"
        if (Test-Path $resPath) {
            Write-Host "=== RESULT-PRIVATE.JSON ==="
            Get-Content $resPath
        }
    } else {
        Write-Host "Directory does not exist!"
    }
} -ArgumentList $Run
