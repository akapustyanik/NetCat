using System.Diagnostics;
using NetCat.Core;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

// Task 19 — SEC-4a (P2): вторая инстанция и ретрай пайпа.
// Первая инстанция захватывает мьютекс Global\NetCat.NetworkOwner в начале
// OnStartup (App.xaml.cs:54), а пайп SHOW/EXIT начинает слушать только в конце
// OnStartup (networkOwner.Listen) — после восстановления обновлений,
// конструктора MainViewModel и создания трея. Вторая инстанция, гонящая с этим
// окном, получала ОДИН коннект ShowExistingAsync с дедлайном 2 с
// (NetworkOwner.cs) — ложное «другая сессия/пользователь» и выход; при
// hidden-autostart окно первой инстанции не появлялось вовсе. Фикс: ретрай
// пайпа ~10 с перед сообщением (App.ShowExistingWithRetryAsync).
// Паттерны: ReviewFixesTask8Tests (internal-хелпер App + wiring по source-text) +
// Candidate32Dev5StateIpcTests / TrayRecoveryTests (пайп-интеграция).
public sealed class ReviewFixesTask19Tests
{
    // (a) Характеризация гонки находки («как опровергнуть»: мьютекс захвачен →
    // пайп стартует позже 2 с): одиночная попытка с 2-секундным дедлайном
    // теряется SHOW — старый false-negative.
    [Fact]
    public async Task SingleShowAttemptLosesPipeThatOpensLate()
    {
        var id = Guid.NewGuid().ToString("N");
        using var owner = new NetworkOwner("Local\\NetCat.Task19-" + id);
        Assert.True(owner.Acquired);
        var pipe = "NetCat.Task19-" + id;
        var single = NetworkOwner.ShowExistingAsync(pipe); // попытка стартует сразу — сервера ещё нет
        await Task.Delay(2600);
        owner.Listen(() => Task.CompletedTask, pipe);
        Assert.False(await single); // уже истекла внутри своего 2-секундного окна
    }

    // (b) Фикс: ретрай находит пайп, поднявшийся ПОСЛЕ окна первой попытки.
    [Fact]
    public async Task ShowRetryWaitsForPipeThatOpensLate()
    {
        var id = Guid.NewGuid().ToString("N");
        using var owner = new NetworkOwner("Local\\NetCat.Task19-Late." + id);
        Assert.True(owner.Acquired);
        var pipe = "NetCat.Task19-Late." + id;
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retry = App.ShowExistingWithRetryAsync(pipe); // первая попытка — сервера ещё нет
        await Task.Delay(2600);                           // её 2-секундное окно истекло
        owner.Listen(() => { shown.TrySetResult(); return Task.CompletedTask; }, pipe);
        Assert.True(await retry.WaitAsync(TimeSpan.FromSeconds(6)));
        Assert.True(shown.Task.IsCompleted); // ack сервер пишет только после show
    }

    // (c) Второй false-negative находки: пайп готов, но Show длится >2 с
    // (дедлайн клиента 2 с против серверных 5 с). Ретрай восстанавливается.
    // Второй show случается уже ПОСЛЕ завершения первого (переиспользование
    // pendingShow в полёте пинится TimedOutShowDoesNotStartDuplicateInFlightCallback):
    // команда второй попытки приходит, когда pendingShow завершён → вызов repeat.
    [Fact]
    public async Task ShowRetryRecoversWhenFirstShowExceedsClientDeadline()
    {
        var id = Guid.NewGuid().ToString("N");
        using var owner = new NetworkOwner("Local\\NetCat.Task19-Slow." + id);
        Assert.True(owner.Acquired);
        var pipe = "NetCat.Task19-Slow." + id;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        owner.Listen(() => { Interlocked.Increment(ref calls); return release.Task; }, pipe);
        var retry = App.ShowExistingWithRetryAsync(pipe);
        await Task.Delay(2600); // первая попытка истекла на 2 с — show ещё исполняется
        release.TrySetResult(); // show завершился поздно для первого ack
        Assert.True(await retry.WaitAsync(TimeSpan.FromSeconds(6)));
        Assert.Equal(2, Volatile.Read(ref calls)); // повторный show — после завершения первого
    }

    // (d) Владельца в сессии нет: ретрай ограничен бюджетом ~10 с и возвращает
    // false — сообщение «другая сессия/пользователь» по-прежнему появляется,
    // но не преждевременно.
    [Fact]
    public async Task ShowRetryGivesUpAfterBudgetWhenNoOwnerExists()
    {
        Assert.Equal(10, App.ShowRetryBudgetSeconds);
        var started = Stopwatch.StartNew();
        Assert.False(await App.ShowExistingWithRetryAsync("NetCat.Task19.Missing." + Guid.NewGuid().ToString("N")));
        Assert.InRange(started.Elapsed, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(15));
    }

    // (e) Wiring: ветка !networkOwner.Acquired зовёт хелпер ретрая, а не голый
    // ShowExistingAsync(); MessageBox остаётся фолбэком после бюджета.
    [Fact]
    public void SecondInstanceBranchRetriesPipeBeforeMessageBox()
    {
        var source = File.ReadAllText(Path.Combine(RoutingTests.FindRoot(), "src", "NetCat.UI", "App.xaml.cs"));
        var line = source.Split('\n').Single(l => l.Contains("уже управляет сетью в другой Windows-сессии"));
        Assert.Contains("ShowExistingWithRetryAsync", line);
        Assert.DoesNotContain("ShowExistingAsync()", line);
        Assert.Contains("internal static async Task<bool> ShowExistingWithRetryAsync", source);
    }

    // (f) End-to-end находки: вторая инстанция стартует, пока первая ещё
    // грузится — мьютекс занят, а пайп появляется поздно (после окна первой
    // попытки). SHOW должен дойти до владельца: ack пишется только после show.
    // На этом хосте трей-NetCat держит Global\NetCat.NetworkOwner, а его пайп
    // отбивает меж-elevation коннект (ACCESS_DENIED) — гонка не воспроизводима,
    // тест честно скипается (прецедент условного e2e — T17).
    [Fact]
    public async Task SecondInstanceStartupReachesOwnerWhenPipeOpensLate()
    {
        using var owner = new NetworkOwner();
        if (!owner.Acquired) return; // живой NetCat в трее — см. комментарий выше
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // A separate WPF process owns its dispatcher and Application singleton.
        // Invoking async void OnStartup by reflection on a bare STA thread loses
        // the synchronization context and can crash the next test on Shutdown.
        var app = typeof(App).Assembly.Location;
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add(app);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Failed to start NetCat");
        try
        {
            await Task.Delay(2600);
            Assert.False(child.HasExited);
            owner.Listen(() => { shown.TrySetResult(); return Task.CompletedTask; });
            await shown.Task.WaitAsync(TimeSpan.FromSeconds(12));
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, child.ExitCode);
        }
        finally
        {
            if (!child.HasExited) { child.Kill(); await child.WaitForExitAsync(); }
        }
    }
}
