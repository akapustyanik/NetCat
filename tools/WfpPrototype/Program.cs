using System.Runtime.InteropServices;
using WfpPrototype;

// =====================================================================================
//  WfpPrototype — isolated test harness for the NetCat WFP allow-list mechanism.
//
//  Modes:
//    selfcheck            verify struct sizes/layout (no admin, no WFP calls)
//    smoke                install + uninstall a policy, verify WFP accepts everything
//    install <exe...>     install the policy and leave it active
//    uninstall <exe...>   remove the policy
//    status               report which NetCat objects currently exist
//
//  Exit code 0 = success, non-zero = failure. All output is line-oriented for parsing.
// =====================================================================================

int exitCode = 0;
try
{
    string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "selfcheck";
    switch (mode)
    {
        case "selfcheck":
            exitCode = RunSelfCheck();
            break;
        case "smoke":
            exitCode = RunSmoke();
            break;
        case "install":
            exitCode = RunInstall(args.Skip(1));
            break;
        case "uninstall":
            exitCode = RunUninstall(args.Skip(1));
            break;
        case "status":
            exitCode = RunStatus();
            break;
        case "hold":
            exitCode = RunHold(args.Skip(1));
            break;
        case "diag":
            exitCode = RunDiag();
            break;
        default:
            Console.Error.WriteLine($"unknown mode: {mode}");
            exitCode = 2;
            break;
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FATAL: {ex.GetType().Name}: {ex.Message}");
    exitCode = 1;
}

return exitCode;

// -------------------------------------------------------------------------------------

static int RunSelfCheck()
{
    Console.WriteLine("== struct layout self-check (x64) ==");
    int failures = 0;
    void Check<T>(string name, int expected)
    {
        int actual = Marshal.SizeOf<T>();
        bool ok = actual == expected;
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {name,-26} expected={expected,4} actual={actual,4}");
        if (!ok) failures++;
    }

    Check<FWP_BYTE_BLOB>("FWP_BYTE_BLOB", 16);
    Check<FWPM_DISPLAY_DATA0>("FWPM_DISPLAY_DATA0", 16);
    Check<FWP_VALUE0>("FWP_VALUE0", 16);
    Check<FWPM_ACTION0>("FWPM_ACTION0", 20);
    Check<FWPM_FILTER_CONDITION0>("FWPM_FILTER_CONDITION0", 40);
    Check<FWPM_FILTER0>("FWPM_FILTER0", 200);
    Check<FWPM_PROVIDER0>("FWPM_PROVIDER0", 64);
    Check<FWPM_SUBLAYER0>("FWPM_SUBLAYER0", 72);

    // Sanity: a derived permit key must be stable and well-formed.
    var k1 = WfpPolicyManager.PermitFilterKey(Wfp.LayerAleAuthConnectV4, @"C:\Windows\System3\WindowsPowerShell\v1.0\powershell.exe");
    var k2 = WfpPolicyManager.PermitFilterKey(Wfp.LayerAleAuthConnectV4, @"c:\windows\system3\windowspowershell\v1.0\powershell.exe");
    bool stable = k1 == k2;
    Console.WriteLine($"  {(stable ? "PASS" : "FAIL")} PermitFilterKey case-insensitive stable");
    if (!stable) failures++;

    // Regression: V4 and V6 permit filters for the same exe must get distinct keys,
    // otherwise the second FwpmFilterAdd0 fails with 0x80320009 (already exists).
    var kv4 = WfpPolicyManager.PermitFilterKey(Wfp.LayerAleAuthConnectV4, @"C:\Windows\System32\cmd.exe");
    var kv6 = WfpPolicyManager.PermitFilterKey(Wfp.LayerAleAuthConnectV6, @"C:\Windows\System32\cmd.exe");
    bool distinct = kv4 != kv6;
    Console.WriteLine($"  {(distinct ? "PASS" : "FAIL")} PermitFilterKey V4/V6 distinct");
    if (!distinct) failures++;

    Console.WriteLine(failures == 0 ? "SELFCHECK: PASS" : $"SELFCHECK: FAIL ({failures})");
    return failures == 0 ? 0 : 1;
}

static int RunSmoke()
{
    Console.WriteLine("== smoke: install + uninstall ==");
    Console.WriteLine($"  [diag] Is64BitProcess={Environment.Is64BitProcess} Is64BitOS={Environment.Is64BitOperatingSystem} SystemDirectory={Environment.SystemDirectory}");
    // A real executable that exists on the test machine, used as the "permitted" subject.
    // Try bitness-safe candidates in order (System32 may be WOW64-redirected for a 32-bit host).
    string? permittedExe = FindTestExe();
    if (permittedExe == null)
    {
        Console.Error.WriteLine("smoke: no suitable test exe found");
        return 1;
    }
    Console.WriteLine($"  [diag] using permitted exe: {permittedExe}");

    using var mgr = new WfpPolicyManager();
    var options = new WfpPolicyOptions();
    options.PermittedExePaths.Add(permittedExe);

    try
    {
        Console.WriteLine("-- install --");
        mgr.Install(options);
        Console.WriteLine("INSTALL: OK");

        Console.WriteLine("-- uninstall --");
        mgr.Uninstall(options);
        Console.WriteLine("UNINSTALL: OK");

        Console.WriteLine("SMOKE: PASS");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"SMOKE: FAIL — {ex.Message}");
        // Best-effort cleanup so a failed smoke does not leave the firewall blocked.
        try { mgr.Uninstall(options); Console.Error.WriteLine("cleanup-after-fail: OK"); }
        catch (Exception ce) { Console.Error.WriteLine($"cleanup-after-fail failed: {ce.Message}"); }
        return 1;
    }
}

