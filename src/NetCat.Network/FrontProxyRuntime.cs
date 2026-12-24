using System.Diagnostics;
using System.Net;
using NetCat.Core;

namespace NetCat.Network;

public static class FrontProxyRuntime
{
    private static readonly HashSet<string> SharedProcesses = new(StringComparer.OrdinalIgnoreCase)
    { "svchost.exe", "services.exe", "lsass.exe", "wininit.exe", "winlogon.exe", "System", "NetCat.exe", "opera.exe", "chrome.exe", "msedge.exe", "firefox.exe",
      "dotnet.exe", "python.exe", "pythonw.exe", "node.exe", "powershell.exe", "pwsh.exe", "java.exe", "javaw.exe", "rundll32.exe" };

    public static string ResolveLocalProcessPath(FrontProxySettings proxy, IReadOnlyCollection<int> ownedPids)
    {
        if (!proxy.IsLoopback) return "";
        var address = IPAddress.Parse(proxy.ServerHost);
        int pid = LocalListener.Owner(new IPEndPoint(address, proxy.Port));
        if (pid <= 0 || pid == Environment.ProcessId || ownedPids.Contains(pid))
            throw new FrontProxyUnavailableException(new(FrontProxyHealth.RecursionRejected, false, false,
                "Нельзя использовать собственный вход NetCat или неоднозначного владельца локального прокси. Запустите отдельную программу прокси."));
        string path;
        try { using var owner = Process.GetProcessById(pid); path = owner.MainModule?.FileName ?? throw new IOException("Process path unavailable"); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        { throw new FrontProxyUnavailableException(new(FrontProxyHealth.Unavailable, true, false, "Не удалось подтвердить EXE локального прокси. Проверьте его запуск и доступ к процессу.")); }
        if (SharedProcesses.Contains(Path.GetFileName(path)))
            throw new FrontProxyUnavailableException(new(FrontProxyHealth.RecursionRejected, true, false,
                "Для промежуточного прокси требуется отдельная программа; системный процесс или весь браузер не исключается из VPN автоматически."));
        if (proxy.ProcessPath.Length > 0 && !Path.GetFullPath(proxy.ProcessPath).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            throw new FrontProxyUnavailableException(new(FrontProxyHealth.RecursionRejected, true, false,
                "Владелец локального SOCKS/HTTP-порта отличается от выбранной программы прокси. Проверьте путь и порт."));
        return Path.GetFullPath(path);
    }

    public static async Task<FrontProxyCheck> PrepareAsync(Profile profile, AppSettings settings, NetworkSnapshot physical,
        IReadOnlyCollection<int> reservedPorts, IReadOnlyCollection<int> ownedPids, CancellationToken ct,TorService? tor=null,bool prepareFailClosed=false)
    {
        FrontProxySettings.Validate(profile, settings.SocksPort);
        if (!profile.FrontProxy.Enabled) return FrontProxyCheck.Direct;
        if(profile.FrontProxy.IsBuiltInTor)
        {
            if(tor==null)throw new IOException("Служба встроенного Tor недоступна.");
            if(prepareFailClosed)
            {
                try{await tor.StartAsync(settings.Tor,physical,ct).ConfigureAwait(false);}
                catch(Exception error)when(error is IOException or UnauthorizedAccessException or InvalidDataException)
                { /* Owned front remains rejecting; no old direct VPN rollback. */ }
            }
            var ready=prepareFailClosed?tor.Snapshot:await tor.EnsureReadyAsync(settings.Tor,physical,ct).ConfigureAwait(false);
            var front=tor.FrontEndpoint();
            profile.FrontProxy.RuntimePort=front.Port;profile.FrontProxy.RuntimeUsername=front.Username;profile.FrontProxy.RuntimePassword=front.Password;
            profile.FrontProxy.RuntimeServerAddress="127.0.0.1";profile.FrontProxy.RuntimeProcessPath=tor.Executable;
            if(prepareFailClosed)return new(FrontProxyHealth.Unknown,true,false,"Канал Tor настроен fail-closed; передача данных проверяется отдельно.");
            var check=await FrontProxyProbe.CheckAsync(profile,physical,settings.DirectDns,ct,connectVpnEndpoint:true).ConfigureAwait(false);
            if(!check.Success||!tor.Snapshot.IsReady||tor.Snapshot.Generation!=ready.Generation)throw new FrontProxyUnavailableException(check with{State=FrontProxyHealth.Unavailable,Detail="Встроенный Tor не подтвердил канал до VPN-сервера. Прямой обход выключен."});
            return check;
        }
        if (profile.FrontProxy.IsLoopback && reservedPorts.Contains(profile.FrontProxy.Port))
            throw new FrontProxyUnavailableException(new(FrontProxyHealth.RecursionRejected, false, false,
                "Промежуточный прокси указывает на внутренний порт NetCat. Рекурсивное подключение отклонено."));
        var result = await FrontProxyProbe.CheckAsync(profile, physical, settings.DirectDns, ct, connectVpnEndpoint: true).ConfigureAwait(false);
        if (!result.Success) throw new FrontProxyUnavailableException(result);
        if (settings.Tun && profile.FrontProxy.IsLoopback)
            profile.FrontProxy.RuntimeProcessPath = ResolveLocalProcessPath(profile.FrontProxy, ownedPids);
        profile.FrontProxy.RuntimeServerAddress = result.ResolvedAddress;
        return result;
    }
}
