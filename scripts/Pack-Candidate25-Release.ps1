param([string]$BuildName = 'NetCat-1.0.0-beta.1-Candidate25')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
Push-Location $taskRoot
try {
    $taskDestination = Join-Path $taskRoot "artifacts/$BuildName"
    if (Test-Path -LiteralPath $taskDestination) {
        Remove-Item -LiteralPath $taskDestination -Recurse -Force
    }
    $taskOutput = Join-Path $taskRoot ("artifacts/.build-"+[guid]::NewGuid().ToString('N'))
    $candidateName = if($BuildName -match '(Candidate\d+)$') { $Matches[1] } else { 'Release' }
    Write-Host "Publishing NetCat.UI single-file..."
    dotnet publish src/NetCat.UI/NetCat.UI.csproj -c Release -r win-x64 --self-contained true -o $taskOutput -p:CandidateName=$candidateName -p:DebugType=None -p:DebugSymbols=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    New-Item -ItemType Directory -Force (Join-Path $taskOutput 'modules') | Out-Null
    Copy-Item -Path (Join-Path $taskRoot 'bin/*') -Destination (Join-Path $taskOutput 'modules') -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $taskRoot 'README.md') -Destination (Join-Path $taskOutput 'README.md') -Force
    Copy-Item -LiteralPath (Join-Path $taskRoot 'THIRD_PARTY_NOTICES.md') -Destination (Join-Path $taskOutput 'THIRD_PARTY_NOTICES.md') -Force
    if (Test-Path -LiteralPath (Join-Path $taskRoot 'licenses')) {
        Copy-Item -Path (Join-Path $taskRoot 'licenses') -Destination (Join-Path $taskOutput 'licenses') -Recurse -Force
    }
    $taskPropsXml = [xml](Get-Content -Raw -LiteralPath (Join-Path $taskRoot 'Directory.Build.props'))
    $taskVer = [string]$taskPropsXml.Project.PropertyGroup.Version
    $taskNote = Join-Path $taskRoot "docs/releases/v$taskVer.md"
    if (Test-Path -LiteralPath $taskNote) {
        Copy-Item -LiteralPath $taskNote -Destination (Join-Path $taskOutput 'RELEASE_NOTES.md') -Force
    }
    & (Join-Path $PSScriptRoot 'Write-PackageManifest.ps1') -Folder $taskOutput
    Move-Item -LiteralPath $taskOutput -Destination $taskDestination
    Write-Host "Created release folder: $taskDestination"
    
    $reviewZip = Join-Path $taskRoot "artifacts/$BuildName-review.zip"
    if (Test-Path -LiteralPath $reviewZip) { Remove-Item -LiteralPath $reviewZip -Force }
    if (Test-Path -LiteralPath ($reviewZip + '.sha256')) { Remove-Item -LiteralPath ($reviewZip + '.sha256') -Force }
    & (Join-Path $PSScriptRoot 'Pack-Portable.ps1') -Folder $taskDestination -Archive $reviewZip -TestBuild
    Write-Host "Created review zip: $reviewZip"
} finally {
    Pop-Location
}
