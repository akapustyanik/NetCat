using System.Collections.Concurrent;
using NetCat.Core;
using NetCat.Engine;

namespace NetCat.Network;

// Owned by the application ViewModel, including startup hidden in the tray.
public sealed class SubscriptionScheduler(
    Func<IReadOnlyList<Subscription>> read,
    Func<Subscription, CancellationToken, Task> refresh,
    Func<bool> ready,
    Action<Guid, string> failed)
{
    // NET-1i/CONC-4j: TickAsync writes both dictionaries under the gate, while
    // GetFailureCount is read from the UI thread without it — ConcurrentDictionary
    // keeps those ungated reads from ever observing a half-applied update.
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> attempts = [];
    private readonly ConcurrentDictionary<Guid, int> failureCounts = [];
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
            // NET-1i: iterate a snapshot, not the caller's live list — the tick runs off
            // the UI thread and must not depend on the list staying stable mid-iteration.
            foreach (var sub in read().ToArray())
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
                    failureCounts.TryRemove(sub.Id, out _);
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
                catch (SubscriptionSecurityApprovalRequiredException approval)
                {
                    // NET-1a: a user decision (approve the TLS downgrade in subscription
                    // settings), not an infrastructure failure — the exception's own text
                    // reaches the log; the failure count keeps the retry on the backoff pace.
                    int failures = priorFailures + 1;
                    failureCounts[sub.Id] = failures;
                    int nextMinutes = BackoffMinutes(failures);
                    failed(sub.Id, $"{approval.Message} Повтор через {nextMinutes} мин.");
                }
                catch (Exception ex)
                {
                    // ERR-10a: type + redacted reason so a scripts/log reader can tell a
                    // broken YAML apart from a full disk; Redact keeps the subscription URL
                    // (and any secret inside it) out of the message — Candidate32 contract.
                    int failures = priorFailures + 1;
                    failureCounts[sub.Id] = failures;
                    int nextMinutes = BackoffMinutes(failures);
                    failed(sub.Id, $"Не удалось обновить подписку: {ex.GetType().Name}: {ProcessHost.Redact(ex.Message)}; прежние профили сохранены (повтор через {nextMinutes} мин).");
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
