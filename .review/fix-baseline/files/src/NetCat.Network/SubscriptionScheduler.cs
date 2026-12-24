using NetCat.Core;

namespace NetCat.Network;

// Owned by the application ViewModel, including startup hidden in the tray.
public sealed class SubscriptionScheduler(
    Func<IReadOnlyList<Subscription>> read,
    Func<Subscription, CancellationToken, Task> refresh,
    Func<bool> ready,
    Action<Guid, string> failed)
{
    private readonly Dictionary<Guid, DateTimeOffset> attempts = [];
    private readonly Dictionary<Guid, int> failureCounts = [];
    private readonly SemaphoreSlim gate = new(1);
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;

    public int GetFailureCount(Guid id) => failureCounts.GetValueOrDefault(id, 0);

    public static int BackoffMinutes(int failureCount) => failureCount switch
    {
        <= 1 => 15,
        2 => 30,
        3 => 60,
        4 => 120,
        _ => 240
    };

    public async Task TickAsync(CancellationToken ct)
    {
        if (!ready() || !await gate.WaitAsync(0, ct).ConfigureAwait(false)) return;
        try
        {
            var now = Now();
            foreach (var sub in read())
            {
                ct.ThrowIfCancellationRequested();
                if (sub.UpdateHours <= 0 || sub.UpdatedAt is { } last && now - last < TimeSpan.FromHours(Math.Min(sub.UpdateHours, 8760))) continue;
                
                int priorFailures = failureCounts.GetValueOrDefault(sub.Id, 0);
                if (priorFailures > 0)
                {
                    var backoff = TimeSpan.FromMinutes(BackoffMinutes(priorFailures));
                    if (attempts.TryGetValue(sub.Id, out var tried) && now - tried < backoff) continue;
                }
                else if (attempts.TryGetValue(sub.Id, out var tried) && now - tried < TimeSpan.FromMinutes(5))
                {
                    continue;
                }

                attempts[sub.Id] = now;
                try
                {
                    await refresh(sub, ct).ConfigureAwait(false);
                    failureCounts.Remove(sub.Id);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (SubscriptionReadException sre)
                {
                    int failures = priorFailures + 1;
                    failureCounts[sub.Id] = failures;
                    int nextMinutes = BackoffMinutes(failures);
                    failed(sub.Id, $"Не удалось обновить подписку: {sre.SafeMessage}; прежние профили сохранены (повтор через {nextMinutes} мин).");
                }
                catch (Exception)
                {
                    int failures = priorFailures + 1;
                    failureCounts[sub.Id] = failures;
                    int nextMinutes = BackoffMinutes(failures);
                    failed(sub.Id, $"Не удалось обновить подписку; прежние профили сохранены (повтор через {nextMinutes} мин).");
                }
            }
        }
        finally { gate.Release(); }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            do { await TickAsync(ct).ConfigureAwait(false); } while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
