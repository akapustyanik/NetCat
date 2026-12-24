# Task 1 baseline snapshot — all file paths from «Files:» sections of every task
# in .review\FIX-PLAN.md (Modify/Create/Read entries; ":line" anchors stripped).
# Task 5 lists 3 projects (Core/UI/Network) with "AssemblyInfo (или csproj)" —
# both candidate forms are copied where they exist (AssemblyInfo.cs: UI/Network; Core has none).
# Task 3's Files entries are written `scripts\Run-Candidate30-Acceptance.ps1` etc., but the
# files actually live in `scripts\verification\` (recursive glob + anchor spot-check
# Status="SUCCESS" @~:34 / $ovpnReady @:39) — the verification\ paths are snapshotted.
# Creates: tests\NetCat.Tests\ReviewFakeUpdateTests.cs (T9) / ReviewFixesTask4Tests.cs (T4)
# do not exist yet -> skipped. Deny-list: .env*, *.ovpn, gateway.json, configs.txt, artifacts\*.
# External ref: ReviewFakeUpdateTests.cs source (T9/T23 import source) -> refs\.
$ErrorActionPreference = 'Stop'
$repo  = 'D:\MyNetCat_v1.0'
$base  = Join-Path $repo '.review\fix-baseline'
$files = Join-Path $base 'files'

$planFiles = @(
  'scripts\Build-Release.ps1',
  'scripts\Build-Test.ps1',
  'scripts\Sign-Release.ps1',
  'scripts\Fetch-TelegramHeadless.ps1',
  'scripts\Pack-Portable.ps1',
  'scripts\Write-PackageManifest.ps1',
  'scripts\verification\Run-Candidate30-Acceptance.ps1',
  'scripts\verification\Test-Candidate26-Startup.ps1',
  'scripts\verification\Run-PreFlight.ps1',
  'scripts\verification\Test-OpenVpnStandaloneProbe.ps1',
  'scripts\verification\Deploy-Candidate26.ps1',
  'scripts\verification\Deploy-Candidate28.ps1',
  'scripts\verification\Measurements.ps1',
  'scripts\verification\Invoke-GuestStage.ps1',
  'RELEASE_GUIDE.md',
  'src\NetCat.Updater\PublisherTrust.cs',
  'src\NetCat.Updater\PortableUpdate.cs',
  'src\NetCat.Updater\RecoveryChannel.cs',
  'src\NetCat.Updater\UpdateJournal.cs',
  'src\NetCat.Updater\ComponentInstallJournal.cs',
  'src\NetCat.Updater\ModuleUpdater.cs',
  'src\NetCat.ReleaseTool\Program.cs',
  'src\NetCat.Engine\PackageComponentAllowlist.json',
  'src\NetCat.Engine\PackageStagingValidator.cs',
  'src\NetCat.Engine\ProcessHost.cs',
  'src\NetCat.Core\SettingsStore.cs',
  'src\NetCat.Core\AutostartService.cs',
  'src\NetCat.Core\ProfileSettingsMerge.cs',
  'src\NetCat.Core\NetCat.Core.csproj',
  'src\NetCat.UI\NetCat.UI.csproj',
  'src\NetCat.UI\AssemblyInfo.cs',
  'src\NetCat.Network\NetCat.Network.csproj',
  'src\NetCat.Network\AssemblyInfo.cs',
  'src\NetCat.UI\JournalActionFeedback.cs',
  'src\NetCat.UI\App.xaml.cs',
  'src\NetCat.UI\MainViewModel.cs',
  'src\NetCat.UI\MainWindow.xaml.cs',
  'src\NetCat.UI\TrayIntegration.cs',
  'src\NetCat.Network\OpenVpnService.cs',
  'src\NetCat.Network\TelegramService.cs',
  'src\NetCat.Network\ZapretService.cs',
  'src\NetCat.Network\RouterService.cs',
  'src\NetCat.Network\OpenVpnSidecar.cs',
  'src\NetCat.Network\TorService.cs',
  'src\NetCat.Network\NetworkRecovery.cs',
  'src\NetCat.Network\PhysicalNetworkMonitor.cs',
  'src\NetCat.Network\RuntimeCoordinator.cs',
  'src\NetCat.Network\SubscriptionScheduler.cs',
  'src\NetCat.Network\CorporateDnsGuard.cs',
  'src\NetCat.Network\TcpListenerRecovery.cs',
  'src\NetCat.Network\GuardedDirectGateway.cs',
  'src\NetCat.Network\LocalListener.cs',
  'src\NetCat.Network\OpenVpnRetryController.cs',
  'tests\NetCat.Tests\VerificationModel.cs',
  'tests\NetCat.Tests\Candidate32FinalAuditTests.cs',
  '.review\findings\ERR-7.md',
  '.review\findings\ERR-11.md',
  '.review\stage3\verifier.md'
)

