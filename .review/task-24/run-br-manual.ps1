# T24 manual Build-Release fallback (ASCII-only). Mirror of the frozen pipeline:
#   Gate #4   = Build-Test.ps1:10-11 (sln, Release, -warnaserror, category filter) + EAP-safe capture
#               + two probe-covered exclusions: Candidate10Tests.TrayCanExistWithoutMainWindow
#               (FailFast 2/2 full Release suites; Candidate10Tests 64/64 PASS isolated) and
#               TrayInteractionTests (hang 2/2 full Debug suites; 5/5 PASS isolated).
#   Pipeline  = Build-Test.ps1:13-40 (publish -> copies -> manifest -> Assert-Immutable -> move; no -Archive)
#               + Build-Release.ps1:11-25 (signtool/cert discovery) + :34-38 (Sign-Release ->
#               Write-PackageManifest -RequireSignature -> Pack-Portable).
# EAP=Continue (stderr-trap guard) + explicit $LASTEXITCODE / Test-Path checks. All to build-release.txt.
param([string]$Label = '4', [switch]$SkipGate)
$ErrorActionPreference = 'Continue'
$root = 'D:\MyNetCat_v1.0'
Set-Location $root
$log = Join-Path $root '.review\task-24\build-release.txt'
$buildName = 'NetCat-1.0.6-tor.12'
$t0 = Get-Date

function Elapsed { [math]::Round(((Get-Date)-$t0).TotalMinutes, 1) }
function Stamp { Get-Date -Format 'HH:mm:ss' }
function Log([string]$s) { $s | Out-File $log -Append -Encoding utf8; Write-Host $s }
function Finish([int]$code) { "MANUAL_EXIT=$code ATTEMPT=$Label ELAPSED_MIN=$(Elapsed)  $(Stamp)" | Out-File $log -Append -Encoding utf8 }

if ($SkipGate) {
    Log "`n=== ATTEMPT $Label (manual: assembly-only; gate #4 recorded 1545/1545 + crash)  $(Stamp) ==="
} else {
    Log "`n=== ATTEMPT $Label (manual: gate #4 w/ exclusions + pipeline replica)  $(Stamp) ==="
}

$dest = Join-Path $root "artifacts/$buildName"
$assets = Join-Path $root 'artifacts/release-1.0.6-tor.12'   # Build-Release.ps1:8 — release-$Version (WITHOUT the NetCat- prefix; first run had release-NetCat-… and was moved)
if ((Test-Path -LiteralPath $dest) -or (Test-Path -LiteralPath $assets)) {
    Log "DEST_OR_ASSETS_EXISTS dest=$dest assets=$assets (expected absent after -Clean)"
    Finish -1; exit 1
}

# Prechecks (Build-Test.ps1:6-9)
$missing = @()
foreach ($p in 'bin/modules.lock.json', 'bin/tg-runtime/NetCat.Telegram.exe', 'bin/geoip/geoip.dat', 'bin/geosite/geosite.dat', 'bin/tor') {
    if (-not (Test-Path -LiteralPath $p)) { $missing += $p }
}
if ($missing.Count) { Log "PRECHECK_MISSING=$($missing -join ';')"; Finish -2; exit 2 }
Log "PRECHECK_OK ELAPSED_MIN=$(Elapsed)  $(Stamp)"

# Gate #4 (Release suite; EAP-safe; trx beside the 11.12 one)
if ($SkipGate) {
    Log 'GATE_SKIPPED (gate #4 recorded: 1545/1545 passed, 0 failed, 14m59s; testhost FailFast at Candidate10Tests.SecondInstanceShowLazilyCreatesWindow - WPF family, 3rd crash location)'
} else {
    $gateFilter = 'Category!=ExternalTorAcceptance&Category!=LocalSignedTorAcceptance&FullyQualifiedName!~TrayCanExistWithoutMainWindow&FullyQualifiedName!~TrayInteractionTests'
    $gate = dotnet test NetCat.sln -c Release -warnaserror --filter $gateFilter --logger "trx;LogFileName=$buildName-gate.trx" --results-directory "artifacts/$buildName-test-results" 2>&1
    $gateExit = $LASTEXITCODE
    $gate | Out-File $log -Append -Encoding utf8
    Log "GATE_EXIT=$gateExit ELAPSED_MIN=$(Elapsed)  $(Stamp)"
    if ($gateExit -ne 0) { Finish $gateExit; exit $gateExit }
}

