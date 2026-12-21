param([Parameter(Mandatory=$true)][string]$Folder,[string]$Version,[switch]$RequireSignature)
$ErrorActionPreference='Stop'
$taskProps=[xml](Get-Content -Raw -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) 'Directory.Build.props'))
if(-not $Version) { $Version=[string]$taskProps.Project.PropertyGroup.Version }
$taskRoot=(Resolve-Path -LiteralPath $Folder).Path
$allowlistFile = Join-Path (Split-Path $PSScriptRoot -Parent) 'src/NetCat.Engine/PackageComponentAllowlist.json'
if(-not (Test-Path -LiteralPath $allowlistFile)) { throw "Cannot find canonical package allowlist: $allowlistFile" }
$approvedComponents = [System.Collections.Generic.HashSet[string]]::new([string[]](Get-Content -Raw -LiteralPath $allowlistFile | ConvertFrom-Json), [System.StringComparer]::OrdinalIgnoreCase)

$allowedRootFiles = @(
    'NetCat.exe',
    'NetCat.dll',
    'NetCat-Publisher.cer',
    'README.md',
    'THIRD_PARTY_NOTICES.md',
    'RELEASE_NOTES.md',
    'modules.lock.json',
    'metadata/release-manifest.json',
    'metadata/release-manifest.sig',
    'metadata/installed.json'
)

$forbiddenRegex = '(\.key|\.pfx|\.dpapi|\.corrupt|\.restore|\.bak|\.pdb|\.trx|\.tmp)$|secret|private|NetCat-Key-Backup|settings\.dpapi|desired-state\.json|profiles\.json|tor-bridges\.txt|resource-diagnostics'
$allowedExts = @('.exe','.dll','.json','.dat','.cer','.md','.txt','.pyd','.py','.pyc','.zip','.ico','.png','.pem','.xml','.config','.sys','.bat','.ps1','.vbs','.reg','.cat','._pth','.typed','.h','.pyi','.apache','.bsd','.cfg','.sig','.bin','.backup','.enabled','')
foreach($checkFile in Get-ChildItem -LiteralPath $taskRoot -File -Recurse) {
    $norm = $checkFile.FullName.Substring($taskRoot.Length+1).Replace('\','/')
    if($checkFile.Name -match $forbiddenRegex -or $norm -match $forbiddenRegex) { throw "Forbidden file in staging: $($checkFile.FullName)" }
    if($checkFile.Extension -eq '.pem' -and $norm -notmatch 'certifi/cacert\.pem$') { throw "Unauthorized PEM certificate in staging: $($checkFile.FullName)" }
    if($norm.StartsWith('modules/') -and -not $approvedComponents.Contains($norm)) { throw "Unapproved component file in staging: $norm" }
    if(-not $norm.StartsWith('modules/') -and -not ($allowedRootFiles -contains $norm)) { throw "Unapproved root/metadata file in staging: $norm" }
    if($checkFile.Extension -notin $allowedExts -and $checkFile.Name -notin @('LICENSE','geoip','geoip6','torrc-defaults')) { throw "Unapproved file extension in staging: $($checkFile.FullName)" }
}
if($RequireSignature -and (Get-AuthenticodeSignature -LiteralPath (Join-Path $taskRoot 'NetCat.exe')).Status -ne 'Valid') { throw 'Release requires a trusted Authenticode signature.' }
$taskLock=Get-Content -Raw -LiteralPath (Join-Path $taskRoot 'modules/modules.lock.json') | ConvertFrom-Json
$taskVersions=@{netcat=$Version}
foreach($taskEntry in $taskLock) { $taskVersions[$taskEntry.key]=$taskEntry.version }
$taskComponents=@()
foreach($required in 'tor','sing-box','xray','zapret','tg-ws-proxy','openvpn','wintun','geoip','geosite') {
 if(-not $taskVersions.ContainsKey($required) -or -not (Test-Path -LiteralPath (Join-Path $taskRoot "modules/$required") -PathType Container)) {
  throw "Компонент $required отсутствует в полной сборке NetCat. Проверьте modules.lock.json и staging."
 }
}
foreach($taskKey in $taskVersions.Keys | Sort-Object) {
 if($taskKey -ne 'netcat') {
  $taskSource=Join-Path $taskRoot "modules/$taskKey/netcat-source.json"
  if(Test-Path -LiteralPath $taskSource) { $taskVersions[$taskKey]=(Get-Content -Raw -LiteralPath $taskSource | ConvertFrom-Json).Version }
 }
 if(-not $taskVersions[$taskKey]) { throw "Компонент $taskKey без версии: нет netcat-source.json или записи в modules/modules.lock.json" }
 $taskFiles=@()
 if($taskKey -eq 'netcat') { $taskCandidates=@(Get-Item -LiteralPath (Join-Path $taskRoot 'NetCat.exe')) }
 else {
  $taskFolders=@($taskKey); if($taskKey -eq 'tg-ws-proxy') { $taskFolders+= 'tg-runtime' }
  $taskCandidates=@(foreach($taskSub in $taskFolders) { Get-ChildItem -LiteralPath (Join-Path $taskRoot "modules/$taskSub") -File -Recurse })
  if($taskKey -in @('sing-box','openvpn')) { $taskCandidates=@($taskCandidates | Where-Object Name -ne 'wintun.dll') }
  if($taskKey -eq 'wintun') { foreach($taskSecondary in @('sing-box','openvpn')) { $taskCandidates+=Get-Item -LiteralPath (Join-Path $taskRoot "modules/$taskSecondary/wintun.dll") } }
 }
 foreach($taskFile in $taskCandidates) {
  $taskRelative=$taskFile.FullName.Substring($taskRoot.Length+1).Replace('\','/')
  if($taskRelative.StartsWith('modules/') -and -not $approvedComponents.Contains($taskRelative)) {
   throw "Unapproved component file encountered: $taskRelative"
  }
  $taskFiles+=@{Path=$taskRelative;Sha256=(Get-FileHash -LiteralPath $taskFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
 }
 $taskComponents+=@{Key=$taskKey;Version=$taskVersions[$taskKey];Files=@($taskFiles)}
}
New-Item -ItemType Directory -Force (Join-Path $taskRoot 'metadata') | Out-Null
$taskEncoding=[Text.UTF8Encoding]::new($false)
$taskManifest=@{Schema=1;Version=$Version;Components=$taskComponents}
$minimum=[string]$taskProps.Project.PropertyGroup.MinimumUpdaterVersion
if($minimum) { $taskManifest.MinimumUpdaterVersion=$minimum }
[IO.File]::WriteAllText((Join-Path $taskRoot 'metadata/release-manifest.json'),($taskManifest|ConvertTo-Json -Depth 9),$taskEncoding)
[IO.File]::WriteAllText((Join-Path $taskRoot 'metadata/installed.json'),($taskVersions|ConvertTo-Json),$taskEncoding)
