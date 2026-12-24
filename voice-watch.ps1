Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
# Watch VOICE-PANEL ping element (pid 47564, Text, '<digits> ms', y>1200) every 20s x 30 (~10min).
# Also counts new 'bind:'/'forbidden' log lines per interval. Log to voice-watch.log
$logPath = "$env:LOCALAPPDATA\NetCat\diagnostic.log"
$out = 'D:\MyNetCat_v1.0\voice-watch.log'
function Get-VoicePing {
  $roots = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
  foreach ($w in $roots) {
    try {
      if ($w.Current.ProcessId -ne 47564) { continue }
      $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
      foreach ($t in $all) {
        try {
          $ct = ''; try { $ct = $t.Current.ControlType.ProgrammaticName } catch {}
          if ($ct -notmatch 'Text') { continue }
          $n = $t.Current.Name
          if ($n -notmatch '^\d[\d.,\s]*\s*ms$') { continue }
          $b = $t.Current.BoundingRectangle
          if ($b.Y -gt 1200) { return $n }
        } catch {}
      }
    } catch {}
  }
  return '?'
}
$prev = (Get-Content $logPath).Count
"voice-watch start $(Get-Date -Format HH:mm:ss)" | Out-File $out -Encoding utf8
for ($i = 0; $i -lt 30; $i++) {
  Start-Sleep 20
  $v = Get-VoicePing
  $now = Get-Date -Format 'HH:mm:ss'
  $lines = Get-Content $logPath | Select-Object -Skip $prev
  $prev = (Get-Content $logPath).Count
  $bind = @($lines | Where-Object { $_ -match 'bind:|forbidden' }).Count
  $flag = if ($v -match '5000|\?' -or ($v -match '^(\d+)' -and [int]$Matches[1] -gt 300)) { ' <== CHECK' } else { '' }
  "$now voice=$v bindErr=$bind$flag" | Out-File $out -Append -Encoding utf8
}
"voice-watch done $(Get-Date -Format HH:mm:ss)" | Out-File $out -Append -Encoding utf8
$udp = @(Get-NetUDPEndpoint -OwningProcess 48852 -ErrorAction SilentlyContinue)
$conn = @($udp | Where-Object { $_.RemoteAddress })
"final: voice-UDP=$($udp.Count) connected=$($conn.Count)" | Out-File $out -Append -Encoding utf8
$conn | ForEach-Object { "  $($_.LocalAddress):$($_.LocalPort) -> $($_.RemoteAddress):$($_.RemotePort)" | Out-File $out -Append -Encoding utf8 }