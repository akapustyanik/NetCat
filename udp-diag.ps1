$out = 'D:\MyNetCat_v1.0\udp-diag.out'
$log = @()
$log += "=== dynamicport udp now ==="
$log += (netsh int ipv4 show dynamicport udp)
$log += "=== ephemeral UDP x10 with error detail ==="
$ok = @(); $codes = @{}
for ($i = 0; $i -lt 10; $i++) {
  try {
    $u = New-Object System.Net.Sockets.UdpClient((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, 0)))
    $ok += $u.Client.LocalEndPoint.Port
    $u.Close()
  } catch {
    $e = $_.Exception; while ($e.InnerException -ne $null) { $e = $e.InnerException }
    $k = "$($e.GetType().Name)"
    if ($e -is [System.Net.Sockets.SocketException]) { $k += "/$($e.SocketErrorCode)/HResult=$($e.HResult)" }
    $codes[$k] = 1 + $codes[$k]
  }
}
$log += "udp ephemeral: ok=$($ok.Count)/10"
if ($ok.Count -gt 0) { $log += "  ports: $($ok -join ',')" }
$codes.GetEnumerator() | ForEach-Object { $log += "  ERR $($_.Key) x$($_.Value)" }
$log += "=== explicit UDP probes ==="
foreach ($p in 62700, 62800, 63000, 63500, 64000, 65000, 65535) {
  try {
    $u = New-Object System.Net.Sockets.UdpClient((New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Loopback, $p)))
    $log += "explicit ${p}: OK"
    $u.Close()
  } catch {
    $e = $_.Exception; while ($e.InnerException -ne $null) { $e = $e.InnerException }
    $r = if ($e -is [System.Net.Sockets.SocketException]) { "$($e.SocketErrorCode)/HResult=$($e.HResult)" } else { $e.GetType().Name }
    $log += "explicit ${p}: FAIL $r"
  }
}
$log += "=== explicit TCP probes (control) ==="
foreach ($p in 64830, 65000, 65535) {
  try {
    $l = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, $p)
    $l.Start(); $log += "tcp explicit ${p}: OK"; $l.Stop()
  } catch {
    $e = $_.Exception; while ($e.InnerException -ne $null) { $e = $e.InnerException }
    $r = if ($e -is [System.Net.Sockets.SocketException]) { "$($e.SocketErrorCode)/HResult=$($e.HResult)" } else { $e.GetType().Name }
    $log += "tcp explicit ${p}: FAIL $r"
  }
}
$log | Out-File $out -Encoding utf8