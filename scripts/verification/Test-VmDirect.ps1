$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$res = Invoke-Command -VMName VM_win11 -Credential $cred -ScriptBlock {
    42
}
Write-Output "Result: $res"
