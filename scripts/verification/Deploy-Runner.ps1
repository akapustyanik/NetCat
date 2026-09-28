$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$credPath = "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$cred = Import-Clixml $credPath

$inputZipLocal = Join-Path $repoRoot 'artifacts\Candidate25-vm-input.zip'
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Write-Host "Copying Candidate25-vm-input.zip to guest..."
    Copy-Item -LiteralPath $inputZipLocal -Destination 'C:\NetCat-C26-acceptance\input.zip' -ToSession $s -Force
    Invoke-Command -Session $s -ScriptBlock {
        Expand-Archive -LiteralPath 'C:\NetCat-C26-acceptance\input.zip' -DestinationPath 'C:\NetCat-C26-acceptance\work' -Force
        $runner = 'C:\NetCat-C26-acceptance\work\runner\NetCat.VmAcceptance.exe'
        Write-Host "Runner present: $(Test-Path $runner)"
        if (Test-Path $runner) {
            $ver = (Get-Item $runner).LastWriteTime
            Write-Host "Runner LastWriteTime: $ver"
        }
    }
} finally {
    Remove-PSSession $s
}
