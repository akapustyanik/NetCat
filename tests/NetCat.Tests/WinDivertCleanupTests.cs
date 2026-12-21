using NetCat.Engine;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;
public sealed class WinDivertCleanupTests
{
    private sealed class Platform : IWinDivertCleanupPlatform
    {
        public WinDivertRegistration? Registration { get; set; }
        public int[] Clients { get; set; } = [];
        public bool StopResult { get; set; } = true;
        public int Probes, Stops;
        public WinDivertRegistration? ReadRegistration() => Registration;
        public IReadOnlyList<int> ActiveClients(string library) { Probes++; return Clients; }
        public bool StopAndDelete(string expectedDriver) { Stops++; return StopResult; }
    }
    private static string Modules => Path.Combine(Path.GetTempPath(), "NetCat-Cleanup", "modules");
    private static string Driver => Path.Combine(Modules, "zapret", "bin", "WinDivert64.sys");
    [Fact]
    public void MissingServiceDoesNotLoadLibraryOrChangeSystem()
    {
        var platform = new Platform();
        Assert.Equal(WinDivertCleanupResult.NotInstalled, WinDivertDriverCleanup.Cleanup(Modules, platform));
        Assert.Equal(0, platform.Probes); Assert.Equal(0, platform.Stops);
    }
    [Theory]
    [InlineData("C:\\Other\\WinDivert64.sys", 1)]
    [InlineData("WinDivert64.sys", 1)]
    [InlineData("own", 16)]
    public void ForeignOrNonDriverServiceIsNeverStopped(string path, uint type)
    {
        var platform = new Platform { Registration = new(path == "own" ? Driver : path, type) };
        Assert.Equal(WinDivertCleanupResult.ForeignInstallation, WinDivertDriverCleanup.Cleanup(Modules, platform));
        Assert.Equal(0, platform.Probes); Assert.Equal(0, platform.Stops);
    }
    [Fact]
    public void ClientFromAnyApplicationPreventsDriverUnload()
    {
        var platform = new Platform { Registration = new(Driver, 1), Clients = [123] };
        Assert.Equal(WinDivertCleanupResult.InUse, WinDivertDriverCleanup.Cleanup(Modules, platform));
        Assert.Equal(1, platform.Probes); Assert.Equal(0, platform.Stops);
    }
    [Theory]
    [InlineData("")][InlineData("\\??\\")][InlineData("\\\\?\\")]
    public void OnlyUnusedDriverFromThisInstallationIsRemoved(string prefix)
    {
        var platform = new Platform { Registration = new(prefix + Driver, 1) };
        Assert.Equal(WinDivertCleanupResult.Removed, WinDivertDriverCleanup.Cleanup(Modules, platform));
        Assert.Equal(1, platform.Probes); Assert.Equal(1, platform.Stops);
    }
    [Fact]
    public void FailedOrRacedStopDoesNotClaimSuccess()
    {
        var platform = new Platform { Registration = new(Driver, 1), StopResult = false };
        Assert.Equal(WinDivertCleanupResult.Unavailable, WinDivertDriverCleanup.Cleanup(Modules, platform));
    }

    [Theory]
    [InlineData("compatible", WinDivertCleanupResult.CompatibleRegistrationPreserved)]
    [InlineData("changed", WinDivertCleanupResult.ForeignInstallation)]
    [InlineData("candidate-changed", WinDivertCleanupResult.ForeignInstallation)]
    [InlineData("previous", WinDivertCleanupResult.ForeignInstallation)]
    [InlineData("missing", WinDivertCleanupResult.ForeignInstallation)]
    public void UpdatePreservesOnlyTheReviewedDriverOutsideTheSwap(string scenario, WinDivertCleanupResult expected)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var modules = Path.Combine(root.FullName, "modules");
            var candidate = Path.Combine(modules, ".prepared", "zapret");
            var registeredFolder = scenario == "previous" ? Path.Combine(modules, "zapret.previous") : Path.Combine(root.FullName, "old-copy");
            var registered = SeedDriver(registeredFolder, scenario == "changed");
            SeedDriver(candidate, scenario == "candidate-changed");
            if (scenario == "missing") File.Delete(registered);
            var platform = new Platform { Registration = new(@"\??\" + registered, 1), Clients = [123] };

            Assert.Equal(WinDivertCleanupResult.ForeignInstallation, WinDivertDriverCleanup.Cleanup(modules, platform));
            Assert.Equal(expected, WinDivertDriverCleanup.PrepareUpdate(modules, candidate, platform));
            Assert.Equal(0, platform.Probes);
            Assert.Equal(0, platform.Stops);
        }
        finally { root.Delete(true); }
    }

    private static string SeedDriver(string folder, bool change)
    {
        var bin = Directory.CreateDirectory(Path.Combine(folder, "bin"));
        var driver = Path.Combine(bin.FullName, "WinDivert64.sys");
        File.Copy(Path.Combine(RoutingTests.ModuleRoot, "zapret", "bin", "WinDivert64.sys"), driver);
        if (change) File.AppendAllText(driver, "changed");
        return driver;
    }

    [Theory]
    [InlineData("C1E060EE19444A259B2162F8AF0F3FE8C4428A1C6F694DCE20DE194AC8D7D9A2")] // 1.9.7, 1.10.3
    [InlineData("16ABD6A029E65557C6A309BEA7B13BF81FFF4E193567582E1CDDBF6719F323E0")] // 2.0.0
    public void ReviewedLibraryIsKnown(string hash)
    {
        Assert.Equal(64, hash.Length);
        Assert.True(WinDivertDriverCleanup.IsKnownLibraryHash(hash));
    }

    [Fact]
    public void CandidateWithUnknownLibraryIsRejected()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var bin = root.CreateSubdirectory("bin");
            File.WriteAllText(Path.Combine(bin.FullName, "WinDivert.dll"), "unknown");
            Assert.Throws<InvalidDataException>(
                () => ZapretUpdatePreflight.EnsureSupportedLibrary(root.FullName));
        }
        finally { root.Delete(true); }
    }
}
