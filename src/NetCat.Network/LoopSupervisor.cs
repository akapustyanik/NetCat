using System.Net.Sockets;
using NetCat.Engine;

namespace NetCat.Network;

// NET-3c (merge of CONC-5c + NET-5d, DECISIONS:385): one loop helper for the
// gateways' fire-and-forget cycles. An accept loop used to die for good on any
// SocketException outside TcpListenerRecovery's retry filter — the port stayed
// bound but deaf ("порт занят, соединения не принимаются"). A serve task's
// Win32Exception (iphlpapi ownership tables) or FormatException (unparseable
// binding address) escaped the narrow serve filter into an unobserved task —
// the client closed without a SOCKS reply and the journal stayed empty. The
// helper owns that decision: a crashed loop is logged with its reason and
// restarted under a bounded backoff; a faulted serve task is observed and
// logged; cancellation ends the supervision quietly. The shape mirrors
// CorporateDnsGuard.Supervise (NET-2a) so the two supervisors never diverge.
internal static class LoopSupervisor
{
    /// <summary>Runs one loop generation at a time; a crash is logged with its
    /// reason and the loop restarts. A body that returns normally means
    /// shutdown — the supervision ends without a log line. The log slot is
    /// passed per crash, so late wiring by the host reaches every restart.</summary>
    internal static async Task SuperviseAsync(string loop, CancellationToken ct, Action<string>? log, Func<Task> body)
    {
        var delay = 100;
        while (!ct.IsCancellationRequested)
        {
            var started = Environment.TickCount64;
            try { await body().ConfigureAwait(false); return; }
            catch (Exception e)
            {
                if (ct.IsCancellationRequested) return;
                // A failing log slot must not fault the supervision itself.
                try { log?.Invoke($"GATEWAY_LOOP_RESTART loop={loop} error={e.GetType().Name} reason={Reason(e)}"); }
                catch (Exception) { }
                // A loop that served for a while restarts promptly; the growing
                // delay applies to consecutive crashes only (cap 1 s).
                delay = Environment.TickCount64 - started < 1000 ? Math.Min(delay * 2, 1000) : 100;
                try { await Task.Delay(delay, ct).ConfigureAwait(false); }
                catch (Exception shutdown) when (shutdown is OperationCanceledException or ObjectDisposedException) { return; }
            }
        }
    }

    /// <summary>Observes a fire-and-forget serve task so its fault reaches the
    /// log instead of dying unobserved (NET-3c/CONC-5c). A faulted task logs
    /// error type + redacted reason; a completed task stays silent.</summary>
    internal static void Observe(Task task, Action<string>? log)
    {
        _ = task.ContinueWith(faulted =>
        {
            var error = faulted.Exception?.InnerException ?? faulted.Exception;
            if (error == null) return;
            // A failing log slot must not fault anything else.
            try { log?.Invoke($"GATEWAY_SERVE_FAILED error={error.GetType().Name} reason={Reason(error)}"); }
            catch (Exception) { }
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    internal static string Reason(Exception e) =>
        e is SocketException se ? se.SocketErrorCode.ToString() : ProcessHost.Redact(e.Message);
}