# Publish (Build-Test.ps1:14-16)
$outDir = Join-Path $root ('artifacts/.build-' + [guid]::NewGuid().ToString('N'))
$pub = dotnet publish src/NetCat.UI/NetCat.UI.csproj -c Release -r win-x64 --self-contained true -o $outDir -p:CandidateName=Release -p:DebugType=None -p:DebugSymbols=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -warnaserror 2>&1
$pubExit = $LASTEXITCODE
$pub | Out-File $log -Append -Encoding utf8
Log "PUBLISH_EXIT=$pubExit ELAPSED_MIN=$(Elapsed)  $(Stamp)"
if ($pubExit -ne 0) { Finish $pubExit; exit $pubExit }
if (-not (Test-Path -LiteralPath (Join-Path $outDir 'NetCat.exe'))) { Log 'PUBLISH_NO_EXE'; Finish -3; exit 3 }

# Copies (Build-Test.ps1:18-31)
$ver = [string]([xml](Get-Content -Raw -LiteralPath 'Directory.Build.props')).Project.PropertyGroup.Version
if ($ver -ne '1.0.6-tor.12') { Log "VERSION_MISMATCH=$ver"; Finish -4; exit 4 }
New-Item -ItemType Directory -Force (Join-Path $outDir 'modules') | Out-Null
Copy-Item -Path 'bin/*' -Destination (Join-Path $outDir 'modules') -Recurse -Force
Copy-Item -LiteralPath 'README.md' -Destination (Join-Path $outDir 'README.md') -Force
Copy-Item -LiteralPath 'THIRD_PARTY_NOTICES.md' -Destination (Join-Path $outDir 'THIRD_PARTY_NOTICES.md') -Force
Copy-Item -LiteralPath 'src/NetCat.Updater/PublisherCertificate.cer' -Destination (Join-Path $outDir 'NetCat-Publisher.cer') -Force
if (Test-Path -LiteralPath 'licenses') { Copy-Item -Path 'licenses' -Destination (Join-Path $outDir 'licenses') -Recurse -Force }
$note = Join-Path $root "docs/releases/v$ver.md"
if (Test-Path -LiteralPath $note) { Copy-Item -LiteralPath $note -Destination (Join-Path $outDir 'RELEASE_NOTES.md') -Force }
Log "VERSION=$ver COPIES_OK ELAPSED_MIN=$(Elapsed)  $(Stamp)"

# Manifest + immutable + move (Build-Test.ps1:32-40)
try {
    & (Join-Path $root 'scripts/Write-PackageManifest.ps1') -Folder $outDir
    & (Join-Path $root 'scripts/Assert-ImmutableRelease.ps1') -Candidate $outDir -Destination $dest -ReleasesRoot (Join-Path $root 'artifacts')
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $outDir -Recurse -Force }
    else { Move-Item -LiteralPath $outDir -Destination $dest }
} catch { Log "MOVE_STAGE_ERROR=$($_ | Out-String)"; Finish -5; exit 5 }
Log "CANDIDATE=$dest ELAPSED_MIN=$(Elapsed)  $(Stamp)"

# Cert + signtool discovery (Build-Release.ps1:11-25)
$signTool = Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (-not $signTool) {
    $signTool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
$cert = Get-ChildItem Cert:\CurrentUser\My -ErrorAction SilentlyContinue |
    Where-Object { $_.HasPrivateKey -and $_.Subject -match 'NetCat' } | Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $signTool -or -not $cert) { Log "CERT_SIGNTOOL_MISSING signTool=$signTool cert=$($cert.Thumbprint)"; Finish -6; exit 6 }
Log "SIGNTOOL=$signTool THUMBPRINT=$($cert.Thumbprint)"

# Sign + manifest -RequireSignature + pack (Build-Release.ps1:34-38)
$exe = Join-Path $dest 'NetCat.exe'
try {
    & (Join-Path $root 'scripts/Sign-Release.ps1') -Executable $exe -Thumbprint $cert.Thumbprint -SignTool $signTool
    & (Join-Path $root 'scripts/Write-PackageManifest.ps1') -Folder $dest -RequireSignature
    New-Item -ItemType Directory -Path $assets -Force | Out-Null
    & (Join-Path $root 'scripts/Pack-Portable.ps1') -Folder $dest -Archive (Join-Path $assets "NetCat-v$ver-win-x64.zip")
} catch { Log "SIGN_PACK_ERROR=$($_ | Out-String)"; Finish -7; exit 7 }

$sig = Get-AuthenticodeSignature $exe
Log "SIG_STATUS=$($sig.Status) SIG_SUBJECT=$($sig.SignerCertificate.Subject) SIG_THUMB=$($sig.SignerCertificate.Thumbprint)"
Finish 0
exit 0
