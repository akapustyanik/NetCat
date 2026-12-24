$pub = 'D:\MyNetCat_v1.0\src\NetCat.UI\bin\Release\net8.0-windows\win-x64\publish'
# 1. kill running NetCat 97316 (High IL)
$p = Get-Process -Id 97316 -ErrorAction SilentlyContinue
if($p){
  $p.CloseMainWindow() | Out-Null
  Start-Sleep 3
  if(-not $p.HasExited){ Stop-Process -Id 97316 -Force -ErrorAction SilentlyContinue }
  Start-Sleep 2
}
# 2. republish (fix a734681)
Set-Location 'D:\MyNetCat_v1.0'
if(Test-Path global.json){ Move-Item global.json global.json.bak -Force }
$env:DOTNET_ROLL_FORWARD='LatestMajor'
dotnet publish src\NetCat.UI -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true --nologo -v minimal *> 'D:\MyNetCat_v1.0\publish_fix.out'
$pubExit = $LASTEXITCODE
if(Test-Path global.json.bak){ Move-Item global.json.bak global.json -Force }
# 3. launch
Start-Process "$pub\NetCat.exe"
Start-Sleep 25
# 4. dump
$out = @()
$out += "publishExit=$pubExit"
$out += "modules=$(Test-Path "$pub\modules\sing-box\sing-box.exe") metadata=$(Test-Path "$pub\metadata\installed.json")"
$out += "=== NetCat ==="
$out += (Get-Process NetCat -ErrorAction SilentlyContinue | Select-Object Id,StartTime | Format-Table -AutoSize | Out-String)
$out += "=== sing-box ==="
$out += (Get-CimInstance Win32_Process -Filter "Name='sing-box.exe'" | Select-Object ProcessId,CreationDate | Format-Table -AutoSize | Out-String)
$out += "=== winws ==="
$out += (Get-CimInstance Win32_Process -Filter "Name='winws.exe'" | Select-Object ProcessId,CreationDate | Format-Table -AutoSize | Out-String)
$out += "=== log tail 25 ==="
$out += (Get-Content "$env:LOCALAPPDATA\NetCat\diagnostic.log" -Tail 25)
$out | Out-File 'D:\MyNetCat_v1.0\restart_fix.out' -Encoding utf8