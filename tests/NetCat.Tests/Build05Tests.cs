using System.Net;
using System.Text.Json;
using System.Security.Cryptography;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.Updater;
using Xunit;
namespace NetCat.Tests;
public sealed class Build05Tests
{
    [Theory]
    [InlineData("v1.2.0","1.2",false)]
    [InlineData("0.5.0","0.5.0-test.5",true)]
    [InlineData("0.5.0-test.5","0.5.0",false)]
    [InlineData("0.5.0-test.10","0.5.0-test.5",true)]
    public void VersionsDoNotDowngrade(string remote,string local,bool newer) => Assert.Equal(newer,ModuleUpdater.IsNewer(remote,local));
    [Theory]
    [InlineData("../NetCat.exe")][InlineData("modules/xray/../../NetCat.exe")][InlineData("C:/temp/evil")][InlineData("modules/xray/file:stream")]
    [InlineData("modules/next/NUL.txt")][InlineData("modules/next/COM1 .dat")][InlineData("modules/next/name?.dat")]
    public void PackagePathsCannotEscape(string path) => Assert.Throws<InvalidDataException>(()=>PortableUpdate.SafePath(Path.GetTempPath(),path));

    [Fact]
    public async Task FuturePackageAddsModuleAndPreservesOmittedComponentsAcrossRollbackAndCommit()
    {
        var root = RoutingTests.TestArtifacts("future-update-" + Guid.NewGuid().ToString("N"));
        var payload = Path.Combine(root, "payload");
        var installed = Path.Combine(root, "installed");
        const string futureModulePath = "modules/future-module/future.exe";
        const string omittedModulePath = "modules/xray/xray.exe";
        var oldApp = WriteComponent(installed, "netcat", "1.1.0", "NetCat.exe");
        var omittedModule = WriteComponent(installed, "xray", "26.11.9", omittedModulePath);
        var installedModule = WriteComponent(installed, "sing-box", "1.14.10", "modules/sing-box/sing-box.exe");
        WriteManifest(installed, new(1, "1.1.0", [oldApp, omittedModule, installedModule]));
        var newApp = WriteComponent(payload, "netcat", "1.2.0", "NetCat.exe");
        var newModule = WriteComponent(payload, "future-module", "3.0.0", futureModulePath);
        var newExistingModule = WriteComponent(payload, "sing-box", "1.15.0", "modules/sing-box/sing-box.exe");
        var inner = new PackageManifest(1, "1.2.0", [newApp, newModule, newExistingModule], MinimumUpdaterVersion: "1.1.0");
        var manifestFile = WriteManifest(payload, inner);
        var signed = inner with { ExtraFiles = [new(PortableUpdate.ManifestPath, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(manifestFile))))] };
        await ReleaseTrust.VerifyPayloadAsync(signed, payload, default);
        await Assert.ThrowsAsync<InvalidDataException>(() => ReleaseTrust.VerifyPayloadAsync(signed with { MinimumUpdaterVersion = "1.2.0" }, payload, default));

        var versions = new Dictionary<string, string> { ["netcat"] = "1.1.0", ["xray"] = "26.11.9", ["sing-box"] = "1.14.10" };
        string Installed(string key) => versions.GetValueOrDefault(key, "Не установлен");
        var plan = PortableUpdate.Plan(signed, Installed, new HashSet<string>(), applicationOnly: true);
        Assert.Equal(new[] { "netcat", "future-module" }, plan.Select(component => component.Key));
        Assert.Single(PortableUpdate.Plan(signed, Installed, new HashSet<string> { "future-module" }, applicationOnly: true));

        Assert.Throws<SimulatedUpdateCrash>(() => PortableUpdate.ApplyFiles(installed, payload, plan, versions,
            (mutation, _) => { if (mutation == 4) throw new SimulatedUpdateCrash(); }));
        Assert.True(File.Exists(Path.Combine(installed, futureModulePath)));
        DurableUpdate.Recover(installed);
        Assert.False(File.Exists(Path.Combine(installed, futureModulePath)));
        Assert.Equal("1.1.0", File.ReadAllText(Path.Combine(installed, "NetCat.exe")));

        PortableUpdate.ApplyFiles(installed, payload, plan, versions);
        Assert.Equal("1.2.0", File.ReadAllText(Path.Combine(installed, "NetCat.exe")));
        Assert.Equal("3.0.0", File.ReadAllText(Path.Combine(installed, futureModulePath)));
        var installedManifest = JsonSerializer.Deserialize<PackageManifest>(File.ReadAllText(Path.Combine(installed, PortableUpdate.ManifestPath)), JsonSettings.Options)!;
        Assert.Contains(installedManifest.Components, component => component.Key == "xray" && component.Version == "26.11.9");
        Assert.Contains(installedManifest.Components, component => component.Key == "sing-box" && component.Version == "1.14.10");
        Assert.Equal("26.11.9", versions["xray"]);
    }

    [Fact]
    public async Task ExtensiblePackageRejectsDuplicateModulesAndFilesOutsideTheirOwnership()
    {
        var root = RoutingTests.TestArtifacts("invalid-future-update-" + Guid.NewGuid().ToString("N"));
        var app = WriteComponent(root, "netcat", "1.2.0", "NetCat.exe");
        var module = WriteComponent(root, "future-module", "1.0.0", "modules/future-module/future.exe");
        foreach (var components in new List<PackageComponent>[]
        {
            [app, module, module],
            [app, module with { Key = "CON" }],
            [app, module with { Key = "tg-runtime" }],
            [app, module with { Files = [module.Files[0] with { Path = "modules/future-module/../xray/xray.exe" }] }],
            [app, module with { Files = [module.Files[0] with { Path = "README.md" }] }],
            [module],
        })
        {
            WriteManifest(root, new(1, "1.2.0", components));
            await Assert.ThrowsAsync<InvalidDataException>(() => PortableUpdate.VerifyAsync(root, default));
        }
    }

    [Fact]
    public void ReleaseRequiringNewerUpdaterShowsManualInstallation()
    {
        var release = new ModuleRelease("netcat", "akapustyanik/NetCat", "99.0.0", "NetCat-v99.0.0-win-x64.zip",
            "https://github.com/akapustyanik/NetCat/releases/download/v99.0.0/NetCat-v99.0.0-win-x64.zip", new string('a', 64));
        var check = new ModuleCheck("netcat", ReleaseTrust.CurrentVersion, release with { MinimumUpdaterVersion = "98.0.0" });
        Assert.True(check.Available);
        Assert.False(check.InstallableUpdate);
        Assert.Contains("ручная установка", check.Status);
        Assert.True(new ModuleCheck("netcat", ReleaseTrust.CurrentVersion, release with { MinimumUpdaterVersion = "1.1.0" }).InstallableUpdate);
    }

    private static PackageComponent WriteComponent(string root, string key, string version, string relative)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, version);
        return new(key, version, [new(relative, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))]);
    }

    private static string WriteManifest(string root, PackageManifest manifest)
    {
        var path = Path.Combine(root, PortableUpdate.ManifestPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, JsonSettings.Options));
        return path;
    }
    [Fact]
    public async Task PackageUpdatesOnlyOlderUnpinnedComponentsAndRejectsCorruption()
    {
        var root=RoutingTests.TestArtifacts("package-test-"+Guid.NewGuid().ToString("N"));var payload=Path.Combine(root,"payload");var installed=Path.Combine(root,"installed");Directory.CreateDirectory(payload);Directory.CreateDirectory(installed);
        var components=new List<PackageComponent>();
        foreach(var key in ModuleUpdater.Keys)
        {
            var relative=key=="netcat"?"NetCat.exe":"modules/"+key+"/test.bin";var path=PortableUpdate.SafePath(payload,relative);Directory.CreateDirectory(Path.GetDirectoryName(path)!);await File.WriteAllTextAsync(path,"new-"+key);
            components.Add(new(key,"2.0.0",[new(relative,Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))))]));
            var old=PortableUpdate.SafePath(installed,relative);Directory.CreateDirectory(Path.GetDirectoryName(old)!);await File.WriteAllTextAsync(old,"old-"+key);
        }
        var manifest=new PackageManifest(1,"2.0.0",components);Directory.CreateDirectory(Path.Combine(payload,"metadata"));await File.WriteAllTextAsync(Path.Combine(payload,PortableUpdate.ManifestPath),JsonSerializer.Serialize(manifest,JsonSettings.Options));
        await PortableUpdate.VerifyAsync(payload,CancellationToken.None);
        var versions=ModuleUpdater.Keys.ToDictionary(k=>k,k=>k=="xray"?"3.0.0":"1.0.0");var plan=PortableUpdate.Plan(manifest,k=>versions[k],new HashSet<string>{"zapret"});
        Assert.DoesNotContain(plan,c=>c.Key is "xray" or "zapret");
        PortableUpdate.ApplyFiles(installed,payload,plan,versions);
        Assert.Equal("old-xray",File.ReadAllText(Path.Combine(installed,"modules/xray/test.bin")));Assert.Equal("old-zapret",File.ReadAllText(Path.Combine(installed,"modules/zapret/test.bin")));Assert.Equal("new-netcat",File.ReadAllText(Path.Combine(installed,"NetCat.exe")));
        await File.WriteAllTextAsync(Path.Combine(payload,"NetCat.exe"),"corrupted");await Assert.ThrowsAsync<InvalidDataException>(()=>PortableUpdate.VerifyAsync(payload,CancellationToken.None));
    }
    [Fact]
    public void GlobalModeHonorsExplicitServiceRoutes()
    {
        var profile=ProfileImporter.ParseLink("socks://192.0.2.1:1080#test");
        var config=SingBoxConfig.Build(new AppSettings {Mode=RoutingMode.Global,TelegramSocks=true},new("Ethernet",1,"192.168.1.2","192.168.1.1",[]),profile,null,false);
        var rules=config["route"]!["rules"]!.ToJsonString();Assert.Contains("\"outbound\":\"telegram\"",rules);Assert.Contains("youtube.com",rules);Assert.Equal("vpn",config["route"]!["final"]!.ToString());
    }
    [Fact]
    public void UpdateRestoresAlreadyChangedFilesWhenLaterFileFails()
    {
        var root=RoutingTests.TestArtifacts("rollback-test-"+Guid.NewGuid().ToString("N"));var installed=Path.Combine(root,"installed");var payload=Path.Combine(root,"payload");Directory.CreateDirectory(installed);Directory.CreateDirectory(payload);
        File.WriteAllText(Path.Combine(installed,"NetCat.exe"),"old");File.WriteAllText(Path.Combine(payload,"NetCat.exe"),"new");
        var components=new List<PackageComponent>{new("netcat","2.0",[new("NetCat.exe","")]),new("xray","2.0",[new("modules/xray/missing.exe","")])};
        Assert.ThrowsAny<IOException>(()=>PortableUpdate.ApplyFiles(installed,payload,components,new()));
        Assert.Equal("old",File.ReadAllText(Path.Combine(installed,"NetCat.exe")));
    }
    [Theory][InlineData(true)][InlineData(false)]
    public async Task ZapretCanCancelPendingHttpWithoutWaitingForTestTimeout(bool stop)
    {
        var root=RoutingTests.FindRoot();var handler=new HangingHandler();using var service=new FakeZapret(RoutingTests.ModuleRoot,RoutingTests.TestArtifacts("zapret-cancel-"+Guid.NewGuid().ToString("N")),handler);
        using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(35));var row=new StrategyResult {File="test.bat"};
        var test=service.TestAsync(new AppSettings {TestTimeoutSeconds=60},[row],new Progress<StrategyResult>(),ct.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        if(stop)await service.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));else ct.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>test.WaitAsync(TimeSpan.FromSeconds(5)));Assert.False(service.Running);Assert.Equal("Отменён",row.YouTube);
    }
    private sealed class HangingHandler:HttpMessageHandler
    {
        public TaskCompletionSource Started {get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){Started.TrySetResult();await Task.Delay(Timeout.Infinite,ct);return new(HttpStatusCode.OK);}
    }
    private sealed class FakeZapret(string bin,string runtime,HangingHandler handler):ZapretService(bin,runtime)
    {
        protected override Task StartInternal(AppSettings s,string file,CancellationToken ct)=>Task.CompletedTask;
        protected override HttpClient CreateTestClient(int port,int timeout)=>new(handler){Timeout=TimeSpan.FromSeconds(timeout)};
    }
}
