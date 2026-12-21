using System.Reflection;
using NetCat.Core;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

// Task 8 (M1: CONC-2a + CONC-3c + CONC-4l) — fire-and-forget Telegram из трей-меню.
// Трей-переключатель идёт через RunAsync (тот же путь, что и кнопки окна): ошибка
// попадает в Status+лог, Busy-гейт соблюдается, исключение не растворяется в unobserved task.
public sealed class ReviewFixesTask8Tests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "NetCat-ReviewTask8-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        if (!Directory.Exists(folder)) return;
        // Log-pump (Task.Run) может дописывать diagnostic.log после vm.Dispose — ретраи, как в ReviewFixesTask4Tests.
        for (var attempt = 0; attempt < 50; attempt++)
            try { Directory.Delete(folder, true); return; }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        Directory.Delete(folder, true);
    }

    private static BufferedLog LogOf(MainViewModel vm) =>
        (BufferedLog)typeof(MainViewModel).GetField("logQueue", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;

    // (a) SetTelegramEnabledAsync бросает (порт 0 → FormatException до первого await) →
    //     задача fire-and-forget завершается штатно, ошибка видна в Status+логе.
    [Fact]
    public async Task TrayTelegramToggleFailureReachesStatusAndLogInsteadOfUnobservedTask()
    {
        using var vm = new MainViewModel(new SettingsStore(folder), new AppSettings { TelegramWsPort = 0 });
        var loggedBefore = LogOf(vm).Received;
        await App.ToggleTelegramFromTrayAsync(vm); // Без catch-а этот await выбросил бы FormatException.
        Assert.Contains("Порт Telegram", vm.Status);
        Assert.True(LogOf(vm).Received > loggedBefore);
    }

    // (b) Busy-гейт: трей-клик во время занятой операции молча пропускается (CONC-3c —
    //     меню живёт по устаревшему снимку Idle, гонка с handoff закрыта гейтом).
    [Fact]
    public async Task TrayTelegramToggleRespectsBusyGate()
    {
        using var vm = new MainViewModel(new SettingsStore(folder), new AppSettings());
        vm.Busy = true;
        await App.ToggleTelegramFromTrayAsync(vm);
        Assert.False(vm.Telegram.Running);
    }

    // (c) Wiring: пункт трей-меню зовёт хелпер, а не голый `_ = vm.SetTelegramEnabledAsync(...)`;
    //     хелпер маршрутизирует через RunAsync.
    [Fact]
    public void TrayTelegramCommandRoutesThroughRunAsyncHelper()
    {
        var source = File.ReadAllText(Path.Combine(RoutingTests.FindRoot(), "src", "NetCat.UI", "App.xaml.cs"));
        var line = source.Split('\n').Single(l => l.Contains("Telegram · WS proxy"));
        Assert.Contains("ToggleTelegramFromTrayAsync", line);
        Assert.DoesNotContain("_ = vm.SetTelegramEnabledAsync", line);
        var helper = source.IndexOf("internal static Task ToggleTelegramFromTrayAsync", StringComparison.Ordinal);
        Assert.True(helper >= 0);
        Assert.Contains("RunAsync", source[helper..(helper + 220)], StringComparison.Ordinal);
    }
}
