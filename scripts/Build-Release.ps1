param([string]$Version = '1.0.0',[switch]$CandidateConfirmed,[string]$Thumbprint,[string]$SignTool,[switch]$Clean,[string]$UpdaterVersion = $Version,[string]$UpdaterAsset)
$ErrorActionPreference='Stop'
if(-not $CandidateConfirmed) { throw 'Validate the candidate manually before preparing release assets. This script never publishes.' }
$taskRoot=Split-Path $PSScriptRoot -Parent
$taskProps=[xml](Get-Content -Raw -LiteralPath (Join-Path $taskRoot 'Directory.Build.props'))
if($Version -ne [string]$taskProps.Project.PropertyGroup.Version) { throw 'Version must match Directory.Build.props.' }
$taskFolder=Join-Path $taskRoot "artifacts/NetCat-$Version"
$taskAssets=Join-Path $taskRoot "artifacts/release-$Version"
# UPD-2a: найти сертификат подписи заранее (до Build-Test), чтобы падать быстро и без пересборки.
# Порядок — RELEASE_GUIDE.md:55: подпись → манифест → ZIP; Sign-Release.ps1 требует Thumbprint+SignTool.
if(-not $SignTool) {
    $taskSignTool=Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
    if(-not $taskSignTool) {
        $taskSignTool=Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    }
    if($taskSignTool) { $SignTool=$taskSignTool }
}
if(-not $SignTool) { throw 'signtool.exe не найден: передайте -SignTool <путь> или установите Windows SDK.' }
if(-not $Thumbprint) {
    $taskCert=Get-ChildItem Cert:\CurrentUser\My -ErrorAction SilentlyContinue |
        Where-Object { $_.HasPrivateKey -and $_.Subject -match 'NetCat' } | Sort-Object NotAfter -Descending | Select-Object -First 1
    if($taskCert) { $Thumbprint=$taskCert.Thumbprint }
}
if(-not $Thumbprint) { throw 'Сертификат подписи не найден в хранилище CurrentUser\My: передайте -Thumbprint <sha1> или установите сертификат издателя NetCat с закрытым ключом.' }
# UPD-2e: -Clean пересобирает версию с нуля вместо голого throw при существующих каталогах.
if((Test-Path -LiteralPath $taskFolder) -or (Test-Path -LiteralPath $taskAssets)) {
    if(-not $Clean) { throw 'Existing release assets are immutable; never overwrite them. Для пересборки той же версии передайте -Clean.' }
    foreach($taskStale in @($taskFolder,$taskAssets)) { if(Test-Path -LiteralPath $taskStale) { Remove-Item -LiteralPath $taskStale -Recurse -Force } }
}
& (Join-Path $PSScriptRoot 'Build-Test.ps1') -BuildName "NetCat-$Version"
# UPD-2a: подпись Authenticode между Build-Test и Pack-Portable. Подпись меняет хэш exe,
# поэтому манифест пересоздаётся сразу после подписи (требование Sign-Release.ps1:8).
& (Join-Path $PSScriptRoot 'Sign-Release.ps1') -Executable (Join-Path $taskFolder 'NetCat.exe') -Thumbprint $Thumbprint -SignTool $SignTool
& (Join-Path $PSScriptRoot 'Write-PackageManifest.ps1') -Folder $taskFolder -RequireSignature
New-Item -ItemType Directory -Path $taskAssets | Out-Null
if($UpdaterVersion -cnotmatch '^\d+\.\d+\.\d+(?:-[a-zA-Z0-9.]+)?$') { throw 'Invalid updater version.' }
$taskWorker=Join-Path $taskAssets "NetCat.Updater-v$UpdaterVersion-win-x64.exe"
if($UpdaterAsset) {
    Copy-Item -LiteralPath (Resolve-Path -LiteralPath $UpdaterAsset).Path -Destination $taskWorker
} else {
    $workerBuild=Join-Path $taskRoot "artifacts/worker-build-$UpdaterVersion"
    dotnet publish (Join-Path $taskRoot 'src/NetCat.UpdateWorker') -c Release -r win-x64 --self-contained true -o $workerBuild -p:Version=$UpdaterVersion -p:InformationalVersion=$UpdaterVersion -p:DebugType=None -p:DebugSymbols=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -warnaserror
    if($LASTEXITCODE -ne 0) { throw 'Updater build failed.' }
    Copy-Item -LiteralPath (Join-Path $workerBuild 'NetCat.UpdateWorker.exe') -Destination $taskWorker
    & (Join-Path $PSScriptRoot 'Sign-Release.ps1') -Executable $taskWorker -Thumbprint $Thumbprint -SignTool $SignTool
}
& (Join-Path $PSScriptRoot 'Pack-Portable.ps1') -Folder $taskFolder -Archive (Join-Path $taskAssets "NetCat-v$Version-win-x64.zip") -Updater $taskWorker
Copy-Item -LiteralPath (Join-Path $taskFolder 'NetCat-Publisher.cer') -Destination $taskAssets
Write-Output "Signed assets prepared in $taskAssets. NOT PUBLISHED."
