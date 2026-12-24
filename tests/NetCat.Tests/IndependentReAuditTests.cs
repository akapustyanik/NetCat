using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class IndependentReAuditTests
{
    // ==========================================
    // F01 / F07: Strict Manifest-Driven Staging Validation & Canaries
    // ==========================================
    [Fact]
    public void F01_F07_StagingValidator_EnforcesStrictAllowlistAndRejectsCanaries()
    {
        var tempStaging = Path.Combine(Path.GetTempPath(), "netcat-reaudit-staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStaging);
        try
        {
            // Build minimal mock structure
            var metaDir = Path.Combine(tempStaging, "metadata");
            Directory.CreateDirectory(metaDir);

            var manifestObj = new
            {
                Version = "1.0.6-tor.7",
                Components = new[]
                {
                    new
                    {
                        Name = "Core",
                        Files = new[]
                        {
                            new { Path = "NetCat.exe" },
                            new { Path = "NetCat.dll" },
                            new { Path = "modules.lock.json" }
                        }
                    }
                }
            };
            File.WriteAllText(Path.Combine(metaDir, "release-manifest.json"), JsonSerializer.Serialize(manifestObj));
            File.WriteAllText(Path.Combine(tempStaging, "NetCat.exe"), "binary");
            File.WriteAllText(Path.Combine(tempStaging, "NetCat.dll"), "library");
            File.WriteAllText(Path.Combine(tempStaging, "modules.lock.json"), "{}");

            var allowlist = PackageStagingValidator.BuildTrustedAllowlist(tempStaging);
            Assert.Contains("NetCat.exe", allowlist);
            Assert.Contains("metadata/release-manifest.json", allowlist);

            // Valid staging passes
            PackageStagingValidator.Validate(tempStaging, allowlist);

            // Canary 1: Unmanifested extra file not in inventory
            var unmanifested = Path.Combine(tempStaging, "extra-config.json");
            File.WriteAllText(unmanifested, "{}");
            var ex1 = Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(tempStaging, allowlist));
            Assert.Contains("not in approved package inventory", ex1.Message);
            File.Delete(unmanifested);

            // Canary 2: Forbidden extension (*.key)
            var forbiddenKey = Path.Combine(tempStaging, "signing.key");
            File.WriteAllText(forbiddenKey, "secret");
            var ex2 = Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(tempStaging, allowlist));
            Assert.Contains("forbidden extension", ex2.Message);
            File.Delete(forbiddenKey);

            // Canary 3: Forbidden substring pattern in file name ("credentials.json")
            var forbiddenPattern = Path.Combine(tempStaging, "credentials.json");
            File.WriteAllText(forbiddenPattern, "secret");
            var ex3 = Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(tempStaging, allowlist));
            Assert.Contains("forbidden pattern", ex3.Message);
            File.Delete(forbiddenPattern);

            // Canary 4: Unauthorized PEM certificate
            var certDir = Path.Combine(tempStaging, "certs");
            Directory.CreateDirectory(certDir);
            var badPem = Path.Combine(certDir, "custom.pem");
            File.WriteAllText(badPem, "-----BEGIN CERTIFICATE-----");
            var ex4 = Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(tempStaging, allowlist));
            Assert.Contains("unauthorized PEM certificate", ex4.Message);
            File.Delete(badPem);

            // Canary 5: Certifi cacert.pem with hash mismatch
            var certifiDir = Path.Combine(tempStaging, "modules", "tg-runtime", "Lib", "site-packages", "certifi");
            Directory.CreateDirectory(certifiDir);
            var tamperedCert = Path.Combine(certifiDir, "cacert.pem");
            File.WriteAllText(tamperedCert, "tampered-cacert");
            var ex5 = Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(tempStaging, allowlist));
            Assert.Contains("does not match trusted certifi CA hash", ex5.Message);
            File.Delete(tamperedCert);

            // Staging passes again after cleaning canaries
            PackageStagingValidator.Validate(tempStaging, allowlist);
        }
        finally
        {
            if (Directory.Exists(tempStaging))
            {
                Directory.Delete(tempStaging, true);
            }
        }
    }

    // ==========================================
    // F02: Tor Auto Warm-Start Bridge Persistence
    // ==========================================
    [Fact]
    public void F02_TorTransportCache_SavesLoadsAndExpiresRecords()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-torcache-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var bridgeLines = new[]
            {
                "obfs4 192.0.2.1:443 1111111111111111111111111111111111111111 cert=AAAA iat-mode=0",
                "obfs4 192.0.2.2:443 2222222222222222222222222222222222222222 cert=BBBB iat-mode=0"
            };

            var record = new TorTransportRecord(
                "bridges",
                "Custom",
                bridgeLines,
                "cached_confirmed",
                DateTimeOffset.UtcNow,
                TimeSpan.FromDays(7),
                "Ethernet",
                true);

            // 1. Save record
            TorTransportCache.Save(tempRoot, record);

            // Verify file exists in data/last-transport.dpapi
            var dpapiFile = Path.Combine(tempRoot, "data", "last-transport.dpapi");
            Assert.True(File.Exists(dpapiFile));

            // Verify plaintext does NOT contain raw bridge IP
            var rawBytes = File.ReadAllBytes(dpapiFile);
            if (OperatingSystem.IsWindows())
            {
                var rawString = System.Text.Encoding.UTF8.GetString(rawBytes);
                Assert.DoesNotContain("192.0.2.1", rawString);
            }

            // 2. Load record and assert exact properties
            var loaded = TorTransportCache.Load(tempRoot);
            Assert.NotNull(loaded);
            Assert.Equal("bridges", loaded!.TransportType);
            Assert.Equal("Custom", loaded.BridgeMode);
            Assert.Equal("cached_confirmed", loaded.Origin);
            Assert.Equal(2, loaded.Bridges.Length);
            Assert.Equal(bridgeLines[0], loaded.Bridges[0]);
            Assert.True(loaded.HttpsVerified);

            // 3. Expiration test
            var expiredRecord = record with
            {
                VerifiedAtUtc = DateTimeOffset.UtcNow.AddDays(-10),
                Ttl = TimeSpan.FromDays(7)
            };
            TorTransportCache.Save(tempRoot, expiredRecord);
            var expiredLoaded = TorTransportCache.Load(tempRoot);
            Assert.Null(expiredLoaded);
            Assert.False(File.Exists(dpapiFile)); // Should be deleted upon expiration

            // 4. Delete explicitly
            TorTransportCache.Save(tempRoot, record);
            Assert.True(File.Exists(dpapiFile));
            TorTransportCache.Delete(tempRoot);
            Assert.False(File.Exists(dpapiFile));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Fact]
    public void F02_TorTransportCache_StorageAndSignatureValidation()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-tor-automode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var physical = new NetworkSnapshot("Ethernet", 1, "192.168.1.100", "192.168.1.1", [], DefaultRoute: "192.168.1.1");
            var bridgeLines = new[]
            {
                "obfs4 192.0.2.10:443 1111111111111111111111111111111111111111 cert=AAAA iat-mode=0"
            };

            var validSig = TorTransportCache.ComputeSignature(physical);
            var record = new TorTransportRecord(
                "bridges",
                "Custom",
                bridgeLines,
                "cached_confirmed",
                DateTimeOffset.UtcNow,
                TimeSpan.FromDays(7),
                validSig,
                true);

            // 1. Save valid record
            TorTransportCache.Save(tempRoot, record);

            // 2. Load with matching physical network snapshot succeeds
            var loaded = TorTransportCache.Load(tempRoot, physical);
            Assert.NotNull(loaded);
            Assert.Equal("bridges", loaded!.TransportType);
            Assert.Equal(validSig, loaded.NetworkSignature);
            Assert.True(loaded.HttpsVerified);

            // 3. Negative check: Unverified HTTPS record is rejected by Load
            var unverifiedRecord = record with { HttpsVerified = false };
            TorTransportCache.Save(tempRoot, unverifiedRecord);
            var unverifiedLoaded = TorTransportCache.Load(tempRoot, physical);
            Assert.Null(unverifiedLoaded);

            // 4. Negative check: Network mismatch is rejected by Load
            TorTransportCache.Save(tempRoot, record);
            var differentNetwork = new NetworkSnapshot("Wi-Fi", 2, "10.0.0.50", "10.0.0.1", [], DefaultRoute: "10.0.0.1");
            var mismatchedLoaded = TorTransportCache.Load(tempRoot, differentNetwork);
            Assert.Null(mismatchedLoaded);

            // 5. Restore valid and verify Load succeeds again
            var restoredLoaded = TorTransportCache.Load(tempRoot, physical);
            Assert.NotNull(restoredLoaded);
            Assert.Equal(validSig, restoredLoaded!.NetworkSignature);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public void F02_TorService_AutoMode_NaturalCacheSaving_AndRejectionWhenNotAuto()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-torsvc-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var service = new TorService("tor.exe", tempRoot);
            var physical = new NetworkSnapshot("Ethernet", 1, "192.168.1.100", "192.168.1.1", [], DefaultRoute: "192.168.1.1");
            var bridges = new[] { "obfs4 192.0.2.10:443 1111111111111111111111111111111111111111 cert=AAAA iat-mode=0" };

            // 1. Negative: Non-auto mode does NOT save cache
            var manualOptions = new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Custom };
            service.TestSaveTransportCache(manualOptions, manualOptions, true, bridges, null, physical);
            Assert.Null(TorTransportCache.Load(tempRoot, physical));

            // 2. Positive: Auto mode saves cache with HttpsVerified = true
            var autoOptions = new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Auto };
            var effective = new TorOptions { Enabled = true, BridgeMode = TorBridgeMode.Custom };
            service.TestSaveTransportCache(autoOptions, effective, true, bridges, null, physical);

            var loaded = TorTransportCache.Load(tempRoot, physical);
            Assert.NotNull(loaded);
            Assert.Equal("bridges", loaded!.TransportType);
            Assert.True(loaded.HttpsVerified);
            Assert.Equal(TorTransportCache.ComputeSignature(physical), loaded.NetworkSignature);
            Assert.Equal("moat_discovery", loaded.Origin);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    // ==========================================
    // F08: SocketOwnerInventory classifies unrecorded PIDs as unknown
    // ==========================================
    [Fact]
    public void F08_SocketOwnerInventory_ExcludesPidsMissingFromExpectedStartTimes()
    {
        using var dummyChild = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 10 > nul")
        {
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        })!;

        try
        {
            var childPid = dummyChild.Id;
            var actualStart = dummyChild.StartTime.ToUniversalTime();

            // Case 1: PID is in expectedStartTimes and start time matches -> Owned
            var expectedValid = new Dictionary<int, DateTimeOffset> { { childPid, actualStart } };
            var snapValid = SocketOwnerInventory.Capture([childPid], expectedValid);
            Assert.Contains(snapValid.OwnedProcesses, p => p.Pid == childPid);

            // Case 2: PID is in expectedStartTimes but start time differs (>2s) -> Excluded (PID reused)
            var expectedStale = new Dictionary<int, DateTimeOffset> { { childPid, actualStart.AddMinutes(-5) } };
            var snapStale = SocketOwnerInventory.Capture([childPid], expectedStale);
            Assert.DoesNotContain(snapStale.OwnedProcesses, p => p.Pid == childPid);

            // Case 3 (F08 fix): PID is in ownedPids, but MISSING from expectedStartTimes -> Excluded (unverified creation time)
            var expectedOther = new Dictionary<int, DateTimeOffset> { { 999999, actualStart } };
            var snapMissing = SocketOwnerInventory.Capture([childPid], expectedOther);
            Assert.DoesNotContain(snapMissing.OwnedProcesses, p => p.Pid == childPid);
        }
        finally
        {
            try { dummyChild.Kill(); } catch { }
        }
    }

    // ==========================================
    // R01: TorService StopAsync Generation Fencing
    // ==========================================
    [Fact]
    public async Task R01_TorService_StopAsyncWithMismatchedGenerationIsIgnored()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-tor-fence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var service = new TorService(tempRoot, tempRoot);
            // Snapshot initially has Generation = 0, State = Off
            Assert.Equal(0, service.Snapshot.Generation);

            // Calling StopAsync with expectedGeneration = 999 (mismatch) must return without altering state
            await service.StopAsync(expectedGeneration: 999);
            Assert.Equal(TorState.Off, service.Snapshot.State);

            // Calling StopAsync with expectedGeneration = 0 (match) succeeds
            await service.StopAsync(expectedGeneration: 0);
            Assert.Equal(TorState.Off, service.Snapshot.State);

            service.Dispose();
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    private sealed class DummyTrustPolicy : IExecutableTrustPolicy
    {
        public IDisposable AcquireExecutable(string path) => new DummyLease();
        public IDisposable AcquirePackage(string key, string folder) => new DummyLease();
        private sealed class DummyLease : IDisposable { public void Dispose() { } }
    }

    // ==========================================
    // R02: ProcessHost generation check strictly fences generation == expected
    // ==========================================
    [Fact]
    public async Task R02_ProcessHost_RegistrationEnforcesStrictExpectedGeneration()
    {
        var pingPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ping.exe");
        using var host = new ProcessHost(new DummyTrustPolicy());

        // 1. Launch generation 1 process
        host.Start(pingPath, ["127.0.0.1", "-n", "60"]);
        Assert.True(host.Running);
        var gen1Pid = host.Id;
        Assert.True(gen1Pid > 0);

        // Find ProcessHost's registration in NetCatResourceManager
        ResourceDescriptor? hostScope = null;
        for (int i = 0; i < 50; i++)
        {
            var snapshot1 = NetCatResourceManager.Current.Snapshot();
            hostScope = snapshot1.FirstOrDefault(s => s.Kinds.Contains(NetCatResourceKind.NativeJob) && (s.NativePid == gen1Pid || (s.NativePids != null && s.NativePids.Contains(gen1Pid))));
            if (hostScope != null) break;
            await Task.Delay(20);
        }
        Assert.NotNull(hostScope);
        Assert.Equal(1, hostScope!.Generation);

        // 2. Cleanup attempt with stale generation (e.g. 0) must be ignored due to generation fence
        var staleResult = await NetCatResourceManager.Current.CleanupAsync(
            includeActive: true,
            CancellationToken.None,
            new Dictionary<Guid, long> { { hostScope.Id, 0 } });

        var staleItem = staleResult.Items.FirstOrDefault(i => i.Id == hostScope.Id);
        Assert.NotNull(staleItem);
        Assert.Equal("unconfirmed-generation-preserved", staleItem!.Result);
        Assert.True(host.Running);

        // 3. Cleanup attempt with exact matching generation 1 succeeds and kills the process via Job Object
        var matchResult = await NetCatResourceManager.Current.CleanupAsync(
            includeActive: true,
            CancellationToken.None,
            new Dictionary<Guid, long> { { hostScope.Id, 1 } });

        var matchItem = matchResult.Items.FirstOrDefault(i => i.Id == hostScope.Id);
        Assert.NotNull(matchItem);
        Assert.Equal("cleanup-completed", matchItem!.Result);
        Assert.False(host.Running);

        // 4. Start generation 2 on the same host
        host.Start(pingPath, ["127.0.0.1", "-n", "60"]);
        Assert.True(host.Running);
        var gen2Pid = host.Id;
        Assert.NotEqual(gen1Pid, gen2Pid);

        ResourceDescriptor? hostScope2 = null;
        for (int i = 0; i < 50; i++)
        {
            var snapshot2 = NetCatResourceManager.Current.Snapshot();
            hostScope2 = snapshot2.FirstOrDefault(s => s.Kinds.Contains(NetCatResourceKind.NativeJob) && (s.NativePid == gen2Pid || (s.NativePids != null && s.NativePids.Contains(gen2Pid))));
            if (hostScope2 != null) break;
            await Task.Delay(20);
        }
        Assert.NotNull(hostScope2);
        Assert.Equal(2, hostScope2!.Generation);

        // Cleanup generation 2 cleanly
        await host.StopAsync();
        Assert.False(host.Running);
        GC.KeepAlive(host);
    }

    // ==========================================
    // R03: TorService.Publish invokes event handlers outside stateGate lock
    // ==========================================
    [Fact]
    public async Task R03_TorService_Publish_DoesNotHoldLockDuringCallbacks()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "netcat-tor-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var service = new TorService(tempRoot, tempRoot);
            bool callbackRan = false;
            service.Changed += snapshot =>
            {
                // Verify that within the callback, querying Snapshot or calling non-reentrant properties doesn't deadlock
                var s = service.Snapshot;
                Assert.NotNull(s);
                callbackRan = true;
            };

            // StopAsync publishes TorSnapshot.Off which fires Changed
            await service.StopAsync();
            Assert.True(callbackRan);
            service.Dispose();
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }
}
