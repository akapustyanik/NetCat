using System.Text.Json;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;

// One corrupt journal must not brick recovery of the other components:
// RecoverAll reports per-key failures instead of aborting on the first throw.
public sealed class ComponentInstallJournalRecoverAllTests
{
    [Fact]
    public void CorruptJournalFailsOnlyItsOwnKeyAndHealthyKeysStillRecover()
    {
        var bin = Path.Combine(Path.GetTempPath(), "ncj-recover-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(bin, ".transactions"));

        // Healthy transaction: geoip target matches Next, Previous=null -> Recover deletes target + journal.
        Directory.CreateDirectory(Path.Combine(bin, "geoip"));
        File.WriteAllText(Path.Combine(bin, "geoip", "a.txt"), "x");
        var geoipNext = ComponentInstallJournal.Capture(Path.Combine(bin, "geoip"));
        var geoipRecord = new ComponentInstallJournal(1, "geoip", null, geoipNext);
        File.WriteAllText(Path.Combine(bin, ".transactions", "geoip.json"), JsonSerializer.Serialize(geoipRecord));

        // Corrupt transaction: unknown schema -> Recover throws InvalidDataException.
        File.WriteAllText(Path.Combine(bin, ".transactions", "zapret.json"),
            JsonSerializer.Serialize(new ComponentInstallJournal(99, "zapret", null, new Dictionary<string, string>())));

        var failures = ComponentInstallJournal.RecoverAll(bin);

        Assert.Single(failures);
        Assert.Contains("zapret", failures[0], StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(bin, ".transactions", "geoip.json")));
        Assert.False(Directory.Exists(Path.Combine(bin, "geoip")));
        Assert.True(File.Exists(Path.Combine(bin, ".transactions", "zapret.json")),
            "txn=" + string.Join(",", Directory.GetFileSystemEntries(Path.Combine(bin, ".transactions"))) + " fail=" + failures[0]);
        Directory.Delete(bin, true);
    }
}