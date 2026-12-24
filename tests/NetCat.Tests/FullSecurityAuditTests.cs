using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class FullSecurityAuditTests
{
    // ==========================================
    // NC-01: Obligatory active cleanup confirmation
    // ==========================================
    [Fact]
    public async Task NC01_ActiveCleanupWithoutConfirmationFailsClosed()
    {
        var manager = new NetCatResourceManager();
        int activeCleanups = 0;
        using var scope = manager.Register("ActiveService", [NetCatResourceKind.Socket],
            () => true,
            (_, _, _) => { activeCleanups++; return Task.CompletedTask; });
        scope.SetGeneration(1);

        // 1. confirmedActive is null
        var rNull = await manager.CleanupAsync(true, CancellationToken.None, confirmedActive: null);
        Assert.Equal(0, activeCleanups);
        Assert.Contains(rNull.Items, i => i.Result == "unconfirmed-generation-preserved");

        // 2. confirmedActive is empty dictionary
        var rEmpty = await manager.CleanupAsync(true, CancellationToken.None, new Dictionary<Guid, long>());
        Assert.Equal(0, activeCleanups);
        Assert.Contains(rEmpty.Items, i => i.Result == "unconfirmed-generation-preserved");

        // 3. confirmedActive has wrong GUID
        var rWrongId = await manager.CleanupAsync(true, CancellationToken.None, new Dictionary<Guid, long> { { Guid.NewGuid(), 1 } });
        Assert.Equal(0, activeCleanups);
        Assert.Contains(rWrongId.Items, i => i.Result == "unconfirmed-generation-preserved");

        // 4. confirmedActive has stale generation (approved gen 1, but scope is at gen 2)
        scope.SetGeneration(2);
        var rStaleGen = await manager.CleanupAsync(true, CancellationToken.None, new Dictionary<Guid, long> { { scope.Id, 1 } });
        Assert.Equal(0, activeCleanups);
        Assert.Contains(rStaleGen.Items, i => i.Result == "unconfirmed-generation-preserved");

        // 5. confirmedActive matches exact ID and current generation
        var rApproved = await manager.CleanupAsync(true, CancellationToken.None, new Dictionary<Guid, long> { { scope.Id, 2 } });
        Assert.Equal(1, activeCleanups);
        Assert.Contains(rApproved.Items, i => i.Result == "cleanup-completed");
    }

    // ==========================================
    // NC-02: Generation TOCTOU during async cleanup
    // ==========================================
    [Fact]
    public async Task NC02_GenerationRaceDuringAwaitCancelsOrSupersedesCleanup()
    {
        var manager = new NetCatResourceManager();
        var cleanupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool cancelledDuringAwait = false;
        bool gen2ResourceDisposed = false;
        using var gen2Resource = new MemoryStream();

        using var scope = manager.Register("RacyService", [NetCatResourceKind.ComponentScope],
            () => true,
            async (targetGen, includeActive, ct) =>
            {
                cleanupStarted.TrySetResult();
                try
                {
                    await Task.Delay(10000, ct);
                }
                catch (OperationCanceledException)
                {
                    cancelledDuringAwait = true;
                }
                if (targetGen == 2)
                {
                    gen2ResourceDisposed = true;
                }
            });
        scope.SetGeneration(1);

        var approved = new Dictionary<Guid, long> { { scope.Id, 1 } };
        var cleanupTask = Task.Run(() => manager.CleanupAsync(true, CancellationToken.None, approved));

        await cleanupStarted.Task;

        // While cleanup of gen 1 is awaiting, a new generation 2 starts!
        scope.SetGeneration(2);

        var result = await cleanupTask;

        // Cleanup of gen 1 must be cancelled or superseded, never claiming successful completion of gen 1
        Assert.True(cancelledDuringAwait || result.Items.Any(i => i.Result == "cleanup-superseded"));
        // Generation 2 owned resource must remain untouched
        Assert.False(gen2ResourceDisposed);
        Assert.True(gen2Resource.CanWrite);

        // Generation 2 descriptor is preserved and active
        var snap = manager.Snapshot().Single(s => s.Id == scope.Id);
        Assert.Equal(2, snap.Generation);
        Assert.False(snap.Cleaning);
    }

    // ==========================================
    // NC-03: Resource maintenance without unwanted ManualRetry
    // ==========================================
    [Fact]
    public async Task NC03_ResourceMaintenanceDoesNotTriggerReconcileOnIdleOrFailure()
    {
        var desired = new Candidate9Tests.FakeDesiredProvider(new() { MainVpnEnabled = true, TunEnabled = false });
        int ensureRunningCalls = 0;
        var router = new Candidate9Tests.FakeRouterRuntime { OnEnsureRunning = () => { ensureRunningCalls++; } };

        using var coordinator = new RuntimeCoordinator(desired, router, new Candidate12Tests.Zapret(), new Candidate12Tests.OpenVpn())
        {
            PhysicalNetworkProvider = new Candidate9Tests.FakePhysicalProvider(),
            TunnelInspector = new Candidate12Tests.Tunnel(),
            GetSettings = () => new() { Tun = false }
        };

        // 1. Idle cleanup: returns false -> no reconcile scheduled
        int initialCalls = ensureRunningCalls;
        await coordinator.RunResourceMaintenanceAsync(async ct =>
        {
            await Task.Yield();
            return false; // restoreRequested = false
        }, CancellationToken.None);

        await Task.Delay(100);
        Assert.Equal(initialCalls, ensureRunningCalls);

        // 2. Cleanup throws exception -> no reconcile scheduled
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            coordinator.RunResourceMaintenanceAsync(new Func<CancellationToken, Task<bool>>(ct =>
                throw new InvalidOperationException("Cleanup failed")), CancellationToken.None));

        await Task.Delay(100);
        Assert.Equal(initialCalls, ensureRunningCalls);

        // 3. Cleanup cancelled -> no reconcile scheduled
        using var cancelledCts = new CancellationTokenSource();
        cancelledCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            coordinator.RunResourceMaintenanceAsync(new Func<CancellationToken, Task<bool>>(async ct =>
            {
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                return true;
            }), cancelledCts.Token));

        await Task.Delay(100);
        Assert.Equal(initialCalls, ensureRunningCalls);
    }

    // ==========================================
    // NC-04: TorControlSession single-flight serialization
    // ==========================================
    [Fact]
    public async Task NC04_TorControlSessionSerializesConcurrentCommandsWithoutConnectionStorm()
    {
        int connectionAttempts = 0;
        using var listener = TestSockets.CreateSafeListener();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        // Dummy Tor control server responding to SETEVENTS and GETINFO
        var serverTask = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(); } catch { break; }
                _ = Task.Run(async () =>
                {
                    using (client)
                    using (var stream = client.GetStream())
                    using (var reader = new StreamReader(stream, System.Text.Encoding.ASCII))
                    using (var writer = new StreamWriter(stream, System.Text.Encoding.ASCII) { AutoFlush = true })
                    {
                        while (await reader.ReadLineAsync() is { } line)
                        {
                            if (line.StartsWith("SETEVENTS", StringComparison.OrdinalIgnoreCase))
                                await writer.WriteLineAsync("250 OK");
                            else if (line.StartsWith("GETINFO", StringComparison.OrdinalIgnoreCase))
                                await writer.WriteLineAsync("250-version=0.4.9.15\r\n250 OK");
                            else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                                break;
                        }
                    }
                });
            }
        });

        try
        {
            // Connect factory creates a TorControlClient with dummy SAFECOOKIE bypass
            using var session = new TorControlSession(async token =>
            {
                Interlocked.Increment(ref connectionAttempts);
                var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, port, token);
                // Instantiate client through reflection or construct directly
                var ctor = typeof(TorControlClient).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)[0];
                return (TorControlClient)ctor.Invoke([tcp]);
            });

            // 50 concurrent GETINFO commands
            var tasks = Enumerable.Range(0, 50).Select(_ => session.CommandAsync("GETINFO version", CancellationToken.None)).ToArray();
            var results = await Task.WhenAll(tasks);

            Assert.All(results, r => Assert.Contains("version=0.4.9.15", r));
            // Exactly 1 connection established, not 50!
            Assert.Equal(1, connectionAttempts);
            Assert.Equal(0, session.Reconnects);
        }
        finally
        {
            listener.Stop();
        }
    }

    // ==========================================
    // NC-09: SocketOwnerInventory PID reuse check
    // ==========================================
    [Fact]
    public void NC09_SocketOwnerInventoryExcludesPidReusedWithDifferentStartTime()
    {
        // Start a real child process to obtain a valid non-self PID
        var psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 10 >nul")
        {
            CreateNoWindow = true,
            UseShellExecute = false
        };
        using var child = Process.Start(psi)!;
        try
        {
            var childPid = child.Id;
            var actualStart = child.StartTime.ToUniversalTime();

            // Case 1: Start time matches -> included in owned processes
            var validExpectedTimes = new Dictionary<int, DateTimeOffset> { { childPid, actualStart } };
            var snapValid = SocketOwnerInventory.Capture([childPid], validExpectedTimes);
            Assert.Contains(snapValid.OwnedProcesses, p => p.Pid == childPid);

            // Case 2: Stale start time (simulating PID reuse by an unrelated process) -> excluded!
            var staleStart = actualStart.AddHours(-1);
            var staleExpectedTimes = new Dictionary<int, DateTimeOffset> { { childPid, staleStart } };
            var snapStale = SocketOwnerInventory.Capture([childPid], staleExpectedTimes);
            Assert.DoesNotContain(snapStale.OwnedProcesses, p => p.Pid == childPid);
        }
        finally
        {
            try { if (!child.HasExited) child.Kill(); } catch { }
        }
    }

    // ==========================================
    // NC-10: ProcessHost Exited callback invoked outside lock
    // ==========================================
    [Fact]
    public async Task NC10_ProcessHostInvokesExitedHandlersOutsideLock()
    {
        using var host = new ProcessHost();
        var callbackEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbackCanFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherThreadAcquiredLock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        host.Exited += (pid, code) =>
        {
            callbackEntered.TrySetResult();
            // Start a concurrent operation on ANOTHER thread to prove host lock is NOT held by this callback thread
            Task.Run(() =>
            {
                try
                {
                    // Accessing host.Running acquires lock(sync). If callback was invoked inside lock(sync),
                    // this would block/deadlock while callback waits on callbackCanFinish.
                    _ = host.Running;
                    otherThreadAcquiredLock.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    otherThreadAcquiredLock.TrySetException(ex);
                }
            });

            callbackCanFinish.Task.Wait(TimeSpan.FromSeconds(5));
        };

        // Start powershell process that exits immediately
        host.Start(ProcessHost.PowerShellPath, ["-NoProfile", "-Command", "exit 42"], log: false);
        await callbackEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The other thread MUST have acquired lock(sync) and returned while the callback is still active
        var lockAcquired = await otherThreadAcquiredLock.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(lockAcquired, "Other thread must be able to acquire sync lock while Exited handler executes.");

        callbackCanFinish.TrySetResult();
        await host.StopAsync();
    }

    // ==========================================
    // NC-11: ProcessHost RunAsync bounds output accumulation
    // ==========================================
    [Fact]
    public async Task NC11_ProcessHostRunAsyncBoundsOutput()
    {
        // 1. Multi-line output exceeding maxCharacters
        var (code1, output1) = await ProcessHost.RunAsync(
            ProcessHost.PowerShellPath,
            ["-NoProfile", "-Command", "1..200 | ForEach-Object { 'LINE-OF-OUTPUT-DATA-THAT-REPEATS-' + $_ }"],
            maxCharacters: 500);

        Assert.Equal(0, code1);
        Assert.True(output1.Length <= 1000, $"Output length was {output1.Length}");
        Assert.Contains("вывод обрезан", output1);

        // 2. Giant single line exceeding maxCharacters without newlines (A10)
        var (code2, output2) = await ProcessHost.RunAsync(
            ProcessHost.PowerShellPath,
            ["-NoProfile", "-Command", "[Console]::Out.Write(('A' * 200000))"],
            maxCharacters: 1000);

        Assert.Equal(0, code2);
        Assert.True(output2.Length <= 2000, $"Giant single line output length was {output2.Length}");
        Assert.Contains("вывод обрезан", output2);
    }

    // ==========================================
    // NC-12: Strict Tor Exit IP filtering (RFCs)
    // ==========================================
    [Theory]
    [InlineData("100.64.0.1", false)] // CGNAT RFC 6598
    [InlineData("100.127.255.254", false)] // CGNAT RFC 6598
    [InlineData("192.0.2.1", false)] // TEST-NET-1 RFC 5737
    [InlineData("198.51.100.1", false)] // TEST-NET-2 RFC 5737
    [InlineData("203.0.113.1", false)] // TEST-NET-3 RFC 5737
    [InlineData("198.18.0.1", false)] // Benchmarking RFC 2544
    [InlineData("198.19.255.1", false)] // Benchmarking RFC 2544
    [InlineData("192.0.0.1", false)] // IETF Protocol Assignments RFC 6890
    [InlineData("192.88.99.1", false)] // 6to4 Relay Anycast RFC 7526
    [InlineData("10.0.0.1", false)] // Private RFC 1918
    [InlineData("172.16.0.1", false)] // Private RFC 1918
    [InlineData("172.31.255.255", false)] // Private RFC 1918
    [InlineData("192.168.1.1", false)] // Private RFC 1918
    [InlineData("127.0.0.1", false)] // Loopback
    [InlineData("169.254.1.1", false)] // Link-local RFC 3927
    [InlineData("224.0.0.1", false)] // Multicast
    [InlineData("240.0.0.1", false)] // Reserved
    [InlineData("255.255.255.255", false)] // Limited Broadcast
    [InlineData("0.0.0.0", false)] // "This network"
    [InlineData("1.1.1.1", true)] // Public Cloudflare
    [InlineData("8.8.8.8", true)] // Public Google DNS
    [InlineData("185.220.101.5", true)] // Public Tor Exit Node
    [InlineData("fe80::1", false)] // IPv6 Link-Local
    [InlineData("fc00::1", false)] // IPv6 Unique-Local
    [InlineData("2001:db8::1", false)] // IPv6 Documentation
    [InlineData("100::1", false)] // IPv6 Discard prefix
    [InlineData("::1", false)] // IPv6 Loopback
    [InlineData("2001:4860:4860::8888", true)] // Public Google IPv6
    public void NC12_TorConnectionDiagnostics_StrictIpFilterValidation(string address, bool expectedPublic)
    {
        var ip = IPAddress.Parse(address);
        bool isPublic = TorConnectionDiagnostics.IsPublicTorExitIp(ip);
        Assert.Equal(expectedPublic, isPublic);
    }

    // ==========================================
    // NC-16: Package Denylist against private keys & secrets
    // ==========================================
    [Fact]
    public void NC16_PackageDenylistRejectsPrivateFilesAndKeys()
    {
        // 1. Verify build output contains no forbidden files
        var root = AppContext.BaseDirectory;
        var files = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories);

        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            Assert.False(name.EndsWith(".key", StringComparison.OrdinalIgnoreCase), $"Release output contains key: {name}");
            Assert.False(name.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase), $"Release output contains pfx: {name}");
            Assert.False(name.Equals("release-key.dpapi", StringComparison.OrdinalIgnoreCase), $"Release output contains DPAPI release key: {name}");
            Assert.False(name.Contains("NetCat-Key-Backup", StringComparison.OrdinalIgnoreCase), $"Release output contains Key Backup: {name}");
        }

        // 2. Validate PackageStagingValidator on clean staging vs canary injections
        var tempStaging = Path.Combine(Path.GetTempPath(), "netcat-staging-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStaging);
        try
        {
            File.WriteAllText(Path.Combine(tempStaging, "NetCat.exe"), "binary");
            File.WriteAllText(Path.Combine(tempStaging, "NetCat.dll"), "library");
            File.WriteAllText(Path.Combine(tempStaging, "modules.lock.json"), "{}");

            // Clean staging must pass validation
            PackageStagingValidator.Validate(tempStaging);

            // Canary 1: *.key file injection
            var canaryKey = Path.Combine(tempStaging, "canary-secret.key");
            File.WriteAllText(canaryKey, "supersecretkey");
            var ex1 = Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(tempStaging));
            Assert.Contains("canary-secret.key", ex1.Message);
            File.Delete(canaryKey);

            // Canary 2: *.dpapi file injection
            var canaryDpapi = Path.Combine(tempStaging, "settings.dpapi");
            File.WriteAllText(canaryDpapi, "encrypted");
            var ex2 = Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(tempStaging));
            Assert.Contains("settings.dpapi", ex2.Message);
            File.Delete(canaryDpapi);

            // Canary 3: unauthorized *.pem file
            var canaryPem = Path.Combine(tempStaging, "unauthorized.pem");
            File.WriteAllText(canaryPem, "pem");
            var ex3 = Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(tempStaging));
            Assert.Contains("unauthorized.pem", ex3.Message);
            File.Delete(canaryPem);

            // Clean staging again passes
            PackageStagingValidator.Validate(tempStaging);
        }
        finally
        {
            if (Directory.Exists(tempStaging))
            {
                Directory.Delete(tempStaging, true);
            }
        }
    }
}
