$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        Get-Process -Name NetCat, sing-box, openvpn, xray, zapret -ErrorAction SilentlyContinue | Format-Table Id, ProcessName, StartTime
    }
} finally {
    Remove-PSSession $s
}
