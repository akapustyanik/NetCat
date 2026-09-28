param(
    [string]$TargetZip = 'artifacts/Candidate25-source-snapshot.zip',
    [Parameter(Mandatory)][string]$PrivacyFixture
)
$ErrorActionPreference='Stop'
$repoRoot=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$target=[IO.Path]::GetFullPath((Join-Path $repoRoot $TargetZip))
if(Test-Path -LiteralPath $target){throw 'Snapshot already exists; choose a new output path.'}
$excluded=@('.git','.vs','bin','obj','TestResults','artifacts','__pycache__','profiles','secrets','private','vm-secrets')
$extensions=@('.cs','.csproj','.props','.targets','.sln','.slnx','.xaml','.resx','.manifest','.json','.ps1','.py','.md','.txt','.png','.ico','.yml','.yaml','.config')
$files=[Collections.Generic.List[string]]::new()
function Add-SourceTree([string]$Directory) {
    foreach($item in Get-ChildItem -LiteralPath $Directory -Force){
        if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Source snapshot refuses reparse points.'}
        if($item.PSIsContainer){if($item.Name -notin $excluded){Add-SourceTree $item.FullName};continue}
        if($item.Extension -notin $extensions){continue}
        if($item.Name -match '(?i)(credential|secret.fixture|site-a|vpn.profiles|settings.dpapi|desired-state|auth.pass|management.pass)'){continue}
        $files.Add($item.FullName)
    }
}
foreach($folder in @('src','tests','scripts','docs')){
    $path=Join-Path $repoRoot $folder
    if(Test-Path -LiteralPath $path){Add-SourceTree $path}
}
foreach($item in Get-ChildItem -LiteralPath $repoRoot -File){
    if($item.Name -match '^(README.*\.md|THIRD_PARTY_NOTICES\.md|LICENSE.*|.*\.slnx?|Directory\.Build\.(props|targets)|global\.json|NuGet\.config|\.gitignore)$'){$files.Add($item.FullName)}
}
$ordered=$files.ToArray()
[Array]::Sort($ordered,[StringComparer]::Ordinal)
# Scan the exact allowlisted file set, not just documentation. Fixture is external.
$scanResult=Join-Path $repoRoot 'artifacts/source-privacy-scan.json'
New-Item -ItemType Directory -Force (Split-Path $scanResult) | Out-Null
$fileList=Join-Path $repoRoot 'artifacts/source-snapshot-inputs.json'
ConvertTo-Json -InputObject @($ordered) | Set-Content -LiteralPath $fileList -Encoding UTF8
& python (Join-Path $PSScriptRoot 'Test-ShareablePrivacy.py') --fixture $PrivacyFixture --repo $repoRoot --output $scanResult --file-list $fileList
if($LASTEXITCODE -ne 0){throw 'Privacy scan did not pass; snapshot not created.'}
Add-Type -AssemblyName System.IO.Compression
$stream=[IO.File]::Open($target,[IO.FileMode]::CreateNew)
try {
    $archive=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
    try {
        foreach($file in $ordered){
            $relative=$file.Substring($repoRoot.Length+1).Replace('\','/')
            $entry=$archive.CreateEntry($relative,[IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $entry.ExternalAttributes=0
            $input=[IO.File]::OpenRead($file);$output=$entry.Open()
            try{$input.CopyTo($output)}finally{$output.Dispose();$input.Dispose()}
        }
    } finally {$archive.Dispose()}
} finally {$stream.Dispose()}
& python (Join-Path $PSScriptRoot 'Test-ShareablePrivacy.py') --fixture $PrivacyFixture --repo $repoRoot --output $scanResult $target
if($LASTEXITCODE -ne 0){throw 'Archive privacy scan failed; archive must not be shared.'}
Get-FileHash -LiteralPath $target -Algorithm SHA256
