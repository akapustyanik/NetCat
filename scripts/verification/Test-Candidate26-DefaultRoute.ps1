param(
    [Parameter(Mandatory=$true)][int]$PhysicalInterfaceIndex,
    [Parameter(Mandatory=$true)][string]$PrivateProbeConfig,
    [int]$MainSocksPort = 1080,
    [uint32]$RaisedMetric = 20000,
    [switch]$RemovePhysicalDefault
)
$ErrorActionPreference='Stop'
# Deliberately no remoting/credential handling. Gemini runs this INSIDE the
# disposable guest after a checkpoint. Never run on the developer host.
if($env:COMPUTERNAME -ne 'WIN-FMC6ISGUK3D') { throw 'Disposable acceptance guest required.' }
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
if(-not ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Guest administrator required.' }
# Config remains guest-private: PublicAddress, PublicHttpsUri,
# CorporateAddress, CorporateHttpsUri. No endpoint values are printed.
$cfg=Get-Content -Raw -LiteralPath $PrivateProbeConfig | ConvertFrom-Json
foreach($key in @('PublicAddress','CorporateAddress')) {
    $parsed=$null
    if(-not [Net.IPAddress]::TryParse([string]$cfg.$key,[ref]$parsed) -or $parsed.AddressFamily -ne 'InterNetwork') { throw 'IPv4 probe addresses required.' }
}
foreach($key in @('PublicHttpsUri','CorporateHttpsUri')) {
    if(([uri]$cfg.$key).Scheme -ne 'https') { throw 'HTTPS endpoints required.' }
}
$adapter=Get-NetAdapter -IncludeHidden | Where-Object ifIndex -eq $PhysicalInterfaceIndex
if(@($adapter).Count -ne 1 -or $adapter.Name -match 'NetCat|OpenVPN|Loopback') { throw 'Explicit guest uplink required.' }
$corp=Get-NetIPInterface -AddressFamily IPv4 -InterfaceAlias 'NetCat-OpenVPN' -ErrorAction Stop
if(@($corp).Count -ne 1 -or $corp.InterfaceIndex -eq $PhysicalInterfaceIndex) { throw 'Distinct corporate interface required.' }
$original=Get-NetIPInterface -AddressFamily IPv4 -InterfaceIndex $PhysicalInterfaceIndex
$defaults=@(Get-NetRoute -AddressFamily IPv4 -InterfaceIndex $PhysicalInterfaceIndex -DestinationPrefix '0.0.0.0/0' -PolicyStore ActiveStore)
if(-not $defaults.Count) { throw 'Guest physical default must exist before scenario.' }
$folder=Join-Path $env:LOCALAPPDATA ('NetCat-Test\candidate26-routing-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder | Out-Null
function Save-State($name) {
    @{ Interfaces=@(Get-NetIPInterface -AddressFamily IPv4 | Select-Object InterfaceIndex,InterfaceAlias,InterfaceMetric,AutomaticMetric,IgnoreDefaultRoutes)
       Defaults=@(Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' | Select-Object InterfaceIndex,DestinationPrefix,NextHop,RouteMetric)
       CorporateRoutes=@(Get-NetRoute -AddressFamily IPv4 -InterfaceIndex $corp.InterfaceIndex | Select-Object InterfaceIndex,DestinationPrefix,NextHop,RouteMetric)
    } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $folder ($name+'.private.json'))
}
function Selected-Index($address) {
    $best=@(Find-NetRoute -RemoteIPAddress $address -ErrorAction Stop)
    $route=@($best | Where-Object { $_.CimClass.CimClassName -eq 'MSFT_NetRoute' })
    if($route.Count -ne 1) { throw 'Ambiguous Windows best-route result.' }
    return [int]$route[0].InterfaceIndex
}
function Http-Works([string]$uri,[string[]]$extra) {
    # No response body, stderr, hostnames or headers enter evidence.
    $status=& curl.exe --silent --head --output NUL --write-out '%{http_code}' --max-time 8 @extra $uri 2>$null
    return $LASTEXITCODE -eq 0 -and $status -match '^[23][0-9][0-9]$'
}
function Check-Paths {
    $publicIndex=Selected-Index $cfg.PublicAddress
    $corporateIndex=Selected-Index $cfg.CorporateAddress
    $uri=[uri]$cfg.CorporateHttpsUri
    $resolve=('{0}:{1}:{2}' -f $uri.DnsSafeHost,$uri.Port,$cfg.CorporateAddress)
    [ordered]@{
        PublicSelectedInterface=$publicIndex
        CorporateSelectedInterface=$corporateIndex
        HelperDidNotWin=($publicIndex -ne $corp.InterfaceIndex)
        CorporateRouteSelected=($corporateIndex -eq $corp.InterfaceIndex)
        OrdinaryInternet=(Http-Works $cfg.PublicHttpsUri @('--noproxy','*'))
        MainVpn=(Http-Works $cfg.PublicHttpsUri @('--noproxy','nonexistent.invalid','--proxy',('socks5h://127.0.0.1:'+ $MainSocksPort)))
        CorporateTcpTls=(Http-Works $cfg.CorporateHttpsUri @('--noproxy','*','--resolve',$resolve))
    }
}
$report=[ordered]@{Candidate='Candidate26';Before=$null;Raised=$null;Removed=$null;Recovered=$null;MetricRestored=$false;DefaultsRestored=$false;Status='Incomplete'}
try {
    Save-State 'before';$report.Before=Check-Paths
    Set-NetIPInterface -AddressFamily IPv4 -InterfaceIndex $PhysicalInterfaceIndex -AutomaticMetric Disabled -InterfaceMetric $RaisedMetric -ErrorAction Stop
    Save-State 'raised';$report.Raised=Check-Paths
    if($RemovePhysicalDefault) {
        foreach($route in $defaults) { $route | Remove-NetRoute -Confirm:$false -ErrorAction Stop }
        Save-State 'removed'
        # No matching route is safe failure, never an OpenVPN default takeover.
        $selected=$null;$known=$true
        try { $selected=Selected-Index $cfg.PublicAddress } catch { $known=$_.CategoryInfo.Category -eq 'ObjectNotFound' }
        $report.Removed=@{PublicSelectedInterface=$selected;LookupVerified=$known;HelperDidNotWin=($known -and ($null -eq $selected -or $selected -ne $corp.InterfaceIndex))}
    }
} finally {
    $restoreFailure=$false
    try { foreach($route in $defaults) {
        $present=@(Get-NetRoute -AddressFamily IPv4 -InterfaceIndex $PhysicalInterfaceIndex -DestinationPrefix '0.0.0.0/0' -PolicyStore ActiveStore | Where-Object NextHop -eq $route.NextHop)
        if(-not $present.Count) {
            New-NetRoute -InterfaceIndex $PhysicalInterfaceIndex -DestinationPrefix '0.0.0.0/0' -NextHop $route.NextHop -RouteMetric $route.RouteMetric -PolicyStore ActiveStore -ErrorAction Stop | Out-Null
        }
    } } catch { $restoreFailure=$true } finally {
        Set-NetIPInterface -AddressFamily IPv4 -InterfaceIndex $PhysicalInterfaceIndex -InterfaceMetric $original.InterfaceMetric -AutomaticMetric $original.AutomaticMetric -ErrorAction Stop
    }
    $after=Get-NetIPInterface -AddressFamily IPv4 -InterfaceIndex $PhysicalInterfaceIndex
    $report.MetricRestored=($after.AutomaticMetric -eq $original.AutomaticMetric -and ($original.AutomaticMetric -eq 'Enabled' -or $after.InterfaceMetric -eq $original.InterfaceMetric))
    $restored=@(Get-NetRoute -AddressFamily IPv4 -InterfaceIndex $PhysicalInterfaceIndex -DestinationPrefix '0.0.0.0/0' -PolicyStore ActiveStore)
    $report.DefaultsRestored=@($defaults | Where-Object { $expected=$_; -not @($restored | Where-Object { $_.NextHop -eq $expected.NextHop -and $_.RouteMetric -eq $expected.RouteMetric }).Count }).Count -eq 0
    Save-State 'after'
    try { $report.Recovered=Check-Paths } catch { $restoreFailure=$true }
    $passed=-not $restoreFailure -and $report.MetricRestored -and $report.DefaultsRestored -and $null -ne $report.Before -and $null -ne $report.Raised
    if($RemovePhysicalDefault) { $passed=$passed -and $null -ne $report.Removed -and $report.Removed.HelperDidNotWin }
    foreach($phase in @($report.Before,$report.Raised,$report.Recovered)) {
        if($null -ne $phase) { foreach($key in @('HelperDidNotWin','CorporateRouteSelected','OrdinaryInternet','MainVpn','CorporateTcpTls')) { $passed=$passed -and $phase[$key] } }
    }
    $report.Status=if($passed){'Verified'}else{'FailedOrIncomplete'}
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $folder 'result.json')
}
Write-Output ('Guest evidence directory: '+$folder)
if($report.Status -ne 'Verified') { throw 'Routing acceptance failed or incomplete; original metric restoration attempted.' }
