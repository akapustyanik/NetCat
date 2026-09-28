$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
Push-Location $repoRoot
try {
    Copy-Item 'artifacts/NetCat-1.0.0-beta.1-Candidate25-review.zip' 'artifacts/Gemini-Candidate25-full-audit/Candidate25-release-review.zip' -Force

    $targets = @(
        'artifacts/NetCat-1.0.0-beta.1-Candidate25/NetCat.exe',
        'artifacts/NetCat-1.0.0-beta.1-Candidate25-review.zip',
        'artifacts/Candidate25-vm-input.zip',
        'artifacts/Candidate25-source-snapshot.zip',
        'artifacts/Gemini-Candidate25-full-audit/Candidate25-release-review.zip',
        'artifacts/Gemini-Candidate25-full-audit/Candidate25-source-snapshot.zip',
        'artifacts/Gemini-Candidate25-full-audit/full-suite.trx',
        'artifacts/Gemini-Candidate25-full-audit/preliminary-suite.trx',
        'artifacts/Gemini-Candidate25-full-audit/test-inventory.csv',
        'artifacts/Gemini-Candidate25-full-audit/test-cleanup-report.md',
        'artifacts/Gemini-Candidate25-full-audit/independent-audit.md'
    )

    $lines = foreach ($rel in $targets) {
        if (Test-Path -LiteralPath $rel) {
            $hash = (Get-FileHash -LiteralPath $rel -Algorithm SHA256).Hash
            "$hash  $rel"
        }
    }

    $lines | Set-Content -LiteralPath 'artifacts/Gemini-Candidate25-full-audit/hashes.sha256' -Encoding utf8
    Get-Content -LiteralPath 'artifacts/Gemini-Candidate25-full-audit/hashes.sha256'
} finally {
    Pop-Location
}
