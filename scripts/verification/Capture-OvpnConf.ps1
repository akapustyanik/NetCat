$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    $res = Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
        $runtime = Join-Path $env:LOCALAPPDATA 'NetCat\runtime'
        $conf = Join-Path $runtime 'openvpn\openvpn.conf'
        $saved = 'C:\NetCat-C26-acceptance\saved-openvpn.conf'
        
        # Stop NetCat
        Get-Process NetCat -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
        
        # Start NetCat
        $app = 'C:\NetCat-C26-acceptance\work\NetCat.exe'
        $p = Start-Process -FilePath $app -ArgumentList '--autostart' -WindowStyle Hidden -PassThru
        
        # Loop for up to 15 seconds watching for openvpn.conf
        $deadline = [datetime]::UtcNow.AddSeconds(15)
        $captured = $false
        do {
            if (Test-Path $conf) {
                try {
                    Copy-Item $conf $saved -Force
                    $captured = $true
                    break
                } catch {}
            }
            Start-Sleep -Milliseconds 100
        } while ([datetime]::UtcNow -lt $deadline)

        # Also wait for OpenVPN process to start and capture its command line
        $ovpnProc = Get-CimInstance Win32_Process | Where-Object { $_.Name -match 'openvpn' } | Select-Object ProcessId, CommandLine
        
        [ordered]@{
            ConfCaptured = $captured
            SavedConfExists = Test-Path $saved
            SavedConfLength = if (Test-Path $saved) { (Get-Item $saved).Length } else { 0 }
            OpenVpnProcess = $ovpnProc
        }
    }
    $res | Format-List | Out-String | Write-Host
} finally {
    Remove-PSSession $s
}
