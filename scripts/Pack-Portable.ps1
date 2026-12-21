param([Parameter(Mandatory=$true)][string]$Folder,[Parameter(Mandatory=$true)][string]$Archive,[switch]$TestBuild,[string]$Updater)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Archive) { throw 'Archive already exists; do not overwrite a release.' }
$taskRoot=(Resolve-Path -LiteralPath $Folder).Path

# Reparse point check on root folder
$rootItem = Get-Item -LiteralPath $taskRoot
if(($rootItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'Staging root must not be a reparse point/junction.' }

$manifestPath = Join-Path $taskRoot 'metadata/release-manifest.json'
if(-not (Test-Path -LiteralPath $manifestPath)) { throw 'Missing metadata/release-manifest.json in staging root.' }
$taskManifest=Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json

# UPD-2a: релизный пакет обязан нести доверенную подпись Authenticode (RELEASE_GUIDE.md:55);
# -TestBuild освобождает локальный тестовый архив от этого требования.
if(-not $TestBuild) {
    $taskExeSignature=Get-AuthenticodeSignature -LiteralPath (Join-Path $taskRoot 'NetCat.exe')
    if($taskExeSignature.Status -ne 'Valid') { throw "Релизный пакет требует доверенную подпись NetCat.exe (статус: $($taskExeSignature.Status)). Выполните scripts/Sign-Release.ps1, затем пересоздайте манифест и архив." }
}

if(-not $TestBuild -and -not $env:NETCAT_RELEASE_KEY_FILE -and -not $env:NETCAT_RELEASE_KEY_BASE64 -and -not (Test-Path -LiteralPath (Join-Path $env:USERPROFILE '.netcat-release/release-key.dpapi'))) { throw 'Detached Ed25519 signing requires a release key outside the repository.' }

# Allowed root files
$allowedRootFiles = @(
    'NetCat.exe',
    'NetCat.dll',
    'NetCat-Publisher.cer',
    'README.md',
    'THIRD_PARTY_NOTICES.md',
    'RELEASE_NOTES.md',
    'modules.lock.json',
    'modules/modules.lock.json',
    'metadata/release-manifest.json',
    'metadata/release-manifest.sig',
    'metadata/installed.json'
)

# Load independent canonical component allowlist
$allowlistFile = Join-Path (Split-Path $PSScriptRoot -Parent) 'src/NetCat.Engine/PackageComponentAllowlist.json'
if(-not (Test-Path -LiteralPath $allowlistFile)) { throw "Cannot find canonical package allowlist: $allowlistFile" }
$approvedComponents = [System.Collections.Generic.HashSet[string]]::new([string[]](Get-Content -Raw -LiteralPath $allowlistFile | ConvertFrom-Json), [System.StringComparer]::OrdinalIgnoreCase)

# Build strict manifest-driven allowlist of full relative paths
$allowedPaths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$manifestHashes = [System.Collections.Generic.Dictionary[string,string]]::new([System.StringComparer]::OrdinalIgnoreCase)

foreach($rf in $allowedRootFiles) {
    $allowedPaths.Add($rf) | Out-Null
}

foreach($taskComponent in $taskManifest.Components) {
    foreach($taskFile in $taskComponent.Files) {
        $p = $taskFile.Path.Replace('\','/')
        # Independent source-of-truth check: component files must be in canonical inventory
        if(-not $approvedComponents.Contains($p) -and -not ($allowedRootFiles -contains $p)) {
            throw "Manifest contains unapproved component file: $p"
        }
        $allowedPaths.Add($p) | Out-Null
        $manifestHashes[$p] = $taskFile.Sha256
        $localFile = Join-Path $taskRoot $taskFile.Path
        if(-not (Test-Path -LiteralPath $localFile)) { throw "Manifest declared file missing from staging: $($taskFile.Path)" }
        $actualHash = (Get-FileHash -LiteralPath $localFile -Algorithm SHA256).Hash
        if($actualHash -ne $taskFile.Sha256) { throw "Manifest mismatch: $($taskFile.Path)" }
    }
}

if(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'metadata') -Filter 'update*' -ErrorAction SilentlyContinue) { throw 'Use a clean build folder, not a used installation.' }

# Reparse point check on all directories
foreach($dir in Get-ChildItem -LiteralPath $taskRoot -Directory -Recurse) {
    if(($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Reparse point/junction directory detected: $($dir.FullName)" }
}

$forbiddenRegex = '(\.key|\.pfx|\.dpapi|\.corrupt|\.restore|\.bak|\.pdb|\.trx|\.tmp)$|secret|private|NetCat-Key-Backup|settings\.dpapi|desired-state\.json|profiles\.json|tor-bridges\.txt|resource-diagnostics|credentials\.json|account\.txt|token|password'
$allowedExts = @('.exe','.dll','.json','.dat','.cer','.md','.txt','.pyd','.py','.pyc','.zip','.ico','.png','.pem','.xml','.config','.sys','.bat','.ps1','.vbs','.reg','.cat','._pth','.typed','.h','.pyi','.apache','.bsd','.cfg','.sig','.bin','.backup','.enabled','')
$trustedCacertHash = '9CC2A774B5198DCFF14D9BE1E66091F538975D867CE029A96BCE15A55DFD730F'

# Strict scan of all files in staging
foreach($checkFile in Get-ChildItem -LiteralPath $taskRoot -File -Recurse) {
    if(($checkFile.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Reparse point/symlink file detected: $($checkFile.FullName)" }
    $norm = $checkFile.FullName.Substring($taskRoot.Length+1).Replace('\','/')
    if($norm.StartsWith('/') -or $norm.StartsWith('../') -or $norm.Contains('/../')) { throw "Path traversal detected: $norm" }

    # Strict allowlist: must be in declared manifest or authorized root files
    if(-not $allowedPaths.Contains($norm)) { throw "Unapproved extra file in staging: $norm" }
    if($norm.StartsWith('modules/') -and -not $approvedComponents.Contains($norm)) { throw "Unapproved component file in staging: $norm" }

    if($checkFile.Name -match $forbiddenRegex -or $norm -match $forbiddenRegex) { throw "Forbidden file pattern in staging: $norm" }
    if($checkFile.Extension -eq '.pem') {
        if($norm -notmatch 'certifi/cacert\.pem$') { throw "Unauthorized PEM certificate in staging: $norm" }
        $pemHash = (Get-FileHash -LiteralPath $checkFile.FullName -Algorithm SHA256).Hash
        if($pemHash -ne $trustedCacertHash) { throw "PEM certificate hash mismatch: $norm" }
    }
    if($checkFile.Extension -notin $allowedExts -and $checkFile.Name -notin @('LICENSE','geoip','geoip6','torrc-defaults')) { throw "Unapproved file extension in staging: $norm" }
}

# Validate metadata/installed.json when present
if(Test-Path -LiteralPath (Join-Path $taskRoot 'metadata/installed.json')) {
    $installedPath = Join-Path $taskRoot 'metadata/installed.json'
    if((Get-Item -LiteralPath $installedPath).Length -gt 16384) { throw "metadata/installed.json exceeds maximum size of 16KB" }
    $installedObj = Get-Content -Raw -LiteralPath $installedPath | ConvertFrom-Json
    if(-not $installedObj.netcat) { throw "metadata/installed.json missing required 'netcat' version" }
}

# Validate RELEASE_NOTES.md when present
if(Test-Path -LiteralPath (Join-Path $taskRoot 'RELEASE_NOTES.md')) {
    $notesPath = Join-Path $taskRoot 'RELEASE_NOTES.md'
    if((Get-Item -LiteralPath $notesPath).Length -gt 65536) { throw "RELEASE_NOTES.md exceeds maximum size of 64KB" }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
$taskArchive=[IO.Path]::GetFullPath($Archive)
$taskZip=[IO.Compression.ZipFile]::Open($taskArchive,[IO.Compression.ZipArchiveMode]::Create)
try {
 foreach($taskFile in Get-ChildItem -LiteralPath $taskRoot -File -Recurse) {
  $taskRelative=$taskFile.FullName.Substring($taskRoot.Length+1).Replace('\','/')
  if(-not $allowedPaths.Contains($taskRelative)) { throw "Attempted to package unapproved file: $taskRelative" }
  [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($taskZip,$taskFile.FullName,$taskRelative,[IO.Compression.CompressionLevel]::Optimal) | Out-Null
 }
} finally { $taskZip.Dispose() }

# Post-ZIP validation: verify every archive entry is strictly in allowlist
$verifyZip = [IO.Compression.ZipFile]::OpenRead($taskArchive)
try {
    foreach($entry in $verifyZip.Entries) {
        $entryNorm = $entry.FullName.Replace('\','/')
        if(-not $allowedPaths.Contains($entryNorm)) { throw "Zip contains unauthorized entry: $entryNorm" }
    }
} finally { $verifyZip.Dispose() }

[IO.File]::WriteAllText($taskArchive+'.sha256',(Get-FileHash -LiteralPath $taskArchive -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($taskArchive)+[Environment]::NewLine)

if(-not $TestBuild) {
 $taskSigningArgs=@($taskRoot,$taskArchive)
 if($Updater) { $taskSigningArgs+=(Resolve-Path -LiteralPath $Updater).Path }
 dotnet run --project (Join-Path (Split-Path $PSScriptRoot -Parent) 'src/NetCat.ReleaseTool') -c Release -- @taskSigningArgs
 if($LASTEXITCODE -ne 0) {
     # UPD-2c: сбой подписи не должен оставлять полуфабрикат, блокирующий повтор (:3 «Archive already exists»).
     foreach($taskPartial in @($taskArchive,($taskArchive+'.sha256'),(Join-Path (Split-Path $taskArchive -Parent) 'release-manifest.json'),(Join-Path (Split-Path $taskArchive -Parent) 'release-manifest.sig'))) { Remove-Item -LiteralPath $taskPartial -Force -ErrorAction SilentlyContinue }
     throw 'Detached release signing failed. Do not publish the archive. Полуфабрикат удалён — повторите Pack-Portable.'
 }
}
