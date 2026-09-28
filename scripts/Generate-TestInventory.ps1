param(
    [string]$TrxPath = "artifacts/Gemini-Candidate25-full-audit/full-suite.trx",
    [string]$CsvPath = "artifacts/Gemini-Candidate25-full-audit/test-inventory.csv"
)

$ErrorActionPreference = 'Stop'
[xml]$trx = Get-Content -LiteralPath $TrxPath
$results = @($trx.TestRun.Results.UnitTestResult)
$definitions = @{}
foreach ($def in $trx.TestRun.TestDefinitions.UnitTest) {
    $definitions[$def.id] = $def.TestMethod
}

$rows = foreach ($r in $results) {
    $method = $definitions[$r.testId]
    $className = if ($method) { $method.className } else { "" }
    $methodName = if ($method) { $method.name } else { $r.testName }
    $suite = if ($className -match '\.([A-Za-z0-9_]+Tests)') { $Matches[1] } else { "General" }
    [pscustomobject]@{
        TestName = $r.testName
        MethodName = $methodName
        ClassName = $className
        Outcome = $r.outcome
        Duration = $r.duration
        Suite = $suite
    }
}

$rows | Export-Csv -LiteralPath $CsvPath -NoTypeInformation -Encoding utf8

$total = $rows.Count
$passed = @($rows | Where-Object { $_.Outcome -eq 'Passed' }).Count
$failed = @($rows | Where-Object { $_.Outcome -ne 'Passed' }).Count
$skipped = @($rows | Where-Object { $_.Outcome -eq 'NotExecuted' }).Count
$c25Cases = @($rows | Where-Object { $_.ClassName -match 'Candidate25' }).Count
$c25Methods = @($rows | Where-Object { $_.ClassName -match 'Candidate25' } | Select-Object -ExpandProperty MethodName -Unique).Count

Write-Host "=== TEST INVENTORY AUDIT ==="
Write-Host "Candidate24HistoricalCases=880"
Write-Host "Candidate25NewMethods=$c25Methods"
Write-Host "Candidate25NewCases=$c25Cases"
Write-Host "FinalMethods=$($rows | Select-Object -ExpandProperty MethodName -Unique | Measure-Object | Select-Object -ExpandProperty Count)"
Write-Host "FinalCases=$total"
Write-Host "Passed=$passed"
Write-Host "Failed=$failed"
Write-Host "Skipped=$skipped"
