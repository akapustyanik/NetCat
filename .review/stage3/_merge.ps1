$ErrorActionPreference = 'Stop'
$root = 'D:\MyNetCat_v1.0\.review'
$out  = "$root\stage3\merge.md"
$rx = '^\s*[#*\-`]*\s*((?:SEC|UPD|CONC|NET|ERR)-\d+[a-z]*(?:-[a-z])?)\s*\|\s*(P[0-3])\s*\|'

# ---------- batch metadata (from citecheck files) ----------
# FALSE ids per batch (full lists as parsed from the 4 skeptic reports)
$falseIds = @(
 # ERR-1..6
 'ERR-2a','ERR-2b','ERR-2c','ERR-2d','ERR-2e','ERR-2f','ERR-2g','ERR-2h','ERR-2i','ERR-2j','ERR-2k','ERR-2l','ERR-2m','ERR-2n','ERR-2o','ERR-2p',
 'ERR-3v','ERR-3x',
 # SEC+UPD
 'SEC-2h','SEC-3a','SEC-5h','SEC-5j','SEC-6c','SEC-6e','SEC-6g','SEC-7c','SEC-7d','UPD-2b','UPD-4d','UPD-4v'
 # CONC+NET
  # CONC+NET deep: все 11 W1-FALSE перевёрнуты в TRUE (микроатрибуции; citecheck-concnet.md) — FALSE(CONC+NET)=0
  # 'CONC-2d','CONC-2e','CONC-2b-d','CONC-3e','CONC-4e','CONC-5f','CONC-6k','NET-1l','NET-3e','NET-4d','NET-6q','NET-6r',
 # ERR-7..11
 # 'ERR-11f'  # W2 deep: FALSE(W2)=0, 146/146 TRUE; прежнее FALSE опровергнуто (Test-15:61, Test-01:44)
)
# UNCLEAR
$unclearIds = @('SEC-3e','UPD-4j')
# cite-FIX (substance TRUE, line numbers corrected by skeptic)
$citeFix = @{
 'ERR-1v'='частичных классов 24, не 25 (substance держится)'
 'ERR-3j'=':134→:157 (off-by-23>±3, substance TRUE)'
 'SEC-5e'='MainViewModel :1812→:1821'
 'SEC-5f'='TorService :518→:526'
 'SEC-5i'='Beta1RuntimeTests :100/106→:102/:108'
 'SEC-5j2'='' # placeholder, removed below (SEC-5j is FALSE; cite-fix list had SEC-5j too — keep FALSE verdict priority)
 'SEC-7a'='TorService :586→:594, :590-591→:598-599; MainViewModel :1814/1818→:1823/:1827'
 'UPD-3a'='MainViewModel :1978→:1987'
 'UPD-3c'='MainViewModel :1835→:1844'
 'UPD-3e'='MainViewModel :2033-2034→:2042-2043'
 'CONC-2f'='MainViewModel :1825→:1834 (+9, не uniform)'
 'CONC-4d'='MainViewModel :1808/:1814/:1817-1818→:1817/:1823/:1826-1827 (+9)'
 'NET-1b'='MainViewModel :1526→:1535 (+9-регион)'
 'NET-3e'='RuntimeCoordinator :1566→:1568'
 'NET-5a'='TorService :464-466→:472-474, :898-902→:906-910 (+8)'
 'NET-5b'='TorService :524→:532, :660-666→:668-674, L526-529→:536 (+8)'
 'NET-5g'='TorService :617-624→:625-632 (+8)'
 'NET-5h'='TorService :537→:545 (+8)'
 'NET-6a'='Models.cs :155→:156'
 'UPD-4b'='ModuleUpdater :950-974→:958-982 (+8 сдвиг — второе подтверждение)'
}
$citeFix.Remove('SEC-5j2')
# NARROWED (TRUE but substance narrowed by skeptic)
$narrowed = @{
 'ERR-3h'='премисса опровергнута: ProjectReference ReferenceOutputAssembly="false" НЕ исключает сборку проекта; остаётся хрупкость layout-пути bin/<cfg>/net8.0-windows'
 'UPD-2a'='сужена: Build-Release→Build-Test без подписи :15 → Pack-Portable :12 → sign-ветка ReleaseTool БЕЗ проверки Authenticode :65-110 → «Signed assets prepared» :13; Sign-Release никем не зван (grep); ручной порядок RELEASE_GUIDE.md:55 — документированный фикс'
 'SEC-2c'='ядро — `""` в AllowedExtensions обнуляет проверку файлов без расширения :155; AllowedExtensionlessFiles мёртв; НЕ fail-open Count==0 — латентен'
 'SEC-7a'='реальный путь — faulted-задача мимо фильтров :83/:116 → GetResult бросает внутри lock(stateGate), а не «drain завис >15 с»'
 'SEC-4i'='формальный CA5392'
 'NET-5f'='сужена: остаётся ветка «секундный GETINFO» (:448-458); ветка «teardown поколения» опровергнута guard''ом :455-456'
 'UPD-2f'='латентность/учёт'; 'UPD-2g'='латентность/учёт'; 'UPD-2h'='латентность/учёт; global.json НА ДИСКЕ vs coverage «удалён» — расхождение учёта'
 'UPD-2k'='латентность/учёт'; 'UPD-2l'='латентность/учёт'; 'UPD-2m'='латентность/учёт'
}

