# fix-range-revert.ps1 — RUN ELEVATED (UAC). Reverts dynamic port range to DEFAULT and
# releases the stale WinNAT reservation that blocks NetCat's fixed port 10808.
$ErrorActionPreference = 'Continue'
$log = 'D:\MyNetCat_v1.0\fix-range-revert.log'
function Log($m) { $line = "[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss'), $m; $line | Out-File $log -Append -Encoding utf8; Write-Host $line }

"=== fix-range-revert start $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ===" | Out-File $log -Encoding utf8
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
$pr = New-Object Security.Principal.WindowsPrincipal($id)
Log ("elevated = " + $pr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator))

function Test-Bind($port, $proto) {
  $st = if ($proto -eq 'Tcp') { [System.Net.Sockets.SocketType]::Stream } else { [System.Net.Sockets.SocketType]::Dgram }
  $pt = if ($proto -eq 'Tcp') { [System.Net.Sockets.ProtocolType]::Tcp } else { [System.Net.Sockets.ProtocolType]::Udp }
  try { $s = New-Object System.Net.Sockets.Socket([System.Net.Sockets.AddressFamily]::InterNetwork, $st, $pt); $s.Bind([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, $port)); $s.Close(); return $true } catch { return $false }
}

Log "--- BEFORE: dynamicport tcp/udp ---"
netsh int ipv4 show dynamicport tcp 2>&1 | ForEach-Object { Log $_ }
netsh int ipv4 show dynamicport udp 2>&1 | ForEach-Object { Log $_ }
Log ("10808 tcp bindable BEFORE = " + (Test-Bind 10808 'Tcp'))
Log ("10808 udp bindable BEFORE = " + (Test-Bind 10808 'Udp'))

Log "=== STEP 1: revert dynamic range to DEFAULT 49152/16384 ==="
netsh int ipv4 set dynamicport tcp start=49152 num=16384 2>&1 | ForEach-Object { Log $_ }
netsh int ipv4 set dynamicport udp start=49152 num=16384 2>&1 | ForEach-Object { Log $_ }

Log "=== STEP 2: restart winnat (release stale reservation) ==="
try { Restart-Service winnat -Force -ErrorAction Stop; Log "winnat restarted" } catch { Log "winnat restart FAIL: $($_.Exception.Message)" }
Start-Sleep -Seconds 6
Log ("10808 tcp bindable after winnat = " + (Test-Bind 10808 'Tcp'))

if (-not (Test-Bind 10808 'Tcp')) {
  Log "=== STEP 2b: 10808 still blocked -> restart hns (fallback) ==="
  try { Restart-Service hns -Force -ErrorAction Stop; Log "hns restarted" } catch { Log "hns restart FAIL: $($_.Exception.Message)" }
  Start-Sleep -Seconds 6
}

Log "=== AFTER: dynamicport ==="
netsh int ipv4 show dynamicport tcp 2>&1 | ForEach-Object { Log $_ }
netsh int ipv4 show dynamicport udp 2>&1 | ForEach-Object { Log $_ }
Log "=== AFTER: excludedportrange tcp ==="
netsh int ipv4 show excludedportrange protocol=tcp 2>&1 | ForEach-Object { Log $_ }
Log "=== AFTER: excludedportrange udp ==="
netsh int ipv4 show excludedportrange protocol=udp 2>&1 | ForEach-Object { Log $_ }
Log ("10808 tcp bindable FINAL = " + (Test-Bind 10808 'Tcp'))
Log ("10808 udp bindable FINAL = " + (Test-Bind 10808 'Udp'))
Log "=== fix-range-revert done ==="