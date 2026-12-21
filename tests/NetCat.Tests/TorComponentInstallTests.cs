using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;
[Collection("Candidate18 native resources")]
public sealed class TorComponentInstallTests
{
    private sealed class ArchiveHandler(string path):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Assert.StartsWith(ModuleUpdater.ComponentReleaseBase("tor","0.4.9.15"),request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(File.OpenRead(path))});
        }
    }
    [Theory]
    [Trait("Category","LocalSignedTorAcceptance")]
    [InlineData("install")] [InlineData("tamper")] [InlineData("rollback")]
    public async Task ActualPublisherApprovedTorPackagePreservesTrustProgressAndRollback(string scenario)
    {
        var input=Path.Combine(RoutingTests.FindRoot(),"artifacts","Tor-Publisher-Approved-20261104");
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Install-"+Guid.NewGuid().ToString("N"));
        var bin=Path.Combine(root,"modules");Directory.CreateDirectory(bin);
        var bytes=File.ReadAllBytes(Path.Combine(input,ComponentTrust.ManifestName));var signature=File.ReadAllBytes(Path.Combine(input,ComponentTrust.SignatureName));
        var manifest=ComponentTrust.Verify(bytes,signature,"tor");
        var release=new ModuleRelease("tor",manifest.Provider,manifest.Version,manifest.Asset,
            ModuleUpdater.ComponentReleaseBase("tor",manifest.Version)+manifest.Asset,manifest.ArchiveSha256)
            {ComponentManifestBase64=Convert.ToBase64String(bytes),ComponentSignatureBase64=Convert.ToBase64String(signature)};
        using var updater=new ModuleUpdater(bin,()=>0,_=>new HttpClient(new ArchiveHandler(Path.Combine(input,manifest.Asset))));
        var progress=new List<UpdateProgress>();updater.Progress+=progress.Add;
        var settings=new AppSettings();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=timeout.Token;
        bool health=false;
        try
        {
            await updater.InstallAsync(release,settings,ct,prepareOnly:true);
            Assert.True(updater.HasPrepared(release));Assert.Equal(UpdateProgressPhase.Prepared,progress[^1].Phase);
            Assert.DoesNotContain(progress,p=>p.Percent==100);
            var target=Path.Combine(bin,"tor");
            if(scenario=="tamper")
            {
                var prepared=Directory.GetFiles(Path.Combine(bin,".prepared"),"tor.exe",SearchOption.AllDirectories).Single();
                await File.AppendAllTextAsync(prepared,"changed",ct);
                await Assert.ThrowsAsync<InvalidDataException>(()=>updater.InstallPreparedAsync(release,settings,ct,_=>{health=true;return Task.CompletedTask;}));
                Assert.False(health);Assert.False(Directory.Exists(target));Assert.Equal(UpdateProgressPhase.Failed,progress[^1].Phase);
                Assert.DoesNotContain(progress,p=>p.Percent==100);return;
            }
            if(scenario=="rollback")
            {
                Directory.CreateDirectory(target);
                // Model an already damaged older installation. It is preserved
                // byte-for-byte on a failed health check, never executed.
                await File.WriteAllTextAsync(Path.Combine(target,"netcat-source.json"),"{\"Version\":\"0.4.9.14\"}",ct);
                await File.WriteAllTextAsync(Path.Combine(target,"previous-state.txt"),"previous bytes",ct);
                await Assert.ThrowsAsync<IOException>(()=>updater.InstallPreparedAsync(release,settings,ct,_=>throw new IOException("synthetic health rejection")));
                Assert.Equal("previous bytes",await File.ReadAllTextAsync(Path.Combine(target,"previous-state.txt"),ct));
                Assert.False(File.Exists(Path.Combine(target,"tor.exe")));Assert.Equal(UpdateProgressPhase.Failed,progress[^1].Phase);return;
            }
            await updater.InstallPreparedAsync(release,settings,ct,async token=>
            {
                using(var lease=TorBundleTrust.Acquire(target)){}
                var version=await ProcessHost.RunAsync(Path.Combine(target,"tor.exe"),["--version"],token);
                Assert.Equal(0,version.Code);health=true;
            });
            Assert.True(health);Assert.Equal("0.4.9.15",updater.InstalledVersion("tor"));
            Assert.Equal(UpdateProgressPhase.Completed,progress[^1].Phase);Assert.Equal(100,progress[^1].Percent);
            Assert.All(progress.Where(p=>p.Phase!=UpdateProgressPhase.Downloading),p=>Assert.Equal(0,p.BytesPerSecond));
            using var verified=TorBundleTrust.Acquire(target);
        }
        finally
        {
            if(Directory.Exists(root))
            {
                try
                {
                    foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                    {
                        try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                    }
                    Directory.Delete(root, true);
                }
                catch { }
            }
        }
    }
}
