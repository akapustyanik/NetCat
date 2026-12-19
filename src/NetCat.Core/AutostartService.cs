using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace NetCat.Core;

public sealed record StartupTask(string Executable, string UserSid, bool Enabled = true,
    bool Highest = true, bool Interactive = true, string Arguments = "");

public interface IStartupTasks
{
    bool HasLegacyEntry => false;
    StartupTask? Read();
    void Write(StartupTask task);
    void Delete();
    void RemoveLegacyEntries();
}

// Persistence is injected so a failed task registration never commits an enabled switch.
public sealed class AutostartService(IStartupTasks tasks, string executable, string sid)
{
    private StartupTask Expected => new(Path.GetFullPath(executable), sid, Arguments: "--autostart");
    public bool Enabled => IsMatch(tasks.Read(), Expected);
    public StartupTask? RegisteredTask => tasks.Read();
    private bool Owns(StartupTask task) => !string.IsNullOrWhiteSpace(task.Executable) &&
        Path.GetFullPath(task.Executable.Trim('"', ' ')).Equals(Expected.Executable, StringComparison.OrdinalIgnoreCase);

    public static bool IsMatch(StartupTask? actual, StartupTask expected)
    {
        if (actual == null) return false;
        var actualExe = Path.GetFullPath(actual.Executable.Trim('"', ' '));
        var expectedExe = Path.GetFullPath(expected.Executable.Trim('"', ' '));
        if (!string.Equals(actualExe, expectedExe, StringComparison.OrdinalIgnoreCase)) return false;
        if (actual.Enabled != expected.Enabled) return false;
        if (actual.Highest != expected.Highest) return false;
        if (actual.Interactive != expected.Interactive) return false;
        if (!string.Equals(actual.Arguments?.Trim() ?? "", expected.Arguments?.Trim() ?? "", StringComparison.Ordinal)) return false;

        if (string.Equals(actual.UserSid, expected.UserSid, StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            var expectedAccount = new SecurityIdentifier(expected.UserSid).Translate(typeof(NTAccount)).Value;
            if (string.Equals(actual.UserSid, expectedAccount, StringComparison.OrdinalIgnoreCase)) return true;
        }
        catch { }
        try
        {
            var actualSid = new NTAccount(actual.UserSid).Translate(typeof(SecurityIdentifier)).Value;
            if (string.Equals(actualSid, expected.UserSid, StringComparison.OrdinalIgnoreCase)) return true;
        }
        catch { }
        return false;
    }

    public async Task SetAsync(bool enabled, Func<bool, Task> save)
    {
        var previous = tasks.Read();
        if (!enabled && previous != null && !Owns(previous))
            throw new InvalidOperationException("Автозапуск принадлежит другой копии NetCat. Его отключение из этой копии заблокировано.");
        try
        {
            if (enabled) tasks.Write(Expected); else tasks.Delete();
            if (enabled ? !Enabled : tasks.Read() != null) throw new IOException("Проверка задачи автозапуска NetCat не пройдена.");
            await save(enabled);
        }
        catch
        {
            if (previous == null) tasks.Delete(); else tasks.Write(previous);
            throw;
        }
        tasks.RemoveLegacyEntries();
    }

    public async Task ReconcileAsync(bool? desired, Func<bool, Task> save)
    {
        // Compatibility/migration API; observing a foreign owner never transfers
        // or deletes it. UI refresh only reads RegisteredTask/Enabled.
        if (tasks.Read() is { } registered && !Owns(registered)) return;
        if (desired == true || desired == null && (tasks.Read() != null || tasks.HasLegacyEntry))
            await SetAsync(true, save);
        else if (desired == false && (tasks.Read() != null || tasks.HasLegacyEntry))
            await SetAsync(false, save);
    }
}

public sealed class WindowsStartupTasks(Action<string>? log = null, string? taskNameOverride = null, bool userFacingJournal = false) : IStartupTasks
{
    public string TaskName => taskNameOverride ?? ("NetCat_AutoStart_" + WindowsIdentity.GetCurrent().User!.Value);

