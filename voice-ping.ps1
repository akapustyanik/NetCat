Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
# Reads the VOICE-STATUS ping: Text element in window pid 47564 with BoundingRectangle.Y > 1200 (bottom-left voice panel), name matching '<digits> ms'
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
        $zone = if ($b.Y -gt 1200) { 'VOICE-PANEL' } else { 'other' }
        "{0} '{1}' at y={2}" -f $zone, $n, [int]$b.Y
      } catch {}
    }
  } catch {}
}