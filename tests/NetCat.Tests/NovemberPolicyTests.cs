using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;

public sealed class NovemberPolicyTests
{
    [Fact]
    public void OpenVpnIgnoresNativeRoutePushButKeepsAuthoritativeSplitParser()
    {
        var prepared = OpenVpnConfiguration.Prepare("client\ndev tun\nremote 192.0.2.1 1194\n");
        Assert.Contains("pull-filter ignore \"route \"", prepared);
        Assert.Contains("route-nopull", prepared);
        Assert.Contains("route-noexec", prepared);
        var push = OpenVpnPushParser.Parse(["route 10.0.117.0 255.255.255.0", "route-gateway 10.0.117.1"], false);
        Assert.Equal("10.0.117.0/24", Assert.Single(push.Routes).Prefix);
        Assert.Throws<InvalidDataException>(() => OpenVpnPushParser.Parse(["route 0.0.0.0 0.0.0.0"], true));
        Assert.Throws<InvalidDataException>(() => OpenVpnPushParser.Parse(["redirect-gateway def1"], false));
    }

    [Fact]
    public void BrokenProxyDoesNotProveARejectedDpiStrategy()
    {
        var failed = new ProbeOutcome("YouTube", "HTTPS", false, 3, "synthetic") { FailureClass = "ProxyTunnelError" };
        var result = ZapretStrategyValidation.Evaluate([failed], [failed], ["YouTube"]);
        Assert.False(result.Accepted);
        Assert.Equal("probe-transport-unavailable", result.Reason);
        Assert.Contains("проверка недоступна", ZapretProbes.Summary([failed], "YouTube"));
        var healthy = new ProbeOutcome("YouTube", "HTTPS", true, 12, "HTTP 200")
            { DnsClass = "resolved-via-proxy", TcpClass = "connected", TlsClass = "verified", HttpStatus = 200 };
        Assert.True(ZapretStrategyValidation.Evaluate([failed], [healthy], ["YouTube"]).Accepted);
        Assert.Equal("available-bypass-unconfirmed", ZapretStrategyValidation.Evaluate([healthy], [healthy], ["YouTube"]).Reason);
    }

    [Theory]
    [InlineData(WinDivertCleanupResult.InUse)]
    [InlineData(WinDivertCleanupResult.ForeignInstallation)]
    [InlineData(WinDivertCleanupResult.Unavailable)]
    public void DriverPreflightNeverMutatesAWorkingForeignOrBusyInstallation(WinDivertCleanupResult result)
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-DriverState-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = Path.Combine(root, "zapret", "bin"); Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "WinDivert64.sys"); File.WriteAllText(file, "old-driver");
            Assert.Throws<IOException>(() => ZapretUpdatePreflight.Prepare(root, release: () => result));
            Assert.Equal("old-driver", File.ReadAllText(file));
            Assert.False(Directory.Exists(Path.Combine(root, ".transactions")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("zapret")]
    [InlineData("zapret.previous")]
    public void LockedDriverIsDetectedBeforeDeletingOrRenamingAnyModule(string lockedFolder)
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-DriverLock-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var folder in new[] { "zapret", "zapret.previous" })
            {
                var bin = Path.Combine(root, folder, "bin"); Directory.CreateDirectory(bin);
                File.WriteAllText(Path.Combine(bin, "WinDivert64.sys"), folder);
            }
            using (var locked = new FileStream(Path.Combine(root, lockedFolder, "bin", "WinDivert64.sys"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Throws<IOException>(() => ZapretUpdatePreflight.Prepare(root, release: () => WinDivertCleanupResult.NotInstalled));
            Assert.Equal("zapret", File.ReadAllText(Path.Combine(root, "zapret", "bin", "WinDivert64.sys")));
            Assert.Equal("zapret.previous", File.ReadAllText(Path.Combine(root, "zapret.previous", "bin", "WinDivert64.sys")));
            ZapretUpdatePreflight.Prepare(root, release: () => WinDivertCleanupResult.CompatibleRegistrationPreserved);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