# ---------- parse findings ----------
$files = Get-ChildItem "$root\findings" -Filter *.md | Sort-Object Name
$all = New-Object System.Collections.Generic.List[object]
$perFile = [ordered]@{}
foreach ($f in $files) {
  $cl = Get-Content $f.FullName -Encoding UTF8
  $n = 0
  for ($i = 0; $i -lt $cl.Count; $i++) {
    $m = [regex]::Match($cl[$i], $rx)
    if (-not $m.Success) { continue }
    $n++
    $id = $m.Groups[1].Value
    $prio = $m.Groups[2].Value
    # snippet: next non-empty line <=180 chars
    $snip = ''
    for ($j = $i + 1; $j -lt $cl.Count; $j++) {
      $nx = $cl[$j].Trim()
      if ($nx -eq '') { continue }
      if ($nx -match '^```' -or $nx -match '^---' -or $nx -match '^#') { continue }
      if ([regex]::IsMatch($nx, $rx)) { break }
      if ($nx.Length -gt 180) { $nx = $nx.Substring(0, 180) }
      $snip = $nx -replace '`', ''
      break
    }
    $all.Add([pscustomobject]@{ Id = $id; P = $prio; File = $f.BaseName; Line = ($i + 1); Snip = $snip })
  }
  $perFile[$f.BaseName] = $n
}
$total = $all.Count

# ---------- verdict ----------
$falseSet = @{}; foreach ($x in $falseIds) { $falseSet[$x] = $true }
$uncSet   = @{}; foreach ($x in $unclearIds) { $uncSet[$x] = $true }

$mergeIds = @('CONC-1a','CONC-2a','CONC-3a','CONC-3c','CONC-4l','CONC-5a','CONC-3d','CONC-4d','CONC-5b',
  'NET-3c','NET-5c','NET-5d','NET-3g','NET-5e','NET-1i','NET-4j','NET-5i','SEC-1j','SEC-1k',
  'UPD-4b','UPD-4c','UPD-4k','UPD-4l','UPD-4o')
$mergeSet = @{}; foreach ($x in $mergeIds) { $mergeSet[$x] = $true }

