Stop-Process -Id 60968 -Force -ErrorAction SilentlyContinue
Start-Sleep 3
Start-Process 'D:\MyNetCat_v1.0\src\NetCat.UI\bin\Release\net8.0-windows\win-x64\publish\NetCat.exe'
Start-Sleep 25
$nc = Get-Process NetCat -ErrorAction SilentlyContinue | Select-Object Id,StartTime,Path
$sb = Get-CimInstance Win32_Process -Filter "Name='sing-box.exe'" | Select-Object ProcessId,CreationDate
$ww = Get-CimInstance Win32_Process -Filter "Name='winws.exe'" | Select-Object ProcessId,CreationDate
$log = Get-Content "$env:LOCALAPPDATA\NetCat\diagnostic.log" -Tail 12
@("== NetCat ==","$nc","== sing-box ==","$sb","== winws ==","$ww","== log tail ==",$log) | Out-File 'D:\MyNetCat_v1.0\deploy_smoke.out' -Encoding utf8
