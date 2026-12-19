using System.Net.Http.Headers;
using System.Text.Json;

namespace NetCat.Network;

/// <summary>
/// One active connection as reported by the sing-box <c>experimental.clash_api</c>.
/// </summary>
/// <param name="Host">The destination host/domain, or <c>null</c> when unknown.</param>
/// <param name="Process">The process path/name, or <c>null</c> when unknown.</param>
/// <param name="DownloadBytes">Bytes downloaded so far on this connection.</param>
/// <param name="UploadBytes">Bytes uploaded so far on this connection.</param>
public record PriorityConnection(string? Host, string? Process, long DownloadBytes, long UploadBytes, string? Id = null);

/// <summary>
/// Source of live connections for the priority control loop.
/// </summary>
public interface IConnectionsSource
{
    /// <summary>
    /// Returns the current connections, or <c>null</c> when the source is unavailable
    /// (the caller then holds a constant budget instead of adapting).
    /// Caller-driven cancellation propagates as <see cref="OperationCanceledException"/>;
    /// it is shutdown, not "unavailable".
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct);
}

/// <summary>
/// Reads live connections from the sing-box <c>experimental.clash_api</c> REST endpoint
/// (<c>GET http://127.0.0.1:&lt;port&gt;/connections</c>, authenticated with
/// <c>Authorization: Bearer &lt;secret&gt;</c>; no auth header when no secret is configured).
/// Because <c>experimental.clash_api</c> is experimental, every failure — API not up,
/// non-success status, timeout, malformed JSON — degrades to <c>null</c> and never throws,
/// so the control loop can fall back to a constant budget. The secret is never logged.
/// </summary>
public sealed class ClashApiConnectionsClient : IConnectionsSource
{
    /// <summary>Default upper bound for a single request to the local API.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    private readonly int _port;
    private readonly string? _secret;
    private readonly TimeSpan _timeout;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClashApiConnectionsClient"/> class.
    /// </summary>
    /// <param name="port">The clash_api external_controller port (1–65535); an out-of-range port simply reports "unavailable".</param>
    /// <param name="secret">The clash_api secret, sent as <c>Authorization: Bearer</c>; <c>null</c>/empty/whitespace means no auth.</param>
    /// <param name="timeout">Per-request timeout; non-positive values use <see cref="DefaultTimeout"/>.</param>
    public ClashApiConnectionsClient(int port, string? secret, TimeSpan? timeout = null)
    {
        _port = port;
        _secret = string.IsNullOrWhiteSpace(secret) ? null : secret.Trim();
        _timeout = timeout.HasValue && timeout.Value > TimeSpan.Zero ? timeout.Value : DefaultTimeout;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PriorityConnection>?> GetConnectionsAsync(CancellationToken ct)
    {
        if (_port is < 1 or > 65535) return null; // "priority disabled" config: degrade, do not throw
        try
        {
            // Short-lived handler/client per call, same as ConnectionLatency: no pooled socket outlives the call.
            using var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { Timeout = _timeout, MaxResponseContentBufferSize = 8 * 1024 * 1024 };
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(_timeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_port}/connections");
            if (_secret != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _secret);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, deadline.Token);
            if (!response.IsSuccessStatusCode) return null;
            var body = await response.Content.ReadAsStringAsync(deadline.Token);
            return Parse(body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; } // timed out
        catch (OperationCanceledException) { throw; } // caller shutdown: propagate, same contract as ConnectionLatency
        catch (Exception) { return null; } // clash_api is experimental: any failure means "unavailable"
    }

    /// <summary>
    /// Parses a sing-box clash_api snapshot (<c>{"connections":[...]}</c>). A broken top-level
    /// shape returns <c>null</c> (the snapshot is unreliable); optional per-connection fields
    /// default leniently (missing host/process => <c>null</c>, missing counters => 0).
    /// </summary>
    private static IReadOnlyList<PriorityConnection>? Parse(string body)
    {
        using var document = JsonDocument.Parse(body);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
        if (!document.RootElement.TryGetProperty("connections", out var connections) || connections.ValueKind != JsonValueKind.Array) return null;
        var result = new List<PriorityConnection>(connections.GetArrayLength());
        foreach (var element in connections.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) return null; // unexpected shape => unreliable snapshot
            string? host = null;
            string? process = null;
            if (element.TryGetProperty("metadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object)
            {
                host = OptionalString(metadata, "host");
                // sing-box emits processPath; the plain "process" key covers other Clash-compatible APIs.
                process = OptionalString(metadata, "processPath") ?? OptionalString(metadata, "process");
            }
            result.Add(new PriorityConnection(host, process, OptionalInt64(element, "download"), OptionalInt64(element, "upload"), OptionalString(element, "id")));
        }
        return result;
    }

    private static string? OptionalString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    private static long OptionalInt64(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : 0;
}