# ---------- output ----------
$sb = New-Object System.Collections.Generic.List[string]
$sb.Add("# STAGE 3 — MERGE (рабочий файл: вердикты cite-check × находки)")
$sb.Add("")
$sb.Add("Дата: 2026-12-11 · HEAD b435190f · всего находок: $total · цитат-вердиктов: 530/530 (4 батча cite-check)")
$sb.Add("")
$sb.Add("## Правила")
$sb.Add("- Dиск — истина; номера строк субагентов систематически редужены: **grep по тексту цитаты, не доверять номерам**. Сдвиги: MainViewModel +9 (≥~1450), TorService +8, Beta1RuntimeTests +2, PhysicalNetworkMonitor +7, ModuleUpdater +8, SubscriptionClient ±3; MainWindow.xaml.cs без сдвига.")
$sb.Add("- FALSE отсеиваются до merge. FIX — номер исправлен скептиком (указан в строке). СУЖЕНА — суть claim сужена (указано).")
$sb.Add("- FALSE `PROBE-d` в отчёте CONC+NET = находка `CONC-2b-d` (Program.cs LifetimeProbe); при merge пакет CONC-2b-* → PROBE-*.")
$sb.Add("- Коллизия ID: находка `ERR-8b` (в файле ERR-8.md) ≠ пакет `ERR-8b` (ERR-8b-a..o) — при слиянии находку ERR-8b переименовать в `PROBE-b`… нет: `REALAPP-b` (в queue принято «переименовать» — здесь закреплено имя REALAPP-b).")
$sb.Add("- Пакет `CONC-2b` → `PROBE` (PROBE-a..e). ID-пропуск ERR-9x — находки нет.")
$sb.Add("")
$sb.Add("## Вердикты по пакетам")
foreach ($k in $perFile.Keys) { $sb.Add("- $k = $($perFile[$k])") }
$sb.Add("")
$sb.Add("## FALSE (отсеяны, $($falseIds.Count))")
foreach ($x in $falseIds) { $sb.Add("- $x") }
$sb.Add("")
$sb.Add("## UNCLEAR (2 — на judge при необходимости)")
foreach ($x in $unclearIds) { $sb.Add("- $x") }
$sb.Add("")
$sb.Add("## Cite-FIX (substance TRUE, номера исправлены — $($citeFix.Count))")
foreach ($k in $citeFix.Keys) { $sb.Add("- ${k}: $($citeFix[$k])") }
$sb.Add("")
$sb.Add("## СУЖЕНЫ (TRUE, суть сужена — $($narrowed.Count))")
foreach ($k in $narrowed.Keys) { $sb.Add("- ${k}: $($narrowed[$k])") }
$sb.Add("")
$sb.Add("## Merge-группы (подтверждены кодом — слить в одну запись)")
$sb.Add("- **M1 App.xaml.cs:205** `_ = vm.SetTelegramEnabledAsync(...)` unobserved: CONC-2a + CONC-3c + CONC-4l (сверено кодом: App.xaml.cs:205 дословно; JUDGE исправил состав — CONC-1a (ProcessHost.cs:190-193 гонка readers) и CONC-3a (реентрантный ExitAsync) к :205 НЕ относятся, выведены; CONC-3a сливается с CONC-3b/UPD-3c отдельной группой; аспект CONC-3c — устаревший снимок Telegram.Running — сохранить подпунктом слитой записи под ID CONC-2a; sibling CONC-4b — связанный пункт темы telegram (+NET-6a)).")
$sb.Add("- **M2** CONC-5a (+ CONC-3d) — подтверждено.")
$sb.Add("- **M3** CONC-4d + CONC-5b — подтверждено.")
$sb.Add("- **M4** NET-3c + NET-5c + NET-5d — подтверждено.")
$sb.Add("- **M5** NET-3g + NET-5e — подтверждено (замечание Claude снято, substance TRUE).")
$sb.Add("- **M6** NET-1i + NET-4j — подтверждено.")
$sb.Add("- **M7** NET-5i + NET-5c + NET-4k — подтверждено (cite-FIX NET-5i).")
$sb.Add("- **M8** SEC-1j + SEC-1k — подтверждено.")
$sb.Add("- **M9 UPD-4** UPD-4b + UPD-4c + UPD-4k + UPD-4l + UPD-4o (CONC-6k FALSE → остаётся UPD-4b; cite-FIX :958-982).")
$sb.Add("- Прочие заготовки queue «Этап 3 — заготовки» (текст-вместо-поведения ×25; дубли хелперов; гигиена фикстур; тайминги; silent skip; локальные копии production-логики; русские presentation-строки) — сворачивать в темы при подготовке REPORT, FALSE-участники уже отсеяны.")
$sb.Add("")
$sb.Add("## Находки по пакетам (verdict × id × файл)")
$cur = ''
foreach ($a in ($all | Sort-Object File, Line)) {
  if ($a.File -ne $cur) { $cur = $a.File; $sb.Add(""); $sb.Add("### $cur") }
  $v = 'TRUE'
  if ($falseSet[$a.Id]) { $v = 'FALSE' }
  elseif ($uncSet[$a.Id]) { $v = 'UNCLEAR' }
  $tags = @()
  if ($citeFix.ContainsKey($a.Id)) { $tags += 'FIX' }
  if ($narrowed.ContainsKey($a.Id)) { $tags += 'СУЖЕНА' }
  if ($mergeSet[$a.Id]) { $tags += 'MERGE' }
  $t = if ($tags.Count) { " [$($tags -join ',')]" } else { '' }
  $sb.Add("- $($a.Id) | $($a.P) | $($a.File):$($a.Line) | $v$t")
}
[System.IO.File]::WriteAllLines($out, [string[]]$sb.ToArray(), (New-Object System.Text.UTF8Encoding($false)))
"TOTAL=$total"
"FALSE=$($falseIds.Count) UNCLEAR=$($unclearIds.Count) FIX=$($citeFix.Count) NARROWED=$($narrowed.Count)"
"WROTE=$out"
