# Task 4: деплой NetCat-DefaultState1 в VM11 + сброс состояния к новым дефолтам.
# Запускать с хоста ПОСЛЕ успешного scripts/Build-Test.ps1 -BuildName NetCat-DefaultState1.
# Порядок критичен: стоп процессов → бэкап+удаление state-файлов → деплой → task → проверка.
$ErrorActionPreference = 'Stop'
$sec = ConvertTo-SecureString '<VM11_PASSWORD>' -AsPlainText -Force
$cred = New-Object System.Management.Automation.PSCredential('astra', $sec)
$src = 'D:\MyNetCat_v1.0\artifacts\NetCat-DefaultState1'
$stateDir = 'C:\Users\astra\AppData\Local\NetCat'

if (-not (Test-Path "$src\NetCat.exe")) { throw "Артефакт не найден: $src\NetCat.exe — сначала запусти scripts/Build-Test.ps1 -BuildName NetCat-DefaultState1" }
$srcHash = (Get-FileHash "$src\NetCat.exe" -Algorithm SHA256).Hash

Write-Output '=== 1. STOP VM processes (before any state file deletion) ==='
Invoke-Command -VMName VM11 -Credential $cred -ScriptBlock {
  Get-Process NetCat,sing-box,xray,tor -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Seconds 5
  $left = @(Get-Process NetCat,sing-box,xray,tor -ErrorAction SilentlyContinue)
  if ($left.Count -gt 0) { throw ('Процессы живы: ' + (($left | ForEach-Object { $_.ProcessName }) -join ',')) }
  Write-Output 'all stopped'
}

Write-Output '=== 2. BACKUP + delete state files (suffix .pre-defaults) ==='
Invoke-Command -VMName VM11 -Credential $cred -ScriptBlock {
  $dir = 'C:\Users\astra\AppData\Local\NetCat'
  foreach ($f in @('settings.dpapi','desired-state.json','desired-state.json.bak','ui-state.json')) {
    $p = Join-Path $dir $f
    if (Test-Path $p) { Copy-Item $p ($p + '.pre-defaults') -Force; Remove-Item $p -Force; Write-Output ("backed up + removed: " + $f) }
    else { Write-Output ("not present (skip): " + $f) }
  }
}

Write-Output '=== 3. Deploy artifact (exe + modules) ==='
Invoke-Command -VMName VM11 -Credential $cred -ScriptBlock {
  New-Item -ItemType Directory -Force -Path 'C:\NetCat-Test\DefaultState1\modules' | Out-Null
}
$session = New-PSSession -VMName VM11 -Credential $cred
try {
  Copy-Item -Path "$src\NetCat.exe" -Destination 'C:\NetCat-Test\DefaultState1\NetCat.exe' -ToSession $session -Force
  Copy-Item -Path "$src\modules\*" -Destination 'C:\NetCat-Test\DefaultState1\modules\' -ToSession $session -Recurse -Force
} finally { Remove-PSSession $session }
$guestHash = Invoke-Command -VMName VM11 -Credential $cred -ScriptBlock { (Get-FileHash 'C:\NetCat-Test\DefaultState1\NetCat.exe' -Algorithm SHA256).Hash }
if ($guestHash -ne $srcHash) { throw "HASH MISMATCH host=$srcHash guest=$guestHash" }
Write-Output "Hash OK: $srcHash"

Write-Output '=== 4. Re-point scheduled task NetCatYadro + start ==='
Invoke-Command -VMName VM11 -Credential $cred -ScriptBlock {
  $t = Get-ScheduledTask -TaskName 'NetCatYadro'
  $a = $t.Actions[0]
  $a.Execute = 'C:\NetCat-Test\DefaultState1\NetCat.exe'
  $a.WorkingDirectory = 'C:\NetCat-Test\DefaultState1'
  Set-ScheduledTask -TaskName 'NetCatYadro' -Action $a | Out-Null
  Start-ScheduledTask -TaskName 'NetCatYadro'
  Start-Sleep -Seconds 20
  $p = Get-Process NetCat -ErrorAction SilentlyContinue
  if (-not $p) { throw 'NetCat не запущен после Start-ScheduledTask' }
  Write-Output ('NetCat PID=' + $p.Id)
}

Write-Output '=== 5. VERIFY ==='
Invoke-Command -VMName VM11 -Credential $cred -ScriptBlock {
  function Test-Tcp($t,$p,$ms){ $c=New-Object System.Net.Sockets.TcpClient; $iar=$c.BeginConnect($t,$p,$null,$null); $ok=$iar.AsyncWaitHandle.WaitOne($ms); $c.Close(); if($ok -and $c.Connected){'OK'}else{'FAIL'} }
  Write-Output '--- diagnostic.log tail 20 (ожидаю: exe=C:\NetCat-Test\DefaultState1\NetCat.exe, desired vpn=off tun=on) ---'
  Get-Content 'C:\Users\astra\AppData\Local\NetCat\diagnostic.log' -Tail 20 -Encoding UTF8
  Write-Output '--- processes (ожидаю: только NetCat, без sing-box/tor — автостарта нет) ---'
  Get-Process NetCat,sing-box,xray,tor -ErrorAction SilentlyContinue | ForEach-Object { '{0}={1}' -f $_.ProcessName, $_.Id }
  Write-Output ('internet: microsoft=' + (Test-Tcp 'microsoft.com' 443 5000) + ' 1.1.1.1=' + (Test-Tcp '1.1.1.1' 443 5000) + ' (google FAIL = регионалка, ожидаемо)')
  Write-Output '--- settings/desired state files (ожидаю: новых нет, только .pre-defaults бэкапы) ---'
  Get-ChildItem 'C:\Users\astra\AppData\Local\NetCat' -File | ForEach-Object { '{0}  {1}' -f $_.Name, $_.Length }
}
Write-Output 'DEPLOY_DONE'