param(
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [string]$Runner
)
$ErrorActionPreference='Stop'
if (-not $Runner) {
    $Runner = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\tests\NetCat.VmAcceptance\bin\Debug\net8.0-windows\NetCat.VmAcceptance.exe'))
}
$files=@(Get-ChildItem -LiteralPath $EvidenceDirectory -Filter '*-25.1.json' -File)
if(-not $files.Count){throw 'No Candidate25.1 evidence found.'}
$invalid=0
foreach($file in $files){
    & $Runner --validate-evidence $file.FullName | Out-Null
    if($LASTEXITCODE -ne 0){$invalid++}
}
[ordered]@{AuditedFiles=$files.Count;InvalidEvidence=$invalid;Status=if($invalid -eq 0){'ConfirmedPass'}else{'ConfirmedFail'}} | ConvertTo-Json
if($invalid){exit 1}
