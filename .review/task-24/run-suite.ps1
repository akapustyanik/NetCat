# T24 Step 1 - full suite on frozen tree (gate command + lock-retry x5 sleep 60)
$ErrorActionPreference = 'Continue'
Set-Location D:\MyNetCat_v1.0
$env:DOTNET_ROLL_FORWARD = 'LatestMajor'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$log = 'D:\MyNetCat_v1.0\.review\task-24\suite.txt'
$altbin = 'D:\MyNetCat_v1.0\.review\task-24\altbin'
$t0 = Get-Date
$attempt = 0
$done = $false
$usedAlt = $false
$code = $null

while (-not $done -and $attempt -lt 6) {
    $attempt++
    "" | Out-Null
    ("`n=== ATTEMPT $attempt  $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ===") | Out-File $log -Append -Encoding utf8
    $out = dotnet test tests\NetCat.Tests\NetCat.Tests.csproj 2>&1
    $code = $LASTEXITCODE
    $out | Out-File $log -Append -Encoding utf8
    $txt = $out | Out-String
    if ($txt -match 'Passed!|Failed!') { $done = $true; break }
    # MSB3021/3027 (copy-lock) or CS build errors (mid-edit) - retry after sleep 60
    if ($txt -match 'MSB3021|MSB3027' -or ($txt -match 'Build FAILED' -and $txt -match 'error CS')) {
        if ($attempt -lt 6) {
            "  [lock/mid-edit - retry after 60s]" | Out-File $log -Append -Encoding utf8
            Start-Sleep 60
            continue
        }
    }
    break
}

if (-not $done) {
    "=== ALT-BIN FALLBACK (tests\bin locked) ===" | Out-File $log -Append -Encoding utf8
    $usedAlt = $true
    $out = dotnet build tests\NetCat.Tests\NetCat.Tests.csproj -p:OutputPath=$altbin 2>&1
    $out | Out-File $log -Append -Encoding utf8
    $txt = $out | Out-String
    if ($txt -match 'Build succeeded') {
        $v = dotnet vstest "$altbin\NetCat.Tests.dll" 2>&1
        $v | Out-File $log -Append -Encoding utf8
        $code = $LASTEXITCODE
        $done = (($v | Out-String) -match 'Passed!|Failed!')
    }
}

$elapsed = [math]::Round(((Get-Date)-$t0).TotalMinutes,1)
"SUITE_EXIT=$code ATTEMPTS=$attempt ALT_BIN=$usedAlt DONE=$done ELAPSED_MIN=$elapsed  $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" | Out-File $log -Append -Encoding utf8
