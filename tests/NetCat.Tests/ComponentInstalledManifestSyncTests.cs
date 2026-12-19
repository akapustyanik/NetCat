using System.IO;
using System.Text.Json.Nodes;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;

public sealed class ComponentInstalledManifestSyncTests
{
    [Fact]
    public void RecordOwnershipSyncsInstalledManifestWithReceiptVersion()
    {
        var root = Path.Combine(Path.GetTempPath(), "nc-manifest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var bin = Path.Combine(root, "modules");
            var zapret = Path.Combine(bin, "zapret");
            Directory.CreateDirectory(zapret);
            File.WriteAllText(Path.Combine(zapret, "netcat-source.json"), """{"Version":"2.0.0"}""");
            var manifest = Path.Combine(root, "metadata", "installed.json");
            Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
            File.WriteAllText(manifest, """{"zapret":"1.10.3","netcat":"1.0.6"}""");

            var updater = new ModuleUpdater(bin);
            updater.RecordOwnership("zapret");

            var node = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
            Assert.Equal("2.0.0", node["zapret"]?.ToString());
            Assert.Equal("1.0.6", node["netcat"]?.ToString());
            Assert.True(File.Exists(Path.Combine(root, "metadata", "components", "zapret.json")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}