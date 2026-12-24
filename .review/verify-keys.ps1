# Read-only verification of release key material. ASCII-only for PS 5.1.
# Derives the Ed25519 public key from each DPAPI-protected seed file and
# compares against the embedded ReleasePublicKey.hex. Does NOT modify anything.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
$bcPath = Join-Path $env:USERPROFILE '.nuget\packages\bouncycastle.cryptography\2.6.2\lib\net461\BouncyCastle.Cryptography.dll'
if (-not (Test-Path $bcPath)) { throw "BouncyCastle not found at $bcPath" }
Add-Type -Path $bcPath

function Get-PubHex {
    param([string]$Path)
    if (-not (Test-Path $Path)) { throw "key file not found: $Path" }
    $seed = [System.Security.Cryptography.ProtectedData]::Unprotect(
        [System.IO.File]::ReadAllBytes($Path), $null,
        [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
    if ($seed.Length -ne 32) { throw "seed from $Path is $($seed.Length) bytes (expected 32)" }
    $key = [Org.BouncyCastle.Crypto.Parameters.Ed25519PrivateKeyParameters]::new($seed)
    $pub = $key.GeneratePublicKey().GetEncoded()
    if ($pub.Length -ne 32) { throw "public key from $Path is $($pub.Length) bytes (expected 32)" }
    $sb = New-Object System.Text.StringBuilder
    foreach ($b in $pub) { [void]$sb.Append($b.ToString('x2')) }
    return $sb.ToString().ToUpper()
}

$canonical = Join-Path $env:USERPROFILE '.netcat-release\release-key.dpapi'
$backup    = Join-Path $env:USERPROFILE '.netcat-release\release-20261004-review\release-key.dpapi'
$hexPath   = 'src\NetCat.Updater\ReleasePublicKey.hex'

$pubCanonical = Get-PubHex $canonical
$pubBackup    = Get-PubHex $backup
$hex          = (Get-Content -Raw $hexPath).Trim()

Write-Output "canonical dpapi pub : $pubCanonical"
Write-Output "backup dpapi pub    : $pubBackup"
Write-Output "ReleasePublicKey.hex: $hex"
Write-Output "----"
Write-Output ("backup == hex      : {0}" -f ($pubBackup -eq $hex))
Write-Output ("canonical == hex   : {0}" -f ($pubCanonical -eq $hex))
Write-Output ("backup == 76DC1BAE : {0}" -f ($pubBackup.StartsWith('76DC1BAE')))
Write-Output ("canonical == 76DC1BAE : {0}" -f ($pubCanonical.StartsWith('76DC1BAE')))