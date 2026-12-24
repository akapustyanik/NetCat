param(
    [Parameter(Mandatory=$true)][string]$ManifestPath,
    [Parameter(Mandatory=$true)][string]$SigPath
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
$bcPath = Join-Path $env:USERPROFILE '.nuget\packages\bouncycastle.cryptography\2.6.2\lib\net461\BouncyCastle.Cryptography.dll'
Add-Type -Path $bcPath

# Read the embedded release public key (source of truth).
$hexPath = Join-Path $PSScriptRoot '..\src\NetCat.Updater\ReleasePublicKey.hex'
$hex = (Get-Content -Raw $hexPath).Trim()
$pubBytes = New-Object byte[] ($hex.Length / 2)
for ($i = 0; $i -lt $pubBytes.Length; $i++) {
    $pubBytes[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16)
}

$manifestBytes = [System.IO.File]::ReadAllBytes($ManifestPath)
$sigBytes = [System.IO.File]::ReadAllBytes($SigPath)

$pubKey = [Org.BouncyCastle.Crypto.Parameters.Ed25519PublicKeyParameters]::new($pubBytes, 0)
$signer = [Org.BouncyCastle.Crypto.Signers.Ed25519Signer]::new()
$signer.Init($false, $pubKey)
$signer.BlockUpdate($manifestBytes, 0, $manifestBytes.Length)
$valid = $signer.VerifySignature($sigBytes)

Write-Output ("manifest      : {0}" -f $ManifestPath)
Write-Output ("sig length    : {0}" -f $sigBytes.Length)
Write-Output ("pubkey hex    : {0}" -f $hex)
Write-Output ("ED25519 VALID : {0}" -f $valid)

# Parse and show key manifest fields.
$json = Get-Content -Raw $ManifestPath | ConvertFrom-Json
Write-Output ("Schema        : {0}" -f $json.Schema)
Write-Output ("Version       : {0}" -f $json.Version)
Write-Output ("Channel       : {0}" -f $json.Channel)
Write-Output ("Package.Name  : {0}" -f $json.Package.Name)
Write-Output ("Package.Sha256: {0}" -f $json.Package.Sha256)