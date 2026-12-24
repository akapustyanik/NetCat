using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Text;
using System.Windows;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

// Task 13 — семья планировщика подписок: политика исключений NET-1a + ERR-10a
// (ApprovalRequired — наружу пользователю, остальные — тип+причина в failed),
// ревизия NET-1b (фиксируется в момент проверки/применения, не до 25-сек загрузки)
// и concurrent-словари NET-1i (слияние CONC-4j). Паттерны: ReviewFixesTask4/8/10/11Tests.
public sealed class ReviewFixesTask13Tests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "NetCat-ReviewTask13-" + Guid.NewGuid().ToString("N"));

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

    // Pump-диспетчер STA (паттерн — Candidate32UiAuditTests.Sta): UiProjection захватывает
    // диспетчер создающего потока при конструировании MainViewModel, а PublishSettingsAsync
    // (catch OCE внутри UpdateSettingsAsync) завершается только при его опросе (pump).
    private static class Sta
    {
        private static readonly TaskCompletionSource<System.Windows.Threading.Dispatcher> dispatcher = new();
        static Sta()
        {
            var thread = new Thread(() =>
            {
                try
                {
                    if (Application.Current == null)
                    {
                        // T10 gap fix: restore WPF's preload state before the cold path (see WpfAppStateRepair).
                        WpfAppStateRepair.Repair();
                        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
                        { Source = new Uri("pack://application:,,,/NetCat;component/Theme.xaml", UriKind.Absolute) });
                    }
                    dispatcher.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher);
                    System.Windows.Threading.Dispatcher.Run();
                }
                // T10 gap fix: a half-constructed app would become Application.Current and hang
                // every later test's warm-path Invoke; reset so the next test cold-starts fresh.
                catch (Exception error) { WpfAppStateRepair.Repair(); dispatcher.TrySetException(error); }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public static Task Run(Func<Task> action)
        {
            var current = Application.Current?.Dispatcher;
            var target = current is { HasShutdownStarted: false, HasShutdownFinished: false } ? current : dispatcher.Task.GetAwaiter().GetResult();
            return target.InvokeAsync(action).Task.Unwrap();
        }
    }

    private const string Link = "vless://11111111-1111-1111-1111-111111111111@vpn.example:443?security=tls&type=ws&path=%2Fsocket#Remote";

    private static Subscription StaleSub() => new()
    {
        Name = "Server A",
        Url = "https://subscription.example/private-token",
        UpdateHours = 1
    };

    // (a) NET-1a/ERR-10a/NET-1o: ApprovalRequired из тика — пользовательский путь: в
    // failed(...) попадает собственный текст исключения (запрос подтверждения), а не
    // обобщённое «прежние профили сохранены»; серия считается — backoff темпит повтор.
    [Fact]
    public async Task ApprovalRequiredFromTickReachesUserPath()
    {
        var sub = StaleSub();
        var messages = new List<string>();
        var scheduler = new SubscriptionScheduler(
            () => new[] { sub },
            (_, _) => throw new SubscriptionSecurityApprovalRequiredException(1),
            () => true,
            (_, msg) => messages.Add(msg))
        { Now = () => DateTimeOffset.UtcNow };
        await scheduler.TickAsync(default);
        var message = Assert.Single(messages);
        Assert.Contains("TLS-сертификатов", message);
        Assert.Contains("подтверждение", message);
        Assert.Contains("Повтор через 15 мин", message);
        Assert.DoesNotContain("прежние профили сохранены", message);
        Assert.Equal(1, scheduler.GetFailureCount(sub.Id));
    }

    // (a2) ERR-10a: общее исключение — тип + причина доходят до failed(...)/лога, а не
    // одна универсальная строка («битый YAML» и «диск полон» различимы для scripts-читателя).
    [Fact]
    public async Task GenericFailureCarriesTypeAndReason()
    {
        var sub = StaleSub();
        var messages = new List<string>();
        var scheduler = new SubscriptionScheduler(
            () => new[] { sub },
            (_, _) => throw new InvalidDataException("битый YAML вместо конфига"),
            () => true,
            (_, msg) => messages.Add(msg))
        { Now = () => DateTimeOffset.UtcNow };
        await scheduler.TickAsync(default);
        var message = Assert.Single(messages);
        Assert.Contains("InvalidDataException", message);
        Assert.Contains("битый YAML вместо конфига", message);
        Assert.Contains("прежние профили сохранены", message); // маркер сбоя сохранён
        Assert.Equal(1, scheduler.GetFailureCount(sub.Id));
    }

    // (a3) ERR-10a + URL-контракт (Candidate32UnifiedSubscriptionTests:117): ProcessHost.Redact
    // не пускает URL подписки в сообщение failed(...).
    [Fact]
    public async Task GenericFailureRedactsSubscriptionUrl()
    {
        var sub = StaleSub();
        var messages = new List<string>();
        var scheduler = new SubscriptionScheduler(
            () => new[] { sub },
            (_, _) => throw new IOException(sub.Url),
            () => true,
            (_, msg) => messages.Add(msg))
        { Now = () => DateTimeOffset.UtcNow };
        await scheduler.TickAsync(default);
        var message = Assert.Single(messages);
        Assert.Contains("IOException", message);
        Assert.DoesNotContain("private-token", message);
    }

    // (b) NET-1b: ревизия фиксируется в момент проверки/применения — фоновый bump ревизии
    // (learned-маршруты, failover, правка пользователя) во время 25-секундной загрузки
    // больше не ложный конфликт: скачанный документ применяется. До правки — OCE
    // «Настройки изменены во время операции» при исправной сети.
    [Fact]
    public Task BackgroundRevisionBumpDuringLoadDoesNotRejectRefresh() => Sta.Run(async () =>
    {
        // SafePort() валидирует порт bind'ом и освобождением (TOCTOU), а регистрация
        // префикса HTTP.sys — отдельный kernel-механизм: параллельный тест может занять
        // тот же порт в зазоре (наблюдено один раз как HttpListenerException в Release
        // наборе). Повторяем весь запуск со свежим портом; намерение теста (локальный
        // сервер подписки) не затрагивается.
        var started = StartSubscriptionListener();
        using var listener = started.Listener;
        var port = started.Port;
        var sub = new Subscription { Name = "Local", Url = $"http://127.0.0.1:{port}/list", AllowInsecureTransport = true, UpdateHours = 1 };
        var settings = new AppSettings { Subscriptions = [sub] };
        var store = new SettingsStore(folder);
        await store.SaveAsync(settings);
        using var vm = new MainViewModel(store, settings);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync();
            requested.TrySetResult();
            await release.Task;
            var body = Encoding.UTF8.GetBytes(Link);
            context.Response.ContentLength64 = body.Length;
            await context.Response.OutputStream.WriteAsync(body);
            context.Response.Close();
        });
        var refresh = vm.RefreshSubscriptionAsync(sub.Id, default);
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(30));
        // Bump во время загрузки — уровень репозитория (тот же путь, что у learned-маршрутов/failover).
        await vm.ConfigRepository.UpdateSettingsAsync(next => { next.BaseColor = "#223344"; return next; });
        release.SetResult();
        var summary = await refresh.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Contains("добавлено: 1", summary);
        var saved = new SettingsStore(folder).Load();
        Assert.Equal("#223344", saved.BaseColor);
        Assert.Single(saved.Profiles);
    });

    // Локальный HTTP-сервер для теста подписки: SafePort()+HttpListener.Start() гонятся
    // за порт (TOCTOU + HTTP.sys); при занятости префикса повторяем со свежим портом.
    private static (HttpListener Listener, int Port) StartSubscriptionListener()
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            int port = TestSockets.SafePort();
            var candidate = new HttpListener();
            candidate.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { candidate.Start(); return (candidate, port); }
            catch (HttpListenerException) { candidate.Abort(); }
        }
        throw new InvalidOperationException("Не удалось занять локальный HTTP-порт для теста подписки после 10 попыток.");
    }

    // (b2) NET-1b: проверка при R1, применение при R2 — конфликт «обрабатывается»: OCE с
    // причиной (её пользователь видит: MainWindow — d.Error.Text, планировщик — ERR-10a),
    // отклонённое применение не пишет профили.
    [Fact]
    public Task StaleApprovedRevisionConflictsWithReason() => Sta.Run(async () =>
    {
        var sub = new Subscription { Name = "Server A", Url = "https://subscription.example/list" };
        var document = ProfileImporter.Parse(Link);
        var settings = new AppSettings { Subscriptions = [sub] };
        var store = new SettingsStore(folder);
        await store.SaveAsync(settings);
        using var vm = new MainViewModel(store, settings);
        var approvedRevision = vm.SettingsRevision;
        await vm.ConfigRepository.UpdateSettingsAsync(next => { next.BaseColor = "#223344"; return next; });
        var error = await Record.ExceptionAsync(() => vm.RefreshSubscriptionAsync(sub.Id, default, approvedDocument: document, approvedRevision: approvedRevision));
        var conflict = Assert.IsType<OperationCanceledException>(error);
        Assert.Contains("Настройки изменены во время операции", conflict.Message);
        var saved = new SettingsStore(folder).Load();
        Assert.Equal("#223344", saved.BaseColor);
        Assert.Empty(saved.Profiles);
    });

    // (c) NET-1i/CONC-4j: attempts/failureCounts — ConcurrentDictionary (структурный пин:
    // тик пишет под gate, GetFailureCount читает из UI-потока без gate).
    [Fact]
    public void SchedulerStateDictionariesAreConcurrent()
    {
        var attempts = typeof(SubscriptionScheduler).GetField("attempts", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(attempts);
        Assert.Equal(typeof(ConcurrentDictionary<Guid, DateTimeOffset>), attempts!.FieldType);
        var failureCounts = typeof(SubscriptionScheduler).GetField("failureCounts", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(failureCounts);
        Assert.Equal(typeof(ConcurrentDictionary<Guid, int>), failureCounts!.FieldType);
    }

    // (c2) Стресс: тик пишет словари, UI-поток параллельно читает GetFailureCount —
    // без исключений и без повреждения: счётчик подписки никогда не уменьшается
    // (чтение не видит устаревшее значение), итоговые счётчики согласованы.
    [Fact]
    public async Task ConcurrentTickAndUiReadsDoNotCorruptState()
    {
        var subs = Enumerable.Range(0, 64).Select(_ => StaleSub()).ToList();
        var now = DateTimeOffset.UtcNow;
        var scheduler = new SubscriptionScheduler(() => subs, (_, _) => throw new IOException("диск полон"), () => true, (_, _) => { }) { Now = () => now };
        Exception? readError = null;
        var lastSeen = new int[subs.Count];
        var monotonic = true;
        var ui = Task.Run(() =>
        {
            try
            {
                for (var i = 0; i < 200_000; i++)
                    for (var j = 0; j < subs.Count; j++)
                    {
                        var count = scheduler.GetFailureCount(subs[j].Id);
                        if (count < lastSeen[j]) monotonic = false;
                        lastSeen[j] = count;
                    }
            }
            catch (Exception ex) { readError = ex; }
        });
        for (var tick = 0; tick < 20; tick++) { now += TimeSpan.FromHours(4); await scheduler.TickAsync(default); }
        await ui;
        Assert.Null(readError);
        Assert.True(monotonic, "Чтение не должно видеть устаревшее значение счётчика.");
        foreach (var s in subs) Assert.Equal(20, scheduler.GetFailureCount(s.Id));
    }
}