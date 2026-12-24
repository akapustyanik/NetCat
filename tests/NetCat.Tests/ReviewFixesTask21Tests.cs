using NetCat.Core;
using Xunit;

namespace NetCat.Tests;

// Task 21 — SEC-1j + NET-1k (слияние NET-1k → SEC-1j, DECISIONS.md:140):
// ProfileSettingsMerge гоняет профили через JSON и теряет [JsonIgnore]-поля
// (Result/ResultDetails/TrafficResult/TrafficDetails — Models.cs:64,66,73,75):
// результаты тестов и трафика всех затронутых профилей обнуляются при каждом
// обновлении подписки и failover. До: результат десериализуется с дефолтом
// «Не проверен»/«Проверка ещё не выполнялась.»; merge [X],[],[] (NET-1k) —
// OperationCanceledException отклоняет весь черновик, хотя намерение удаления
// уже удовлетворено. После: live-поля переносятся точечно из живого экземпляра;
// уже удалённый обеими сторонами профиль черновик не отклоняет.
// Паттерны: Candidate19PolicyTests (тесты merge) + ReviewFixesTask4/8/10/11Tests.
public sealed class ReviewFixesTask21Tests
{
    // (a) Главный SEC-1j: live-профиль с заполненными результатами/трафиком +
    // merge (пользователь переименовал профиль) → поля сохранены. Источник —
    // живой экземпляр (третий аргумент): в baseline другое значение Result —
    // при неверном источнике ассерт упадёт.
    [Fact]
    public void MergeKeepsJsonIgnoreResultsOfTouchedProfile()
    {
        var baseline = new Profile { Name = "Base" };
        baseline.Result = "Базовый результат";
        var live = JsonSettings.Clone(baseline);
        live.Result = "Результат проверки";
        live.ResultDetails = "12.12 10:00 · OK";
        live.TrafficResult = "Трафик проверен";
        live.TrafficDetails = "100 МБ передано";
        var edited = JsonSettings.Clone(baseline);
        edited.Name = "Переименован";
        var merged = Assert.Single(ProfileSettingsMerge.Merge([baseline], [edited], [live]));
        Assert.Equal("Переименован", merged.Name);
        Assert.Equal("Результат проверки", merged.Result);
        Assert.Equal("12.12 10:00 · OK", merged.ResultDetails);
        Assert.Equal("Трафик проверен", merged.TrafficResult);
        Assert.Equal("100 МБ передано", merged.TrafficDetails);
    }

    // (b) SEC-1j через клон на входе Merge: нетронутый пользовательский профиль
    // (DeepEquals(baseline, edited) → continue) тоже проходит JSON-клон на :10 —
    // его поля должны выжить. Фикс, переносящий поля только вокруг строки 28
    // (Deserialize), здесь падает.
    [Fact]
    public void MergeKeepsJsonIgnoreResultsOfUntouchedProfile()
    {
        var touched = new Profile { Name = "Правка" };
        var untouched = new Profile { Name = "Нетронутый" };
        var editedTouched = JsonSettings.Clone(touched);
        editedTouched.Name = "Переименован";
        var editedUntouched = JsonSettings.Clone(untouched);
        // Рантайм-поля живут на живом экземпляре (current): baseline/edited в
        // реальном потоке — JSON-клоны, и [JsonIgnore] всё равно их сбрасывает.
        var liveTouched = JsonSettings.Clone(touched);
        liveTouched.Result = "Результат правленого";
        var liveUntouched = JsonSettings.Clone(untouched);
        liveUntouched.Result = "Результат нетронутого";
        liveUntouched.TrafficResult = "Трафик нетронутого";
        liveUntouched.ResultDetails = "Детали нетронутого";
        var merged = ProfileSettingsMerge.Merge([touched, untouched], [editedTouched, editedUntouched], [liveTouched, liveUntouched]);
        Assert.Equal(2, merged.Count);
        var mergedUntouched = Assert.Single(merged, p => p.Id == untouched.Id);
        Assert.Equal("Нетронутый", mergedUntouched.Name);
        Assert.Equal("Результат нетронутого", mergedUntouched.Result);
        Assert.Equal("Трафик нетронутого", mergedUntouched.TrafficResult);
        Assert.Equal("Детали нетронутого", mergedUntouched.ResultDetails);
        var mergedTouched = Assert.Single(merged, p => p.Id == touched.Id);
        Assert.Equal("Переименован", mergedTouched.Name);
        Assert.Equal("Результат правленого", mergedTouched.Result);
    }

    // (c) NET-1k: пользователь удалил профиль (нет в edited), параллельная
    // операция уже удалила его из живого хранилища (нет в current) → намерение
    // уже удовлетворено, черновик (и прочая правка) не отклоняется. До:
    // OperationCanceledException «Профиль уже удалён другой операцией.» —
    // весь черновик терялся до первого успешного ретрая.
    [Fact]
    public void MergeAcceptsProfileAlreadyRemovedByBothSides()
    {
        var deleted = new Profile { Name = "Удалённый" };
        var kept = new Profile { Name = "Оставленный" };
        var editedKept = JsonSettings.Clone(kept);
        editedKept.Name = "Переименованный оставленный";
        var merged = ProfileSettingsMerge.Merge([deleted, kept], [editedKept], [kept]);
        Assert.Single(merged);
        Assert.Equal("Переименованный оставленный", merged[0].Name);
    }

    // (d) Характеризация NET-1k: профиль, который пользователь ПРАВИЛ, уже удалён
    // из хранилища → конфликт сохраняется (OperationCanceledException) — фикс
    // снимает только случай уже удовлетворённого удаления.
    [Fact]
    public void MergeStillRejectsEditedProfileRemovedByAnotherOperation()
    {
        var profile = new Profile { Name = "Профиль" };
        var edited = JsonSettings.Clone(profile);
        edited.Name = "Правка удалённого";
        var error = Assert.Throws<OperationCanceledException>(() => ProfileSettingsMerge.Merge([profile], [edited], []));
        Assert.Contains("Профиль уже удалён другой операцией", error.Message);
    }

    // (e) Характеризация: профиль, добавленный черновиком, в живом хранилище
    // отсутствует → переносить нечего, дефолтные результаты («Не проверен»).
    [Fact]
    public void MergeAddedProfileKeepsDefaultResults()
    {
        var added = new Profile { Name = "Новый" };
        added.Result = "Значение из черновика";
        var merged = Assert.Single(ProfileSettingsMerge.Merge([], [added], []));
        Assert.Equal("Не проверен", merged.Result);
        Assert.Equal("Проверка ещё не выполнялась.", merged.ResultDetails);
        Assert.Equal("Не проверен", merged.TrafficResult);
        Assert.Equal("Проверка передачи данных ещё не выполнялась.", merged.TrafficDetails);
    }
}
