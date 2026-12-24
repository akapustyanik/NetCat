$ErrorActionPreference = 'Stop'
$repoRoot = 'd:\MyNetCat_v1.0'
$evidenceDir = Join-Path $repoRoot 'artifacts\Candidate30-acceptance-evidence'
if (-not (Test-Path $evidenceDir)) { New-Item -ItemType Directory -Force $evidenceDir | Out-Null }

$testScripts = @(
    'Test-01-CleanStartup.ps1',
    'Test-02-04-OpenVpnCrashRecovery.ps1',
    'Test-05-SameDestination.ps1',
    'Test-06-07-PhysicalInterruption.ps1',
    'Test-10-SameGenerationRepair.ps1',
    'Test-11-RepeatedApply.ps1',
    'Test-13-DefaultRouteRegressions.ps1',
    'Test-14-HardCrashJournalCleanup.ps1',
    'Test-15-XraySidecarRecovery.ps1',
    'Test-16-18-SecurityRouting.ps1',
    'Test-19-ShortSoak.ps1'
)

$summary = @()

foreach ($script in $testScripts) {
    $scriptPath = Join-Path $repoRoot "scripts\verification\acceptance_c30\$script"
    Write-Host "`n========================================================" -ForegroundColor Cyan
    Write-Host "RUNNING: $script" -ForegroundColor Cyan
    Write-Host "========================================================" -ForegroundColor Cyan
    $startTime = [datetime]::UtcNow

    try {
        & powershell.exe -ExecutionPolicy Bypass -File $scriptPath
        $duration = ([datetime]::UtcNow - $startTime).TotalSeconds
        $summary += [ordered]@{
            Script = $script
            Status = "SUCCESS"
            DurationSec = [math]::Round($duration, 1)
            Error = $null
        }
    } catch {
        $duration = ([datetime]::UtcNow - $startTime).TotalSeconds
        Write-Host "FAILED: $script - $_" -ForegroundColor Red
        $summary += [ordered]@{
            Script = $script
            Status = "FAILED"
            DurationSec = [math]::Round($duration, 1)
            Error = $_.ToString()
        }
    }
}

Write-Host "`n========================================================" -ForegroundColor Green
Write-Host "ACCEPTANCE RUN SUMMARY" -ForegroundColor Green
Write-Host "========================================================" -ForegroundColor Green
$summary | Format-Table -Auto | Out-String | Write-Host

$summaryJson = $summary | ConvertTo-Json -Depth 5
Set-Content -LiteralPath (Join-Path $evidenceDir 'acceptance-run-summary.json') -Value $summaryJson -Encoding UTF8
