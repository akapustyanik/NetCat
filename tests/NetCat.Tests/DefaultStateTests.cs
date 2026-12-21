using NetCat.Core;
using NetCat.Engine;
using System.Text.Json;
using Xunit;

namespace NetCat.Tests;

public sealed class DefaultStateTests
{
    [Fact]
    public void FreshSettings_HaveAgreedOutBoxDefaults()
    {
        var s = new AppSettings();
        Assert.Equal(ServiceRoute.Zapret, s.Discord);   // было Vpn
        Assert.Equal(ServiceRoute.Zapret, s.YouTube);   // пин: уже Zapret
        Assert.Equal(RoutingMode.Global, s.Mode);       // было Rules
        Assert.False(s.MinimizeToTray);                 // было true
        Assert.False(s.RestoreConnectionsOnStartup);    // было true
        Assert.Equal(false, s.Autostart);               // было null
        Assert.True(s.Tun);                             // пин: уже true
    }

    [Fact]
    public void FreshDesiredState_VpnOffTunOn()
    {
        var d = new DesiredRuntimeState();
        Assert.False(d.MainVpnEnabled); // пин
        Assert.True(d.TunEnabled);      // пин
    }

    [Fact]
    public void Migration_GlobalSetsFallbackToVpn()
    {
        var s = new AppSettings();
        SettingsMigration.Apply(s);
        Assert.Equal(RoutingMode.Global, s.Mode);
        Assert.Equal(RouteTarget.Vpn, s.Fallback); // связка Global→Fallback=Vpn сохраняется
    }

    [Fact]
    public void SavedValues_AreNotOverwrittenByNewDefaults()
    {
        // Сохранённое значение выигрывает; дефолты заполняют только отсутствующие поля.
        // Те же опции, что и путь загрузки settings (JsonSettings.Options).
        var s = JsonSerializer.Deserialize<AppSettings>("""{"Tun":false}""", JsonSettings.Options);
        Assert.NotNull(s);
        Assert.False(s!.Tun);                       // сохранённое значение выигрывает
        Assert.Equal(RoutingMode.Global, s.Mode);   // отсутствующее → новый дефолт
        Assert.False(s.MinimizeToTray);             // отсутствующее → новый дефолт
    }

    [Fact]
    public void GlobalWithoutProfile_RoutesFinalDirect()
    {
        var s = new AppSettings { Mode = RoutingMode.Global };
        // Сигнатура как в Build05Tests.GlobalModeHonorsExplicitServiceRoutes (profile=null → main==null → direct).
        var config = SingBoxConfig.Build(s, new("Ethernet", 1, "192.168.1.2", "192.168.1.1", []), null, null, false);
        Assert.Equal("direct", config["route"]!["final"]!.ToString());
    }
}