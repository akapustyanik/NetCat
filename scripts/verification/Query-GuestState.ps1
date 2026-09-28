$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        $ncDir = Join-Path $env:LOCALAPPDATA 'NetCat'
        if (Test-Path $ncDir) {
            Get-ChildItem -Path $ncDir | Format-Table Name, Mode, Length | Out-String | Write-Output
        }
        $profDir = Join-Path $ncDir 'profiles'
        if (Test-Path $profDir) {
            Get-ChildItem -Path $profDir | Format-Table Name, Mode, Length | Out-String | Write-Output
        }
    }
} finally {
    Remove-PSSession $s
}
