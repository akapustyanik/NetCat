using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Phase 3 Task 2 — SocksPort bindability decision matrix (plan Task 2 Step 1; design §5.3/§7.5).
// Cases (a)–(g) pin the R2 semantics: the old owner-based condition is preserved exactly
// (selfOwned ≡ core.Running && owner==core.Id ≡ (!core.Running || owner!=core.Id) via De Morgan),
// the bind probe joins ONLY as a third disjunct — never against a self-owned port (a probe of
// one's own listener would be a false InUse) and never after an owner/reserved hit (|| short-circuit)
// — and keepCurrent (CALL C3) stabilises the session port across applies (configured-first
// auto-return when the port becomes bindable again).
// Review Focus #1 → case (g): a retry re-probes; the port is not blindly reused.
// Review Focus #2 → case (f): keepCurrent must not hold a dead ListenPort.
// Harness: RouterServicePriorityTests pattern — real sing-box via RoutingTests.ModuleRoot +
// StartProcessOverride. (f)/(g) kill the core through the ownership-table PID; safe because
// RouterService has no auto-restart (core.Exited handler :33-48 only logs/announces;
// MainCoreExited subscribers are coordinator-level).
public sealed class RouterServicePortTests
{
    // (a) free port → the configured port is kept (probe runs once, port not self-owned).
    [Fact]
    public async Task FreePort_ConfiguredKept()
    {
        var root = RoutingTests.TestArtifacts("t-port-free-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        var probeCalls = 0;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => { probeCalls++; return true; },
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.Equal(settings.SocksPort, router.ListenPort);
            Assert.Equal(1, probeCalls);
            Assert.DoesNotContain(logs, l => l.Contains("Для этой сессии выбран"));
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (b) forbidden (probe→false) → reallocation via Distinct(AllocatePort, reserved)
    // + the «зарезервирован системой» log variant with the live port values.
    [Fact]
    public async Task ForbiddenProbe_Reallocates_SystemReservedLog()
    {
        var root = RoutingTests.TestArtifacts("t-port-forbidden-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => false,
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.NotEqual(settings.SocksPort, router.ListenPort);
            var log = Assert.Single(logs, l => l.Contains("зарезервирован системой"));
            Assert.Contains($"Порт {settings.SocksPort} зарезервирован системой или запрещён (Winsock 10013).", log);
            Assert.Contains($"Для этой сессии выбран 127.0.0.1:{router.ListenPort}.", log);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (c) held-by-other (owner≠0, ≠core.Id) → reallocation + the PID log variant;
    // the owner disjunct fires first, so the probe is NOT called (short-circuit).
    [Fact]
    public async Task HeldByOtherProcess_Reallocates_PidLog_ProbeNotCalled()
    {
        using var held = TestSockets.CreateSafeListener();
        int heldPort = ((IPEndPoint)held.LocalEndpoint!).Port;
        var root = RoutingTests.TestArtifacts("t-port-held-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        var probeCalls = 0;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => { probeCalls++; return true; },
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = heldPort, Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.NotEqual(heldPort, router.ListenPort);
            Assert.Equal(0, probeCalls); // owner hit short-circuits the probe disjunct
            var log = Assert.Single(logs, l => l.Contains("занят другим процессом"));
            Assert.Contains($"Порт {heldPort} занят другим процессом (PID {Environment.ProcessId}).", log);
            Assert.Contains($"Для этой сессии выбран 127.0.0.1:{router.ListenPort}.", log);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (d) self-owned (core.Running, owner==core.Id) → port kept; the probe is NOT called
    // (short-circuit — probing one's own listener would return a false InUse).
    [Fact]
    public async Task SelfOwnedPort_Kept_ProbeNotCalled()
    {
        var root = RoutingTests.TestArtifacts("t-port-self-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var probeCalls = 0;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => { probeCalls++; return true; },
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            int firstPort = router.ListenPort;
            Assert.Equal(settings.SocksPort, firstPort);
            int callsAfterFirst = probeCalls; // first pass probed (port was not self-owned yet)
            // Second apply, same settings: the core now runs and owns the port →
            // selfOwned → blocked=false without ever consulting the probe.
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.Equal(firstPort, router.ListenPort);
            Assert.Equal(callsAfterFirst, probeCalls);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (e) forbidden + keepCurrent-eligible (core.Running + ListenPort>0 + ListenPort≠s.SocksPort
    // + !reserved.Contains(ListenPort) + Owner(Loopback:ListenPort)==core.Id) → ListenPort kept,
    // NO Distinct + the «Сессия продолжает» log (CALL C3 session stability).
    [Fact]
    public async Task ForbiddenKeepCurrentEligible_KeepsListenPort()
    {
        var root = RoutingTests.TestArtifacts("t-port-keep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        var probeForbidden = false;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => !probeForbidden,
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            int p1 = router.ListenPort;
            // Second apply: a DIFFERENT configured port + probe→false → blocked, but the
            // keepCurrent conditions hold (the old core still owns ListenPort at decision
            // time — the decision block runs BEFORE the old core stops) → session continues
            // on p1; the working port does not churn on every apply.
            probeForbidden = true;
            settings.SocksPort = TestSockets.SafePort();
            Assert.NotEqual(p1, settings.SocksPort);
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.Equal(p1, router.ListenPort);
            var log = Assert.Single(logs, l => l.Contains("Сессия продолжает"));
            Assert.Contains($"Порт {settings.SocksPort} недоступен. Сессия продолжает на 127.0.0.1:{p1}.", log);
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (f) forbidden + keepCurrent NOT eligible (core dead → core.Running=false) →
    // fallthrough on Distinct → new port. Review Focus #2: keepCurrent must not hold
    // a dead ListenPort (Owner≠core.Id).
    [Fact]
    public async Task ForbiddenDeadCore_KeepCurrentIneligible_NewPort()
    {
        var root = RoutingTests.TestArtifacts("t-port-dead-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var logs = new ConcurrentQueue<string>();
        var probeForbidden = false;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => !probeForbidden,
        };
        router.Log += line => logs.Enqueue(line);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            int p1 = router.ListenPort;
            await KillCoreAndAwaitAsync(router, ct); // simulate a core crash between applies
            probeForbidden = true;
            settings.SocksPort = TestSockets.SafePort();
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.NotEqual(p1, router.ListenPort); // the dead ListenPort was NOT kept
            var log = Assert.Single(logs, l => l.Contains("Для этой сессии выбран"));
            Assert.Contains($"Порт {settings.SocksPort}", log);
            Assert.Contains("зарезервирован системой", log); // owner==0 → reserved-variant log
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (g) Review Focus #1 (TOCTOU/re-probe): the core died leaving the configured port;
    // the second pass must re-probe (bindability is never cached) and pick a DIFFERENT
    // port — a retry never blindly reuses the same one.
    [Fact]
    public async Task ReProbe_AfterCoreDeath_PortChanged_NotReused()
    {
        var root = RoutingTests.TestArtifacts("t-port-reprobe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var probeCalls = 0;
        var probeForbidden = false;
        using var router = new RouterService(RoutingTests.ModuleRoot, root)
        {
            StartProcessOverride = (host, exe, args) => host.Start(exe, args),
            BindableProbe = _ => { probeCalls++; return !probeForbidden; },
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct = deadline.Token;
        try
        {
            var settings = new AppSettings { Tun = false, SocksPort = TestSockets.SafePort(), Mode = RoutingMode.Rules };
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            int p1 = router.ListenPort;
            Assert.Equal(settings.SocksPort, p1);
            await KillCoreAndAwaitAsync(router, ct);
            probeForbidden = true;
            // SAME settings — same configured port p1, but the probe now fails and the
            // core is dead: the decision block must re-run the probe (not trust pass 1)
            // and reallocate away from p1.
            await router.SetVpnAsync(settings, true, ct, mainVpnEnabled: false);
            Assert.True(router.Running);
            Assert.True(probeCalls >= 2);           // the probe re-ran on the second pass
            Assert.NotEqual(p1, router.ListenPort); // port changed — not the same one
        }
        finally
        {
            await router.StopAllAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // (f)/(g) helper: kill the sing-box PID (found via the ownership table) and wait
    // until RouterService observes the death. Bounded — no test can hang here.
    private static async Task KillCoreAndAwaitAsync(RouterService router, CancellationToken ct)
    {
        int pid = LocalListener.Owner(router.ListenPort);
        Assert.NotEqual(0, pid);
        using var proc = Process.GetProcessById(pid);
        proc.Kill(entireProcessTree: true);
        for (var i = 0; i < 300 && router.Running; i++) await Task.Delay(100, ct);
        Assert.False(router.Running);
    }
}
