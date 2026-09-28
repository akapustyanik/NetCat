# Packages Candidate25 VM input zip containing published NetCat.VmAcceptance and bin/
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$targetZip = Join-Path $repoRoot 'artifacts/Candidate25-vm-input.zip'

if (Test-Path -LiteralPath $targetZip) {
    Remove-Item -LiteralPath $targetZip -Force
}

$tempStaging = Join-Path $repoRoot ("artifacts/.vm-input-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force (Join-Path $tempStaging "runner") | Out-Null
New-Item -ItemType Directory -Force (Join-Path $tempStaging "bin") | Out-Null

try {
    Write-Host "Publishing NetCat.VmAcceptance..."
    dotnet publish (Join-Path $repoRoot 'tests/NetCat.VmAcceptance/NetCat.VmAcceptance.csproj') -c Release -r win-x64 --self-contained true -o (Join-Path $tempStaging "runner") -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw "Publish NetCat.VmAcceptance failed" }

    Write-Host "Copying bin/ modules..."
    Copy-Item -Path (Join-Path $repoRoot 'bin/*') -Destination (Join-Path $tempStaging "bin") -Recurse -Force

    Write-Host "Packaging root marker and controlled fixtures..."
    New-Item -ItemType File -Force (Join-Path $tempStaging "NetCat.sln") | Out-Null
    $uiStaging = Join-Path $tempStaging "src/NetCat.UI"
    New-Item -ItemType Directory -Force $uiStaging | Out-Null
    Copy-Item (Join-Path $repoRoot "src/NetCat.UI/MainWindow.xaml") $uiStaging -Force
    Copy-Item (Join-Path $repoRoot "src/NetCat.UI/MainWindow.xaml.cs") $uiStaging -Force

    Write-Host "Creating $targetZip..."
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($tempStaging, $targetZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    Write-Host "VM input packaged: $targetZip ($([Math]::Round((Get-Item $targetZip).Length / 1MB, 2)) MB)"
} finally {
    if (Test-Path -LiteralPath $tempStaging) {
        Remove-Item -LiteralPath $tempStaging -Recurse -Force
    }
}
