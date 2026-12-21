using System.Net.Sockets;

namespace NetCat.Network;

// One owned controller, with a bounded re-authentication after transport loss.
// A protocol/authentication rejection never becomes a reconnect loop.
internal sealed class TorControlSession(Func<CancellationToken,Task<TorControlClient>> connect):IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private TorControlClient? current;
    private int reconnects;
    private bool disposed;

    public int Reconnects => Volatile.Read(ref reconnects);
    public event Action<string>? StatusEvent;

    public async Task ConnectAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureConnectedLockedAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task EnsureConnectedLockedAsync(CancellationToken ct)
    {
        if (current != null || disposed) return;
        var next = await connect(ct).ConfigureAwait(false);
        try
        {
            next.StatusEvent += line => StatusEvent?.Invoke(line);
            await next.CommandAsync("SETEVENTS STATUS_CLIENT CIRC STREAM ORCONN", ct).ConfigureAwait(false);
            current = next;
        }
        catch
        {
            next.Dispose();
            throw;
        }
    }

    public async Task<string[]> CommandAsync(string command, CancellationToken ct)
    {
        using var overallDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        overallDeadline.CancelAfter(TimeSpan.FromSeconds(15));
        var overallToken = overallDeadline.Token;

        for (int attempt = 0; attempt < 2; attempt++)
        {
            TorControlClient client;
            using var attemptDeadline = CancellationTokenSource.CreateLinkedTokenSource(overallToken);
            attemptDeadline.CancelAfter(TimeSpan.FromSeconds(8));
            var token = attemptDeadline.Token;

            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (current == null)
                {
                    await EnsureConnectedLockedAsync(token).ConfigureAwait(false);
                }
                client = current!;
            }
            finally
            {
                gate.Release();
            }

            try
            {
                return await client.CommandAsync(command, token).ConfigureAwait(false);
            }
            catch (Exception error) when (!overallToken.IsCancellationRequested && attempt == 0 &&
                (error is EndOfStreamException or SocketException or OperationCanceledException || error is IOException { InnerException: SocketException }))
            {
                using var resetTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try
                {
                    await gate.WaitAsync(resetTimeout.Token).ConfigureAwait(false);
                    try
                    {
                        if (ReferenceEquals(current, client))
                        {
                            current?.Dispose();
                            current = null;
                            Interlocked.Increment(ref reconnects);
                        }
                    }
                    finally
                    {
                        gate.Release();
                    }
                }
                catch (OperationCanceledException) { }
                // No Tor process restart, no circuit reset, fresh SAFECOOKIE.
            }
        }
        throw new TimeoutException("Tor command exceeded retry budget.");
    }

    public void Dispose()
    {
        if (disposed) return;
        bool acquired = false;
        try
        {
            acquired = gate.Wait(TimeSpan.FromSeconds(3));
            if (disposed) return;
            disposed = true;
            current?.Dispose();
            current = null;
        }
        catch (ObjectDisposedException) { }
        finally
        {
            if (acquired)
            {
                try { gate.Release(); } catch (ObjectDisposedException) { }
            }
            gate.Dispose();
        }
    }
}
