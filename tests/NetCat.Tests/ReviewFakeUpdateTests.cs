// FAKE-UPDATE CYCL (VM-план п.6, DECISIONS.md:409) — живой end-to-end цикл самообновления
// в worktree: fake release (ReleaseTool release-режим) → Apply → crash → recovery → rename →
// component-journal strand → 90s parent timeout → startup recovery → CONC-3a exit-gate.
// Код приложения не чинится; RED-тесты фиксируют заявленный дефект (pass — после гипотетического фикса).
// T9: в main tree импортирована только пара CONC-3a (RED + GREEN-контраст верификатора).
// T23: импортирован весь файл верификатора (13 тестов). RED-тройка UPD-1b/1c/1d подтверждена
// в main tree и закрыта фиксами T23. Две GREEN-характеризации, чьё поведение изменилось,
// перевёрнуты и переименованы (RenamedFolderWithUnfinishedJournalIsQuarantinedOnRead,
// UserRollbackResolvesTheStrandedComponentJournal); в ApplyCopiesOnlyPlanFiles...
// проверка корневого манифеста обновлена под писателя UPD-1b. EOL — CRLF (конвенция тест-файлов).
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using NetCat.Core;
using NetCat.UI;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;

public sealed class ReviewFakeUpdateTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "NetCat-FakeUpdate-" + Guid.NewGuid().ToString("N"));

    // ExitAsync (MainWindow finally) гасит Application.Current, а CriticalShutdown требует
    // поток-владельца; WPF отказывает в втором экземпляре Application на AppDomain. Слот
    // _appCreatedInThisAppDomain освобождаем рефлексией — до создания своего App и после
    // шатдауна, чтобы Sta следующего UI-класса смог завести свой.
    // T10: делегировано в WpfAppStateRepair.Repair() — сброс одного лишь флага оставлял
    // состояние "конструируемо, но пакета application:/// нет" (DoShutdown делает
    // PreloadedPackages.Clear()), и тема ниже не грузилась (режим падений прогонов #1/#2).
    private static void ResetWpfApplicationSlot() => WpfAppStateRepair.Repair();

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch { }
        if (System.Windows.Application.Current == null) ResetWpfApplicationSlot();
    }

    private static string Put(string root, string relative, string content)
    {
        var file = PortableUpdate.SafePath(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return file;
    }
    private static string Sha(string path) { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); }
    private static string Root => RoutingTests.FindRoot();
    private static string BuildConfiguration => typeof(ReviewFakeUpdateTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
    private string ReleaseToolExe => Path.Combine(Root, "src", "NetCat.ReleaseTool", "bin", BuildConfiguration, "net8.0-windows", "NetCat.ReleaseTool.exe");
    private string UiExe => Path.Combine(Root, "src", "NetCat.UI", "bin", BuildConfiguration, "net8.0-windows", "NetCat.exe");
    // Версия привязана к фактической сборке (Directory.Build.props → InformationalVersion):
    // ReleaseTool.ValidateBuildVersion требует, чтобы версия манифеста совпадала с версиями
    // инструмента подписи и EXE, поэтому жёсткий литерал ломал бы тест при смене версии.
    private static string PackageVersion => ReleaseTrust.CurrentVersion;
    private static readonly ISet<string> NoPins = new HashSet<string>();

    // Один файл на компонент; пути точно из PackageComponentAllowlist (542 записи).
    private static readonly (string Key, string Relative)[] ModuleFiles =
    [
        ("tor", "modules/tor/tor.exe"),
        ("sing-box", "modules/sing-box/sing-box.exe"),
        ("xray", "modules/xray/xray.exe"),
        ("zapret", "modules/zapret/bin/winws.exe"),
        ("tg-ws-proxy", "modules/tg-ws-proxy/proxy/__init__.py"),
        ("openvpn", "modules/openvpn/openvpn.exe"),
        ("wintun", "modules/wintun/wintun.dll"),
        ("geoip", "modules/geoip/geoip.dat"),
        ("geosite", "modules/geosite/geosite.dat"),
    ];

    // Копия «установленной» папки NetCat: старые версии, receipt'ы, installed.json,
    // устаревший корневой release-manifest.json (артефакт ручной развёртки), README и осиротевший файл.
    private string BuildFakeInstalledRoot()
    {
        var root = Path.Combine(folder, "installed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.Copy(UiExe, Path.Combine(root, "NetCat.exe"));
        Put(root, "README.md", "v1 notes");
        var components = new List<PackageComponent>();
        foreach (var (key, relative) in ModuleFiles)
        {
            var path = Put(root, relative, "old " + key);
            components.Add(new PackageComponent(key, "1.0.0", [new PackageFile(relative, Sha(path))]));
        }
        Put(root, "modules/xray/stale.dll", "orphan"); // нет ни в receipt, ни в корневом манифесте
        Put(root, "metadata/components/netcat.json", JsonSerializer.Serialize(
            new PackageComponent("netcat", "1.0.5", [new PackageFile("NetCat.exe", Sha(Path.Combine(root, "NetCat.exe")))]), JsonSettings.Options));
        foreach (var component in components)
            Put(root, "metadata/components/" + component.Key + ".json", JsonSerializer.Serialize(component, JsonSettings.Options));
        var installed = new Dictionary<string, string> { ["netcat"] = "1.0.5" };
        foreach (var component in components) installed[component.Key] = "1.0.0";
        File.WriteAllText(Path.Combine(root, "metadata", "installed.json"), JsonSerializer.Serialize(installed, JsonSettings.Options));
        File.WriteAllText(Path.Combine(root, "metadata", "release-manifest.json"),
            JsonSerializer.Serialize(new PackageManifest(1, "1.0.5", components), JsonSettings.Options));
        return root;
    }

    // Копия «нового пакета»: NetCat.exe + 9 файлов модулей + README + внутренний манифест + installed.json.
    private string BuildFakePackageFolder()
    {
        var pkg = Path.Combine(folder, "package-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pkg);
        File.Copy(UiExe, Path.Combine(pkg, "NetCat.exe"));
        Put(pkg, "README.md", "v2 notes");
        var components = new List<PackageComponent>
        {
            new("netcat", PackageVersion, [new PackageFile("NetCat.exe", Sha(Path.Combine(pkg, "NetCat.exe")))]),
        };
        foreach (var (key, relative) in ModuleFiles)
        {
            var path = Put(pkg, relative, "new " + key);
            components.Add(new PackageComponent(key, "2.0.0", [new PackageFile(relative, Sha(path))]));
        }
        Put(pkg, "metadata/release-manifest.json", JsonSerializer.Serialize(new PackageManifest(1, PackageVersion, components), JsonSettings.Options));
        var installed = new Dictionary<string, string> { ["netcat"] = PackageVersion };
        foreach (var (key, _) in ModuleFiles) installed[key] = "2.0.0";
        Put(pkg, "metadata/installed.json", JsonSerializer.Serialize(installed, JsonSettings.Options));
        return pkg;
    }

    private sealed record SignedRelease(string Folder, string Zip, string ManifestPath, PackageManifest Manifest, byte[] Signature);

    // Шаг 1 живого цикла: zip (file-only entries, как Pack-Portable.ps1) + ReleaseTool release-режим
    // (ValidateBuildVersion + PackageStagingValidator + PortableUpdate.VerifyAsync + Ed25519).
    private async Task<SignedRelease> SignFakeReleaseAsync(string pkg)
    {
        var release = Path.Combine(folder, "release-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(release);
        var zip = Path.Combine(release, $"NetCat-v{PackageVersion}-win-x64.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var file in Directory.GetFiles(pkg, "*", SearchOption.AllDirectories))
                archive.CreateEntryFromFile(file, Path.GetRelativePath(pkg, file).Replace('\\', '/'));
        var psi = new ProcessStartInfo(ReleaseToolExe, $"\"{pkg}\" \"{zip}\"")
        { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.EnvironmentVariables["DOTNET_ROLL_FORWARD"] = "LatestMajor";
        psi.EnvironmentVariables["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("ReleaseTool не запустился.");
        // Читаем stdout и stderr параллельно до WaitForExit, иначе child может заблокироваться на полном буфере.
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        Assert.True(process.ExitCode == 0, $"ReleaseTool exited {process.ExitCode}. stdout: {stdout}stderr: {stderr}");
        var manifestPath = Path.Combine(release, "release-manifest.json");
        var manifest = JsonSerializer.Deserialize<PackageManifest>(File.ReadAllText(manifestPath), JsonSettings.Options)!;
        return new SignedRelease(release, zip, manifestPath, manifest, File.ReadAllBytes(Path.Combine(release, "release-manifest.sig")));
    }

    private static void AssertSignatureVerifies(string manifestPath, byte[] signature)
    {
        var bytes = File.ReadAllBytes(manifestPath);
        var verifier = new Org.BouncyCastle.Crypto.Signers.Ed25519Signer();
        verifier.Init(false, new Org.BouncyCastle.Crypto.Parameters.Ed25519PublicKeyParameters(ReleaseTrust.PublicKey, 0));
        verifier.BlockUpdate(bytes, 0, bytes.Length);
        Assert.True(verifier.VerifySignature(signature), "Ed25519 подпись fake-release не прошла проверку.");
    }

    private static PackageManifest ReadManifest(string path) =>
        JsonSerializer.Deserialize<PackageManifest>(File.ReadAllText(path), JsonSettings.Options)!;

    [Fact]
    public async Task FakeReleaseSignedByReleaseToolVerifiesWithEmbeddedPublicKey()
    {
        var pkg = BuildFakePackageFolder();
        var signed = await SignFakeReleaseAsync(pkg);
        AssertSignatureVerifies(signed.ManifestPath, signed.Signature);
        Assert.Equal(PackageVersion, signed.Manifest.Version);
        Assert.Equal(PackageVersion.Contains('-') ? "beta" : "stable", signed.Manifest.Channel); // зеркало ReleaseTool: Program.cs канал выводится из версии
        Assert.Equal($"NetCat-v{PackageVersion}-win-x64.zip", signed.Manifest.Package!.Name);
        Assert.Equal(new[] { "README.md", "metadata/installed.json", "metadata/release-manifest.json" },
            signed.Manifest.ExtraFiles!.Select(f => f.Path).OrderBy(p => p, StringComparer.Ordinal));
        await ReleaseTrust.VerifyPayloadAsync(signed.Manifest, pkg, CancellationToken.None);
        using var updater = new ModuleUpdater(Path.Combine(BuildFakeInstalledRoot(), "modules"));
        var plan = PortableUpdate.Plan(signed.Manifest, updater.InstalledVersion, NoPins);
        Assert.Equal(ModuleFiles.Length + 1, plan.Count); // все 10 компонентов новее установленных
    }

    [Fact]
    public async Task ApplyCycleTransitionsJournalThroughAllPhasesAndCommits()
    {
        var root = BuildFakeInstalledRoot();
        var pkg = BuildFakePackageFolder();
        var signed = await SignFakeReleaseAsync(pkg);
        using var updater = new ModuleUpdater(Path.Combine(root, "modules"));
        var plan = PortableUpdate.Plan(signed.Manifest, updater.InstalledVersion, NoPins);
        var versions = ModuleFiles.ToDictionary(f => f.Key, _ => "1.0.0");
        versions["netcat"] = "1.0.5";
        var observed = new List<(UpdatePhase Callback, UpdatePhase? Journal)>();
        PortableUpdate.ApplyFiles(root, pkg, plan, versions,
            (n, phase) => observed.Add((phase, DurableUpdate.Read(root)?.Phase)), stage: null);
        Assert.Equal(ModuleFiles.Length + 1, plan.Count);
        Assert.Contains(observed, o => o.Callback == UpdatePhase.Committed && o.Journal == UpdatePhase.Committed);
        Assert.All(observed.Where(o => o.Callback == UpdatePhase.Applying), o => Assert.Equal(UpdatePhase.Applying, o.Journal));
        Assert.Null(DurableUpdate.Read(root)); // журнал удалён после Commit+Cleanup
        var installedNow = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(root, "metadata", "installed.json")), JsonSettings.Options)!;
        Assert.Equal("2.0.0", installedNow["xray"]);
        Assert.Equal("2.0.0", ReadManifest(Path.Combine(root, "metadata", "components", "xray.json")).Version);
        Assert.Equal("new xray", File.ReadAllText(Path.Combine(root, "modules", "xray", "xray.exe")));
    }

    // UPD-1b RED: авто-применение должно обновить корневой release-manifest.json (иначе ветка `previous`
    // UpdateJournal.cs:63-64 в auto-потоке мертва, а файл вечно устаревает). T23: GREEN — писатель в ApplyFiles.
    [Fact]
    public async Task AutoApplyNeverRefreshesTheRootReleaseManifest()
    {
        var root = BuildFakeInstalledRoot();
        var pkg = BuildFakePackageFolder();
        var signed = await SignFakeReleaseAsync(pkg);
        using var updater = new ModuleUpdater(Path.Combine(root, "modules"));
        var plan = PortableUpdate.Plan(signed.Manifest, updater.InstalledVersion, NoPins);
        var versions = ModuleFiles.ToDictionary(f => f.Key, _ => "1.0.0");
        versions["netcat"] = "1.0.5";
        PortableUpdate.ApplyFiles(root, pkg, plan, versions, null, stage: null);
        Assert.Equal(signed.Manifest.Version, ReadManifest(Path.Combine(root, "metadata", "release-manifest.json")).Version);
    }

    // UPD-1b GREEN-характеризация: ExtraFiles не применяются, осиротевшие файлы переживают Apply,
    // при этом план применяется полностью. Корневой манифест — единственное исключение:
    // с T23 (писатель UPD-1b) он обновляется после Apply.
    [Fact]
    public async Task ApplyCopiesOnlyPlanFilesLeavingExtraFilesAndOrphans()
    {
        var root = BuildFakeInstalledRoot();
        var pkg = BuildFakePackageFolder();
        var signed = await SignFakeReleaseAsync(pkg);
        using var updater = new ModuleUpdater(Path.Combine(root, "modules"));
        var plan = PortableUpdate.Plan(signed.Manifest, updater.InstalledVersion, NoPins);
        var versions = ModuleFiles.ToDictionary(f => f.Key, _ => "1.0.0");
        versions["netcat"] = "1.0.5";
        PortableUpdate.ApplyFiles(root, pkg, plan, versions, null, stage: null);
        Assert.Equal(PackageVersion, ReadManifest(Path.Combine(root, "metadata", "release-manifest.json")).Version); // UPD-1b: писатель после Apply
        Assert.Contains("v1 notes", File.ReadAllText(Path.Combine(root, "README.md")));                       // ExtraFiles не скопированы
        Assert.True(File.Exists(Path.Combine(root, "modules", "xray", "stale.dll")));                         // сирота пережил Apply
        Assert.Equal("2.0.0", ReadManifest(Path.Combine(root, "metadata", "components", "xray.json")).Version);
    }

    // Шаг 3 живого цикла: крах посреди Applying → журнал остаётся, Recover восстанавливает.
    [Fact]
    public async Task CrashMidApplyingLeavesJournalAndRecoveryRestores()
    {
        var root = BuildFakeInstalledRoot();
        var pkg = BuildFakePackageFolder();
        var signed = await SignFakeReleaseAsync(pkg);
        using var updater = new ModuleUpdater(Path.Combine(root, "modules"));
        var plan = PortableUpdate.Plan(signed.Manifest, updater.InstalledVersion, NoPins);
        var versions = ModuleFiles.ToDictionary(f => f.Key, _ => "1.0.0");
        versions["netcat"] = "1.0.5";
        var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f), f => Sha(f));
        Assert.Throws<SimulatedUpdateCrash>(() => PortableUpdate.ApplyFiles(root, pkg, plan, versions,
            (n, _) => { if (n == 2) throw new SimulatedUpdateCrash(); }, stage: null));
        var journal = DurableUpdate.Read(root);
        Assert.NotNull(journal);
        Assert.Equal(UpdatePhase.Applying, journal!.Phase);
        Assert.NotEmpty(journal.Operations);
        DurableUpdate.Recover(root);
        DurableUpdate.Recover(root); // идемпотентно
        var after = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f), f => Sha(f));
        Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
        Assert.True(before.All(pair => after.TryGetValue(pair.Key, out var hash) && hash == pair.Value));
        Assert.Null(DurableUpdate.Read(root));
    }

    // UPD-1c GREEN-характеризация (T23-переворот): незавершённый журнал + перенос папки → чужой Root
    // уходит в карантин (update-journal.json.stranded), Read/Recover не бросают, ручное удаление не нужно.
    [Fact]
    public async Task RenamedFolderWithUnfinishedJournalIsQuarantinedOnRead()
    {
        var root = BuildFakeInstalledRoot();
        var pkg = BuildFakePackageFolder();
        var signed = await SignFakeReleaseAsync(pkg);
        using var updater = new ModuleUpdater(Path.Combine(root, "modules"));
        var plan = PortableUpdate.Plan(signed.Manifest, updater.InstalledVersion, NoPins);
        var versions = ModuleFiles.ToDictionary(f => f.Key, _ => "1.0.0");
        versions["netcat"] = "1.0.5";
        Assert.Throws<SimulatedUpdateCrash>(() => PortableUpdate.ApplyFiles(root, pkg, plan, versions,
            (n, _) => { if (n == 2) throw new SimulatedUpdateCrash(); }, stage: null));
        var moved = root + "-moved";
        Directory.Move(root, moved);
        Assert.Null(DurableUpdate.Read(moved));                                                 // карантин вместо броска
        Assert.True(File.Exists(Path.Combine(moved, DurableUpdate.JournalPath + ".stranded"))); // диагностика сохранена
        Assert.Null(DurableUpdate.Read(moved));                                                 // идемпотентно
        DurableUpdate.Recover(moved);                                                           // без броска (App.xaml.cs:76/84)
        Assert.Null(DurableUpdate.Read(moved));
    }

    // UPD-1c RED: после переноса папки запуск не должен умирать — журнал требует autoc-fix.
    [Fact]
    public async Task RenamedFolderWithUnfinishedJournalMustNotKillStartup()
    {
        var root = BuildFakeInstalledRoot();
        var pkg = BuildFakePackageFolder();
        var signed = await SignFakeReleaseAsync(pkg);
        using var updater = new ModuleUpdater(Path.Combine(root, "modules"));
        var plan = PortableUpdate.Plan(signed.Manifest, updater.InstalledVersion, NoPins);
        var versions = ModuleFiles.ToDictionary(f => f.Key, _ => "1.0.0");
        versions["netcat"] = "1.0.5";
        Assert.Throws<SimulatedUpdateCrash>(() => PortableUpdate.ApplyFiles(root, pkg, plan, versions,
            (n, _) => { if (n == 2) throw new SimulatedUpdateCrash(); }, stage: null));
        var moved = root + "-moved";
        Directory.Move(root, moved);
        Assert.Null(Record.Exception(() => DurableUpdate.Read(moved))); // App.xaml.cs:76 → catch :279 → Shutdown(1)
    }

    // UPD-1d RED: pending-журнал компонента + пользовательский Rollback → Recover обязан
    // восстановиться (сейчас: «Backup компонента изменён» вечно, файл журнала не удаляется).
    [Fact]
    public void UserRollbackBeforeRecoveryStrandsTheComponentJournal()
    {
        var root = Path.Combine(folder, "component-" + Guid.NewGuid().ToString("N"));
        var bin = Path.Combine(root, "modules");
        Directory.CreateDirectory(bin);
        Put(root, "modules/geoip/geoip.dat", "old");
        var clean = Path.Combine(root, "clean");
        Put(clean, "geoip.dat", "new");
        ComponentInstallJournal.Begin(bin, "geoip", clean);
        // Крах между Begin и Commit: те же переносы, что установщик (ModuleUpdater.cs:1151-1153).
        Directory.Move(Path.Combine(bin, "geoip"), Path.Combine(bin, "geoip.previous"));
        Directory.Move(clean, Path.Combine(bin, "geoip"));
        using var updater = new ModuleUpdater(bin);
        updater.Rollback("geoip"); // swap target↔backup (ModuleUpdater.cs:1295-1309); журнал не трогает
        var failures = ComponentInstallJournal.RecoverAll(bin);
        Assert.Empty(failures); // после фикса: восстановление успешено, журнал удалён
        Assert.False(File.Exists(Path.Combine(bin, ".transactions", "geoip.json")));
    }

    // UPD-1d GREEN-характеризация (T23-переворот): Rollback до восстановления разрешает
    // транзакцию (target==Previous) — журнал удалён, ключ разблокирован, состояние
    // отката пользователя сохранено (.previous содержит новую версию).
    [Fact]
    public void UserRollbackResolvesTheStrandedComponentJournal()
    {
        var root = Path.Combine(folder, "component-" + Guid.NewGuid().ToString("N"));
        var bin = Path.Combine(root, "modules");
        Directory.CreateDirectory(bin);
        Put(root, "modules/geoip/geoip.dat", "old");
        var clean = Path.Combine(root, "clean");
        Put(clean, "geoip.dat", "new");
        ComponentInstallJournal.Begin(bin, "geoip", clean);
        Directory.Move(Path.Combine(bin, "geoip"), Path.Combine(bin, "geoip.previous"));
        Directory.Move(clean, Path.Combine(bin, "geoip"));
        using var updater = new ModuleUpdater(bin);
        updater.Rollback("geoip");
        var failures = ComponentInstallJournal.RecoverAll(bin); // каждый старт: App.xaml.cs:87-90
        Assert.Empty(failures);
        Assert.False(File.Exists(Path.Combine(bin, ".transactions", "geoip.json")));
        ComponentInstallJournal.EnsureNoPending(bin, "geoip"); // ключ разблокирован (ModuleUpdater.cs:1136)
        Assert.Equal("old", File.ReadAllText(Path.Combine(bin, "geoip", "geoip.dat")));             // Rollback вернул старую версию
        Assert.Equal("new", File.ReadAllText(Path.Combine(bin, "geoip.previous", "geoip.dat")));    // откат-состояние сохранено
    }

    // UPD-1a GREEN-характеризация (~91 с): родитель не завершился за 90 с → TimeoutException вне
    // внутреннего catch → ни Recover, ни перезапуска; единственное свидетельство — last-update.txt.
    [Fact]
    public async Task SlowParentBeyondNinetySecondsCancelsUpdateWithoutRecoveryOrRestart()
    {
        var root = Path.Combine(folder, "slowparent-" + Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(folder, "slowstage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); Directory.CreateDirectory(stage);
        var psi = new ProcessStartInfo("cmd.exe", "/c ping -n 120 127.0.0.1 > nul")
        { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        using var slow = Process.Start(psi)!;
        var job = new UpdateJob(root, stage, slow.Id, slow.StartTime.ToUniversalTime().Ticks, new string('0', 64), []);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PortableUpdate.ApplyAuthenticatedJobAsync(job));
        Assert.Contains("Безопасность автоматического перезапуска не подтверждена", error.Message); // PortableUpdate.cs:384-385
        Assert.IsType<TimeoutException>(error.InnerException);                                       // :204-205, catch :212-226 его не ловят
        var status = File.ReadAllText(Path.Combine(root, "metadata", "last-update.txt"));
        Assert.StartsWith("Обновление отменено: TimeoutException", status);                           // :317-321
        Assert.Null(DurableUpdate.Read(root));    // ApplyFiles не достигнут — журнала нет
        Assert.False(Directory.Exists(Path.Combine(root, "metadata", "rollback")));
        slow.Kill(true);
    }

    // UPD-1e GREEN-характеризация: inline-восстановление запущенного EXE недостижимо,
    // ветка App.xaml.cs:76-80 идёт только через внешнего помощника.
    [Fact]
    public async Task StartupRecoveryOfRunningImageRequiresExternalHelper()
    {
        // (a) ValidateRecoveryJob принимает Applying-журнал с заменой NetCat.exe.
        var root = Path.Combine(folder, "recov-" + Guid.NewGuid().ToString("N"));
        var id = Guid.NewGuid().ToString("N");
        var backup = Path.Combine(root, "metadata", "rollback", id, "NetCat.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.Copy(UiExe, backup);
        Put(root, DurableUpdate.JournalPath, JsonSerializer.Serialize(new UpdateJournal(1, root, id, null,
            UpdatePhase.Applying, new() { ["netcat"] = "1.0.0" }, new() { ["netcat"] = "2.0.0" },
            [new UpdateOperation("NetCat.exe", true, Sha(backup))]), JsonSettings.Options));
        var recoveryJob = new UpdateJob(root, "", Environment.ProcessId, 0, Sha(Path.Combine(root, DurableUpdate.JournalPath)), [], RecoveryOnly: true);
        Assert.Equal(backup, UpdateChannel.ValidateRecoveryJob(recoveryJob));

        // (b) PrepareRecoveryAsync на текущей неподписанной сборке бросает → App.xaml.cs:279 «ошибка запуска».
        var realRoot = Path.GetDirectoryName(Environment.ProcessPath!)!;
        var created = false;
        if (!Directory.Exists(Path.Combine(realRoot, "metadata"))) { Directory.CreateDirectory(Path.Combine(realRoot, "metadata")); created = true; }
        try
        {
            Put(realRoot, DurableUpdate.JournalPath, JsonSerializer.Serialize(new UpdateJournal(1, realRoot, id, null,
                UpdatePhase.Applying, new(), new(), [new UpdateOperation("NetCat.exe", true, Sha(backup))]), JsonSettings.Options));
            var realBackup = Path.Combine(realRoot, "metadata", "rollback", id, "NetCat.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(realBackup)!);
            File.Copy(UiExe, realBackup);
            await Assert.ThrowsAsync<InvalidDataException>(() => UpdateChannel.PrepareRecoveryAsync(realRoot));
        }
        finally
        {
            File.Delete(Path.Combine(realRoot, DurableUpdate.JournalPath));
            Directory.Delete(Path.Combine(realRoot, "metadata", "rollback", id), true);
            if (created) Directory.Delete(Path.Combine(realRoot, "metadata"), true);
        }

        // (c) Recover в процессе, чей EXE == root\NetCat.exe, бросает «внешний помощник» (UpdateJournal.cs:112-114).
        var probeExe = Path.Combine(Root, "tests", "NetCat.RecoveryProbe", "bin", BuildConfiguration, "net8.0-windows", "NetCat.RecoveryProbe.exe");
        var probeRoot = Path.Combine(folder, "probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(probeRoot);
        File.Copy(probeExe, Path.Combine(probeRoot, "NetCat.exe"));
        foreach (var dll in Directory.GetFiles(Path.GetDirectoryName(probeExe)!, "*.dll")) File.Copy(dll, Path.Combine(probeRoot, Path.GetFileName(dll)));
        foreach (var json in Directory.GetFiles(Path.GetDirectoryName(probeExe)!, "*.json")) File.Copy(json, Path.Combine(probeRoot, Path.GetFileName(json)));
        Directory.CreateDirectory(Path.Combine(probeRoot, "metadata", "rollback", id));
        File.Copy(probeRoot + "\\NetCat.exe", Path.Combine(probeRoot, "metadata", "rollback", id, "NetCat.exe"));
        Put(probeRoot, DurableUpdate.JournalPath, JsonSerializer.Serialize(new UpdateJournal(1, probeRoot, id, null,
            UpdatePhase.Applying, new() { ["netcat"] = "1.0.0" }, new() { ["netcat"] = "2.0.0" },
            [new UpdateOperation("NetCat.exe", true, Sha(Path.Combine(probeRoot, "metadata", "rollback", id, "NetCat.exe")))]), JsonSettings.Options));
        var probePsi = new ProcessStartInfo(Path.Combine(probeRoot, "NetCat.exe"), "--self-recovery")
        { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true };
        probePsi.EnvironmentVariables["DOTNET_ROLL_FORWARD"] = "LatestMajor";
        probePsi.EnvironmentVariables["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using var probe = Process.Start(probePsi)!;
        var probeOut = await probe.StandardOutput.ReadToEndAsync();
        await probe.WaitForExitAsync();
        Assert.Equal(0, probe.ExitCode);
        Assert.Contains("\"SelfRecoveryBlocked\":true", probeOut); // NetCat.RecoveryProbe\Program.cs:12-17
        Assert.Contains("\"Displaced\":false", probeOut);          // UPD-1l: displaced-флаг недостижим
    }

    // === CONC-3a: единый exit-gate ===

    private sealed class Sta
    {
        private static readonly TaskCompletionSource<System.Windows.Threading.Dispatcher> dispatcher = new();
        static Sta()
        {
            var thread = new Thread(() =>
            {
                try
                {
                    // Свой Application на своём STA-потоке: переиспользованный чужой App
                    // отбрасывает CriticalShutdown из ExitAsync (VerifyAccess — другой поток-владелец).
                    ResetWpfApplicationSlot();
                    _ = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                    System.Windows.Application.Current!.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                    { Source = new Uri("pack://application:,,,/NetCat;component/Theme.xaml", UriKind.Absolute) });
                    dispatcher.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher);
                    System.Windows.Threading.Dispatcher.Run();
                }
                catch (Exception error) { WpfAppStateRepair.Repair(); dispatcher.TrySetException(error); } // T10: dead app must not remain Current
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        public static Task Run(Func<Task> action)
        {
            var target = dispatcher.Task.GetAwaiter().GetResult();
            return target.InvokeAsync(action).Task.Unwrap();
        }
        public static System.Windows.Threading.Dispatcher Current => dispatcher.Task.GetAwaiter().GetResult();
    }

    private static void SetShutdownCompleted(MainViewModel vm, Action? value) =>
        typeof(MainViewModel).GetField("applicationUpdateShutdownCompleted", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vm, value);

    private sealed record HandoffFixture(string Root, string Stage, UpdateJob Job, ApplicationUpdateHandoff Handoff, MainViewModel Vm)
    {
        public string Token()
        {
            var file = Directory.GetFiles(Path.Combine(Root, "update-resume"), "*.dpapi").Single();
            return Path.GetFileNameWithoutExtension(file);
        }
    }

    private HandoffFixture BuildHandoffFixture()
    {
        var root = Path.Combine(folder, "handoff-" + Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(root, "stage");
        Directory.CreateDirectory(stage);
        var job = new UpdateJob(root, stage, Environment.ProcessId, 0, new string('A', 64), [], Version: "1.0.5");
        var handoff = new ApplicationUpdateHandoff(new ApplicationUpdateResumeStore(root),
            (_, _) => Task.FromResult(job), (_, _) => Task.CompletedTask);
        return new HandoffFixture(root, stage, job, handoff, new MainViewModel(new SettingsStore(root), new AppSettings()));
    }

    // CONC-3a RED: обработчик ApplicationUpdatePrepared dequeued во время дренажа ExitAsync #1 →
    // его exit() реентерентен (MainWindow.xaml.cs:1165 → completed task) → цепочка синхронно
    // обнуляет applicationUpdateShutdownCompleted (MainViewModel.cs:1204) до Interlocked.Exchange
    // в StopForExitAsync (:1844) → proof-файл не пишется → хелпер откатывает и перезапускает старую версию.
    [Fact]
    public async Task ReentrantExitDuringUpdateDrainLosesShutdownProof()
    {
        var fixture = BuildHandoffFixture();
        await Sta.Run(async () =>
        {
            var window = new NetCat.UI.MainWindow(fixture.Vm);
            fixture.Vm.Busy = true; // ExitAsync #1 уже дренажится (MainWindow.xaml.cs:1170 ждёт операцию)
            var exit1 = window.ExitAsync();
            // Обработчик автообновления dequeued во время дренажа — его цепочка:
            await System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
            {
                await fixture.Handoff.RunAsync("job", "1.0.5", false, () => Task.CompletedTask,
                    () =>
                    {
                        // MainViewModel.cs:1202 — exit-lambda (поле private):
                        SetShutdownCompleted(fixture.Vm, fixture.Handoff.RecordSuccessfulShutdown);
                        fixture.Vm.Busy = false;
                        var reentrant = window.ExitAsync(); // App.xaml.cs:142 → MainWindow.xaml.cs:1165
                        Assert.True(reentrant.IsCompleted, "Реентрантный ExitAsync обязан вернуть completed task.");
                        return reentrant;
                    }, CancellationToken.None);
                // MainViewModel.cs:1204 — finally LaunchApplicationUpdateAsync: exit #2 вернулся
                // синхронно, цепочка завершена и обнуляет gate ДО дренажа #1.
                SetShutdownCompleted(fixture.Vm, null);
                fixture.Vm.Busy = false;
            });
            await exit1; // дренаж #1 доходит до Interlocked.Exchange (MainViewModel.cs:1844) — получает null
        });
        // Desired-поведение: proof сохранён, перезапуск авторизован. Сейчас: gate обнулён на :1204 →
        // :1844 получает null → proof не пишется → RequireSuccessfulShutdown бросает (PortableUpdate.cs:140-142).
        PortableUpdate.RequireSuccessfulShutdown(fixture.Job with { ResumeToken = fixture.Token() }, 0);
        Assert.NotEmpty(Directory.GetFiles(fixture.Stage, "shutdown-*.ok")); // RED: desired — proof сохранён
        fixture.Vm.Dispose();
    }

    // CONC-3a GREEN-contrast: если выход приложения — первый (цепочка обновления вызывает ExitAsync),
    // proof пишется и перезапуск авторизован. Тот же реальный StopForExitAsync (:1844).
    [Fact]
    public async Task UpdateExitFirstKeepsShutdownProofAndAuthorizesRestart()
    {
        var fixture = BuildHandoffFixture();
        await fixture.Handoff.RunAsync("job", "1.0.5", false, () => Task.CompletedTask,
            () => { SetShutdownCompleted(fixture.Vm, fixture.Handoff.RecordSuccessfulShutdown); return fixture.Vm.StopForExitAsync(); },
            CancellationToken.None);
        Assert.Single(Directory.GetFiles(fixture.Stage, "shutdown-*.ok"));
        PortableUpdate.RequireSuccessfulShutdown(fixture.Job with { ResumeToken = fixture.Token() }, 0); // без броска
        fixture.Vm.Dispose();
    }
}
