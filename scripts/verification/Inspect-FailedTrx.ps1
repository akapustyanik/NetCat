param(
    [string]$TrxPath = "D:\MyNetCat_v1.0\artifacts\NETCAT_FINAL_INDEPENDENT_AUDIT\full-suite-independent-release.trx"
)

[xml]$trx = Get-Content $TrxPath
$failed = @($trx.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Failed' })
Write-Host "Failed count: $($failed.Count)"
foreach ($item in $failed) {
    Write-Host "----------------------------------------"
    Write-Host "TEST: $($item.testName)"
    Write-Host "DURATION: $($item.duration)"
    $msg = $item.Output.ErrorInfo.Message
    if ($msg) {
        $firstLine = ($msg -split "`r?`n")[0]
        Write-Host "ERROR: $firstLine"
    }
}
