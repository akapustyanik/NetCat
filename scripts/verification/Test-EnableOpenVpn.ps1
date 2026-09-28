$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        $runner = 'C:\NetCat-C26-acceptance\work\runner\NetCat.VmAcceptance.exe'
        $p = Start-Process -FilePath $runner -ArgumentList 'C:\NetCat-C26-acceptance\evidence', '--enable-openvpn' -NoNewWindow -Wait -PassThru -RedirectStandardOutput 'C:\NetCat-C26-acceptance\runner.stdout.txt' -RedirectStandardError 'C:\NetCat-C26-acceptance\runner.stderr.txt'
        Write-Host "ExitCode: $($p.ExitCode)"
        Write-Host "Stdout: $(Get-Content 'C:\NetCat-C26-acceptance\runner.stdout.txt' -Raw)"
        Write-Host "Stderr: $(Get-Content 'C:\NetCat-C26-acceptance\runner.stderr.txt' -Raw)"
        $desiredFile = Join-Path $env:LOCALAPPDATA 'NetCat\desired-state.json'
        if (Test-Path $desiredFile) {
            Write-Host "=== DESIRED STATE ==="
            Get-Content $desiredFile
        }
    }
} finally {
    Remove-PSSession $s
}
