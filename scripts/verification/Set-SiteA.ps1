$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        'vault.kravt-studio.com' | Set-Content -LiteralPath 'C:\NetCat-C26-acceptance\site-a.txt' -Encoding ASCII
        Write-Host "SiteA written: $(Get-Content 'C:\NetCat-C26-acceptance\site-a.txt')"
    }
} finally {
    Remove-PSSession $s
}
