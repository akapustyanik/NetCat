$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        $desiredFile = Join-Path $env:LOCALAPPDATA 'NetCat\desired-state.json'
        if (Test-Path $desiredFile) {
            Write-Host "=== DESIRED STATE ==="
            Get-Content $desiredFile
        } else {
            Write-Host "desired-state.json not found"
        }
        $logFile = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        if (Test-Path $logFile) {
            Write-Host "`n=== RECENT DIAGNOSTIC LOG (LAST 25 LINES) ==="
            Get-Content $logFile -Tail 25
        }
    }
} finally {
    Remove-PSSession $s
}
