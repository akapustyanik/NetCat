$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        $log = 'C:\NetCat-C26-acceptance\standalone-ovpn.log'
        if (Test-Path $log) {
            Get-Content $log
        }
        $err = 'C:\NetCat-C26-acceptance\standalone-ovpn.log.err'
        if (Test-Path $err) {
            Get-Content $err
        }
    }
} finally {
    Remove-PSSession $s
}
