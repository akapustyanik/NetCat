$ErrorActionPreference = 'Continue'
"=== 1. dynamicport current ==="
netsh int ipv4 show dynamicport tcp | Select-Object -Last 3
netsh int ipv4 show dynamicport udp | Select-Object -Last 3
"=== 2. explicit bind 10808 (tcp/udp) ==="
foreach ($proto in @('Tcp','Udp')) {
  $st = if ($proto -eq 'Tcp') { [System.Net.Sockets.SocketType]::Stream } else { [System.Net.Sockets.SocketType]::Dgram }
  $pt = if ($proto -eq 'Tcp') { [System.Net.Sockets.ProtocolType]::Tcp } else { [System.Net.Sockets.ProtocolType]::Udp }
  try { $s = New-Object System.Net.Sockets.Socket([System.Net.Sockets.AddressFamily]::InterNetwork, $st, $pt); $s.Bind([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, 10808)); $s.Close(); "  ${proto} 10808: OK" }
  catch { "  ${proto} 10808: FAIL $($_.Exception.InnerException.SocketErrorCode)" }
}
"=== 3. excludedportrange tcp ==="
netsh int ipv4 show excludedportrange protocol=tcp
"=== 4. excludedportrange udp ==="
netsh int ipv4 show excludedportrange protocol=udp
"=== 5. bind(:0) probe x50 (tcp then udp) ==="
foreach ($proto in @('Tcp','Udp')) {
  $st = if ($proto -eq 'Tcp') { [System.Net.Sockets.SocketType]::Stream } else { [System.Net.Sockets.SocketType]::Dgram }
  $pt = if ($proto -eq 'Tcp') { [System.Net.Sockets.ProtocolType]::Tcp } else { [System.Net.Sockets.ProtocolType]::Udp }
  $fail = 0; $lands = @(); $codes = @{}
  for ($i = 0; $i -lt 50; $i++) {
    try { $s = New-Object System.Net.Sockets.Socket([System.Net.Sockets.AddressFamily]::InterNetwork, $st, $pt); $s.Bind([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Any, 0)); $lands += $s.LocalEndPoint.Port; $s.Close() }
    catch { $fail++; $c = $_.Exception.InnerException.SocketErrorCode; if (-not $c) { $c = 'Other' }; $codes[$c]++ }
  }
  $min = if ($lands.Count) { ($lands | Measure-Object -Minimum).Minimum } else { '-' }
  $max = if ($lands.Count) { ($lands | Measure-Object -Maximum).Maximum } else { '-' }
  "  ${proto}: fail=$fail/50 lands=$min..$max codes=$(($codes.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ',')"
}
"=== 6. listeners on 10808 + processes ==="
netstat -ano | Select-String ':10808\s' | ForEach-Object { "  $_" }
Get-Process NetCat,sing-box,winws -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,StartTime | Format-Table -AutoSize | Out-String
"=== 7. log tail 25 ==="
Get-Content "$env:LOCALAPPDATA\NetCat\diagnostic.log" -Tail 25