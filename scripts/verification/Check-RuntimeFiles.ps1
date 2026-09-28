$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        $runtime = Join-Path $env:LOCALAPPDATA 'NetCat\runtime'
        Get-ChildItem -Path $runtime -File | Format-Table Name, Length, LastWriteTime
        $conf = Join-Path $runtime 'openvpn.conf'
        if (Test-Path $conf) {
            Write-Host "=== OPENVPN.CONF ==="
            Get-Content $conf | Where-Object { $_ -notmatch 'cert|key|<ca>|BEGIN|END|[A-Za-z0-9+/=]{30,}' }
        }
    }
} finally {
    Remove-PSSession $s
}
