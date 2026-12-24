using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Xml.Linq;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;

// Task 4 «Малое закаливание»: SEC-1c, SEC-1d (+слияние SEC-7c), SEC-4g, SEC-2c, SEC-3c.
public sealed class ReviewFixesTask4Tests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "NetCat-ReviewTask4-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        if (!Directory.Exists(folder)) return;
        // Потомок NetCat.exe (перезапуск в ApplyRecoveryAsync) может держать образ EXE до выхода.
        for (var attempt = 0; attempt < 50; attempt++)
            try { Directory.Delete(folder, true); return; }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        Directory.Delete(folder, true);
    }

    // (a) SEC-1c: Load зажимает TestTimeoutSeconds в те же границы, что write-path (MainViewModel).
    [Theory]
    [InlineData(0, 2)]
    [InlineData(-1, 2)]
    [InlineData(61, 60)]
    [InlineData(8, 8)]
    public async Task LoadClampsTestTimeoutSeconds(int saved, int expected)
    {
        await new SettingsStore(folder).SaveAsync(new AppSettings { TestTimeoutSeconds = saved });
        Assert.Equal(expected, new SettingsStore(folder).Load().TestTimeoutSeconds);
    }

    // (b) SEC-2c: пустой инвентарь одобренных файлов → throw вместо fail-open.
    [Fact]
    public void EmptyApprovedInventoryThrowsInsteadOfAllowingEverything()
    {
        var staging = Path.Combine(folder, "staging");
        Directory.CreateDirectory(Path.Combine(staging, "modules", "x"));
        Directory.CreateDirectory(Path.Combine(staging, "metadata"));
        File.WriteAllText(Path.Combine(staging, "modules", "x", "xray.exe"), "binary");
        File.WriteAllText(Path.Combine(staging, "metadata", "release-manifest.json"),
            """{"Components":[{"Name":"x","Files":[{"Path":"modules/x/xray.exe"}]}]}""");
        var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(staging, null, empty));
        Assert.Throws<InvalidDataException>(() => PackageStagingValidator.BuildTrustedAllowlist(staging, empty));
    }

    [Fact]
    public void ApprovedInventoryGateStillRejectsUnlistedAndExtensionlessFiles()
    {
        var staging = Path.Combine(folder, "staging");
        Directory.CreateDirectory(Path.Combine(staging, "modules", "x"));
        File.WriteAllText(Path.Combine(staging, "modules", "x", "xray.exe"), "binary");
        var approved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "modules/x/xray.exe" };
        PackageStagingValidator.Validate(staging, null, approved);
        File.WriteAllText(Path.Combine(staging, "modules", "x", "rogue.exe"), "binary");
        Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(staging, null, approved));
        File.Delete(Path.Combine(staging, "modules", "x", "rogue.exe"));
        // Файл без расширения: "" удалён из AllowedExtensions — живёт только AllowedExtensionlessFiles.
        File.WriteAllText(Path.Combine(staging, "modules", "x", "data"), "no extension");
        Assert.Throws<InvalidDataException>(() => PackageStagingValidator.Validate(staging, null, approved));
        File.Delete(Path.Combine(staging, "modules", "x", "data"));
        File.WriteAllText(Path.Combine(staging, "modules", "x", "geoip"), "geo");
        approved.Add("modules/x/geoip");
        PackageStagingValidator.Validate(staging, null, approved);
    }

    [Fact]
    public void TrustedAllowlistRejectsManifestFilesOutsideInventory()
    {
        var staging = Path.Combine(folder, "staging");
        Directory.CreateDirectory(Path.Combine(staging, "metadata"));
        File.WriteAllText(Path.Combine(staging, "metadata", "release-manifest.json"),
            """{"Components":[{"Name":"x","Files":[{"Path":"modules/x/xray.exe"},{"Path":"modules/x/rogue.bin"}]}]}""");
        var approved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "modules/x/xray.exe" };
        Assert.Throws<InvalidDataException>(() => PackageStagingValidator.BuildTrustedAllowlist(staging, approved));
        approved.Add("modules/x/rogue.bin");
        var allowlist = PackageStagingValidator.BuildTrustedAllowlist(staging, approved);
        Assert.Contains("modules/x/xray.exe", allowlist);
        Assert.Contains("modules/x/rogue.bin", allowlist);
        Assert.Contains("NetCat.exe", allowlist);
    }

    // (c) SEC-3c: фильтрcatch канала восстановления покрывает «оригинал уже вышел».
    [Fact]
    public void RecoveryChannelSwallowsExitedOriginalLookupExceptions()
    {
        var source = File.ReadAllText(Path.Combine(RoutingTests.FindRoot(), "src", "NetCat.Updater", "RecoveryChannel.cs"));
        var start = source.IndexOf("Process.GetProcessById", StringComparison.Ordinal);
        var end = source.IndexOf("updateLock", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var guard = source[start..end];
        Assert.Contains("ArgumentException", guard);
        Assert.Contains("InvalidOperationException", guard);
        Assert.Contains("Win32Exception", guard);
    }

    [Fact]
    public async Task RecoveryChannelCompletesWhenOriginalAlreadyExited()
    {
        var installed = Path.Combine(folder, "installed");
        var payload = Path.Combine(folder, "payload");
        var stage = Path.Combine(folder, "stage");
        Directory.CreateDirectory(installed); Directory.CreateDirectory(payload); Directory.CreateDirectory(stage);
        // Лизинг издателя требует подписанный PE: testhost.exe (Microsoft) — и старая, и новая копия.
        var signed = Environment.ProcessPath!;
        File.Copy(signed, Path.Combine(installed, "NetCat.exe"));
        File.Copy(signed, Path.Combine(payload, "NetCat.exe"));
        var oldBytes = File.ReadAllBytes(Path.Combine(installed, "NetCat.exe"));
        Assert.Throws<SimulatedUpdateCrash>(() => DurableUpdate.Apply(installed, payload,
            [new PackageComponent("netcat", "9.0.0", [new PackageFile("NetCat.exe", "")])], new() { ["netcat"] = "1.0.0" },
            (_, _) => throw new SimulatedUpdateCrash()));
        var journalPath = Path.Combine(installed, DurableUpdate.JournalPath);
        var used = Process.GetProcesses().Select(p => p.Id).ToHashSet();
        var deadParent = Enumerable.Range(500000, 1_000_000).First(id => !used.Contains(id));
        var job = new UpdateJob(installed, stage, deadParent, 0,
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(journalPath))), [], RecoveryOnly: true);
        var apply = typeof(UpdateChannel).GetMethod("ApplyRecoveryAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        await (Task)apply.Invoke(null, [job])!;
        Assert.Equal(oldBytes, File.ReadAllBytes(Path.Combine(installed, "NetCat.exe")));
        // Лизинг backup ещё держится на момент Recover: очистка отложена (deferred), журнал сохранён.
        Assert.Equal(UpdatePhase.CleanupPending, DurableUpdate.Read(installed)!.Phase);
        DurableUpdate.Recover(installed); // Повтор после освобождения лизинга — как при следующем запуске.
        Assert.Null(DurableUpdate.Read(installed));
    }

    // (d) SEC-4g: фильтр Open синхронизирован с фильтром OpenTelegramProxy.
    [Fact]
    public void OpenHandoffFilterMatchesTelegramProxyFilter()
    {
        var source = File.ReadAllText(Path.Combine(RoutingTests.FindRoot(), "src", "NetCat.UI", "JournalActionFeedback.cs"));
        var open = source.IndexOf("private static ShellHandoffResult Open(", StringComparison.Ordinal);
        Assert.True(open >= 0);
        var catchAt = source.IndexOf("catch (Exception ex) when", open, StringComparison.Ordinal);
        Assert.True(catchAt >= 0);
        var whenAt = source.IndexOf("when", catchAt, StringComparison.Ordinal);
        var filter = source[catchAt..source.IndexOf(')', whenAt)];
        Assert.Contains("Win32Exception", filter);
    }

    // (e) SEC-1d: сборка аргументов и XML фолбэка — чистые функции (реальный schtasks на хосте не запускается).
    [Fact]
    public void SchtasksFallbackBuildsXmlWithNoLimitAndStartWhenAvailable()
    {
        var args = WindowsStartupTasks.BuildSchtasksCreateArgs("NetCat_AutoStart_S-1-5-21", @"C:\staging\task.xml");
        Assert.Equal(new[] { "/Create", "/F", "/TN", "NetCat_AutoStart_S-1-5-21", "/XML", @"C:\staging\task.xml" }, args);
        var xml = WindowsStartupTasks.BuildSchtasksTaskXml("S-1-5-21-0", @"C:\A & B\NetCat.exe", "--autostart", true);
        Assert.Equal("Task", XDocument.Parse(xml).Root!.Name.LocalName);
        Assert.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", xml);
        Assert.Contains("<StartWhenAvailable>true</StartWhenAvailable>", xml);
        Assert.Contains("<LogonTrigger><Enabled>true</Enabled><UserId>S-1-5-21-0</UserId></LogonTrigger>", xml);
        Assert.Contains("<RunLevel>HighestAvailable</RunLevel>", xml);
        Assert.Contains("<Command>C:\\A &amp; B\\NetCat.exe</Command>", xml);
        Assert.Contains("<Arguments>--autostart</Arguments>", xml);
        Assert.Contains("<WorkingDirectory>C:\\A &amp; B</WorkingDirectory>", xml);
        var least = WindowsStartupTasks.BuildSchtasksTaskXml("S-1-5-21-0", @"C:\NetCat.exe", "", false);
        Assert.Contains("<RunLevel>LeastPrivilege</RunLevel>", least);
        Assert.DoesNotContain("<Arguments>", least);
    }
}