    public bool HasLegacyEntry
    {
        get
        {
            if (LegacyShortcuts().Any()) return true;
            using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (new[] { "NetCat", "NetCat.Focus" }.Any(name => IsNetCatCommand(run?.GetValue(name) as string))) return true;
            dynamic service = Connect(); dynamic folder = service.GetFolder("\\");
            try { dynamic old = folder.GetTask("NetCat_AutoStart"); return LegacyTaskOwned(old); }
            catch (Exception e) when ((uint)e.HResult == 0x80070002 || e is FileNotFoundException) { return false; }
            finally { Marshal.FinalReleaseComObject(folder); Marshal.FinalReleaseComObject(service); }
        }
    }

    private static IEnumerable<string> LegacyShortcuts()
    {
        var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        foreach (var name in new[] { "NetCat.lnk", "NetCat.Focus.lnk" })
        {
            var path = Path.Combine(startup, name); if (!File.Exists(path)) continue;
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
            dynamic link = shell.CreateShortcut(path);
            bool owned;
            try { owned = Path.GetFileName((string)link.TargetPath).Equals("NetCat.exe", StringComparison.OrdinalIgnoreCase); }
            finally { Marshal.FinalReleaseComObject(link); Marshal.FinalReleaseComObject(shell); }
            if (owned) yield return path;
        }
    }

