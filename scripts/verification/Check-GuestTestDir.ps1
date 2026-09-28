$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        $p = Join-Path $env:LOCALAPPDATA 'NetCat-Test'
        if (Test-Path $p) {
            Get-ChildItem $p | Format-Table Name, Length, LastWriteTime
        }
    }
} finally {
    Remove-PSSession $s
}