$external = @(
  @{ Src = 'C:\Users\akap\AppData\Local\Temp\opencode\netcat-verify\tests\NetCat.Tests\ReviewFakeUpdateTests.cs';
     Rel = 'refs\ReviewFakeUpdateTests.cs' }
)

function Test-Denied([string]$p) {
  $name = [System.IO.Path]::GetFileName($p)
  if ($name -like '.env*')     { return $true }
  if ($name -like '*.ovpn')    { return $true }
  if ($name -eq 'gateway.json'){ return $true }
  if ($name -eq 'configs.txt') { return $true }
  if ($p -like 'artifacts\*')  { return $true }
  return $false
}

$copied = New-Object System.Collections.Generic.List[string]
$missing = New-Object System.Collections.Generic.List[string]
$denied  = New-Object System.Collections.Generic.List[string]

foreach ($rel in $planFiles) {
  if (Test-Denied $rel) { $denied.Add($rel); continue }
  $src = Join-Path $repo $rel
  if (-not (Test-Path -LiteralPath $src -PathType Leaf)) { $missing.Add($rel); continue }
  $dst = Join-Path $files $rel
  $dstDir = Split-Path $dst -Parent
  if (-not (Test-Path -LiteralPath $dstDir)) { New-Item -ItemType Directory -Force -Path $dstDir | Out-Null }
  Copy-Item -LiteralPath $src -Destination $dst -Force
  $copied.Add($rel)
}
foreach ($e in $external) {
  $dst = Join-Path $base $e.Rel
  $dstDir = Split-Path $dst -Parent
  if (-not (Test-Path -LiteralPath $dstDir)) { New-Item -ItemType Directory -Force -Path $dstDir | Out-Null }
  if (Test-Path -LiteralPath $e.Src -PathType Leaf) {
    Copy-Item -LiteralPath $e.Src -Destination $dst -Force
    $copied.Add($e.Rel)
  } else { $missing.Add($e.Rel) }
}

# MANIFEST.sha256 — paths relative to .review\fix-baseline\ (files\<rel> and refs\<name>)
$lines = New-Object System.Collections.Generic.List[string]
Get-ChildItem -Recurse -File -Path $files | Sort-Object FullName | ForEach-Object {
  $relFromBase = $_.FullName.Substring($base.Length + 1)
  $h = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLower()
  $lines.Add("$h  $relFromBase")
}
foreach ($e in $external) {
  $p = Join-Path $base $e.Rel
  if (Test-Path -LiteralPath $p -PathType Leaf) {
    $h = (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLower()
    $lines.Add("$h  $($e.Rel)")
  }
}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllLines((Join-Path $base 'MANIFEST.sha256'), $lines, $utf8NoBom)

# status.txt — literal `git status --porcelain >` (cmd redirect = byte-exact)
cmd /c "git -C D:\MyNetCat_v1.0 status --porcelain > D:\MyNetCat_v1.0\.review\fix-baseline\status.txt"

# tracked/untracked split for the report (one bulk ls-files — no per-file stderr)
$repoCopied = @($copied | Where-Object { $_ -notlike 'refs\*' })
$trackedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
git -C $repo ls-files | ForEach-Object { [void]$trackedSet.Add($_) }
$tracked = New-Object System.Collections.Generic.List[string]
$untracked = New-Object System.Collections.Generic.List[string]
foreach ($rel in $repoCopied) {
  $gitPath = $rel -replace '\\','/'
  if ($trackedSet.Contains($gitPath)) { $tracked.Add($rel) } else { $untracked.Add($rel) }
}

Write-Host "PLAN_FILES=$($planFiles.Count)"
Write-Host "COPIED_TOTAL=$($copied.Count) (repo=$($repoCopied.Count), refs=$($copied.Count - $repoCopied.Count))"
Write-Host "MISSING=$($missing.Count)$(if ($missing.Count) { ': ' + ($missing -join '; ') })"
Write-Host "DENIED=$($denied.Count)$(if ($denied.Count) { ': ' + ($denied -join '; ') })"
Write-Host "TRACKED=$($tracked.Count) UNTRACKED=$($untracked.Count)"
Write-Host "UNTRACKED_LIST: $($untracked -join '; ')"
Write-Host "MANIFEST_LINES=$($lines.Count)"
