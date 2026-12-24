param(
    [string]$VmName = 'VM11',
    [string]$CredentialPath = "$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml",
    [ValidatePattern('^[A-Za-z0-9._-]+$')][string]$Run = 'p0-sockets',
    [string]$Filter = 'FullyQualifiedName~NovemberSocketTests|FullyQualifiedName~NovemberLifecycleTests',
    [switch]$SyncSources,
    [ValidateSet('Debug','Release')][string]$Configuration='Release',
    [ValidateRange(1,45)][int]$TimeoutMinutes = 20,
    [ValidateRange(30,3600)][int]$PerTestTimeoutSeconds = 180
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$resultsRoot = Join-Path $projectRoot 'artifacts\NETCAT_20261103'
$guestRoot = 'C:\NetCat-Audit\20261103'
$guestOutput = "$guestRoot\baseline\tests\NetCat.Tests\bin\$Configuration\net8.0-windows"
$sourceOutput = Join-Path $projectRoot "tests\NetCat.Tests\bin\$Configuration\net8.0-windows"
$session = New-PSSession -VMName $VmName -Credential (Import-Clixml -LiteralPath $CredentialPath)
try {
    Invoke-Command -Session $session -ScriptBlock {
        param($root)
        $busy = @(Get-CimInstance Win32_Process | Where-Object {
            $_.Name -in 'testhost.exe','dotnet.exe','NetCat.exe','sing-box.exe','xray.exe','winws.exe','openvpn.exe','tor.exe','lyrebird.exe','conjure-client.exe'
        })
        if ($busy.Count) { throw 'VM has active test/VPN processes. Refusing concurrent execution.' }
        if (-not (Test-Path -LiteralPath "$root\sdk\dotnet.exe")) { throw 'Audit SDK is not prepared.' }
    } -ArgumentList $guestRoot
    $exists=Invoke-Command -Session $session -ScriptBlock {param($folder)Test-Path -LiteralPath $folder} -ArgumentList $guestOutput
    if(-not $exists)
    {
        Invoke-Command -Session $session -ScriptBlock {param($folder)New-Item -ItemType Directory -Path $folder -Force | Out-Null} -ArgumentList $guestOutput
        foreach($file in Get-ChildItem -LiteralPath $sourceOutput -File | Where-Object Extension -in '.dll','.exe','.pdb','.json')
            {Copy-Item -LiteralPath $file.FullName -Destination "$guestOutput\$($file.Name)" -ToSession $session -Force}
        if(Test-Path -LiteralPath "$sourceOutput\runtimes"){Copy-Item -LiteralPath "$sourceOutput\runtimes" -Destination $guestOutput -ToSession $session -Recurse -Force}
    }
    # App/IPC fixtures must execute this revision too, not an older UI DLL left
    # in the baseline. The root has already been checked for active runtimes.
    $sourceUi=Join-Path $projectRoot "src\NetCat.UI\bin\$Configuration\net8.0-windows"
    $guestUi="$guestRoot\baseline\src\NetCat.UI\bin\$Configuration\net8.0-windows"
    Invoke-Command -Session $session -ScriptBlock {param($folder)New-Item -ItemType Directory -Path $folder -Force | Out-Null} -ArgumentList $guestUi
    foreach($file in Get-ChildItem -LiteralPath $sourceUi -File | Where-Object Extension -in '.dll','.exe','.pdb','.json')
        {Copy-Item -LiteralPath $file.FullName -Destination "$guestUi\$($file.Name)" -ToSession $session -Force}
    if ($SyncSources) {
        # Explicit source-only copy: no working settings, captures, credentials,
        # build artifacts or Android sources enter this guest snapshot.
        $files = @(rg --files src tests scripts docs -g '!**/bin/**' -g '!**/obj/**' -g '!**/android/**' -g '*.cs' -g '*.xaml' -g '*.csproj' -g '*.ps1' -g '*.py' -g '*.md' -g '*.json')
        foreach ($relative in $files) {
            $destination = "$guestRoot\baseline\$relative"
            Invoke-Command -Session $session -ScriptBlock { param($file) New-Item -ItemType Directory -Path (Split-Path $file -Parent) -Force | Out-Null } -ArgumentList $destination
            Copy-Item -LiteralPath (Join-Path $projectRoot $relative) -Destination $destination -ToSession $session -Force
        }
    }
    foreach ($name in 'NetCat.Tests.dll','NetCat.Tests.pdb','NetCat.Network.dll','NetCat.Engine.dll','NetCat.Core.dll','NetCat.Updater.dll','NetCat.dll') {
        Copy-Item -LiteralPath (Join-Path $sourceOutput $name) -Destination "$guestOutput\$name" -ToSession $session -Force
    }
    $result = Invoke-Command -Session $session -ScriptBlock {
        param($root,$output,$filter,$run,$timeoutMinutes,$perTestTimeoutSeconds)
        $ErrorActionPreference = 'Stop'
        $env:NETCAT_TEST_MODULE_ROOT = "$root\baseline\bin"
        $env:VSLANG = '1033'
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new()
        Set-Content -LiteralPath "$output\xunit.runner.json" -Value '{"parallelizeAssembly":false,"parallelizeTestCollections":false,"maxParallelThreads":1}' -Encoding ASCII
        $destination = "$root\incident-targeted"
        New-Item -ItemType Directory -Force -Path $destination | Out-Null
        Set-Location "$root\baseline"
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $arguments = @('vstest', "$output\NetCat.Tests.dll", "/Logger:trx;LogFileName=$run.trx", "/ResultsDirectory:$destination",
            '/Logger:console;verbosity=normal',"/Blame:CollectHangDump;TestTimeout=$($perTestTimeoutSeconds)s;HangDumpType=none")
        if ($filter) { $arguments += "/TestCaseFilter:$filter" }
        $process = Start-Process -FilePath "$root\sdk\dotnet.exe" -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput "$destination\$run.out.txt" -RedirectStandardError "$destination\$run.err.txt"
        $processHandle = $process.Handle # Keep the exit status readable in Windows PowerShell 5.1.
        if (-not $process.WaitForExit($timeoutMinutes * 60000)) {
            # Terminate only this exact guest test tree, never host processes or
            # unrelated applications. All native fixtures have bounded jobs.
            & taskkill.exe /PID $process.Id /T /F | Out-Null
            throw 'The bounded VM test run exceeded its deadline.'
        }
        $process.WaitForExit()
        $exit = $process.ExitCode
        $text = @(Get-Content -LiteralPath "$destination\$run.out.txt" -Encoding UTF8) + @(Get-Content -LiteralPath "$destination\$run.err.txt" -Encoding UTF8)
        $text | Set-Content -LiteralPath "$destination\$run.stdout.txt" -Encoding UTF8
        [pscustomobject]@{ ExitCode=$exit; Seconds=$watch.Elapsed.TotalSeconds; Filter=$filter; Run=$run; Output=@($text | ForEach-Object { $_.ToString() }) }
    } -ArgumentList $guestRoot,$guestOutput,$Filter,$Run,$TimeoutMinutes,$PerTestTimeoutSeconds
    foreach ($name in "$Run.trx","$Run.stdout.txt") {
        Copy-Item -FromSession $session -LiteralPath "$guestRoot\incident-targeted\$name" -Destination (Join-Path $resultsRoot $name) -Force
    }
    $result | Select-Object ExitCode,Seconds,Filter,Run | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $resultsRoot "$Run.json") -Encoding UTF8
    [xml]$testReport=Get-Content -Raw -LiteralPath (Join-Path $resultsRoot "$Run.trx")
    if([int]$testReport.TestRun.ResultSummary.Counters.executed -lt 1){throw "No tests executed: $Run"}
    $result.Output | Select-Object -Last 35
    if ($result.ExitCode -ne 0) { throw "VM targeted tests failed: $Run" }
} finally { Remove-PSSession $session }
