$ErrorActionPreference = 'Continue'
"=== VM11 state ==="
try { Get-VM -Name VM11 -ErrorAction Stop | Select-Object Name,State,Status,UptimeStatus | Format-List | Out-String } catch { "  Get-VM fail: $($_.Exception.Message)" }
"=== winnat / hns services ==="
Get-Service winnat,hns -ErrorAction SilentlyContinue | Select-Object Name,Status,StartType | Format-Table -AutoSize | Out-String
"=== NetCat fixed ports from settings-plain.json ==="
$p = 'D:\MyNetCat_v1.0\settings-plain.json'
if (Test-Path $p) {
  $j = Get-Content $p -Raw | ConvertFrom-Json
  "  SocksPort = $($j.SocksPort)"
  "  TelegramSocksPort = $($j.TelegramSocksPort)"
  "  TelegramWsPort = $($j.TelegramWsPort)"
  "  SocksPort type = $($j.SocksPort.GetType().Name)"
} else { "  settings-plain.json missing" }
"=== any listener currently on 10808 / who owns it ==="
netstat -ano | Select-String ':10808' | ForEach-Object { "  $_" }
"=== is 10808 in any excluded range? (tcp) ==="
$ex = netsh int ipv4 show excludedportrange protocol=tcp
$ex | Select-String '10[0-9]{3}' | ForEach-Object { "  $_" }
"=== winnat reservation source: check hns network names ==="
Get-HnsNetwork -ErrorAction SilentlyContinue | Select-Object Name,Type | Format-Table -AutoSize | Out-String