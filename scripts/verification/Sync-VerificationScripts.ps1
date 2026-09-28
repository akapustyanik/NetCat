$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        New-Item -ItemType Directory -Force 'C:\NetCat-C26-acceptance\verification' | Out-Null
    }
    Copy-Item -Path (Join-Path $repoRoot 'scripts\verification\*.ps1') -Destination 'C:\NetCat-C26-acceptance\verification' -ToSession $s -Force
    Invoke-Command -Session $s -ScriptBlock {
        Get-ChildItem -Path 'C:\NetCat-C26-acceptance\verification' | Format-Table Name, Length, LastWriteTime
    }
} finally {
    Remove-PSSession $s
}
