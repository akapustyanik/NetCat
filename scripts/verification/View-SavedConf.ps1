$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        Get-Content 'C:\NetCat-C26-acceptance\saved-openvpn.conf' -TotalCount 40 | Where-Object { $_ -notmatch 'BEGIN|END|[A-Za-z0-9+/=]{40,}' }
    }
} finally {
    Remove-PSSession $s
}
