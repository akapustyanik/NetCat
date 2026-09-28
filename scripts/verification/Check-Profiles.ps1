$ErrorActionPreference = 'Stop'
$cred = Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm_win11_credential.xml"
$s = New-PSSession -VMName VM_win11 -Credential $cred
try {
    Invoke-Command -Session $s -ScriptBlock {
        Add-Type -Path 'C:\NetCat-C26-acceptance\work\modules\NetCat.Core.dll' -ErrorAction SilentlyContinue
        # Or read settings using C# script via dotnet or PowerShell
        $work = 'C:\NetCat-C26-acceptance\work'
        $script = @"
using System;
using System.IO;
using System.Linq;
using NetCat.Core;

var store = new SettingsStore();
var s = store.Load();
Console.WriteLine($"Total profiles: {s.Profiles.Count}");
foreach(var p in s.Profiles) {
    Console.WriteLine($"Profile: Id={p.Id}, Name={p.Name}, IsOpenVpn={p.IsOpenVpn}");
}
var main = s.Profiles.FirstOrDefault(p => !p.IsOpenVpn);
var ovpn = s.Profiles.FirstOrDefault(p => p.IsOpenVpn);
store.SaveDesiredState(new DesiredRuntimeState
{
    MainVpnEnabled = main != null,
    TunEnabled = true,
    SelectedVpnProfileId = main?.Id,
    OpenVpnEnabled = ovpn != null,
    SelectedOpenVpnProfileId = ovpn?.Id,
    ZapretEnabled = false
});
Console.WriteLine("Desired state saved!");
"@
        Set-Content -LiteralPath 'C:\NetCat-C26-acceptance\setup-state.cs' -Value $script -Encoding UTF8
    }
} finally {
    Remove-PSSession $s
}
