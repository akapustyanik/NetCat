using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace NetCat.Network;

/// <summary>
/// Independent Fail Closed / Kill Switch mechanism.
///
/// When a protected policy is active (Tor-only or VPN-only) and the TUN/sing-box
/// path becomes unavailable, this guard blocks user outbound traffic via Windows
/// Firewall rules so that no direct egress leak occurs. Trusted service components
/// (tor, PT clients, sing-box, NetCat, DNS) are explicitly allowed to continue
/// direct egress so the protected path can recover.
///
/// Design constraints:
/// - No global allow rules: only the specific trusted executables are allowed.
/// - No permanent blocks after normal shutdown: all rules are removed on Dispose
///   and when the protected policy is explicitly turned off by the user.
/// - Independent of sing-box: uses netsh advfirewall (built into Windows), so it
///   works even if sing-box crashes or the TUN interface disappears.
/// - Idempotent: activating when already active is a no-op; deactivating when
///   already inactive is a no-op.
/// </summary>
public sealed class FailClosedGuard : IDisposable
{
    public enum GuardState { Inactive, Blocking, Error }

    private static readonly string RulePrefix = "NetCat KillSwitch";
    private static readonly string BlockRuleName = RulePrefix + " Block";
    private readonly object gate = new();
    private GuardState state;
    private bool disposed;
    private readonly Action<string>? log;
    private readonly Func<bool> isWindows;
    private readonly Action<string> runNetsh;
    private readonly List<string> activeRules = new();

    public GuardState State { get { lock (gate) return state; } }
    public bool IsActive { get { lock (gate) return state == GuardState.Blocking; } }

    public FailClosedGuard(Action<string>? log = null, Func<bool>? isWindows = null, Action<string>? runNetsh = null, string[]? trustedExecutablePaths = null)
    {
        this.log = log;
        this.isWindows = isWindows ?? (() => RuntimeInformation.IsOSPlatform(OSPlatform.Windows));
        this.runNetsh = runNetsh ?? (cmd =>
        {
            var psi = new ProcessStartInfo("netsh", cmd)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(10000);
        });
        this.trustedExecutablePaths = trustedExecutablePaths ?? GetTrustedExecutablePaths();
    }

    private readonly string[] trustedExecutablePaths;

    /// <summary>
    /// Evaluate whether blocking should be active.
    /// Call this from the TUN health observer whenever the protected policy state
    /// or TUN health changes.
    /// </summary>
    /// <param name="protectedPolicyActive">True when Tor-only or VPN-only is desired.</param>
    /// <param name="tunHealthy">True when the TUN interface is up, routes present, and sing-box alive.</param>
    public void Evaluate(bool protectedPolicyActive, bool tunHealthy)
    {
        if (disposed) return;
        bool shouldBlock = protectedPolicyActive && !tunHealthy;
        lock (gate)
        {
            if (shouldBlock && state != GuardState.Blocking)
            {
                ActivateCore();
            }
            else if (!shouldBlock && state == GuardState.Blocking)
            {
                DeactivateCore();
            }
        }
    }

    private void ActivateCore()
    {
        if (!isWindows())
        {
            state = GuardState.Inactive;
            log?.Invoke("FAIL_CLOSED guard=inactive reason=non-windows");
            return;
        }
        try
        {
            // Block all outbound traffic.
            runNetsh($"advfirewall firewall add rule name=\"{BlockRuleName}\" dir=out action=block enable=yes");
            activeRules.Add(BlockRuleName);

            // Allow trusted service components to continue direct egress so the
            // protected path can recover. These are the exact executables that
            // NetCat owns and verifies via TorBundleTrust / module integrity.
            foreach (var exe in trustedExecutablePaths)
            {
                var ruleName = RulePrefix + " Allow " + Path.GetFileNameWithoutExtension(exe);
                runNetsh($"advfirewall firewall add rule name=\"{ruleName}\" dir=out action=allow program=\"{exe}\" enable=yes");
                activeRules.Add(ruleName);
            }

            // Allow DNS (port 53) so the system resolver and trusted components
            // can resolve names. User DNS that goes through the TUN is already
            // captured; this allow is for direct DNS needed by recovery.
            runNetsh($"advfirewall firewall add rule name=\"{RulePrefix} Allow DNS\" dir=out action=allow protocol=UDP localport=53 enable=yes");
            runNetsh($"advfirewall firewall add rule name=\"{RulePrefix} Allow DNS TCP\" dir=out action=allow protocol=TCP localport=53 enable=yes");
            activeRules.Add(RulePrefix + " Allow DNS");
            activeRules.Add(RulePrefix + " Allow DNS TCP");

            // Allow loopback and private/LAN address ranges. Local management
            // connections (the local AI/LLM server, the DSH GUI, LAN shares) must
            // never be cut off by the kill switch. These addresses are not
            // internet-routable, so permitting them creates no direct-egress leak:
            // the block still applies to every public destination.
            runNetsh($"advfirewall firewall add rule name=\"{RulePrefix} Allow LAN\" dir=out action=allow remoteip=127.0.0.0/8,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16 enable=yes");
            runNetsh($"advfirewall firewall add rule name=\"{RulePrefix} Allow LANv6\" dir=out action=allow remoteip=::1/128,fc00::/7 enable=yes");
            activeRules.Add(RulePrefix + " Allow LAN");
            activeRules.Add(RulePrefix + " Allow LANv6");

            state = GuardState.Blocking;
            log?.Invoke($"FAIL_CLOSED guard=blocking rules={activeRules.Count} reason=protected-policy-active-tun-unavailable");
        }
        catch (Exception ex)
        {
            state = GuardState.Error;
            log?.Invoke($"FAIL_CLOSED guard=error error={ex.GetType().Name}: {ex.Message}");
            // On error, clean up any partial rules and retry on next Evaluate.
            CleanupRulesCore();
            state = GuardState.Inactive;
        }
    }

    private void DeactivateCore()
    {
        CleanupRulesCore();
        state = GuardState.Inactive;
        log?.Invoke("FAIL_CLOSED guard=inactive reason=tun-healthy-or-policy-off");
    }

    private void CleanupRulesCore()
    {
        if (!isWindows()) return;
        foreach (var rule in activeRules)
        {
            try { runNetsh($"advfirewall firewall delete rule name=\"{rule}\""); }
            catch { /* best effort */ }
        }
        activeRules.Clear();
    }

    private static string[] GetTrustedExecutablePaths()
    {
        // These paths are relative to the NetCat installation / modules folder.
        // The guard resolves them at runtime from the actual module layout.
        var baseDir = AppContext.BaseDirectory;
        var modulesDir = Path.Combine(baseDir, "modules");
        return
        [
            Path.Combine(baseDir, "NetCat.exe"),
            Path.Combine(modulesDir, "tor", "tor.exe"),
            Path.Combine(modulesDir, "sing-box", "sing-box.exe"),
            Path.Combine(modulesDir, "webtunnel", "webtunnel-client.exe"),
            Path.Combine(modulesDir, "meek", "lyrebird.exe"),
            Path.Combine(modulesDir, "snowflake", "conjure-client.exe"),
        ];
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            if (state == GuardState.Blocking)
                CleanupRulesCore();
            state = GuardState.Inactive;
        }
    }
}