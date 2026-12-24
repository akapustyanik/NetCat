# prep-state-dapi.ps1 — guest-side state preparation for port-bindability smoke.
# DPAPI via crypt32.dll P/Invoke (CryptProtectData = the exact API behind
# ProtectedData.Protect; blob format identical, guest app decrypts with Unprotect).
# Run as astra on VM-11. Idempotent: overwrites settings.dpapi + desired-state.json.
$ErrorActionPreference = "Stop"
if (-not ("Win32.Dapi" -as [type])) {
    Add-Type -MemberDefinition @'
[DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
public static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string szDataDescr, ref DATA_BLOB pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);
[DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
public static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, System.Text.StringBuilder szDataDescr, ref DATA_BLOB pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct DATA_BLOB { public int cbData; public IntPtr pbData; }
'@ -Name Dapi -Namespace Win32
}
$dir = Join-Path $env:LOCALAPPDATA "NetCat"
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$guid = [Guid]::Parse("33333333-3333-4333-8333-333333333333")
$settings = [ordered]@{
    Profiles = @([ordered]@{
        Id           = $guid.ToString()
        Name         = "SmokeTest"
        Protocol     = "vless"
        Core         = "sing-box"
        Host         = "127.0.0.1"
        Port         = 9
        OutboundJson = '{"type":"vless","server":"127.0.0.1","server_port":9,"uuid":"11111111-1111-1111-1111-111111111111"}'
    })
    MainProfileId               = $guid.ToString()
    Tun                         = $false
    SocksPort                   = 10808
    CheckModuleUpdates          = $false
    RestoreConnectionsOnStartup = $true
}
$json = $settings | ConvertTo-Json -Depth 5
$bytes = [System.Text.Encoding]::UTF8.GetBytes($json)

# Protect (DPAPI CurrentUser, no entropy, UI forbidden = 0x01 — same as ProtectedData.Protect)
$in = New-Object Win32.Dapi+DATA_BLOB
$in.cbData = $bytes.Length
$in.pbData = [System.Runtime.InteropServices.Marshal]::AllocHGlobal($bytes.Length)
[System.Runtime.InteropServices.Marshal]::Copy($bytes, 0, $in.pbData, $bytes.Length)
$entropy = New-Object Win32.Dapi+DATA_BLOB
$out = New-Object Win32.Dapi+DATA_BLOB
$ok = [Win32.Dapi]::CryptProtectData([ref]$in, $null, [ref]$entropy, [IntPtr]::Zero, [IntPtr]::Zero, 0x01, [ref]$out)
if (-not $ok) { throw ("CryptProtectData failed, Win32=" + [System.Runtime.InteropServices.Marshal]::GetLastWin32Error()) }
$protected = New-Object byte[] $out.cbData
[System.Runtime.InteropServices.Marshal]::Copy($out.pbData, $protected, 0, $out.cbData)
[System.IO.File]::WriteAllBytes((Join-Path $dir "settings.dpapi"), $protected)

# Roundtrip verify: Unprotect must return the exact JSON (proves the app can decrypt)
$uin = New-Object Win32.Dapi+DATA_BLOB
$uin.cbData = $protected.Length
$uin.pbData = [System.Runtime.InteropServices.Marshal]::AllocHGlobal($protected.Length)
[System.Runtime.InteropServices.Marshal]::Copy($protected, 0, $uin.pbData, $protected.Length)
$uentropy = New-Object Win32.Dapi+DATA_BLOB
$uout = New-Object Win32.Dapi+DATA_BLOB
$uok = [Win32.Dapi]::CryptUnprotectData([ref]$uin, $null, [ref]$uentropy, [IntPtr]::Zero, [IntPtr]::Zero, 0x01, [ref]$uout)
if (-not $uok) { throw ("CryptUnprotectData failed, Win32=" + [System.Runtime.InteropServices.Marshal]::GetLastWin32Error()) }
$roundtrip = New-Object byte[] $uout.cbData
[System.Runtime.InteropServices.Marshal]::Copy($uout.pbData, $roundtrip, 0, $uout.cbData)
$decoded = [System.Text.Encoding]::UTF8.GetString($roundtrip)
if ($decoded -ne $json) { throw "DPAPI roundtrip mismatch" }

# desired-state.json (plaintext; app ReadDesired validates LastUpdatedUtc)
$desired = [ordered]@{
    MainVpnEnabled           = $true
    TorEnabled               = $false
    TunEnabled               = $false
    ZapretEnabled            = $false
    OpenVpnEnabled           = $false
    SelectedVpnProfileId     = $guid.ToString()
    SelectedOpenVpnProfileId = $null
    LastUpdatedUtc           = (Get-Date).ToUniversalTime().ToString("o")
}
$desired | ConvertTo-Json -Depth 3 | Set-Content (Join-Path $dir "desired-state.json") -Encoding UTF8

Write-Output ("PREP-STATE OK: LOCALAPPDATA=" + $env:LOCALAPPDATA + " dpapi=" + (Get-Item (Join-Path $dir "settings.dpapi")).Length + "B desired=" + (Get-Item (Join-Path $dir "desired-state.json")).Length + "B roundtrip=VERIFIED")