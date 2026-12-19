using System.Windows;
using NetCat.Core;
using NetCat.Engine;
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
        if (e.Args is ["--release-driver", var moduleFolder])
        {
            // Explicit maintenance command: no IPC, connection restoration or UI.
            // It refuses a foreign driver path and any remaining WinDivert client.
            var result = NetCat.Engine.WinDivertDriverCleanup.TryCleanup(moduleFolder);
            Shutdown(result is NetCat.Engine.WinDivertCleanupResult.Removed or NetCat.Engine.WinDivertCleanupResult.NotInstalled
                or NetCat.Engine.WinDivertCleanupResult.ForeignInstallation ? 0 : 3);
            return;
        }
        if(e.Args.Contains(SystemTrafficProbeWorker.Argument))
        {
            // This branch precedes all ownership, IPC, recovery and UI startup.
            if(!SystemTrafficProbeWorker.IsValidInvocation(e.Args, Environment.ProcessPath)) { Shutdown(2); return; }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            TrafficTestResult result;
            try { result = await SystemTrafficProbe.MeasureAsync(timeout.Token); }
            catch(Exception ex) { result = TrafficTestResult.Failed("Проверка TUN недоступна (" + ex.GetType().Name + ")"); }
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(result));
            await Console.Out.FlushAsync();
            Shutdown();
            return;
        }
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
                // SEC-4a: the pipe appears late in the first instance's startup —
                // retry ~10 s before the "another session/user" message.
                if(!await ShowExistingWithRetryAsync()) MessageBox.Show("NetCat уже управляет сетью в другой Windows-сессии или от имени другого пользователя.","NetCat");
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
                if(restoredExecutable)
                {
                    var recoveryJob = await NetCat.Updater.UpdateChannel.PrepareRecoveryAsync(AppContext.BaseDirectory);
                    await NetCat.Updater.UpdateChannel.LaunchAsync(recoveryJob);
                    Shutdown();return;
                }
                NetCat.Updater.DurableUpdate.Recover(AppContext.BaseDirectory);
                NetCat.Updater.UpdateCleanup.RetainRecent(diagnostic:startupMessages.Add);
            }
            if(!IsSmoke)
            {
                using var recoveryUpdater=new NetCat.Updater.ModuleUpdater(Path.Combine(AppContext.BaseDirectory,"modules"));
                foreach(var recoveryFailure in recoveryUpdater.RecoverInterruptedInstalls())
                    startupMessages.Add("Журнал установки: восстановление не удалось — " + recoveryFailure);
            }
            // UPD-3b: the update helper records its outcome in
            // metadata/last-update.txt ("Обновлено: …" or "Обновление отменено: …",
            // PortableUpdate.TryWriteUpdateStatusAsync) but nothing ever read it —
            // the result died with the helper process. Consume the file after the
            // journal recovery zone and surface it once MainViewModel exists.
            string? lastUpdateResult = null;
            if (!IsSmoke) lastUpdateResult = ReadLastUpdateStatus(AppContext.BaseDirectory);
            var store = new SettingsStore(e.Args.Contains("--smoke") ? Path.Combine(Path.GetTempPath(), "NetCat-Smoke-" + Environment.ProcessId) : null);
            var settings = store.Load(); Theme.Apply(settings);
            ApplicationUpdateResume? updateResume = null;
            if (!IsSmoke)
            {
                if (e.Args.Any(arg => arg.StartsWith(ApplicationUpdateResumeStore.TokenArgument, StringComparison.Ordinal)))
                {
                    try
                    {
                        updateResume = new ApplicationUpdateResumeStore(store.Root).ConsumeArguments(e.Args, AppContext.BaseDirectory, BuildIdentity.Version);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException)
                    {
                        startupMessages.Add("UPDATE_RESUME result=unavailable errorClass=" + ex.GetType().Name);
                    }
                }
            }
            var runtime=Path.Combine(store.Root,"runtime"); PrivateFiles.ProtectDirectory(runtime);
            try { await OpenVpnService.RecoverAsync(Path.Combine(runtime,"openvpn")); }
            finally
            {
                OpenVpnService.CleanupSecrets(Path.Combine(runtime,"openvpn"));
                PrivateFiles.DeleteSecrets(Path.Combine(runtime,"telegram"),"telegram.json");
                PrivateFiles.DeleteSecrets(runtime,"router.json","router.next.json","xray.json");
                foreach(var probe in Directory.GetDirectories(runtime,"probe-*")) PrivateFiles.DeleteSecrets(probe,"test.json","xray.json");
            }
            var savedDesired = store.LoadDesiredState();
            var profileCleanup = SubscriptionMerge.NormalizeSources(settings,
                new[] { savedDesired.SelectedVpnProfileId, savedDesired.SelectedOpenVpnProfileId }.OfType<Guid>());
            if (profileCleanup.Subscriptions > 0 || profileCleanup.Profiles > 0)
            {
                await store.SaveAsync(settings);
                startupMessages.Add($"SUBSCRIPTION_CLEANUP merged={profileCleanup.Subscriptions} duplicates={profileCleanup.Profiles}");
            }
            var vm = new MainViewModel(store, settings);
            appVm = vm;
            // UPD-3b: deliver the previous update's outcome through the existing
            // mechanisms — UpdateStatus is the "Центр обновлений" card caption and
            // WriteLog persists it in the diagnostic log.
            if (lastUpdateResult != null) { vm.UpdateStatus = lastUpdateResult; vm.WriteLog(lastUpdateResult); }
            if (!IsSmoke && e.Args.Contains("--trace-routing"))
            {
                try { vm.Router.EnableRoutingTrace(); vm.WriteLog("ROUTING_TRACE durationSeconds=60 maxBytes=262144 path=" + vm.Router.RoutingTracePath); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { vm.WriteLog("ROUTING_TRACE unavailable errorClass=" + error.GetType().Name); }
            }
            vm.ApplicationUpdatePrepared += job => Dispatcher.BeginInvoke(new Action(async () =>
            {
                // Queue after the maintenance callback finishes so shutdown can
                // drain that callback without waiting on its own completion.
                if (!vm.CanAutomaticallyUpdate) { vm.AutomaticUpdateLaunchFailed(); return; }
                try
                {
                    await vm.LaunchApplicationUpdateAsync(job, async () =>
                    {
                        if (windowManager.CurrentWindow is MainWindow updateWindow) await updateWindow.ExitAsync();
                        else
                        {
                            var exitCode = 0;
                            try { await vm.StopForExitAsync(); }
                            catch (Exception ex) { exitCode = 1; vm.WriteLog("Завершение для обновления: " + ex.Message); }
                            finally { vm.Dispose(); Shutdown(exitCode); }
                        }
                    }, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    vm.Busy = false; vm.AutomaticUpdateLaunchFailed();
                    vm.UpdateStatus = "Автообновление NetCat не выполнено: " + ex.Message; vm.WriteLog(vm.UpdateStatus);
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
            if (!IsSmoke) Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerChanged;
            if (!IsSmoke && (settings.RestoreConnectionsOnStartup || updateResume != null))
            {
                vm.RuntimeCoordinator.RequestReconcile(ReconcileReason.Startup);
            }
            if (updateResume?.TelegramEnabled == true)
            {
                // Start on the dispatcher after normal UI/tray initialization, using the existing bounded startup path.
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                        await vm.SetTelegramEnabledAsync(true, deadline.Token);
                    }
                    catch (Exception ex) { vm.WriteLog("UPDATE_RESUME Telegram: " + ex.Message); }
                }, System.Windows.Threading.DispatcherPriority.Background).Task.Unwrap();
            }
            foreach(var message in startupMessages)vm.WriteLog(message);
            if(!IsSmoke && DesktopIdentity.Warning() is {Length:>0} warning) {vm.Status=warning;vm.WriteLog(warning);}

            bool isAutostart = e.Args.Contains("--autostart");
            var presentation = new WindowPresentationSession(store, isAutostart, settings.MinimizeToTray);
            windowManager.Presentation = presentation;
            bool trayAvailable = IsSmoke;
            const string trayUnavailableStatus = "Значок NetCat в трее недоступен. Окно оставлено открытым для управления.";
            if (!IsSmoke)
            {
                try { trayIconService = new TrayIconService(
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
                        new("Tor",vm.DesiredState.TorEnabled,true,()=>vm.UserRequestedTorChange(!vm.DesiredState.TorEnabled)),
                        new("Zapret", vm.Zapret.Running, vm.Idle, () => vm.UserRequestedZapretChange(!vm.Zapret.Running)),
                        new("Telegram · WS proxy", vm.TelegramRunning, vm.Idle, () => _ = ToggleTelegramFromTrayAsync(vm))
                    },
                    diagnostic: vm.WriteLog,
                    availabilityChanged: available =>
                    {
                        presentation.TrayAvailable = available;
                        if (!available)
                        {
                            vm.Status = trayUnavailableStatus;
                            windowManager.ShowForTrayRecovery(vm);
                        }
                        else if (vm.Status == trayUnavailableStatus) vm.Status = "Готово";
                    }
                ); trayAvailable = trayIconService.TrayVisible; }
                catch (Exception ex)
                {
                    vm.WriteLog("TRAY state=failed reason=" + ex.GetType().Name);
                    vm.Status = trayUnavailableStatus;
                }
            }

            networkOwner?.Listen(
                () => Dispatcher.InvokeAsync(() => windowManager.ShowMainWindow(vm)).Task,
                () => RunOnDispatcherAsync(Dispatcher, async () =>
                {
                    if (windowManager.CurrentWindow is MainWindow mw) await mw.ExitAsync();
                    else { await vm.StopForExitAsync(); Shutdown(0); }
                }));

            presentation.TrayAvailable = trayAvailable;
            var presentationState = presentation.PreferredState;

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
            else if (trayAvailable && isAutostart && presentationState == WindowPresentationState.HiddenToTray && presentation.StartHidden)
            {
                // Headless hidden autostart: MainWindow is not instantiated until tray or IPC show
                vm.WriteLog("WINDOW state=hidden reason=autostart tray=available");
            }
            else
            {
                var window = windowManager.GetOrCreateMainWindow(vm);
                window.WindowState = presentationState == WindowPresentationState.VisibleMaximized ? WindowState.Maximized : WindowState.Normal;
                if (trayAvailable) windowManager.ShowMainWindow(vm);
                else { vm.Status = trayUnavailableStatus; windowManager.ShowForTrayRecovery(vm); }
            }
        }
        catch (Exception ex) { if (e.Args.Contains("--smoke")) Console.Error.WriteLine(ex); else MessageBox.Show(ex.Message, "NetCat — ошибка запуска", MessageBoxButton.OK, MessageBoxImage.Error); Shutdown(1); }
    }
    private static Task RunOnDispatcherAsync(System.Windows.Threading.Dispatcher dispatcher, Func<Task> operation) =>
        dispatcher.InvokeAsync(operation).Task.Unwrap();

    // The tray toggle bypassed the Busy gate and discarded its task, so a failed
    // start dissolved into an unobserved exception. RunAsync routes errors into
    // Status+log like the window buttons and makes the start cancellable.
    internal static Task ToggleTelegramFromTrayAsync(MainViewModel vm) =>
        vm.RunAsync(ct => vm.SetTelegramEnabledAsync(!vm.TelegramRunning, ct));

    // SEC-4a: the first instance opens the SHOW pipe only at the end of OnStartup —
    // after update recovery, MainViewModel construction and tray creation — so a
    // second instance racing that window lost the single 2 s ShowExistingAsync
    // attempt and claimed "another session/user" even within the same session
    // (hidden autostart never surfaced the window). Every attempt keeps its own
    // 2 s deadline (NetworkOwner.cs); the pause between attempts is the pipe
    // server's first backoff step (100 ms) — total budget ~10 s before the message.
    internal const int ShowRetryBudgetSeconds = 10;
    internal static async Task<bool> ShowExistingWithRetryAsync(string? pipeName = null)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(ShowRetryBudgetSeconds));
        while (!budget.IsCancellationRequested)
        {
            if (await NetworkOwner.ShowExistingAsync(pipeName)) return true;
            try { await Task.Delay(100, budget.Token); }
            catch (OperationCanceledException) { break; }
        }
        return false;
    }

    // UPD-3b: read-and-delete consumer for metadata/last-update.txt — the
    // update helper's outcome note (PortableUpdate.TryWriteUpdateStatusAsync).
    // The note is diagnostic, never part of the update transaction, so a
    // missing, empty or locked file means silence: startup must not fail on it
    // and an unreadable file stays for the next startup to consume.
    internal static string? ReadLastUpdateStatus(string root)
    {
        var path = Path.Combine(root, "metadata", "last-update.txt");
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path).Trim();
            File.Delete(path);
            return text.Length > 0 ? text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (appVm is { } vm && !IsSmoke)
        {
            var finalState = windowManager.CurrentWindow == null || !windowManager.CurrentWindow.IsVisible ? WindowPresentationState.HiddenToTray :
                             windowManager.CurrentWindow.WindowState == WindowState.Maximized ? WindowPresentationState.VisibleMaximized :
                             WindowPresentationState.VisibleNormal;
            windowManager.Presentation?.EndSession(finalState);
            vm.FlushDesiredState();
            vm.FlushInterfaceScalePreference();
            vm.FlushAppearancePreference();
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
        finally
        {
            // Secondary SHOW/EXIT helpers and smoke windows must not touch drivers.
            if (!IsSmoke && networkOwner?.Acquired == true)
                NetCat.Engine.WinDivertDriverCleanup.TryCleanup(Path.Combine(AppContext.BaseDirectory, "modules"));
            networkOwner?.Dispose();mutex?.Dispose();base.OnExit(e);
        }
    }
}
