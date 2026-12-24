# VM-11 smoke - port bindability fix (port-audit design §7, ?????? a-d).
# Controller-owned deliverable (builder Q2): ??????????? ????? unit-green ???? ?????.
# VM: astra/<VM11_PASSWORD>; guest .NET: DOTNET_ROLL_FORWARD=LatestMajor.
#
# ??? netsh-???????? - ???????? (store=active, non-persistent), cleanup ????????????
# ? finally-??????. Production-??? ???? 3 ?? ???????? netsh/?????/elevation (acceptance 4).
#
# Usage (? elevated-?????? ????? VM-11, ?? ???????? ????):
#   powershell -ExecutionPolicy Bypass -File .review\port-audit\vm-smoke.ps1 -Item all
#   powershell -ExecutionPolicy Bypass -File .review\port-audit\vm-smoke.ps1 -Item a
# Exit code: 0 = ??? ????????? ?????? PASS; 1 = ???? ?? ???? FAIL.
# Evidence: .review\port-audit\evidence\vm-smoke-<item>-<timestamp>.log (+ snapshot-?????).
# Controller fix 2026-12-18 (smoke-prep): diagnostic.log ???????? ? -Encoding UTF8 -
# PS 5.1 default=ANSI ? mojibake ????????? ? ?????? FAIL/???????? ???????? assert'??
# ? '?????????????? ????????'/'????? ?????? ?????????' (RouterService.cs:579 ????? UTF-8).

param(
    [ValidateSet('a', 'b', 'c', 'd', 'all')]
    [string]$Item = 'all',
    [string]$GuestAppDir = 'C:\NetCat-Audit\phase3\app',          # ??????? ???????????? NetCat ? ?????
    [string]$EvidenceDir = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) '.review\port-audit\evidence'),
    [int]$ConvergedTimeoutSec = 240,
    [int]$StabilizeSec = 20
)

$ErrorActionPreference = 'Stop'
$script:Failures = @()
# Controller fix 2026-12-18 (smoke-prep): $env:SystemDirectory is NOT a standard Windows
# env var (NULL on guest ? Join-Path crash). Resolve netsh via PATH, fallback SystemRoot.
$netsh = (Get-Command netsh.exe -ErrorAction SilentlyContinue).Source
if (-not $netsh) { $netsh = Join-Path $env:SystemRoot 'System32\netsh.exe' }

function Write-Evidence {
    param([string]$Item, [string]$Message, [switch]$Fail)
    $line = "[{0}] [{1}] {2}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Item, $Message
    Write-Host $line
    if ($Fail) { $script:Failures += $line }
    if (-not (Test-Path $EvidenceDir)) { New-Item -ItemType Directory -Path $EvidenceDir -Force | Out-Null }
    Add-Content -LiteralPath (Join-Path $EvidenceDir "vm-smoke-latest.log") -Value $line -Encoding UTF8
}

function Stop-NetCat {
    foreach ($name in 'NetCat', 'sing-box', 'NetCat.Telegram') {
        Get-Process $name -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Seconds 3
}

function Start-NetCatAndWait {
    param([int]$TimeoutSec)
    $logPath = Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log'
    # Controller fix 2026-12-18 (smoke run#2): move the stale diagnostic.log aside so that
    # 'phase=Converged' matches ONLY the current run. Accumulated old 'phase=Converged'
    # lines caused false-positive convergence detection (items could "pass" before the core
    # actually converged). NetCat is stopped by callers before this, so the file is unlocked.
    if (Test-Path $logPath) { Move-Item -LiteralPath $logPath -Destination "$logPath.smokebak" -Force -ErrorAction SilentlyContinue }
    Start-Process -FilePath (Join-Path $GuestAppDir 'NetCat.exe') -WorkingDirectory $GuestAppDir -WindowStyle Hidden
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 5
        if (Test-Path $logPath) {
            $tail = Get-Content $logPath -Tail 200 -Encoding UTF8 -ErrorAction SilentlyContinue
            if ($tail | Select-String -Pattern 'phase=Converged' -Quiet) { return $true }
            if ($tail | Select-String -Pattern 'RETRY in=' -Quiet) { return $false }  # Degraded-????
        }
    }
    return $false
}