static int RunInstall(IEnumerable<string> exePaths)
{
    using var mgr = new WfpPolicyManager();
    var options = new WfpPolicyOptions();
    foreach (var p in exePaths) options.PermittedExePaths.Add(p);
    if (options.PermittedExePaths.Count == 0)
    {
        Console.Error.WriteLine("install: no exe paths given");
        return 2;
    }
    mgr.Install(options);
    Console.WriteLine($"INSTALL: OK ({options.PermittedExePaths.Count} permitted exes)");
    return 0;
}

static int RunUninstall(IEnumerable<string> exePaths)
{
    using var mgr = new WfpPolicyManager();
    var options = new WfpPolicyOptions();
    foreach (var p in exePaths) options.PermittedExePaths.Add(p);
    mgr.Uninstall(options);
    Console.WriteLine("UNINSTALL: OK");
    return 0;
}

static int RunStatus()
{
    Console.WriteLine("== status ==");
    using var mgr = new WfpPolicyManager();
    // Deterministic objects (provider / sublayer / block filters) are always checked.
    // Permit-filter keys depend on the exe path, so they are only checked when paths are given.
    var state = mgr.InspectState();
    Console.WriteLine($"provider:        {(state.Provider ? "EXISTS" : "absent")}{FormatFlags(state.ProviderFlags)}");
    Console.WriteLine($"sublayer:        {(state.SubLayer ? "EXISTS" : "absent")}{FormatFlags(state.SubLayerFlags)}");
    Console.WriteLine($"block filter V4: {(state.BlockV4 ? "EXISTS" : "absent")}{FormatFlags(state.BlockV4Flags)}");
    Console.WriteLine($"block filter V6: {(state.BlockV6 ? "EXISTS" : "absent")}{FormatFlags(state.BlockV6Flags)}");
    if (state.LeftoverPermitFilters.Count > 0)
    {
        Console.WriteLine($"permit leftovers: {state.LeftoverPermitFilters.Count}");
        foreach (var l in state.LeftoverPermitFilters) Console.WriteLine($"  - {l}");
    }
    Console.WriteLine(state.IsClean
        ? "STATUS: CLEAN (no NetCat WFP objects present)"
        : "STATUS: NOT CLEAN (NetCat WFP objects present)");
    return state.IsClean ? 0 : 1;
}

    static string FormatFlags(uint? flags)
    {
        if (flags == null) return "";
        uint f = flags.Value;
        return $"  flags=0x{f:X8}" + ((f & 0x1) != 0 ? " [PERSISTENT]" : " [no-PERSISTENT]");
    }

    static int RunHold(IEnumerable<string> exePaths)
    {
        var paths = exePaths.ToList();
        if (paths.Count == 0)
        {
            Console.Error.WriteLine("hold: no exe paths given");
            return 2;
        }
        // No `using`: the manager and its WFP engine session must stay alive so this process
        // genuinely holds a WFP session that an external kill can interrupt.
        var mgr = new WfpPolicyManager();
        var options = new WfpPolicyOptions();
        foreach (var p in paths) options.PermittedExePaths.Add(p);
        mgr.Install(options);
        Console.WriteLine($"HOLD: installed {paths.Count} permitted exe(s); PID={Environment.ProcessId}; WFP session held - kill this process, then verify the objects survived");
        Console.Out.Flush();
        Thread.Sleep(300_000);
        // Reached only if the process was not killed. Clean up so a forgotten hold does not leak.
        mgr.Uninstall(options);
        mgr.Dispose();
        Console.WriteLine("HOLD: sleep elapsed, uninstalled");
        return 0;
    }

    static string? FindTestExe()
{
    string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    string[] candidates =
    {
        Path.Combine(win, "System32", "cmd.exe"),
        @"C:\Windows\System32\cmd.exe",
        Path.Combine(win, "System32", "WindowsPowerShell", "v1.0", "powershell.exe"),
        @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
    };
    foreach (var c in candidates)
        if (File.Exists(c)) return c;
    return null;
}

static int RunDiag()
{
    Console.WriteLine("== diag ==");
    Console.WriteLine($"IntPtr.Size={IntPtr.Size}");
    Console.WriteLine($"Is64BitProcess={Environment.Is64BitProcess}");
    Console.WriteLine($"Is64BitOperatingSystem={Environment.Is64BitOperatingSystem}");
    Console.WriteLine($"SystemDirectory={Environment.SystemDirectory}");
    Console.WriteLine($"SystemRoot={Environment.GetEnvironmentVariable("SystemRoot")}");
    Console.WriteLine($"WindowsDir={Environment.GetFolderPath(Environment.SpecialFolder.Windows)}");
    Console.WriteLine($"BaseDirectory={AppContext.BaseDirectory}");
    Console.WriteLine($"User={Environment.UserDomainName}\\{Environment.UserName}");
    string[] paths =
    {
        @"C:\Windows\System32\cmd.exe",
        @"C:\Windows\SysWOW64\cmd.exe",
        @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
        @"C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe",
    };
    foreach (var p in paths)
        Console.WriteLine($"File.Exists({p})={File.Exists(p)}");
    Console.WriteLine("DIAG: OK");
    return 0;
}
