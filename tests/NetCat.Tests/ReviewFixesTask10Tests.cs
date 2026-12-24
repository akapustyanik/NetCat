using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using NetCat.Engine;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;

// Task 10 «ProcessHost — гонки ридеров + вариант таймаута RecoveryChannel» (CONC-1a + CONC-4a; слияние SEC-2a по DECISIONS:29).
public sealed class ReviewFixesTask10Tests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "NetCat-ReviewTask10-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        if (!Directory.Exists(folder)) return;
        // Потомок NetCat.exe (перезапуск внутри ApplyRecoveryAsync) может держать образ EXE
        // до выхода — bounded retry (паттерн T4).
        for (var attempt = 0; attempt < 50; attempt++)
            try { Directory.Delete(folder, true); return; }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        Directory.Delete(folder, true);
    }

    // (a) CONC-1a: StopAsync ждёт ридеров СВОЕГО поколения; параллельный Start+Stop того же
    // хоста — без ISE и без ложного ObserverError(TimeoutException) от чужих ридеров.
    [Fact]
    public async Task ConcurrentStartStopWaitsForOwnGenerationReaders()
    {
        for (int iteration = 0; iteration < 40; iteration++)
        {
            using var host = new ProcessHost();
            var observed = new List<Exception>();
            host.ObserverError += observed.Add;
            host.Start(ProcessHost.PowerShellPath, ["-NoProfile", "-NonInteractive", "-Command", "exit 0"]);
            for (int i = 0; i < 400 && !host.TryGetExited(out _, out _); i++) await Task.Delay(10);
            Assert.True(host.TryGetExited(out _, out _), $"iteration {iteration}: P1 не завершился");
            var sw = Stopwatch.StartNew();
            var stop = Task.Run(() => host.StopAsync()); // Stop#1 — пул потоков
            Exception? startError = null;
            try { host.Start(ProcessHost.PowerShellPath, ["-NoProfile", "-NonInteractive", "-Command", "Start-Sleep 12"]); }
            catch (Exception ex) { startError = ex; } // Start#2 — guard обязан пропустить (P1 вышел, stopping=false)
            await stop;
            sw.Stop();
            Assert.Null(startError); // «без ISE»
            // Промах гонки (старый код): Stop#1 ждёт ридеров нового поколения → 10 с таймаута + ObserverError.
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(6), $"iteration {iteration}: StopAsync {sw.Elapsed.TotalSeconds:F1} — чужие ридеры");
            Assert.DoesNotContain(observed, e => e is TimeoutException);
            await host.StopAsync(); // dren P2
            Assert.False(host.Running);
        }
    }

    // (b) SEC-2a (слияние, DECISIONS:29/:214): faulted ридеры не бросаются из StopAsync наружу.
    // White-box: у рантайма хоста статический Encoding.UTF8 мягкий (U+FFFD вместо
    // DecoderFallbackException — проверено: GetString([0xFF]) не бросает;OwnedProcess.cs:86
    // использует именно его), поэтому fault естественно не возникает — подменяем readers
    // faulted-задачей и проверяем канал ObserverError вместо «голого» исключения.
    [Fact]
    public async Task StopAsyncReportsFaultedReadersInsteadOfThrowing()
    {
        using var host = new ProcessHost();
        var observed = new List<Exception>();
        host.ObserverError += observed.Add;
        host.Start(ProcessHost.PowerShellPath, ["-NoProfile", "-NonInteractive", "-Command", "exit 0"]);
        for (int i = 0; i < 400 && !host.TryGetExited(out _, out _); i++) await Task.Delay(10);
        Assert.True(host.TryGetExited(out _, out _), "P1 не завершился");
        var readersField = typeof(ProcessHost).GetField("readers", BindingFlags.NonPublic | BindingFlags.Instance);
        readersField!.SetValue(host, Task.FromException(new DecoderFallbackException("probe", default, default)));
        var error = await Record.ExceptionAsync(() => host.StopAsync());
        Assert.Null(error);
        Assert.Contains(observed, e => e is DecoderFallbackException);
    }

    // (c) CONC-4a: таймаут 90 с ловится в канале восстановления (не «голое» исключение).
    [Fact]
    public void RecoveryChannelCatchesParentWaitTimeout()
    {
        var source = File.ReadAllText(Path.Combine(RoutingTests.FindRoot(), "src", "NetCat.Updater", "RecoveryChannel.cs"));
        var start = source.IndexOf("Process.GetProcessById", StringComparison.Ordinal);
        var end = source.IndexOf("updateLock", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        Assert.Contains("TimeoutException", source[start..end]);
        Assert.Contains("FromSeconds(90)", source); // бюджет production-ожидания сохранён
    }

    // (d) CONC-4a: родитель пережил бюджет → kill + ограниченное повторное ожидание (образец ProcessHost:181-193).
    [Fact]
    public async Task WaitUntilParentExitsAsyncKillsParentThatOutlivesBudget()
    {
        using var parent = Process.Start("cmd.exe", "/c ping -n 30 127.0.0.1") ?? throw new InvalidOperationException("Нет cmd.exe.");
        var job = new UpdateJob(folder, folder, parent.Id, parent.StartTime.ToUniversalTime().Ticks, "", [], RecoveryOnly: true);
        await UpdateChannel.WaitUntilParentExitsAsync(job, TimeSpan.Zero);
        Assert.True(parent.WaitForExit(5000), "Родитель не убит по таймауту.");
    }

    // (e) Родитель вышел внутри бюджета — штатный путь, kill не требуется.
    [Fact]
    public async Task WaitUntilParentExitsAsyncReturnsWhenParentExitsWithinBudget()
    {
        using var parent = Process.Start("cmd.exe", "/c ping -n 3 127.0.0.1") ?? throw new InvalidOperationException("Нет cmd.exe.");
        var job = new UpdateJob(folder, folder, parent.Id, parent.StartTime.ToUniversalTime().Ticks, "", [], RecoveryOnly: true);
        await UpdateChannel.WaitUntilParentExitsAsync(job, TimeSpan.FromSeconds(5));
        Assert.True(parent.HasExited);
        Assert.Equal(0, parent.ExitCode);
    }

    // (f) Полный цикл: таймаут родителя → kill → death-обработка (update.lock/Recover/перезапуск).
    [Fact]
    public async Task RecoveryChannelCompletesDeathProcessingAfterParentTimeout()
    {
        var installed = Path.Combine(folder, "installed");
        var payload = Path.Combine(folder, "payload");
        var stage = Path.Combine(folder, "stage");
        Directory.CreateDirectory(installed); Directory.CreateDirectory(payload); Directory.CreateDirectory(stage);
        // Лизинг издателя требует подписанный PE: testhost.exe (Microsoft) — и старая, и новая копия (паттерн T4).
        var signed = Environment.ProcessPath!;
        File.Copy(signed, Path.Combine(installed, "NetCat.exe"));
        File.Copy(signed, Path.Combine(payload, "NetCat.exe"));
        var oldBytes = File.ReadAllBytes(Path.Combine(installed, "NetCat.exe"));
        Assert.Throws<SimulatedUpdateCrash>(() => DurableUpdate.Apply(installed, payload,
            [new PackageComponent("netcat", "9.0.0", [new PackageFile("NetCat.exe", "")])], new() { ["netcat"] = "1.0.0" },
            (_, _) => throw new SimulatedUpdateCrash()));
        var journalPath = Path.Combine(installed, DurableUpdate.JournalPath);
        using var parent = Process.Start("cmd.exe", "/c ping -n 30 127.0.0.1") ?? throw new InvalidOperationException("Нет cmd.exe.");
        var job = new UpdateJob(installed, stage, parent.Id, parent.StartTime.ToUniversalTime().Ticks,
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(journalPath))), [], RecoveryOnly: true);
        await UpdateChannel.WaitUntilParentExitsAsync(job, TimeSpan.Zero); // таймаут → kill
        Assert.True(parent.WaitForExit(5000));
        // Death-обработка: родитель мёртв → lock/Recover/перезапуск, не «голым» исключением.
        var apply = typeof(UpdateChannel).GetMethod("ApplyRecoveryAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        await (Task)apply.Invoke(null, [job])!;
        Assert.Equal(oldBytes, File.ReadAllBytes(Path.Combine(installed, "NetCat.exe")));
        Assert.Equal(UpdatePhase.CleanupPending, DurableUpdate.Read(installed)!.Phase);
    }
}