# ??? ????? (a): ????-???? 10808 ????? ?????? ????????? ? ?????? (owner-disjunct) + ???????? + ??????? ???
# Controller fix 2026-12-18 (smoke run#2): ????? ?? ????? ?????? HNS ? netsh excludedportrange
# ?????????????? ? show-???????, ?? ?? ????????? explicit binds (???????????: add?show ??????????
# exclusion, ?? exclusive-bind ??? ????? BIND_OK; persistent+reboot ? ?????? winnat ???? ?? ????????).
# ??????? probe-disjunct (owner=0 + non-bindable, «?????????????? ????????») ??????????????? end-to-end
# ?? VM-11; ?? ?????? unit-??????? (RouterServicePortTests BindableProbe=_=>false + «??????????????
# ????????» assert, PortAllocatorTests.IsBindableTcp_SelfHeldPort_False, Telegram/Tor probe tests).
# ???? ????? ????????????? conflicting condition ????? dummy-listener, ???????? 10808 ? owner-disjunct
# («????? ?????? ?????????») ? ??? ?? ????? reallocation/recovery/convergence (acceptance 2+5).
function Invoke-ItemA {
    Write-Evidence a '=== Item A: 10808 held by another process (dummy) ? owner-disjunct reallocation ? Converged ? kill dummy ? configured-first restored ==='
    Write-Evidence a 'NOTE: probe-disjunct (owner=0+non-bindable) unit-covered; guest lacks HNS so netsh exclusions do not enforce. This item tests owner-disjunct end-to-end (same reallocation flow).'
    $dummy = $null
    try {
        Stop-NetCat
        # Dummy-listener, bound 127.0.0.1:10808 (ExclusiveAddressUse), detached, ?????? ????.
        $dummyScript = '$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,10808);$l.Server.ExclusiveAddressUse=$true;$l.Start();while($true){Start-Sleep -Seconds 3}'
        $dummy = Start-Process powershell -ArgumentList '-NoProfile','-Command',$dummyScript -PassThru -WindowStyle Hidden
        # ????, ???? dummy ??????? ???????? 10808, ????? ??????? NetCat (???????? ?????).
        $bound = $false
        for ($i = 0; $i -lt 30; $i++) {
            Start-Sleep -Milliseconds 500
            if (Get-NetTCPConnection -State Listen -LocalPort 10808 -LocalAddress 127.0.0.1 -ErrorAction SilentlyContinue) { $bound = $true; break }
        }
        if (-not $bound) { throw 'dummy listener failed to bind 10808 within 15s' }
        Write-Evidence a "dummy listener bound 10808 (PID $($dummy.Id)) - starting NetCat"
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        $log = Get-Content (Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log') -Tail 400 -Encoding UTF8 -ErrorAction SilentlyContinue | Out-String
        if (-not $ok) { Write-Evidence a 'CORE did not converge (Degraded/RETRY cycle)' -Fail }
        else { Write-Evidence a 'OK: core converged while 10808 was held by another process' }
        if ($log -notmatch '????? ?????? ?????????') { Write-Evidence a 'Expected log «????? ?????? ?????????» missing (owner-disjunct did not fire)' -Fail }
        $fatalCycle = ([regex]::Matches($log, 'forbidden')).Count
        if ($fatalCycle -gt 3) { Write-Evidence a "FATAL-????: forbidden×$fatalCycle ? ?????? ????" -Fail }
        # 10808 ?????? ???????? ?? dummy (?? sing-box) ? reallocation ?????????.
        $owner10808 = @(Get-NetTCPConnection -State Listen -LocalPort 10808 -LocalAddress 127.0.0.1 -ErrorAction SilentlyContinue).OwningProcess
        if ($owner10808 -contains $dummy.Id) { Write-Evidence a 'OK: 10808 still owned by dummy; core reallocated to a different port (no FATAL cycle)' }
        else { Write-Evidence a "10808 owner=$($owner10808 -join ',') (expected dummy $($dummy.Id)) - reallocation did not happen" -Fail }
        Start-Sleep -Seconds $StabilizeSec
    }
    catch { Write-Evidence a "ITEM A ERROR: $_" -Fail }
    finally {
        if ($dummy) { Stop-Process -Id $dummy.Id -Force -ErrorAction SilentlyContinue; Write-Evidence a "dummy listener (PID $($dummy.Id)) killed" }
        Start-Sleep -Seconds 3
    }
    # ????? 2: dummy ???? ? ??????? ? ??????? ?? 10808 (configured-first, probe per-decision)
    try {
        Stop-NetCat
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        if (-not $ok) { Write-Evidence a 'CORE did not converge after dummy removal' -Fail }
        Start-Sleep -Seconds $StabilizeSec
        $back = Get-NetTCPConnection -State Listen -LocalPort 10808 -LocalAddress 127.0.0.1 -ErrorAction SilentlyContinue
        if ($back) { Write-Evidence a 'OK: configured-first restored 10808 after dummy removal' }
        else { Write-Evidence a 'Expected return to configured 10808 after dummy removal - not observed' -Fail }
    }
    catch { Write-Evidence a "ITEM A(part2) ERROR: $_" -Fail }
}

# ??? ????? (b): ?????? dynamic range [10000,49151] ? ???? ???????? (????? range-agnostic) ???
function Invoke-ItemB {
    Write-Evidence b '=== Item B: compressed dynamic range 10000/39152 ? core starts ? revert ==='
    $changed = $false
    try {
        & $netsh interface ipv4 set dynamicport tcp start=10000 num=39152
        & $netsh interface ipv4 set dynamicport udp start=10000 num=39152
        if ($LASTEXITCODE -ne 0) { throw 'netsh set dynamicport failed (????? elevation)' }
        $changed = $true
        Write-Evidence b ((& $netsh interface ipv4 show dynamicport tcp | Out-String))
        Stop-NetCat
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        if (-not $ok) { Write-Evidence b 'CORE did not converge under compressed dynamic range' -Fail }
        else { Write-Evidence b 'OK: core started with compressed dynamic range (probe is range-agnostic)' }
        Start-Sleep -Seconds $StabilizeSec
    }
    catch { Write-Evidence b "ITEM B ERROR: $_" -Fail }
    finally {
        if ($changed) {
            Stop-NetCat
            & $netsh interface ipv4 set dynamicport tcp start=49152 num=16384
            & $netsh interface ipv4 set dynamicport udp start=49152 num=16384
            Write-Evidence b "dynamicport revert exit=$LASTEXITCODE (?????? ????????????)"
        }
    }
}

# ??? ????? (c): discord-???????? [50000,50100] - NetCat/sing-box ?? ???????? ?????? ???
function Invoke-ItemC {
    Write-Evidence c '=== Item C: UDP exclusion over 50000-50100 ? load internal ports ? no NetCat/sing-box UDP sockets in range ==='
    $added = $false
    try {
        & $netsh interface ipv4 add excludedportrange protocol=udp startport=50000 numberofports=101 store=active 2>&1 | Out-Null
        # Controller fix 2026-12-18 (smoke run#2): UDP injection is best-effort. On this guest
        # netsh excludedportrange registers but does NOT enforce binds (no HNS service). The
        # assert below tests code-level AvoidedRanges (PortAllocator) independently - netsh not required.
        if ($LASTEXITCODE -ne 0) { Write-Evidence c "WARN: netsh add excludedportrange (udp) exit=$LASTEXITCODE - injection best-effort; assert tests AvoidedRanges code-level" }
        else { $added = $true; Write-Evidence c 'UDP exclusion 50000-50100 added (exit=0)' }
        Stop-NetCat
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        if (-not $ok) { Write-Evidence c 'CORE did not converge under UDP exclusion' -Fail }
        # ???????? ?? internal-?????: ????????? ????????? internal-?????? (??? REALLOCATE/?????????? ?????)
        Start-Sleep -Seconds $StabilizeSec
        $singBoxPids = (Get-Process sing-box, NetCat -ErrorAction SilentlyContinue).Id
        $badUdp = Get-NetUDPEndpoint -ErrorAction SilentlyContinue | Where-Object {
            $singBoxPids -contains $_.OwningProcess -and $_.LocalPort -ge 50000 -and $_.LocalPort -le 50100
        }
        if ($badUdp) {
            $badUdp | ForEach-Object { Write-Evidence c "UDP socket in avoided range: $($_.LocalAddress):$($_.LocalPort) PID=$($_.OwningProcess)" -Fail }
        }
        else { Write-Evidence c 'OK: no NetCat/sing-box UDP sockets in [50000,50100] (avoidance ? ????)' }
    }
    catch { Write-Evidence c "ITEM C ERROR: $_" -Fail }
    finally {
        if ($added) {
            Stop-NetCat
            & $netsh interface ipv4 delete excludedportrange protocol=udp startport=50000 numberofports=101 store=active
            Write-Evidence c "exclusion cleanup exit=$LASTEXITCODE"
        }
    }
}

# ??? ????? (d): ???????? ???? ??? ???????? ???
function Invoke-ItemD {
    Write-Evidence d '=== Item D: stock host, no injections ==='
    try {
        $exclusions = & $netsh interface ipv4 show excludedportrange protocol=tcp | Out-String
        Write-Evidence d "TCP exclusions before: $exclusions"
        Stop-NetCat
        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        $ok = Start-NetCatAndWait -TimeoutSec $ConvergedTimeoutSec
        $watch.Stop()
        Write-Evidence d ("startup wall time: {0:N1}s" -f $watch.Elapsed.TotalSeconds)
        if (-not $ok) { Write-Evidence d 'CORE did not converge on stock host' -Fail }
        else { Write-Evidence d 'OK: stock host startup Converged; no new logs required host tuning' }
        $log = Get-Content (Join-Path $env:LOCALAPPDATA 'NetCat\diagnostic.log') -Tail 200 -Encoding UTF8 -ErrorAction SilentlyContinue | Out-String
        if ($log -match 'forbidden|????? ?????? ?????????|?????????????? ????????') {
            Write-Evidence d 'WARN: recovery logs present on stock host - investigate (?? ?????????, ?? ??????????)'
        }
        Start-Sleep -Seconds $StabilizeSec
    }
    catch { Write-Evidence d "ITEM D ERROR: $_" -Fail }
}

# ??? ??????????? ???
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin -and $Item -in 'a', 'b', 'c', 'all') { Write-Evidence '-' 'WARNING: ??? elevation - netsh-???????? (a/b/c) ????? ??????; ????? (d) ???????? ??? elevation' }
switch ($Item) {
    'a' { Invoke-ItemA }
    'b' { Invoke-ItemB }
    'c' { Invoke-ItemC }
    'd' { Invoke-ItemD }
    'all' { Invoke-ItemA; Invoke-ItemB; Invoke-ItemC; Invoke-ItemD }
}
Stop-NetCat
if ($script:Failures.Count -gt 0) {
    Write-Evidence '-' "SMOKE RESULT: FAIL ($($script:Failures.Count) problem(s))"
    exit 1
}
Write-Evidence '-' 'SMOKE RESULT: PASS'
exit 0