using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

// Task 20 (SEC-4f) — мёртвый дубль трея TrayIntegration: класс не инстанцировался
// нигде (grep src+tests), единственный пользователь — статический TrayIntegration.CreateMenu
// в smoke MainWindow. CreateMenu консолидирован в TrayIconService (живой трей — его
// идентичная копия там уже жила), TrayCommand переехал к нему, TrayIntegration.cs удалён.
// Фикс структурный — ассерты по исходному тексту (паттерн ReviewFixesTask8Tests (c))
// + поведенческий пин структуры консолидированного меню (smoke-контракт Items[2]).
public sealed class ReviewFixesTask20Tests
{
    private static string RepoRoot => RoutingTests.FindRoot();

    private static string ReadSource(string relative) => File.ReadAllText(Path.Combine(RepoRoot, relative));

    private static string[] TrayIntegrationOffenders(string directory, params string[] patterns) =>
        patterns.SelectMany(pattern => Directory.GetFiles(Path.Combine(RepoRoot, directory), pattern, SearchOption.AllDirectories))
            .Where(file => !Path.GetFileName(file).Equals("ReviewFixesTask20Tests.cs", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains("TrayIntegration", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(RepoRoot, file))
            .Order(StringComparer.Ordinal)
            .ToArray();

    // (a) Мёртвый дубль удалён: TrayIntegration.cs больше не существует.
    [Fact]
    public void DeadTrayIntegrationFileIsDeleted()
    {
        var path = Path.Combine(RepoRoot, "src", "NetCat.UI", "TrayIntegration.cs");
        Assert.False(File.Exists(path), "TrayIntegration.cs всё ещё существует — мёртвый дубль не удалён.");
    }

    // (b) Ни одного упоминания TrayIntegration в src (.cs/.xaml): класс удалён,
    //     потребитель переведён на TrayIconService.
    [Fact]
    public void NoTrayIntegrationReferencesRemainInSrc()
    {
        Assert.Empty(TrayIntegrationOffenders("src", "*.cs", "*.xaml"));
    }

    // (c) TrayCommand пережил переезд: record теперь в TrayIconService.cs
    //     (публичный контракт живого трея — аргументы ctor и CreateMenu).
    [Fact]
    public void TrayCommandRecordMovedToTrayIconService()
    {
        var source = ReadSource(Path.Combine("src", "NetCat.UI", "TrayIconService.cs"));
        Assert.Contains("public sealed record TrayCommand(string Label, bool Checked, bool Enabled, Action Toggle);", source);
    }

    // (d) Wiring: smoke-меню трея MainWindow строится TrayIconService.CreateMenu,
    //     а не мёртвым дублем.
    [Fact]
    public void MainWindowTrayMenuBuildsFromLiveTrayService()
    {
        var source = ReadSource(Path.Combine("src", "NetCat.UI", "MainWindow.xaml.cs"));
        var line = source.Split('\n').Single(l => l.Contains("var trayMenu=", StringComparison.Ordinal));
        Assert.Contains("TrayIconService.CreateMenu", line);
        Assert.DoesNotContain("TrayIntegration", line);
    }

    // (e) grep-контроль рефлексии (Step 1 брифа): Type.GetType|Activator не касается
    //     TrayIntegration, `new TrayIntegration` нет нигде (характеризация — посылка находки).
    [Fact]
    public void NoReflectionOrInstantiationOfTrayIntegration()
    {
        var lines = new[] { "src", "tests" }
            .SelectMany(directory => Directory.GetFiles(Path.Combine(RepoRoot, directory), "*.cs", SearchOption.AllDirectories))
            .Where(file => !Path.GetFileName(file).Equals("ReviewFixesTask20Tests.cs", StringComparison.Ordinal))
            .SelectMany(file => File.ReadAllLines(file))
            .Where(line => line.Contains("TrayIntegration", StringComparison.Ordinal))
            .Where(line => line.Contains("Type.GetType", StringComparison.Ordinal)
                || line.Contains("Activator", StringComparison.Ordinal)
                || line.Contains("new TrayIntegration", StringComparison.Ordinal))
            .ToArray();
        Assert.Empty(lines);
    }

    // (f) Поведенческий пин консолидированного билдера: структура ровно та, на которую
    //     опирается smoke MainWindow (Items[2] — первая команда, клик диспатчит один раз).
    [Fact]
    public void ConsolidatedTrayMenuBuilderKeepsSmokeContract() => OnSta(() =>
    {
        var dispatched = new List<string>();
        var commands = new[]
        {
            new TrayCommand("VPN", true, true, () => dispatched.Add("VPN")),
            new TrayCommand("OpenVPN", false, false, () => dispatched.Add("OpenVPN")),
            new TrayCommand("Zapret", true, true, () => dispatched.Add("Zapret")),
            new TrayCommand("Telegram", false, true, () => dispatched.Add("Telegram")),
        };
        var menu = TrayIconService.CreateMenu(() => dispatched.Add("show"), () => dispatched.Add("exit"), commands);
        Assert.Equal(8, menu.Items.Count);
        Assert.Equal("Открыть NetCat", Assert.IsType<MenuItem>(menu.Items[0]).Header);
        Assert.IsType<Separator>(menu.Items[1]);
        for (var i = 0; i < commands.Length; i++)
        {
            var item = Assert.IsType<MenuItem>(menu.Items[2 + i]);
            Assert.Equal(commands[i].Label, item.Header);
            Assert.Equal((bool?)commands[i].Checked, item.IsChecked);
            Assert.Equal(commands[i].Enabled, item.IsEnabled);
        }
        Assert.IsType<Separator>(menu.Items[6]);
        Assert.Equal("Полностью выйти", Assert.IsType<MenuItem>(menu.Items[7]).Header);
        ((MenuItem)menu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(new[] { "VPN" }, dispatched.ToArray());
    });

    // STA-хост для WPF-элементов: конструирование ContextMenu требует STA
    // (паттерн Candidate10Tests.StaRunner / TrayInteractionTests.OnUi; исключение
    // ассертов всплывает через dispatcher.Invoke).
    private static void OnSta(Action action)
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }
            catch (Exception ex) { ready.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Task.GetAwaiter().GetResult().Invoke(action);
    }
}