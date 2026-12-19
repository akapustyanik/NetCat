using System.Reflection;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 11 (ERR-10f): канал ObserverError ProcessHost подключён во всех 6 продакшн-хостах —
// имя процесса + причина доходят до diagnostic.log вместо анонимной 15-секундной остановки
// (REPORT.md:70-71; раньше подписки были только в тестах).
public sealed class ReviewFixesTask11Tests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "NetCat-ReviewTask11-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    private static ProcessHost HostOf(object service, string field) =>
        (ProcessHost?)service.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(service)
        ?? throw new InvalidOperationException($"Поле {field} не найдено у {service.GetType().Name}.");

    // (a) Поведение канала: хост с Line-обработчиком, бросающим исключение → ObserverError →
    // лог содержит имя процесса + тип исключения + причину (главный тест ERR-10f).
    [Fact]
    public async Task ObserverErrorLogsProcessNameAndReason()
    {
        using var host = new ProcessHost();
        var observed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.LogObserverErrors("sing-box", line => observed.TrySetResult(line));
        host.Line += _ => throw new IOException("handler failed");
        host.Start(ProcessHost.PowerShellPath, ["-NoProfile", "-NonInteractive", "-Command", "Write-Output 'probe'"]);
        try
        {
            var line = await observed.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Contains("sing-box", line);
            Assert.Contains("IOException", line);
            Assert.Contains("handler failed", line);
        }
        finally { try { await host.StopAsync(); } catch { } }
    }

    // (b) RouterService: оба хоста (core=sing-box, xray) подписаны — причина доходит до Router.Log.
    [Fact]
    public void RouterServiceHostsLogObserverError()
    {
        Directory.CreateDirectory(folder);
        using var router = new RouterService(folder, folder);
        var lines = new List<string>();
        router.Log += lines.Add;
        HostOf(router, "core")!.ObserverError!.Invoke(new TimeoutException("stop hung"));
        HostOf(router, "xray")!.ObserverError!.Invoke(new TimeoutException("stop hung"));
        Assert.Contains(lines, line => line.Contains("sing-box") && line.Contains("stop hung"));
        Assert.Contains(lines, line => line.Contains("Xray") && line.Contains("stop hung"));
    }

    // (c) Остальные хосты-конструкторы: OpenVpnService, OpenVpnSidecar, TelegramService,
    // ZapretService — ObserverError подписан при создании и доходит до лога хоста.
    [Fact]
    public void ServiceHostsLogObserverError()
    {
        Directory.CreateDirectory(folder);
        using var openVpn = new OpenVpnService(Path.Combine(folder, "openvpn.exe"), folder);
        var openVpnLines = new List<string>();
        openVpn.Log += openVpnLines.Add;
        HostOf(openVpn, "host").ObserverError!.Invoke(new IOException("openvpn probe"));
        Assert.Contains(openVpnLines, line => line.Contains("OpenVPN") && line.Contains("openvpn probe"));

        var sidecarLines = new List<string>();
        using var sidecar = new OpenVpnSidecar(Path.Combine(folder, "sing-box.exe"), Path.Combine(folder, "sidecar"));
        sidecar.Log = line => sidecarLines.Add(line);
        HostOf(sidecar, "process").ObserverError!.Invoke(new IOException("sidecar probe"));
        Assert.Contains(sidecarLines, line => line.Contains("OpenVPN sidecar") && line.Contains("sidecar probe"));

        using var telegram = new TelegramService(folder, Path.Combine(folder, "telegram"));
        var telegramLines = new List<string>();
        telegram.Log += telegramLines.Add;
        HostOf(telegram, "process").ObserverError!.Invoke(new IOException("telegram probe"));
        Assert.Contains(telegramLines, line => line.Contains("Telegram") && line.Contains("telegram probe"));

        using var zapret = new ZapretService(folder, Path.Combine(folder, "zapret"));
        var zapretLines = new List<string>();
        zapret.Log += zapretLines.Add;
        HostOf(zapret, "process").ObserverError!.Invoke(new IOException("winws probe"));
        Assert.Contains(zapretLines, line => line.Contains("winws") && line.Contains("winws probe"));
    }

    // (d) TorService: ProcessHost создаётся по-поколенчески внутри RunAsync (:276) —
    // подписка проверяется на уровне исходника (паттерн ReviewFixesTask10Tests (c);
    // TorService.cs — untracked WIP, живое поколение требует полного tor-бандла).
    [Fact]
    public void TorServiceSubscribesObserverErrorOnOwnedProcess()
    {
        var source = File.ReadAllText(Path.Combine(RoutingTests.FindRoot(), "src", "NetCat.Network", "TorService.cs"));
        var start = source.IndexOf("using var process=new ProcessHost()", StringComparison.Ordinal);
        Assert.True(start >= 0, "Якорь TorService.cs:276 не найден.");
        var end = source.IndexOf("owned=process", start, StringComparison.Ordinal);
        Assert.True(end > start);
        Assert.Contains("LogObserverErrors", source[start..end]);
    }
}
