using System.Windows;
using NetCat.Core;
using NetCat.Network;
namespace NetCat.UI;
public partial class App : Application
{
    private Mutex? mutex;
    private NetworkOwner? networkOwner;
    private readonly WindowManager windowManager = new();
    private TrayIconService? trayIconService;
    private MainViewModel? appVm;
    public static bool IsSmoke { get; private set; }
    protected override async void OnStartup(StartupEventArgs e)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (e.Args.Contains("--exit") || e.Args.Contains("--stop"))
        {
            var exited = await NetworkOwner.ExitExistingAsync();
            Shutdown(exited ? 0 : 1);
            return;
        }
        if(e.Args is ["--apply-update",var job])
        {
            try { await NetCat.Updater.UpdateChannel.ReceiveAndApplyAsync(job); Shutdown(0); }
            catch(Exception ex) { MessageBox.Show(ex.Message,"NetCat — обновление не выполнено");Shutdown(1); }
            return;
        }
        IsSmoke=e.Args.Contains("--smoke");
        if(!IsSmoke)
        {
            try {networkOwner=new NetworkOwner();}
            catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException) {MessageBox.Show("Не удалось получить владение сетью: "+ex.Message,"NetCat");Shutdown(1);return;}
            if(!networkOwner.Acquired)
            {
                if(!await NetworkOwner.ShowExistingAsync()) MessageBox.Show("NetCat уже управляет сетью в другой Windows-сессии или от имени другого пользователя.","NetCat");
                Shutdown();return;
            }
        }
        if(!IsSmoke && File.Exists(Path.Combine(AppContext.BaseDirectory,"metadata","update.lock")))
        {
            try { using var probe=new FileStream(Path.Combine(AppContext.BaseDirectory,"metadata","update.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None); }
            catch(IOException) { MessageBox.Show("NetCat обновляется. Дождитесь автоматического перезапуска.","NetCat");Shutdown();return; }
        }
        mutex = new Mutex(true, IsSmoke ? "Local\\NetCat.Focus.Smoke."+Environment.ProcessId : "Local\\NetCat.Focus", out var created);
        if (!created) { MessageBox.Show("Уже запущена предыдущая версия NetCat. Откройте её из системного трея.", "NetCat"); Shutdown(); return; }
        try
        {
            var startupMessages=new List<string>();
            if(!IsSmoke)
            {
                var pending=NetCat.Updater.DurableUpdate.Read(AppContext.BaseDirectory);
                bool restoredExecutable=pending?.Phase==NetCat.Updater.UpdatePhase.Applying && pending.Operations.Any(o=>o.Target=="NetCat.exe");
                byte[]? restoredHash=null;
                if(restoredExecutable)
                {
                    var backup=NetCat.Updater.PortableUpdate.SafePath(AppContext.BaseDirectory,"metadata/rollback/"+pending!.UpdateId+"/NetCat.exe");
                    using var verified=NetCat.Updater.PublisherTrust.AcquireRestart(Environment.ProcessPath!,backup);
                    using var file=File.OpenRead(backup);restoredHash=System.Security.Cryptography.SHA256.HashData(file);
                }
                NetCat.Updater.DurableUpdate.Recover(AppContext.BaseDirectory);
                if(restoredExecutable)
                {
                    var executable=Path.Combine(AppContext.BaseDirectory,"NetCat.exe");
                    using var verified=new FileStream(executable,FileMode.Open,FileAccess.Read,FileShare.Read);
                    if(!System.Security.Cryptography.SHA256.HashData(verified).AsSpan().SequenceEqual(restoredHash))throw new InvalidDataException("Восстановленный EXE изменён; перезапуск заблокирован.");
                    networkOwner?.Dispose();networkOwner=null;mutex?.Dispose();mutex=null;
                    using var restarted=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable){UseShellExecute=false});
                    Shutdown();return;
                }
                NetCat.Updater.UpdateCleanup.RetainRecent(diagnostic:startupMessages.Add);
            }
            if(!IsSmoke)
            {
                using var recoveryUpdater=new NetCat.Updater.ModuleUpdater(Path.Combine(AppContext.BaseDirectory,"modules"));
                recoveryUpdater.RecoverInterruptedInstalls();
            }
            var store = new SettingsStore(e.Args.Contains("--smoke") ? Path.Combine(Path.GetTempPath(), "NetCat-Smoke-" + Environment.ProcessId) : null);
            var settings = store.Load(); Theme.Apply(settings.BaseColor, settings.AccentColor);
            var runtime=Path.Combine(store.Root,"runtime"); PrivateFiles.ProtectDirectory(runtime);
            try { await OpenVpnService.RecoverAsync(Path.Combine(runtime,"openvpn")); }
            finally
            {
                OpenVpnService.CleanupSecrets(Path.Combine(runtime,"openvpn"));
                PrivateFiles.DeleteSecrets(Path.Combine(runtime,"telegram"),"telegram.json");
                PrivateFiles.DeleteSecrets(runtime,"router.json","router.next.json","xray.json");
                foreach(var probe in Directory.GetDirectories(runtime,"probe-*")) PrivateFiles.DeleteSecrets(probe,"test.json","xray.json");
            }
            var vm = new MainViewModel(store, settings);
            appVm = vm;
            if (!IsSmoke) Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerChanged;
            if (!IsSmoke && settings.RestoreConnectionsOnStartup)
            {
                vm.RuntimeCoordinator.RequestReconcile(ReconcileReason.Startup);
            }
            foreach(var message in startupMessages)vm.WriteLog(message);
            if(!IsSmoke && DesktopIdentity.Warning() is {Length:>0} warning) {vm.Status=warning;vm.WriteLog(warning);}

            if (!IsSmoke)
            {
                trayIconService = new TrayIconService(
                    openWindow: () => Dispatcher.InvokeAsync(() => windowManager.ShowOrActivate(vm)),
                    exitApp: () => Dispatcher.InvokeAsync(async () =>
                    {
                        if (windowManager.CurrentWindow is { } win)
                        {
                            await win.ExitAsync();
                        }
                        else
                        {
                            await vm.StopForExitAsync();
                            Shutdown(0);
                        }
                    }),
                    getCommands: () => new TrayCommand[] {
                        new("VPN", vm.Router.VpnRequested, vm.Idle, () => vm.UserRequestedVpnChange(!vm.Router.VpnRequested)),
                        new("OpenVPN", vm.DesiredState.OpenVpnEnabled, vm.Idle && (vm.OpenVpnProfile != null || vm.DesiredState.OpenVpnEnabled), () => vm.UserRequestedOpenVpnChange(!vm.DesiredState.OpenVpnEnabled)),
                        new("Zapret", vm.Zapret.Running, vm.Idle, () => vm.UserRequestedZapretChange(!vm.Zapret.Running)),
                        new("Telegram · WS proxy", vm.TelegramRunning, vm.Idle, () => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None))
                    }
                );
            }

            networkOwner?.Listen(
                () => Dispatcher.InvokeAsync(() => windowManager.ShowMainWindow(vm)).Task,
                () => Dispatcher.InvokeAsync(async () =>
                {
                    if (windowManager.CurrentWindow is MainWindow mw) await mw.ExitAsync();
                    else { await vm.StopForExitAsync(); Shutdown(0); }
                }).Task);

            bool isAutostart = e.Args.Contains("--autostart");
            var presentationState = store.LoadPresentationState(isAutostart);

            var d = vm.DesiredState;
            vm.WriteLog($"APP_START\n  version={BuildIdentity.Version}\n  candidate={BuildIdentity.Candidate}\n  pid={Environment.ProcessId}\n  exe={Environment.ProcessPath}\n  mode={(isAutostart ? "autostart" : "manual")}\n  presentation={presentationState}\n  desired vpn={(d.MainVpnEnabled ? "on" : "off")} tun={(d.TunEnabled ? "on" : "off")} zapret={(d.ZapretEnabled ? "on" : "off")} openvpn={(d.OpenVpnEnabled ? "on" : "off")}");

            if (e.Args.Contains("--smoke"))
            {
                var window = windowManager.GetOrCreateMainWindow(vm);
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = -20000;
                window.Top = -20000;
                window.Show();

                await Task.Delay(900);
                var destination = e.Args.FirstOrDefault(a => a.StartsWith("--snapshots="))?[12..];
                if (destination != null) await window.CaptureScreensAsync(destination);
                await window.ExitAsync();
            }
            else if (isAutostart && presentationState == WindowPresentationState.HiddenToTray)
            {
                // Headless hidden autostart: MainWindow is not instantiated until tray or IPC show
            }
            else
            {
                var window = windowManager.GetOrCreateMainWindow(vm);
                window.WindowState = presentationState == WindowPresentationState.VisibleMaximized ? WindowState.Maximized : WindowState.Normal;
                windowManager.ShowMainWindow(vm);
            }
        }
        catch (Exception ex) { if (e.Args.Contains("--smoke")) Console.Error.WriteLine(ex); else MessageBox.Show(ex.Message, "NetCat — ошибка запуска", MessageBoxButton.OK, MessageBoxImage.Error); Shutdown(1); }
    }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (appVm is { } vm && !IsSmoke)
        {
            var finalState = windowManager.CurrentWindow == null || !windowManager.CurrentWindow.IsVisible ? WindowPresentationState.HiddenToTray :
                             windowManager.CurrentWindow.WindowState == WindowState.Maximized ? WindowPresentationState.VisibleMaximized :
                             WindowPresentationState.VisibleNormal;
            vm.Store.SavePresentationState(finalState);
            vm.FlushDesiredState();
        }
    }
    private void OnPowerChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    { if (e.Mode == Microsoft.Win32.PowerModes.Resume) appVm?.NetworkMonitor.Signal(); }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerChanged;
            trayIconService?.Dispose();
            appVm?.Dispose();
        }
        finally {networkOwner?.Dispose();mutex?.Dispose();base.OnExit(e);}
    }
}
