$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
        # Load NetCat.Core.dll from modules
        $bytes = [System.IO.File]::ReadAllBytes('C:\NetCat-C26-acceptance\work\runner\NetCat.Core.dll')
        $asm = [System.Reflection.Assembly]::Load($bytes)
        $storeType = $asm.GetType('NetCat.Core.SettingsStore')
        $store = [System.Activator]::CreateInstance($storeType, [object[]]@())
        $loadMethod = $storeType.GetMethod('Load', [Type[]]@())
        $settings = $loadMethod.Invoke($store, @())
        
        Write-Host "OpenVpnDomains: $($settings.OpenVpnDomains)"
        Write-Host "OpenVpnDns: $($settings.OpenVpnDns)"
        
        $profiles = $settings.Profiles
        foreach ($p in $profiles) {
            Write-Host "Profile: Id=$($p.Id), Name=$($p.Name), IsOpenVpn=$($p.IsOpenVpn)"
            if ($p.IsOpenVpn) {
                Write-Host "OpenVpnConfig length: $($p.OpenVpnConfig.Length)"
                Write-Host "OpenVpnLegacy: $($p.OpenVpnLegacyProviderRequired)"
                # Save config to a file so we can inspect
                [System.IO.File]::WriteAllText('C:\NetCat-C26-acceptance\imported-openvpn.conf', $p.OpenVpnConfig)
            }
        }
    }
} finally {
    Remove-PSSession $s
}