    private static bool IsNetCatCommand(string? command) => command != null &&
        System.Text.RegularExpressions.Regex.IsMatch(command, "^\\s*(?:\"[^\"]*[\\\\/]NetCat\\.exe\"|[^\"]*[\\\\/]NetCat\\.exe)(?:\\s|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static bool LegacyTaskOwned(dynamic old)
    {
        dynamic d = old.Definition; var user = (string)d.Principal.UserId;
        using var current = WindowsIdentity.GetCurrent();
        return (user == current.User!.Value || user.Equals(current.Name, StringComparison.OrdinalIgnoreCase)) &&
            (int)d.Actions.Count == 1 && Path.GetFileName((string)d.Actions.Item(1).Path).Equals("NetCat.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static dynamic Connect()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect(); return service;
    }

    public StartupTask? Read()
    {
        dynamic service = Connect(); dynamic folder = service.GetFolder("\\");
        try
        {
            dynamic task = folder.GetTask(TaskName); dynamic d = task.Definition;
            if ((int)d.Actions.Count != 1 || (int)d.Actions.Item(1).Type != 0 || (int)d.Triggers.Count != 1 || (int)d.Triggers.Item(1).Type != 9) return new("", "", false);
            var path = (string)d.Actions.Item(1).Path;
            var args = (string)d.Actions.Item(1).Arguments;
            if (string.IsNullOrEmpty(args) && path.StartsWith("\"") && path.Contains("\" "))
            {
                var split = path.IndexOf("\" ", StringComparison.Ordinal);
                args = path[(split + 2)..].Trim();
                path = path[1..split];
            }
            return new(path, (string)d.Triggers.Item(1).UserId, (bool)d.Settings.Enabled, (int)d.Principal.RunLevel == 1, (int)d.Principal.LogonType == 3, args);
        }
        catch (Exception e) when ((uint)e.HResult == 0x80070002 || e is FileNotFoundException) { return null; }
        finally { Marshal.FinalReleaseComObject(folder); Marshal.FinalReleaseComObject(service); }
    }

    public void Write(StartupTask task)
    {
        var stages = new List<string>();
        void Stage(string s)
        {
            stages.Add(s);
            if (!userFacingJournal) log?.Invoke(s);
        }
        Stage("AUTOSTART stage=connect");
        dynamic service;
        try { service = Connect(); }
        catch (Exception e) { LogFailure("connect", e, task, stages); throw; }

        Stage("AUTOSTART stage=get-root-folder");
        dynamic folder;
        try { folder = service.GetFolder("\\"); }
        catch (Exception e) { LogFailure("get-root-folder", e, task, stages); Marshal.FinalReleaseComObject(service); throw; }

        try
        {
            Stage("AUTOSTART stage=new-task");
            dynamic d = service.NewTask(0);

            Stage("AUTOSTART stage=principal");
            d.RegistrationInfo.Description = "NetCat: interactive logon, no stored password";
            d.Principal.UserId = task.UserSid;
            d.Principal.LogonType = 3;
            d.Principal.RunLevel = task.Highest ? 1 : 0;
            d.Settings.Enabled = task.Enabled;
            d.Settings.ExecutionTimeLimit = "PT0S";
            d.Settings.DisallowStartIfOnBatteries = false;
            d.Settings.StopIfGoingOnBatteries = false;
            d.Settings.MultipleInstances = 2;
            d.Settings.StartWhenAvailable = true;

            Stage("AUTOSTART stage=trigger");
            dynamic trigger = d.Triggers.Create(9);
            trigger.UserId = task.UserSid;

            Stage("AUTOSTART stage=action");
            dynamic action = d.Actions.Create(0);
            action.Path = task.Executable;
            action.Arguments = task.Arguments;
            var dir = Path.GetDirectoryName(task.Executable);
            if (!string.IsNullOrEmpty(dir)) action.WorkingDirectory = dir;

            Stage("AUTOSTART stage=register");
            try
            {
                // Passing null for userId and password binds to current user's interactive token
                folder.RegisterTaskDefinition(TaskName, d, 6, null, null, 3, null);
            }
            catch (Exception e) when (e is COMException || e is UnauthorizedAccessException || e is FileNotFoundException || (uint)e.HResult == 0x80070002 || (uint)e.HResult == 0x80070005)
            {
                LogFailure("register", e, task, stages);
                Stage("AUTOSTART stage=register-fallback-schtasks");
                TrySchtasksCreate(TaskName, task.Executable, task.Arguments, task.Highest, task.UserSid, Stage);
            }

            Stage("AUTOSTART stage=verify");
            var verified = Read();
            if (verified == null || !AutostartService.IsMatch(verified, task))
            {
                Stage($"AUTOSTART stage=verify failed: verified={(verified == null ? "null" : verified.ToString())}");
                foreach (var st in stages) log?.Invoke(st);
                throw new IOException($"Проверка созданной задачи автозапуска '{TaskName}' не пройдена.");
            }
            log?.Invoke("Автозапуск: задача проверена");
        }
        catch (Exception e)
        {
            LogFailure("general", e, task, stages);
            throw;
        }
        finally
        {
            Marshal.FinalReleaseComObject(folder);
            Marshal.FinalReleaseComObject(service);
        }
    }

    private void LogFailure(string stage, Exception e, StartupTask task, List<string>? stages = null)
    {
        if (stages != null)
        {
            foreach (var st in stages) log?.Invoke(st);
        }
        var dir = Path.GetDirectoryName(task.Executable);
        var dirExists = !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
        log?.Invoke($"AUTOSTART Exception: stage={stage}, HRESULT=0x{e.HResult:X8}, TaskName={TaskName}, Exe={task.Executable}, DirExists={dirExists}, Sid={task.UserSid}");
    }

    // SEC-1d: only the /XML route can express ExecutionTimeLimit and StartWhenAvailable
    // (/DU is rejected for ONLOGON; the /TR route loses both) — parity with the COM path.
    internal static string BuildSchtasksTaskXml(string userSid, string executable, string arguments, bool highest)
    {
        string Esc(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        var dir = Path.GetDirectoryName(executable);
        var workingDirectory = string.IsNullOrEmpty(dir) ? "" : $"<WorkingDirectory>{Esc(dir)}</WorkingDirectory>";
        var taskArguments = string.IsNullOrEmpty(arguments) ? "" : $"<Arguments>{Esc(arguments)}</Arguments>";
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" +
            "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n" +
            "  <RegistrationInfo><Description>NetCat: interactive logon, no stored password</Description></RegistrationInfo>\n" +
            $"  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{Esc(userSid)}</UserId></LogonTrigger></Triggers>\n" +
            $"  <Principals><Principal id=\"Author\"><UserId>{Esc(userSid)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>{(highest ? "HighestAvailable" : "LeastPrivilege")}</RunLevel></Principal></Principals>\n" +
            "  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>true</StartWhenAvailable><RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable><IdleSettings><StopOnIdleEnd>true</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings><AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle><WakeToRun>false</WakeToRun><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority></Settings>\n" +
            $"  <Actions Context=\"Author\"><Exec><Command>{Esc(executable)}</Command>{taskArguments}{workingDirectory}</Exec></Actions>\n" +
            "</Task>";
    }

    internal static IList<string> BuildSchtasksCreateArgs(string taskName, string xmlPath) =>
        ["/Create", "/F", "/TN", taskName, "/XML", xmlPath];

    private static void TrySchtasksCreate(string taskName, string executable, string arguments, bool highest, string userSid, Action<string>? log)
    {
        var xmlPath = Path.Combine(Path.GetTempPath(), "NetCat-AutoStart-" + Guid.NewGuid().ToString("N") + ".xml");
        File.WriteAllText(xmlPath, BuildSchtasksTaskXml(userSid, Path.GetFullPath(executable), arguments, highest), System.Text.Encoding.Unicode);
        try
        {
            var command = BuildSchtasksCreateArgs(taskName, xmlPath);
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            foreach (var argument in command) psi.ArgumentList.Add(argument);

            log?.Invoke($"AUTOSTART schtasks command: schtasks.exe {string.Join(' ', command)}");
            using var executableLease = WindowsExecutableTrust.Acquire(psi.FileName);
            using var proc = Process.Start(psi);
            if (proc == null) throw new IOException("Не удалось запустить schtasks.exe");
            // SEC-7c: both pipes are drained concurrently — sequential ReadToEnd can deadlock on a full buffer.
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(60_000))
            {
                try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw new IOException("schtasks.exe не завершился за 60 секунд");
            }
            var outText = stdout.GetAwaiter().GetResult();
            var errText = stderr.GetAwaiter().GetResult();
            if (proc.ExitCode != 0)
            {
                log?.Invoke($"AUTOSTART schtasks failed: code={proc.ExitCode}, err={errText.Trim()}, out={outText.Trim()}");
                throw new IOException($"schtasks.exe завершился с кодом {proc.ExitCode}: {errText.Trim()} {outText.Trim()}");
            }
        }
        finally
        {
            try { File.Delete(xmlPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public void Delete()
    {
        dynamic service = Connect(); dynamic folder = service.GetFolder("\\");
        try { folder.DeleteTask(TaskName, 0); }
        catch (Exception e) when ((uint)e.HResult == 0x80070002 || e is FileNotFoundException) { }
        finally { Marshal.FinalReleaseComObject(folder); Marshal.FinalReleaseComObject(service); }
    }

    public void RemoveLegacyEntries()
    {
        foreach (var shortcut in LegacyShortcuts()) File.Delete(shortcut);
        using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        // Exact names only. Never scan or remove other applications' startup values.
        foreach (var name in new[] { "NetCat", "NetCat.Focus" }) if (IsNetCatCommand(run?.GetValue(name) as string)) run?.DeleteValue(name, false);
        dynamic service = Connect(); dynamic folder = service.GetFolder("\\");
        try
        {
            dynamic old = folder.GetTask("NetCat_AutoStart");
            if (LegacyTaskOwned(old))
                folder.DeleteTask("NetCat_AutoStart", 0);
        }
        catch (Exception e) when ((uint)e.HResult == 0x80070002 || e is FileNotFoundException) { }
        finally { Marshal.FinalReleaseComObject(folder); Marshal.FinalReleaseComObject(service); }
    }
}
