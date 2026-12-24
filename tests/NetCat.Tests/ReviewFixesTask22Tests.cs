using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

// Task 22 — UPD-3b (P2): читатель metadata/last-update.txt.
// Хелпер обновления пишет итог в metadata/last-update.txt ("Обновлено: …" —
// PortableUpdate.cs:286-291; "Обновление отменено: …" — :317-321), но читателя
// в UI не было: итог умирал вместе с процессом хелпера, а карточка обновлений
// нового процесса стартовала с дефолта «Проверка обновлений ещё не выполнялась»
// (MainViewModel.cs:613). Фикс: App.ReadLastUpdateStatus вызывается при старте
// после зоны восстановления журналов — прочитал, удалил; результат
// доставляется юзеру существующими механизмами (UpdateStatus + WriteLog).
// Паттерн: ReviewFixesTask19Tests (internal-хелпер App + wiring по source-text).
public sealed class ReviewFixesTask22Tests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "NetCat-Task22-" + Guid.NewGuid().ToString("N"));

    private string WriteStatus(string text)
    {
        Directory.CreateDirectory(Path.Combine(root, "metadata"));
        var file = Path.Combine(root, "metadata", "last-update.txt");
        File.WriteAllText(file, text);
        return file;
    }

    // (a) Файл есть → прочитан (текст возвращается) + удалён (показ один раз).
    [Fact]
    public void ExistingStatusFileIsReadAndDeleted()
    {
        var file = WriteStatus("Обновлено: xray 2.0");
        Assert.Equal("Обновлено: xray 2.0", App.ReadLastUpdateStatus(root));
        Assert.False(File.Exists(file));
    }

    // (b) Файла нет → тишина (null), без исключений.
    [Fact]
    public void MissingStatusFileIsSilent()
    {
        Directory.CreateDirectory(Path.Combine(root, "metadata"));
        Assert.Null(App.ReadLastUpdateStatus(root));
    }

    // (c) Пустой/пробельный файл → тишина, но потреблён (удалён),
    // чтобы не читаться заново на каждом старте.
    [Fact]
    public void EmptyStatusFileIsConsumedSilently()
    {
        var file = WriteStatus("   \r\n ");
        Assert.Null(App.ReadLastUpdateStatus(root));
        Assert.False(File.Exists(file));
    }

    // (d) Недочитаемый файл (занят другим дескриптором) не роняет старт:
    // тишина, файл остаётся — будет потреблён следующим запуском.
    [Fact]
    public void LockedStatusFileStaysSilentUntilUnlock()
    {
        var file = WriteStatus("Обновление отменено: IOException: …");
        using (var lease = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Null(App.ReadLastUpdateStatus(root)); // чтение заблокировано → тишина
        Assert.True(File.Exists(file));                   // не удалён — ещё не показан
        Assert.Equal("Обновление отменено: IOException: …", App.ReadLastUpdateStatus(root));
        Assert.False(File.Exists(file));
    }

    // (e) Wiring: старт после зоны журналов зовёт читателя, результат
    // доставляется юзеру (UpdateStatus — карточка «Центр обновлений» +
    // WriteLog — диагностический лог); имя файла совпадает с писателем.
    [Fact]
    public void StartupConsumesLastUpdateAfterJournalRecoveryAndShowsIt()
    {
        var source = File.ReadAllText(Path.Combine(RoutingTests.FindRoot(), "src", "NetCat.UI", "App.xaml.cs"));
        var lines = source.Split('\n');
        var journal = Array.FindIndex(lines, l => l.Contains("RecoverInterruptedInstalls"));
        var read = Array.FindIndex(lines, l => l.Contains("ReadLastUpdateStatus(AppContext.BaseDirectory)"));
        var show = Array.FindIndex(lines, l => l.Contains("vm.UpdateStatus = lastUpdateResult"));
        Assert.True(journal >= 0, "зона RecoverInterruptedInstalls не найдена");
        Assert.True(read > journal, "читатель last-update.txt должен стоять после восстановления журналов");
        Assert.True(show > read, "показ результата — после чтения");
        Assert.Contains("vm.WriteLog(lastUpdateResult)", source);
        Assert.Contains("internal static string? ReadLastUpdateStatus", source);
        // Контракт имя-файла: писатель (PortableUpdate) и читатель (App) сходятся.
        var writer = File.ReadAllText(Path.Combine(RoutingTests.FindRoot(), "src", "NetCat.Updater", "PortableUpdate.cs"));
        Assert.Contains("Path.Combine(meta, \"last-update.txt\")", writer);
        Assert.Contains("\"last-update.txt\"", source);
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
