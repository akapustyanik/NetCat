using System;
using System.IO;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class ZapretFingerprintLuaTests
{
    [Fact]
    public void FingerprintChangesWhenLuaCompensateContentChanges()
    {
        var root = Path.Combine(Path.GetTempPath(), "NetCat-ZapretFpLua-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var zapretDir = Path.Combine(root, "zapret");
            var luaDir = Path.Combine(zapretDir, "lua");
            Directory.CreateDirectory(luaDir);
            var bat = Path.Combine(zapretDir, "general.bat");
            File.WriteAllText(bat, "\"%BIN%winws2.exe\" --filter-udp=443 %YoutubeWSOptions%\r\n");
            var compensate = Path.Combine(luaDir, "wssize-compensate.lua");
            var retry = Path.Combine(luaDir, "wssize-retry.lua");
            File.WriteAllText(compensate, "-- compensate v1");
            File.WriteAllText(retry, "-- retry v1");

            var settings = new AppSettings
            {
                YouTube = ServiceRoute.Zapret,
                Discord = ServiceRoute.Zapret,
                ZapretStrategy = "general.bat",
            };
            var physical = new NetworkSnapshot("Ethernet", 2, "192.0.2.1", "192.0.2.53", []);

            using var zapret = new ZapretService(root, zapretDir);
            var first = zapret.ConfigurationFingerprint(settings, physical);
            File.WriteAllText(compensate, "-- compensate v2");
            var second = zapret.ConfigurationFingerprint(settings, physical);

            Assert.NotEqual(first, second);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}