using System.Diagnostics;
using System.Runtime.InteropServices;
using NetCat.Core;

namespace NetCat.UI;

public enum ShellHandoffResult { OpenedUnelevatedShell, FallbackCopied, Failed }

/// <summary>Restricted operations available to the elevated Journal only.</summary>
public interface IUnelevatedShellLauncher
{
    ShellHandoffResult OpenFile(string path, string allowedRoot, Action<string> copyToClipboard, out string message);
    ShellHandoffResult OpenFolder(string path, string allowedRoot, Action<string> copyToClipboard, out string message);
}

public sealed class UnelevatedExplorerShellLauncher : IUnelevatedShellLauncher
{
    public ShellHandoffResult OpenFile(string path, string allowedRoot, Action<string> copyToClipboard, out string message) => Open(path, allowedRoot, false, copyToClipboard, out message);
    public ShellHandoffResult OpenFolder(string path, string allowedRoot, Action<string> copyToClipboard, out string message) => Open(path, allowedRoot, true, copyToClipboard, out message);

    private static ShellHandoffResult Open(string path, string allowedRoot, bool folder, Action<string> copyToClipboard, out string message)
    {
        try
        {
            var canonical = ValidateOwnedPath(path, allowedRoot, folder);
            if (!WindowsExecutableTrust.IsElevated)
            {
                using var opened = Process.Start(new ProcessStartInfo(canonical) { UseShellExecute = true });
                if (opened == null) throw new InvalidOperationException("Windows не создала обработчик для объекта.");
                message = "Открыто в Windows.";
                return ShellHandoffResult.OpenedUnelevatedShell;
            }
            if (!HasMediumIntegrityExplorerInCurrentSession()) throw new InvalidOperationException("Обычная оболочка Windows не найдена.");
            var shellType = Type.GetTypeFromProgID("Shell.Application") ?? throw new InvalidOperationException("Shell.Application недоступен.");
            dynamic shell = Activator.CreateInstance(shellType) ?? throw new InvalidOperationException("Не удалось подключиться к оболочке Windows.");
            try { shell.ShellExecute(canonical, "", "", "open", 1); }
            finally { Marshal.FinalReleaseComObject(shell); }
            message = "Открыто через обычную оболочку Windows.";
            return ShellHandoffResult.OpenedUnelevatedShell;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            if (JournalActionFeedback.TryCopy(path, copyToClipboard))
            {
                message = "Не удалось открыть автоматически; путь скопирован. Откройте его в обычном приложении.";
                return ShellHandoffResult.FallbackCopied;
            }
            message = "Не удалось открыть объект, и буфер обмена недоступен. Повторите действие.";
            return ShellHandoffResult.Failed;
        }
    }

    internal static string ValidateOwnedPath(string path, string allowedRoot, bool folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(allowedRoot));
        var target = Path.GetFullPath(path);
        if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && !string.Equals(target, root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Объект не принадлежит журналу NetCat.");
        if ((folder && !Directory.Exists(target)) || (!folder && !File.Exists(target))) throw new IOException("Объект журнала не найден.");
        for (var current = target; !string.Equals(current, root, StringComparison.OrdinalIgnoreCase); current = Path.GetDirectoryName(current) ?? throw new IOException("Недопустимый путь журнала."))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("Ссылка в пути журнала заблокирована.");
        return target;
    }

    private static bool HasMediumIntegrityExplorerInCurrentSession() => Process.GetProcessesByName("explorer").Any(process =>
    {
        try { return process.SessionId == Process.GetCurrentProcess().SessionId && IntegrityLevel(process.Id) == 0x2000; }
        catch { return false; }
        finally { process.Dispose(); }
    });

    internal static int IntegrityLevel(int processId)
    {
        using var process = Process.GetProcessById(processId);
        if (!OpenProcessToken(process.Handle, 0x0008, out var token)) throw new System.ComponentModel.Win32Exception();
        try
        {
            GetTokenInformation(token, 25, IntPtr.Zero, 0, out var bytes);
            var memory = Marshal.AllocHGlobal((int)bytes);
            try
            {
                if (!GetTokenInformation(token, 25, memory, bytes, out _)) throw new System.ComponentModel.Win32Exception();
                var sid = Marshal.ReadIntPtr(memory); var count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                return (int)Marshal.ReadIntPtr(GetSidSubAuthority(sid, (uint)(count - 1)));
            }
            finally { Marshal.FreeHGlobal(memory); }
        }
        finally { CloseHandle(token); }
    }

    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int kind, IntPtr info, uint size, out uint needed);
    [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}

/// <summary>
/// Bounded clipboard handoff used when an elevated NetCat process cannot safely
/// ask Explorer or a user shell to open a file on the user's behalf.
/// </summary>
public static class JournalActionFeedback
{
    public static bool TryCopy(string text, Action<string> setClipboard, int attempts = 3, Action<int>? wait = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(setClipboard);
        if (attempts < 1) throw new ArgumentOutOfRangeException(nameof(attempts));

        wait ??= milliseconds => Thread.Sleep(milliseconds);
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                setClipboard(text);
                return true;
            }
            catch when (attempt < attempts)
            {
                // Another desktop application can briefly own the STA clipboard.
                // Retry a bounded number of times; never leave a UI action hanging.
                wait(40);
            }
            catch
            {
                return false;
            }
        }
        return false;
    }
}
