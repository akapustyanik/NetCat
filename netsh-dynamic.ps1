$out = @()
$out += "=== SERVICES ==="
$svc = Get-Service winnat,hns -ErrorAction SilentlyContinue | Select-Object Name,Status
$out += ($svc | Out-String)
$out += "=== DYNAMIC BEFORE ==="
$out += (netsh int ipv4 show dynamicport udp | Out-String)
$out += (netsh int ipv4 show dynamicport tcp | Out-String)
$out += "=== SET (clean zones: udp 62599-65535, tcp 62473-65535) ==="
$out += (netsh int ipv4 set dynamicport udp start=62599 num=2937 | Out-String)
$out += (netsh int ipv4 set dynamicport tcp start=62473 num=3063 | Out-String)
$out += "=== DYNAMIC AFTER ==="
$out += (netsh int ipv4 show dynamicport udp | Out-String)
$out += (netsh int ipv4 show dynamicport tcp | Out-String)
$out += (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
$out | Out-File 'D:\MyNetCat_v1.0\netsh-dynamic.out' -Encoding utf8