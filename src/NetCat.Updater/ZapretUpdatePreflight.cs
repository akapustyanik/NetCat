using System.Security.Cryptography;
using NetCat.Engine;

namespace NetCat.Updater;

internal static class ZapretUpdatePreflight
{
    public const string UnsupportedLibraryMessage =
        "Эта версия Zapret содержит непроверенную WinDivert.dll и не установлена. Текущая версия сохранена.";

    // The candidate must be one NetCat can later update from: its WinDivert.dll
    // has to be a verified official build, checked BEFORE the driver is released.
    public static void EnsureSupportedLibrary(string candidate)
    {
        using var file = File.OpenRead(Path.Combine(candidate, "bin", "WinDivert.dll"));
        if (!WinDivertDriverCleanup.IsKnownLibraryHash(Convert.ToHexString(SHA256.HashData(file))))
            throw new InvalidDataException(UnsupportedLibraryMessage);
    }
    public static void Prepare(string modules, Action<string>? log = null, Func<WinDivertCleanupResult>? release = null,
        string? candidate = null)
    {
        var result = release?.Invoke() ?? WinDivertDriverCleanup.TryPrepareUpdate(modules,
            candidate ?? throw new ArgumentNullException(nameof(candidate)), log);
        log?.Invoke($"UPDATE_DRIVER_PREFLIGHT module=zapret result={result}");
        var reason = result switch
        {
            WinDivertCleanupResult.InUse => "WinDivert используется другим процессом",
            WinDivertCleanupResult.ForeignInstallation => "сторонняя регистрация WinDivert не совпадает с проверенным драйвером обновления",
            WinDivertCleanupResult.Unavailable => "не удалось проверить или освободить WinDivert",
            _ => null
        };
        if (reason != null) throw new IOException($"Обновление Zapret отложено: {reason}. Текущие файлы сохранены.");

        // In particular, a previous update may still be referenced by a loaded
        // driver. Probe BOTH trees before deleting a rollback directory or
        // beginning a transaction. Never try to rename/delete a locked driver.
        foreach (var folder in new[] { Path.Combine(modules, "zapret"), Path.Combine(modules, "zapret.previous") })
        {
            if (!Directory.Exists(folder)) continue;
            ModuleIntegrity.CheckPath(folder);
            foreach (var file in Directory.EnumerateFiles(folder, "WinDivert*", SearchOption.AllDirectories)
                         .Where(p => Path.GetExtension(p).Equals(".sys", StringComparison.OrdinalIgnoreCase) ||
                                     Path.GetExtension(p).Equals(".dll", StringComparison.OrdinalIgnoreCase)))
            {
                ModuleIntegrity.CheckPath(file);
                try { using var handle = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { throw new IOException("Обновление Zapret отложено: файл WinDivert занят или защищён. Рабочая версия и резервная копия сохранены.", error); }
            }
        }
    }
}
