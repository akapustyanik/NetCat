$log = 'D:\MyNetCat_v1.0\restart2.out'
$o = @()
$o += "=== killing NetCat 91064 ==="
$p = Get-Process -Id 91064 -ErrorAction SilentlyContinue
if ($p) {
  try { $p.CloseMainWindow() | Out-Null } catch {}
  Start-Sleep 3
  if (-not $p.HasExited) { try { $p.Kill() } catch {}; Start-Sleep 2 }
  $p.Refresh()
  $o += "killed=$($p.HasExited)"
} else { $o += "91064 not found" }
Start-Sleep 2
$o += "=== old sing-box before launch ==="
$o += (Get-Process sing-box -ErrorAction SilentlyContinue | Select-Object Id,StartTime | Format-Table -AutoSize | Out-String)
$o += "=== launching ==="
Start-Process 'D:\MyNetCat_v1.0\src\NetCat.UI\bin\Release\net8.0-windows\win-x64\publish\NetCat.exe'
Start-Sleep 25
$o += "=== processes after ==="
$o += (Get-Process NetCat,sing-box,winws -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,StartTime | Format-Table -AutoSize | Out-String)
$o += "=== log tail 25 ==="
$o += (Get-Content "$env:LOCALAPPDATA\NetCat\diagnostic.log" -Tail 25)
$o | Out-File $log -Encoding utf8