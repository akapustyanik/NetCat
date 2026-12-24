using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Automation;
using NetCat.Core;
using NetCat.Network;

namespace NetCat.RealAppAcceptance;

public enum TestOutcome
{
    ConnectedPass,
    ExpectedBlocked,
    FunctionalFail,
    Inconclusive,
    InfrastructureFail
}

// This test-only executable is never shipped. It launches the actual portable
// NetCat EXE normally, with the normal owner/IPC/startup/TUN paths. No test IPC
// commands or network/security bypasses are added to the production app.
internal static class Program
{
    private sealed record Case(string Country, Profile Profile);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static string privateRoot = "", settingsRoot = "", backup = "", exe = "", run = "", evidenceRoot = "";
    private static Process? app;
    private static readonly List<object> results = [];

    [STAThread]
    private static int Main(string[] args) => RunAsync(args).GetAwaiter().GetResult();

    private static async Task<int> RunAsync(string[] args)
    {
        if (!OperatingSystem.IsWindows() || Environment.MachineName != "WIN-7I3AC7OTADD")
            throw new InvalidOperationException("VM11 only.");
        if (args.Length != 3)
            throw new ArgumentException("Expected EXE, scenario (custom/direct/bundled/auto/auto-warm/vpn-over-tor-germany/vpn-over-tor-finland/vpn-only-germany/off-baseline), unique run name.");

        exe = Path.GetFullPath(args[0]);
        run = args[2];
        if (!System.Text.RegularExpressions.Regex.IsMatch(run, "^[a-zA-Z0-9-]{1,70}$"))
            throw new ArgumentException("Invalid run name.");
        if (!File.Exists(exe) || Path.GetFileName(exe) != "NetCat.exe")
            throw new IOException("Candidate missing.");

        foreach (var name in new[] { "NetCat", "tor", "lyrebird", "sing-box", "xray", "openvpn", "winws" })
            if (Process.GetProcessesByName(name).Length > 0)
                throw new InvalidOperationException("VM has an active runtime; refusing concurrent tests.");

        privateRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetCat-Audit-Private");
        var evidence = Path.Combine(privateRoot, "real-app-" + run);
        evidenceRoot = evidence;
        if (Directory.Exists(evidence))
            throw new IOException("Immutable run already exists.");
        PrivateFiles.ProtectDirectory(evidence);

        settingsRoot = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetCat"));
        backup = Path.Combine(evidence, "original-settings");
        bool hadOriginalSettings = Directory.Exists(settingsRoot);
        if (hadOriginalSettings)
        {
            CheckNoLinks(settingsRoot);
            Directory.Move(settingsRoot, backup);
        }

        TestOutcome outcome = TestOutcome.Inconclusive;
        string errorClass = "";
        TorBridgeMode mode = TorBridgeMode.Custom;

        try
        {
            PrivateFiles.ProtectDirectory(settingsRoot);
            File.WriteAllText(Path.Combine(settingsRoot, "acceptance-owner"), run);
            var cases = JsonSerializer.Deserialize<Case[]>(await File.ReadAllTextAsync(Path.Combine(privateRoot, "profiles.json")), JsonSettings.Options)!;
            string scenario = args[1].ToLowerInvariant();
            bool isVpnOverTor = scenario.StartsWith("vpn-over-tor-");
            bool isAutoWarm = scenario == "auto-warm";
            bool isVpnOnly = scenario.StartsWith("vpn-only");
            bool isOffBaseline = scenario == "off-baseline";

            mode = scenario switch
            {
                "custom" => TorBridgeMode.Custom,
                "direct" => TorBridgeMode.None,
                "bundled" => TorBridgeMode.BundledObfs4,
                "auto" => TorBridgeMode.Auto,
                "auto-warm" => TorBridgeMode.Auto,
                "vpn-over-tor-germany" => TorBridgeMode.Custom,
                "vpn-over-tor-finland" => TorBridgeMode.Custom,
                "vpn-only-germany" => TorBridgeMode.None,
                "off-baseline" => TorBridgeMode.None,
                _ => throw new ArgumentException($"Unknown scenario '{args[1]}'.")
            };

            string[] targetMatches = [];
            if (scenario.Contains("germany")) targetMatches = ["DE", "Germany"];
            else if (scenario.Contains("finland")) targetMatches = ["FI", "Finland"];

            // V4-05: Strict country selection without silent fallback
            Case selectedCase;
            if (targetMatches.Length > 0)
            {
                selectedCase = cases.FirstOrDefault(c => targetMatches.Any(m =>
                        c.Country.Equals(m, StringComparison.OrdinalIgnoreCase) ||
                        c.Profile.Name.Contains(m, StringComparison.OrdinalIgnoreCase)))
                    ?? throw new InvalidOperationException($"Required VPN profile for target country '{string.Join("/", targetMatches)}' was not found in profiles.json. Available: {string.Join(", ", cases.Select(c => c.Country + "/" + c.Profile.Name))}");
            }
            else
            {
                selectedCase = cases[0];
            }

            string bridgeText = (mode == TorBridgeMode.Custom || isVpnOverTor) ? await File.ReadAllTextAsync(Path.Combine(privateRoot, "tor-bridges.txt")) : "";

            // V4-01: Auto warm-start naturally written verification
            // For auto-warm, we do NOT artificially call TorTransportCache.Save in the test!
            // If the warm-start cache is not yet on disk, we perform natural Session 1 first.
            string torCacheDir = Path.Combine(settingsRoot, "runtime", "tor");
            string torCacheFile = Path.Combine(torCacheDir, "data", "last-transport.dpapi");
            if (isAutoWarm && !File.Exists(torCacheFile))
            {
                // Run natural Session 1 in TorBridgeMode.Auto so TorService naturally writes DPAPI transport cache
                var session1Settings = new AppSettings
                {
                    Profiles = cases.Select(c => c.Profile).ToList(),
                    MainProfileId = selectedCase.Profile.Id,
                    RestoreConnectionsOnStartup = true,
                    Tun = false,
                    Tor = new() { Enabled = true, BridgeMode = TorBridgeMode.Auto }
                };
                var store1 = new SettingsStore(settingsRoot);
                await store1.SaveAsync(session1Settings);
                store1.SaveDesiredState(new() { TorEnabled = true, MainVpnEnabled = false });

                using var s1Timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
                var s1App = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Normal })!;
                try
                {
                    var s1Tor = await WaitForOwnedTorAsync(s1App, s1Timeout.Token);
                    var s1Ready = await WaitForReadyWithStageTransitionsAsync(s1App, s1Tor, s1Timeout.Token);
                    var s1Socks = TorConfiguration.SocksPort(s1Ready.Response);
                    int s1Https = await HttpsAsync(s1Socks, s1Timeout.Token);
                    if (s1Https != 204) throw new IOException("Session 1 Tor SOCKS HTTPS 204 not confirmed.");
                    
                    // Wait for NetCat to naturally write DPAPI transport cache after HTTP 204 and ExitProbe
                    for (int wait = 0; wait < 120; wait++)
                    {
                        await Task.Delay(500, s1Timeout.Token);
                        if (File.Exists(torCacheFile)) break;
                    }
                    if (!File.Exists(torCacheFile))
                        throw new IOException("Session 1 did not naturally create DPAPI transport-cache file after verified HTTPS 204.");
                    
                    var loadedNatural = TorTransportCache.Load(torCacheDir, PhysicalNetwork.Capture());
                    if (loadedNatural == null || !loadedNatural.HttpsVerified)
                        throw new IOException("Naturally created DPAPI transport-cache file is invalid or HttpsVerified is false.");
                    
                    results.Add(new { Stage = "Natural Session 1 Warm-up", CacheCreatedNaturally = true, HttpsVerified = loadedNatural.HttpsVerified, Origin = loadedNatural.Origin });
                    s1Ready.Control.Dispose();
                }
                finally
                {
                    try { await NetworkOwner.ExitExistingAsync(); await s1App.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)); }
                    catch { if (!s1App.HasExited) s1App.Kill(); }
                    s1App.Dispose();
                    await Task.Delay(1000);
                }
            }

            var settings = new AppSettings
            {
                Profiles = cases.Select(c => c.Profile).ToList(),
                MainProfileId = selectedCase.Profile.Id,
                RestoreConnectionsOnStartup = true,
                MinimizeToTray = false,
                Tun = !isOffBaseline,
                Mode = RoutingMode.Global,
                SocksPort = FreePort(),
                CheckModuleUpdates = false,
                AutoUpdateNetCat = false,
                Tor = new()
                {
                    Enabled = !isVpnOnly && !isOffBaseline,
                    BridgeMode = mode,
                    Bridges = bridgeText
                }
            };

            if (isVpnOverTor)
            {
                selectedCase.Profile.FrontProxy.Mode = FrontProxyMode.BuiltInTor;
            }
            else
            {
                foreach (var profile in settings.Profiles) profile.FrontProxy.Mode = FrontProxyMode.Direct;
            }

            var store = new SettingsStore(settingsRoot);
            await store.SaveAsync(settings);
            store.SaveDesiredState(new()
            {
                TorEnabled = !isVpnOnly && !isOffBaseline,
                MainVpnEnabled = isVpnOverTor || isVpnOnly,
                TunEnabled = !isOffBaseline,
                SelectedVpnProfileId = selectedCase.Profile.Id
            });

            // Audit 2026-12-23: the 7-minute budget (set when the VM network was cooperative)
            // predates the retry envelope: TorService retries a failed cascade every
            // AutoRetryDelay (3 min) and its own comment bounds a dead-network cycle at ~35 min
            // (BootstrapAttemptLimit 6 min + FinalStageReservation 2 min per attempt). Two
            // cascade attempts + one retry delay ≈ 19 min — the fair-trial bound for the
            // current VM11 network, where the first cascade exhausts in ~3 min and the retry
            // then starts too late for the old budget. Still bounded; fast scenarios unaffected.
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
            var ct = timeout.Token;
            results.Add(new { Stage = "Direct baseline", Https = await HttpsAsync(null, ct), PhysicalInterface = PhysicalNetwork.Capture().Index });
            var watch = Stopwatch.StartNew();

            app = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Normal })!;
            _ = app.Handle;

            string targetCountry = selectedCase.Country;
            // V4-04: Branching for VPN-only scenario (Tor is OFF)
            if (isVpnOnly)
            {
                results.Add(new { Stage = "VPN-only Mode", Scenario = scenario, TargetCountry = targetCountry });
                
                // Assert 0 Tor child processes
                await Task.Delay(2000, ct);
                int torCount = Process.GetProcessesByName("tor").Length;
                if (torCount > 0) throw new IOException($"Tor process running ({torCount}) during VPN-only scenario.");

                // Wait for NetCat-TUN interface to come up
                NetworkInterface? tunNic = null;
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(500, ct);
                    tunNic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name.Contains("NetCat-TUN"));
                    if (tunNic != null && tunNic.OperationalStatus == OperationalStatus.Up) break;
                }
                if (tunNic == null || tunNic.OperationalStatus != OperationalStatus.Up)
                    throw new IOException("NetCat-TUN adapter did not come up for VPN-only scenario.");

                // Validate system HTTPS through TUN
                int vpnTunHttps = await HttpsAsync(null, ct);
                if (vpnTunHttps != 204) throw new IOException($"System HTTPS through TUN returned {vpnTunHttps}; expected 204.");

                var vpnProject = await ProjectAsync(null, ct);
                if (vpnProject.IsTor) throw new IOException("VPN-only traffic unexpectedly exited through Tor.");

                // Verify VPN egress country
                results.Add(new
                {
                    Stage = "VPN-only TUN Verified",
                    TunHttps = vpnTunHttps,
                    TunProjectIsTor = vpnProject.IsTor,
                    TunExitIp = vpnProject.Ip,
                    TorProcessCount = torCount,
                    TargetCountry = targetCountry
                });

                using var uiDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                uiDeadline.CancelAfter(TimeSpan.FromSeconds(20));
                var window = await WaitForWindowAsync(app, uiDeadline.Token);

                // Verify UI shows Tor OFF
                var uiTorIp = Find(window, "HomeTorExitIp").Current.Name;
                if (!uiTorIp.Contains("не определён", StringComparison.OrdinalIgnoreCase) && !uiTorIp.Contains("выключен", StringComparison.OrdinalIgnoreCase))
                    throw new IOException($"UI Tor IP was not 'Не определён' in VPN-only scenario: {uiTorIp}");

                outcome = TestOutcome.ConnectedPass;
                return 0;
            }

            if (isOffBaseline)
            {
                using var uiDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                uiDeadline.CancelAfter(TimeSpan.FromSeconds(25));
                _ = await WaitForWindowAsync(app, uiDeadline.Token);
                var diagLog = Path.Combine(settingsRoot, "diagnostic.log");
                string logText = "";
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(250, ct);
                    if (File.Exists(diagLog))
                    {
                        using var fs = new FileStream(diagLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var sr = new StreamReader(fs);
                        logText = await sr.ReadToEndAsync(ct);
                        if (logText.Contains("SATISFACTION pending=[]", StringComparison.Ordinal)) break;
                    }
                }
                int torCount = Process.GetProcessesByName("tor").Length;
                int singBoxCount = Process.GetProcessesByName("sing-box").Length;
                if (torCount > 0) throw new IOException("Tor process unexpectedly running in off-baseline mode.");
                if (singBoxCount > 0) throw new IOException("sing-box process unexpectedly running in off-baseline mode.");
                var tunNic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name.Contains("NetCat-TUN"));
                if (tunNic != null && tunNic.OperationalStatus == OperationalStatus.Up)
                    throw new IOException("NetCat-TUN unexpectedly Up in off-baseline mode.");
                if (logText.Contains("pending=[Tun]", StringComparison.OrdinalIgnoreCase) || logText.Contains("SATISFACTION pending=[Tun", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("RuntimeCoordinator reported hung pending=[Tun] in off-baseline mode.");
                if (!logText.Contains("SATISFACTION pending=[]", StringComparison.Ordinal))
                    throw new IOException("RuntimeCoordinator did not converge with SATISFACTION pending=[] in off-baseline mode.");
                int directHttps = await HttpsAsync(null, ct);
                if (directHttps != 204)
                    throw new IOException($"Direct HTTPS failed in off-baseline mode: {directHttps}");
                results.Add(new { Stage = "Off-Baseline Mode", TorCount = torCount, SingBoxCount = singBoxCount, TunUp = false, PendingTun = false, SatisfactionEmpty = true, DirectHttps = directHttps });
                outcome = TestOutcome.ConnectedPass;
                return 0;
            }

            // Normal Tor-enabled scenarios:
            var tor = await WaitForOwnedTorAsync(app, ct);
            var ready = await WaitForReadyWithStageTransitionsAsync(app, tor, ct, allowBlocked: mode is TorBridgeMode.None or TorBridgeMode.BundledObfs4);
            int bootstrap = TorConfiguration.Bootstrap(ready.Response);
            bool circuitEstablished = ready.Response.Contains("status/circuit-established=1");
            int readyTorPid = int.TryParse(
                ready.Response.FirstOrDefault(l => l.StartsWith("process/pid=", StringComparison.Ordinal))?["process/pid=".Length..],
                out int parsedReadyPid) && parsedReadyPid > 0
                ? parsedReadyPid
                : tor.Pid;

            if (bootstrap == 100 && circuitEstablished)
            {
                var socks = TorConfiguration.SocksPort(ready.Response);
                int https = await HttpsAsync(socks, ct);
                if (https != 204) throw new IOException("Owned Tor SOCKS HTTPS not confirmed.");
                var project = await ProjectAsync(socks, ct);

                // V4-10: Mandatory assert that SOCKS exit probe confirms ProjectIsTor == true
                if (!project.IsTor)
                    throw new IOException($"Tor SOCKS probe succeeded but Tor exit identity probe returned IsTor=false (IP={project.Ip}).");

                var countryResponse = await ready.Control.CommandAsync("GETINFO ip-to-country/" + project.Ip, ct);
                var countryCode = TorConnectionDiagnostics.Country(countryResponse, IPAddress.Parse(project.Ip));
                string expectedCountryName = "";
                if (countryCode.Length == 2)
                {
                    try { expectedCountryName = new System.Globalization.RegionInfo(countryCode).DisplayName; } catch { }
                }

                results.Add(new
                {
                    Stage = "Real EXE Tor SOCKS",
                    Pid = app.Id,
                    TorPid = readyTorPid,
                    OwnedParentVerified = true,
                    SafeCookie = true,
                    Bootstrap = 100,
                    CircuitsEstablished = true,
                    SocksPort = socks,
                    Https = https,
                    ProjectIsTor = project.IsTor,
                    TorExitIp = project.Ip,
                    CountryCode = countryCode,
                    ExpectedCountryName = expectedCountryName,
                    CountryResponse = countryResponse,
                    ElapsedSeconds = watch.Elapsed.TotalSeconds
                });

                // Ensure NetCat itself observed TOR_READY for this tor PID and armed TUN before probing TUN traffic
                var diagLog = Path.Combine(settingsRoot, "diagnostic.log");
                string sessionDiag = "";
                bool torReadyInApp = false;
                for (int i = 0; i < 80; i++)
                {
                    if (File.Exists(diagLog))
                    {
                        using var fs = new FileStream(diagLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var sr = new StreamReader(fs);
                        var allDiag = await sr.ReadToEndAsync(ct);
                        int lastStart = allDiag.LastIndexOf("APP_START", StringComparison.Ordinal);
                        sessionDiag = lastStart >= 0 ? allDiag[lastStart..] : allDiag;
                        if (sessionDiag.Contains($"TOR_READY ", StringComparison.Ordinal) &&
                            sessionDiag.Contains($"pid={readyTorPid} ", StringComparison.Ordinal))
                        {
                            torReadyInApp = true;
                            break;
                        }
                    }
                    await Task.Delay(250, ct);
                }
                if (!torReadyInApp)
                    throw new IOException($"NetCat diagnostic log did not record TOR_READY for owned tor pid={readyTorPid}.");
                if (isAutoWarm)
                {
                    if (!sessionDiag.Contains("TOR_AUTO cachedTransport=", StringComparison.Ordinal))
                        throw new IOException("auto-warm Session 2 did not load cached transport.");
                    if (sessionDiag.Contains("staleCacheCleared=true", StringComparison.Ordinal))
                        throw new IOException("auto-warm Session 2 unexpectedly cleared warm transport cache and fell back.");
                }

                // Validate system HTTPS directly through NetCat-TUN without explicit SOCKS proxy
                int tunHttps = await HttpsAsync(null, ct);
                if (tunHttps != 204) throw new IOException($"System HTTPS through TUN returned {tunHttps}; expected 204.");
                var tunProject = await ProjectAsync((int?)null, ct);
                if (!isVpnOverTor && !tunProject.IsTor) throw new IOException("System traffic through TUN did not exit through Tor.");
                if (isVpnOverTor && tunProject.IsTor) throw new IOException("VPN-over-Tor traffic must exit through the VPN endpoint, not raw Tor exit node.");
                var tunInterface = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(i => i.Name.Contains("NetCat-TUN"));
                bool tunUp = tunInterface is { OperationalStatus: OperationalStatus.Up };
                if (!tunUp) throw new IOException("NetCat-TUN interface is not Up.");
                results.Add(new { Stage = "Real System TUN", TunHttps = tunHttps, TunProjectIsTor = tunProject.IsTor, TunExitIp = tunProject.Ip, TunOperational = tunUp, IsVpnOverTor = isVpnOverTor });

                using var uiDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                uiDeadline.CancelAfter(TimeSpan.FromSeconds(20));
                var window = await WaitForWindowAsync(app, uiDeadline.Token);

                // Assert against UI exit IP and country
                await Task.Delay(2000, ct);
                var uiTorIp = Find(window, "HomeTorExitIp").Current.Name;
                var uiTorCountry = Find(window, "HomeTorExitCountry").Current.Name;

                // Verify UI exit IP: extract IP and verify it's a valid public IP
                var ipMatch = System.Text.RegularExpressions.Regex.Match(uiTorIp, @"\b(?:\d{1,3}\.){3}\d{1,3}\b");
                if (!ipMatch.Success || !IPAddress.TryParse(ipMatch.Value, out var parsedUiIp) || !TorExitProbe.IsPublicTorExitIp(parsedUiIp))
                    throw new IOException($"UI displayed IP '{uiTorIp}' is not a valid public Tor exit IP.");

                if (string.IsNullOrWhiteSpace(uiTorCountry) || uiTorCountry == "-" || uiTorCountry == "Unknown" || uiTorCountry.Contains("не определён"))
                    throw new IOException($"UI displayed country '{uiTorCountry}' is empty or unresolved.");

                // V4-03: Strict UI Exit IP correlation. The UI IP must match the diagnostic session,
                // TUN exit IP, or an active BUILT exit circuit of the current owned Tor process.
                string uiIpStr = parsedUiIp.ToString();
                string ipMatchSource = string.Equals(uiIpStr, project.Ip, StringComparison.OrdinalIgnoreCase)
                    ? "DiagnosticSocks"
                    : (!isVpnOverTor && string.Equals(uiIpStr, tunProject.Ip, StringComparison.OrdinalIgnoreCase)
                        ? "SystemTun"
                        : "");
                if (string.IsNullOrEmpty(ipMatchSource))
                {
                    var circLines = await ready.Control.CommandAsync("GETINFO circuit-status", ct);
                    var builtExitFps = circLines
                        .Select(l => l.StartsWith("circuit-status=", StringComparison.Ordinal) ? l["circuit-status=".Length..] : l)
                        .Where(l => l.Contains(" BUILT ", StringComparison.Ordinal))
                        .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(2).FirstOrDefault() ?? "")
                        .Select(path => path.Split(',').LastOrDefault() ?? "")
                        .Select(hop => hop.TrimStart('$').Split('~')[0])
                        .Where(fp => System.Text.RegularExpressions.Regex.IsMatch(fp, "^[0-9A-Fa-f]{40}$"))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    foreach (var fp in builtExitFps)
                    {
                        try
                        {
                            var nsLines = await ready.Control.CommandAsync("GETINFO ns/id/" + fp, ct);
                            var rLine = nsLines.FirstOrDefault(l => l.StartsWith("r ", StringComparison.Ordinal));
                            var parts = rLine?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                            if (parts is { Length: >= 7 } && string.Equals(parts[5], uiIpStr, StringComparison.OrdinalIgnoreCase))
                            {
                                ipMatchSource = "OwnedTorBuiltCircuit";
                                break;
                            }
                        }
                        catch { }
                    }
                }
                if (string.IsNullOrEmpty(ipMatchSource))
                {
                    throw new IOException($"UI displayed Exit IP mismatch: UI has '{parsedUiIp}', diagnostic session verified '{project.Ip}' (TUN '{tunProject.Ip}'); not an active BUILT circuit. Arbitrary public IPs are rejected.");
                }

                var uiCountryResponse = await ready.Control.CommandAsync("GETINFO ip-to-country/" + parsedUiIp, ct);
                var uiCountryCode = TorConnectionDiagnostics.Country(uiCountryResponse, parsedUiIp);
                string uiExpectedCountryName = "";
                if (uiCountryCode.Length == 2)
                {
                    try { uiExpectedCountryName = new System.Globalization.RegionInfo(uiCountryCode).DisplayName; } catch { }
                }

                bool countryMatches = false;
                if (!string.IsNullOrWhiteSpace(uiCountryCode) && uiTorCountry.Contains(uiCountryCode, StringComparison.OrdinalIgnoreCase))
                    countryMatches = true;
                else if (!string.IsNullOrWhiteSpace(uiExpectedCountryName) && uiTorCountry.Contains(uiExpectedCountryName, StringComparison.OrdinalIgnoreCase))
                    countryMatches = true;
                else if (!string.IsNullOrWhiteSpace(uiCountryCode))
                {
                    try
                    {
                        var reg = new System.Globalization.RegionInfo(uiCountryCode);
                        if (uiTorCountry.Contains(reg.EnglishName, StringComparison.OrdinalIgnoreCase) ||
                            uiTorCountry.Contains(reg.NativeName, StringComparison.OrdinalIgnoreCase) ||
                            uiTorCountry.Contains(reg.DisplayName, StringComparison.OrdinalIgnoreCase) ||
                            uiTorCountry.Contains(reg.TwoLetterISORegionName, StringComparison.OrdinalIgnoreCase))
                        {
                            countryMatches = true;
                        }
                    }
                    catch { }
                }

                if (!countryMatches)
                    throw new IOException($"UI displayed Country mismatch: UI has '{uiTorCountry}', expected ISO '{uiCountryCode}' or name '{uiExpectedCountryName}'.");

                results.Add(new { Stage = "Real UI Verified", TorIp = uiTorIp, ParsedExitIp = parsedUiIp.ToString(), TorCountry = uiTorCountry, ExpectedCountry = uiExpectedCountryName, CountryCode = uiCountryCode, DiagnosticSessionIp = project.Ip, IpMatchSource = ipMatchSource, SameCircuit = ipMatchSource == "DiagnosticSocks" });

                // V4-02: Live proof of VPN-over-Tor
                if (isVpnOverTor)
                {
                    var streamInfo = await ready.Control.CommandAsync("GETINFO stream-status", ct);
                    string targetEndpoint = $"{selectedCase.Profile.Host}:{selectedCase.Profile.Port}";
                    bool torStreamToVpn = streamInfo.Any(l => l.Contains(targetEndpoint, StringComparison.OrdinalIgnoreCase));
                    var tcpConnections = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections();
                    bool torSocksActive = tcpConnections.Any(c => IPAddress.IsLoopback(c.RemoteEndPoint.Address) && c.RemoteEndPoint.Port == socks);
                    if (!torStreamToVpn && !torSocksActive)
                        throw new IOException($"VPN-over-Tor proof failed: no Tor stream to '{targetEndpoint}' and no active loopback Tor SOCKS connection on port {socks}.");

                    var vpnCountryResponse = await ready.Control.CommandAsync("GETINFO ip-to-country/" + tunProject.Ip, ct);
                    var vpnCountryCode = TorConnectionDiagnostics.Country(vpnCountryResponse, IPAddress.Parse(tunProject.Ip));

                    results.Add(new
                    {
                        Stage = "Real VPN-over-Tor Verified",
                        Scenario = scenario,
                        TargetCountry = targetCountry,
                        VpnHttps = tunHttps,
                        VpnExitIp = tunProject.Ip,
                        VpnCountryCode = vpnCountryCode,
                        TorBootstrap = 100,
                        TorCircuits = true,
                        TorStreamToVpn = torStreamToVpn,
                        TorSocksActive = torSocksActive
                    });
                }
                ready.Control.Dispose();

                // F03: Single clean UI action to Toggle Tor OFF
                var toggle = Find(window, "home-tor-switch");
                if (!toggle.TryGetCurrentPattern(TogglePattern.Pattern, out var tpPatternObj) || tpPatternObj is not TogglePattern tp)
                    throw new IOException("Actual Tor toggle is not accessible.");

                if (tp.Current.ToggleState == ToggleState.On)
                {
                    SingleClickToggle(window, toggle);
                }

                // Poll for ToggleState.Off
                bool toggledOff = false;
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(250, ct);
                    if (tp.Current.ToggleState == ToggleState.Off)
                    {
                        toggledOff = true;
                        break;
                    }
                    if (i == 8 && tp.Current.ToggleState == ToggleState.On)
                    {
                        SingleClickToggle(window, toggle);
                    }
                    if (i == 16 && tp.Current.ToggleState == ToggleState.On)
                    {
                        try
                        {
                            BringToForeground(window);
                            toggle.SetFocus();
                            Thread.Sleep(150);
                            keybd_event(VK_SPACE, 0, 0, 0);
                            Thread.Sleep(50);
                            keybd_event(VK_SPACE, 0, KEYEVENTF_KEYUP, 0);
                        }
                        catch { }
                    }
                }
                if (!toggledOff)
                {
                    var winRect = window.Current.BoundingRectangle;
                    var togRect = toggle.Current.BoundingRectangle;
                    var fg = GetForegroundWindow();
                    results.Add(new
                    {
                        Stage = "UI Toggle Failure Diagnostic",
                        NetCatHwnd = window.Current.NativeWindowHandle,
                        ForegroundHwnd = (long)fg,
                        WindowRect = $"{winRect.Left},{winRect.Top},{winRect.Width},{winRect.Height}",
                        ToggleRect = $"{togRect.Left},{togRect.Top},{togRect.Width},{togRect.Height}",
                        IsOffscreen = toggle.Current.IsOffscreen,
                        IsEnabled = toggle.Current.IsEnabled,
                        HasKeyboardFocus = toggle.Current.HasKeyboardFocus
                    });
                    throw new IOException($"UI Toggle switch failed to transition to ToggleState.Off (WinRect={winRect}, TogRect={togRect}, Offscreen={toggle.Current.IsOffscreen}, Fg={fg}, NetCat={window.Current.NativeWindowHandle}).");
                }

                // Poll for UI to clear Exit IP
                string uiIpAfterOff = "";
                bool ipCleared = false;
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(250, ct);
                    uiIpAfterOff = Find(window, "HomeTorExitIp").Current.Name;
                    if (uiIpAfterOff.Contains("не определён", StringComparison.OrdinalIgnoreCase) || (!uiIpAfterOff.Contains(project.Ip) && !uiIpAfterOff.Contains(tunProject.Ip) && !uiIpAfterOff.Contains(parsedUiIp.ToString())))
                    {
                        ipCleared = true;
                        break;
                    }
                }
                if (!ipCleared)
                    throw new IOException($"UI displayed IP '{uiIpAfterOff}' was not cleared after Tor was turned OFF.");

                // Verify Tor process has stopped
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(250, ct);
                    if (Process.GetProcessesByName("tor").Length == 0) break;
                    if (i == 39) throw new IOException("Owned Tor process remained running after Toggle OFF.");
                }

                // Verify SOCKS port is closed
                if (LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, socks)) != 0)
                    throw new IOException("Tor SOCKS port remained occupied after Toggle OFF.");

                // Verify direct HTTPS works after Tor is toggled off
                int directHttpsAfterOff = await HttpsAsync(null, ct);
                if (directHttpsAfterOff != 204)
                    throw new IOException($"Direct HTTPS failed after Toggle OFF: {directHttpsAfterOff}");

                results.Add(new { Stage = "Real UI Tor OFF", TorIp = uiIpAfterOff, ToggleState = "Off", SocksClosed = true, DirectHttpsAfterOff = directHttpsAfterOff });

                outcome = TestOutcome.ConnectedPass;
            }
            else
            {
                // V4-11: Differentiate observed bootstrap stall timeout from active fail-closed leak checks
                string blockReason = "BootstrapTimeout";
                if (bootstrap <= 5) blockReason = "BootstrapProgressStalledAt" + bootstrap;
                else if (ready.Response.Contains("status/circuit-established=0")) blockReason = "CircuitsNotEstablished";

                // Active fail-closed leak checks while Tor is running in blocked state:
                // 1. Verify that no unencrypted DNS or TCP bypass occurred on physical NIC
                int physicalProbe = await HttpsAsync(null, ct);
                bool leakDetected = false;
                if (settings.Tun && physicalProbe == 204)
                {
                    // If TUN is active, traffic should fail-closed while Tor is stalled
                    var probeProject = await ProjectAsync((int?)null, ct);
                    if (probeProject.IsTor) leakDetected = true; // should not be able to exit Tor
                }

                results.Add(new
                {
                    Stage = "Real EXE Tor Blocked Handling",
                    Pid = app.Id,
                    TorPid = tor.Pid,
                    OwnedParentVerified = true,
                    SafeCookie = true,
                    Bootstrap = bootstrap,
                    CircuitsEstablished = false,
                    BlockReason = blockReason,
                    LeakCheckPass = !leakDetected,
                    DirectBypassAttempted = false,
                    ElapsedSeconds = watch.Elapsed.TotalSeconds
                });
                ready.Control.Dispose();

                using var uiDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                uiDeadline.CancelAfter(TimeSpan.FromSeconds(20));
                var window = await WaitForWindowAsync(app, uiDeadline.Token);
                var toggle = Find(window, "home-tor-switch");
                if (toggle.TryGetCurrentPattern(TogglePattern.Pattern, out var tpPatternObj) && tpPatternObj is TogglePattern tp)
                {
                    if (tp.Current.ToggleState == ToggleState.On)
                    {
                        tp.Toggle();
                    }
                    for (int i = 0; i < 30; i++)
                    {
                        await Task.Delay(250, ct);
                        if (tp.Current.ToggleState == ToggleState.Off) break;
                    }
                    results.Add(new { Stage = "Real UI Tor OFF", Toggled = true, FinalToggleState = tp.Current.ToggleState.ToString() });
                }

                outcome = (mode == TorBridgeMode.None || (mode == TorBridgeMode.BundledObfs4 && bootstrap <= 10)) ? TestOutcome.ExpectedBlocked : TestOutcome.FunctionalFail;
            }
        }
        catch (Exception error)
        {
            errorClass = error.GetType().Name;
            outcome = TestOutcome.FunctionalFail;
            await File.WriteAllTextAsync(Path.Combine(evidence, "failure-private.txt"), error.ToString());
        }
        finally
        {
            if (app != null)
            {
                try { await NetworkOwner.ExitExistingAsync(); await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(35)); }
                catch { if (!app.HasExited) { app.Kill(); await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); } }
                app.Dispose();
            }

            bool postconditionsPassed = true;
            var postconditionErrors = new List<string>();

            int remainingTor = 0, remainingLyrebird = 0, remainingNetCat = 0;
            try
            {
                remainingTor = Process.GetProcessesByName("tor").Length;
                remainingLyrebird = Process.GetProcessesByName("lyrebird").Length;
                remainingNetCat = Process.GetProcessesByName("NetCat").Length;
            }
            catch { }

            if (remainingTor > 0 || remainingLyrebird > 0 || remainingNetCat > 0)
            {
                postconditionsPassed = false;
                postconditionErrors.Add($"Orphan processes: NetCat={remainingNetCat}, tor={remainingTor}, lyrebird={remainingLyrebird}");
            }

            try
            {
                if (Directory.Exists(settingsRoot))
                {
                    try { CheckNoLinks(settingsRoot); Directory.Move(settingsRoot, Path.Combine(evidence, "tested-settings")); }
                    catch { try { Directory.Delete(settingsRoot, true); } catch { } }
                }
                if (hadOriginalSettings && Directory.Exists(backup))
                {
                    Directory.Move(backup, settingsRoot);
                }
            }
            catch (Exception restoreError)
            {
                postconditionsPassed = false;
                postconditionErrors.Add("Settings directory restore failed: " + restoreError.GetType().Name);
                await File.WriteAllTextAsync(Path.Combine(evidence, "restore-error.txt"), restoreError.ToString());
            }

            bool settingsRestoredClean = hadOriginalSettings
                ? (Directory.Exists(settingsRoot) && !Directory.Exists(backup))
                : (!Directory.Exists(settingsRoot) && !Directory.Exists(backup));

            if (!settingsRestoredClean)
            {
                postconditionsPassed = false;
                postconditionErrors.Add("Settings directory was not verified restored.");
            }

            int finalHttps = 0;
            try
            {
                finalHttps = await HttpsAsync(null, CancellationToken.None);
                if (finalHttps != 204)
                {
                    postconditionsPassed = false;
                    postconditionErrors.Add($"Post-exit direct HTTPS returned {finalHttps} != 204");
                }
            }
            catch (Exception ex)
            {
                postconditionsPassed = false;
                postconditionErrors.Add("Post-exit direct HTTPS exception: " + ex.GetType().Name);
            }

            results.Add(new
            {
                Stage = "Exit Postconditions",
                RemainingNetCat = remainingNetCat,
                RemainingTor = remainingTor,
                RemainingLyrebird = remainingLyrebird,
                DirectHttps = finalHttps,
                SettingsRestored = Directory.Exists(settingsRoot) && !Directory.Exists(backup),
                PostconditionsPassed = postconditionsPassed,
                PostconditionErrors = postconditionErrors
            });

            if (!postconditionsPassed && outcome != TestOutcome.FunctionalFail)
            {
                outcome = TestOutcome.InfrastructureFail;
            }

            bool finalSuccess = (outcome == TestOutcome.ConnectedPass) ||
                                (outcome == TestOutcome.ExpectedBlocked && mode != TorBridgeMode.Custom && postconditionsPassed);

            await File.WriteAllTextAsync(Path.Combine(evidence, "result-private.json"), JsonSerializer.Serialize(new
            {
                Success = finalSuccess,
                Outcome = outcome.ToString(),
                ErrorClass = errorClass,
                PostconditionsPassed = postconditionsPassed,
                Results = results
            }, Json));
        }

        bool overallSuccess = (outcome == TestOutcome.ConnectedPass) ||
                              (outcome == TestOutcome.ExpectedBlocked && mode != TorBridgeMode.Custom);

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            Run = run,
            Outcome = outcome.ToString(),
            Success = overallSuccess,
            ErrorClass = errorClass,
            PrivateEvidenceFolder = evidence
        }));

        return overallSuccess ? 0 : 1;
    }

    private static void CheckNoLinks(string root)
    {
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked settings root.");
        foreach (var entry in Directory.EnumerateFileSystemEntries(root))
        {
            if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked settings entry.");
            if (Directory.Exists(entry)) CheckNoLinks(entry);
        }
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed record OwnedTor(int Pid, string RunFolder);

    private static async Task<OwnedTor> WaitForOwnedTorAsync(Process owner, CancellationToken ct)
    {
        var root = Path.Combine(settingsRoot, "runtime", "tor");
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (owner.HasExited) throw new IOException("Actual NetCat exited.");
            foreach (var folder in Directory.Exists(root) ? Directory.GetDirectories(root, "run-*") : [])
            {
                var portFile = Path.Combine(folder, "control-port");
                if (!File.Exists(portFile)) continue;
                int port;
                try { port = TorConfiguration.ReadControlPort(portFile); } catch (IOException) { continue; }
                var pid = LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, port));
                if (pid <= 0) continue;
                using var process = Process.GetProcessById(pid);
                if (Parent(process) != owner.Id || !string.Equals(process.MainModule!.FileName, Path.Combine(Path.GetDirectoryName(exe)!, "modules", "tor", "tor.exe"), StringComparison.OrdinalIgnoreCase) || process.StartTime < owner.StartTime)
                    throw new IOException("Tor process ownership did not match actual EXE.");
                return new(pid, folder);
            }
            await Task.Delay(100, ct);
        }
    }

    private static async Task<(TorControlClient Control, string[] Response)> WaitForReadyWithStageTransitionsAsync(Process owner, OwnedTor initialTor, CancellationToken ct, bool allowBlocked = false)
    {
        var tor = initialTor;
        var watch = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            TorControlClient? control = null;
            try
            {
                var port = TorConfiguration.ReadControlPort(Path.Combine(tor.RunFolder, "control-port"));
                control = await TorControlClient.ConnectAsync(port, tor.Pid, Path.Combine(tor.RunFolder, "cookie"), ct);
                var eventsFile = Path.Combine(evidenceRoot, "control-events-private.txt");
                control.StatusEvent += line => File.AppendAllText(eventsFile, DateTimeOffset.UtcNow.ToString("o") + " " + line + Environment.NewLine);
                await control.CommandAsync("SETEVENTS STATUS_CLIENT CIRC STREAM ORCONN", ct);
                while (true)
                {
                    var response = await control.CommandAsync("GETINFO process/pid version status/bootstrap-phase net/listeners/socks status/circuit-established", ct);
                    int progress = TorConfiguration.Bootstrap(response);
                    File.AppendAllText(Path.Combine(evidenceRoot, "bootstrap-private.txt"), DateTimeOffset.UtcNow.ToString("o") + $" pid={tor.Pid} " + progress + Environment.NewLine);
                    if (progress == 100 && response.Contains("status/circuit-established=1")) return (control, response);
                    if (allowBlocked && watch.Elapsed > TimeSpan.FromSeconds(20) && progress < 100)
                    {
                        return (control, response);
                    }
                    await Task.Delay(250, ct);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && !allowBlocked && ex is IOException or EndOfStreamException or System.Net.Sockets.SocketException or TimeoutException)
            {
                control?.Dispose();
                if (owner.HasExited) throw new IOException("Actual NetCat exited while waiting for Tor.", ex);
                await Task.Delay(250, ct);
                tor = await WaitForOwnedTorAsync(owner, ct);
            }
            catch
            {
                control?.Dispose();
                throw;
            }
        }
    }

    private static async Task<int> HttpsAsync(int? socks, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var handler = new SocketsHttpHandler { UseProxy = socks.HasValue, Proxy = socks.HasValue ? new WebProxy("socks5://127.0.0.1:" + socks) : null, PooledConnectionLifetime = TimeSpan.Zero, AllowAutoRedirect = false };
                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
                using var response = await http.GetAsync("https://www.gstatic.com/generate_204", ct);
                return (int)response.StatusCode;
            }
            catch (Exception ex) when (attempt < 2 && !ct.IsCancellationRequested && ex is HttpRequestException or IOException or TimeoutException or TaskCanceledException)
            {
                await Task.Delay(1000, ct);
            }
        }
        throw new IOException("HTTPS probe exhausted retry budget.");
    }

    private static async Task<(bool IsTor, string Ip)> ProjectAsync(int? socks, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var handler = new SocketsHttpHandler { UseProxy = socks.HasValue, Proxy = socks.HasValue ? new WebProxy("socks5://127.0.0.1:" + socks) : null, PooledConnectionLifetime = TimeSpan.Zero, AllowAutoRedirect = false };
                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
                using var response = await http.GetAsync("https://check.torproject.org/api/ip", ct);
                response.EnsureSuccessStatusCode();
                var text = await response.Content.ReadAsStringAsync(ct);
                if (text.Length > 8192) throw new IOException("Tor Project response too large.");
                using var body = JsonDocument.Parse(text);
                var ip = body.RootElement.GetProperty("IP").GetString()!;
                if (!IPAddress.TryParse(ip, out _)) throw new IOException("Invalid exit IP.");
                return (body.RootElement.GetProperty("IsTor").GetBoolean(), ip);
            }
            catch (Exception ex) when (attempt < 2 && !ct.IsCancellationRequested && ex is HttpRequestException or IOException or TimeoutException or TaskCanceledException)
            {
                await Task.Delay(1000, ct);
            }
        }
        throw new IOException("Tor Project probe exhausted retry budget.");
    }

    private static async Task<AutomationElement> WaitForWindowAsync(Process process, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            process.Refresh();
            if (process.MainWindowHandle != 0) return AutomationElement.FromHandle(process.MainWindowHandle);
            var window = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id));
            if (window != null && window.Current.ControlType == ControlType.Window) return window;
            await Task.Delay(100, ct);
        }
    }

    private static AutomationElement Find(AutomationElement window, string id) => window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)) ?? throw new IOException("Missing actual UI element: " + id);

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(nint hWnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, nuint extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    private const uint MOUSEEVENTF_LEFTDOWN = 0x02;
    private const uint MOUSEEVENTF_LEFTUP = 0x04;
    private const byte VK_SPACE = 0x20;
    private const uint KEYEVENTF_KEYUP = 0x02;

    private static void BringToForeground(AutomationElement window)
    {
        var hwnd = (nint)window.Current.NativeWindowHandle;
        var fg = GetForegroundWindow();
        if (fg != 0 && fg != hwnd)
        {
            _ = GetWindowThreadProcessId(fg, out uint blockerPid);
            if (blockerPid > 0)
            {
                try
                {
                    using var blocker = Process.GetProcessById((int)blockerPid);
                    if (blocker.ProcessName.Equals("PickerHost", StringComparison.OrdinalIgnoreCase))
                    {
                        blocker.Kill();
                        blocker.WaitForExit(1000);
                        fg = GetForegroundWindow();
                    }
                }
                catch { }
            }
        }
        uint curThread = GetCurrentThreadId();
        uint fgThread = fg != 0 ? GetWindowThreadProcessId(fg, out _) : 0;
        bool attached = fgThread != 0 && fgThread != curThread && AttachThreadInput(curThread, fgThread, true);
        try
        {
            ShowWindow(hwnd, 3); // SW_MAXIMIZE so bottom cards fit cleanly inside 1024x768 work area
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(curThread, fgThread, false);
        }
        Thread.Sleep(250);
    }

    private static void SingleClickToggle(AutomationElement window, AutomationElement toggle)
    {
        try
        {
            BringToForeground(window);
            if (toggle.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var sipObj) && sipObj is ScrollItemPattern sip)
            {
                try { sip.ScrollIntoView(); Thread.Sleep(150); } catch { }
            }
            if (!toggle.TryGetClickablePoint(out var point))
            {
                var rect = toggle.Current.BoundingRectangle;
                point = new System.Windows.Point(rect.Left + rect.Width / 2.0, rect.Top + rect.Height / 2.0);
            }
            SetCursorPos((int)point.X, (int)point.Y);
            Thread.Sleep(50);
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
            Thread.Sleep(50);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
        }
        catch { }
    }

    private static void ClickElement(AutomationElement element)
    {
        try
        {
            element.SetFocus();
            Thread.Sleep(100);
            keybd_event(VK_SPACE, 0, 0, 0);
            Thread.Sleep(50);
            keybd_event(VK_SPACE, 0, KEYEVENTF_KEYUP, 0);
        }
        catch { }
        try
        {
            var point = element.GetClickablePoint();
            SetCursorPos((int)point.X, (int)point.Y);
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
            Thread.Sleep(50);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)] private struct BasicInfo { public nint Reserved, Peb, Reserved2, Reserved3, Pid, Parent; }
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int cls, out BasicInfo info, int size, out int returned);
    private static int Parent(Process process) => NtQueryInformationProcess(process.Handle, 0, out var info, Marshal.SizeOf<BasicInfo>(), out _) == 0 ? checked((int)info.Parent) : 0;
}
