using System.Security.Cryptography;
using System.Text.Json;
using NetCat.Core;
using NetCat.Engine;
namespace NetCat.Network;
public sealed class TelegramService : IDisposable
{
    private readonly string bin, runtime;
    private readonly ProcessHost process = new();
    private readonly List<FileStream> launchFiles = [];
    // T8-minor(3)/CONC-2a(б): serializes Start/Stop — a second start must not slip in
    // between the Running check and process launch, and Stop must not race an in-flight
    // Start (delayed start after Stop).
    private readonly SemaphoreSlim gate = new(1, 1);
    // Let upstream choose its connection-pool default. v1.11 uses the pool
    // for the primary DC WebSocket path, so forcing zero disables that path.
    private const string RunnerScript = "import sys, json\nfrom proxy.tg_ws_proxy import main\nwith open(sys.argv[1], encoding='utf-8') as f: c=json.load(f)\nsys.argv=['tg-ws-proxy','--host','127.0.0.1','--port',str(c['port']),'--secret',c['secret']]\nmain()\n";
    public TelegramService(string bin, string runtime)
    {
        this.bin = bin; this.runtime = runtime;
        process.LogObserverErrors("Telegram", line => Log?.Invoke(line));
    }
    public bool Running => process.Running;
    public int OwnedProcessId=>process.Id;
    private sealed record ProxyConnection(int Port, string Link);
    private volatile ProxyConnection? connection;
    public bool Ready => Running && connection != null;
    public int Port { get; private set; }
    public string Link => Running ? connection?.Link ?? "" : "";
    public bool TryGetProxyLink(out string link, out int port)
    {
        // Read a single published generation: Stop/update may clear readiness
        // between the button binding and its already queued click handler.
        var current = connection;
        if (current == null || !Running) { link = ""; port = 0; return false; }
        link = current.Link; port = current.Port; return true;
    }
    public event Action<string>? Log;
    // port-audit phase 3 §5.3: bindability seam (R1 pattern; testability requirement §7.6).
    // Lambda form — method-group conversion of IsBindableTcp to Func<int,bool> is blocked
    // by its optional probe param (CS0123; same finding as RouterService.BindableProbe).
    public Func<int,bool> BindableProbe { get; init; } = port => PortAllocator.IsBindableTcp(port);
    public async Task StartAsync(AppSettings settings, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try { await StartCoreAsync(settings, ct); }
        finally { gate.Release(); }
    }
    private async Task StartCoreAsync(AppSettings settings, CancellationToken ct)
    {
        if (Running) return;
        connection = null;
        Port = settings.TelegramWsPort;
        if (Port is < 1 or > 65535) throw new FormatException("Порт Telegram: от 1 до 65535.");
        if (LocalListener.Owner(Port) != 0) throw new IOException($"Порт Telegram {Port} занят. Выберите другой порт WS proxy.");
        // port-audit phase 3 §5.3: the Owner table is blind to WinNAT/HNS reservations (no
        // owning PID) — the exclusive-bind probe is the only ground truth. NO reallocation
        // (CALL C7 — tg://-link stability): a clear, actionable error instead.
        if (!BindableProbe(Port)) throw new IOException($"Порт Telegram {Port} зарезервирован системой или запрещён (Winsock 10013). Укажите другой порт WS proxy в настройках.");
        using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();
        PrivateFiles.ProtectDirectory(runtime,new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator));
        // NET-6a: secret policy — an explicit settings secret wins and is mirrored to the
        // file; otherwise the file (ACL — ProtectDirectory above) is the source of truth;
        // otherwise generate once. The file survives Stop/Dispose and startup cleanup and
        // is never logged or written to the settings store.
        settings.TelegramWsSecret = ResolveSecret(settings);
        try
        {
        var config = Path.Combine(runtime, "telegram.json");
        PrivateFiles.DeleteSecrets(runtime,"telegram.json","telegram_runner.py");
        await WriteLockedAsync(config, JsonSerializer.Serialize(new { port = Port, secret = settings.TelegramWsSecret }), ct);
        var runner = Path.Combine(runtime, "telegram_runner.py");
        // Upstream CLI only; no tray/UI modules are imported. Secret is not placed in the process command line.
        await WriteLockedAsync(runner, RunnerScript, ct);
            await PortStartup.RetryAsync(async attempt =>
            {
                try
                {
                    process.Start(Path.Combine(bin,"tg-runtime","NetCat.Telegram.exe"), ["-I","-B","-u",runner,config]);
                    await RouterService.WaitPortAsync(Port,process,ct);
                    return true;
                }
                catch (Exception ex) when (attempt < 2 && (ex.Message.Contains("10013") || ex.Message.Contains("WinError 10013")))
                {
                    await process.StopAsync();
                    await Task.Delay(100, ct);
                    throw new PortCollisionException("Tg-runtime socketpair collision: " + ex.Message);
                }
            }, ct, attempts: 3);
            connection = new(Port, $"tg://proxy?server=127.0.0.1&port={Port}&secret=dd{settings.TelegramWsSecret}");
            Log?.Invoke($"Telegram WS proxy запущен в фоне: 127.0.0.1:{Port}");
        }
        catch { await StopCoreAsync(); throw; }
    }
    private string ResolveSecret(AppSettings settings)
    {
        var path = Path.Combine(runtime, "telegram-secret.txt");
        if (System.Text.RegularExpressions.Regex.IsMatch(settings.TelegramWsSecret, "^[a-fA-F0-9]{32}$"))
        {
            File.WriteAllText(path, settings.TelegramWsSecret);
            return settings.TelegramWsSecret;
        }
        if (File.Exists(path))
        {
            var stored = File.ReadAllText(path).Trim();
            if (System.Text.RegularExpressions.Regex.IsMatch(stored, "^[a-fA-F0-9]{32}$")) return stored;
        }
        var generated = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        File.WriteAllText(path, generated);
        return generated;
    }
    public async Task StopAsync()
    {
        await gate.WaitAsync();
        try { await StopCoreAsync(); }
        finally { gate.Release(); }
    }
    private async Task StopCoreAsync()
    {
        connection = null;
        try { await process.StopAsync(); }
        finally { ReleaseLaunchFiles(); PrivateFiles.DeleteSecrets(runtime,"telegram.json","telegram_runner.py"); }
    }
    private async Task WriteLockedAsync(string path,string text,CancellationToken ct)
    {
        var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read);
        launchFiles.Add(file);
        await file.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text),ct);await file.FlushAsync(ct);
    }
    private void ReleaseLaunchFiles(){foreach(var file in launchFiles)file.Dispose();launchFiles.Clear();}
    public void Dispose() { connection = null; process.Dispose(); ReleaseLaunchFiles(); PrivateFiles.DeleteSecrets(runtime,"telegram.json","telegram_runner.py"); }
}
