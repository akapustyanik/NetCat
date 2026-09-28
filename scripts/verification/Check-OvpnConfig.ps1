$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        $ovpnDir = Join-Path $env:LOCALAPPDATA 'NetCat\runtime\openvpn'
        if (Test-Path $ovpnDir) {
            Get-ChildItem -Path $ovpnDir | Format-Table Name, Length, LastWriteTime
        }
    }
} finally {
    Remove-PSSession $s
}
