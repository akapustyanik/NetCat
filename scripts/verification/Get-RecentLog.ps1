$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        $log = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
        Get-Content $log -Tail 50
    }
} finally {
    Remove-PSSession $s
}
