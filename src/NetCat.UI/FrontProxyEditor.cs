using System.Windows;
using System.Windows.Controls;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;

namespace NetCat.UI;

public sealed class FrontProxyEditor : IDisposable
{
    private readonly FrontProxySettings original;
    private readonly CancellationTokenSource lifetime;
    private readonly EditorDialog dialog;
    private readonly EventHandler closed;
    private bool disposed;
    public ComboBox Mode { get; private set; } = null!;
    public TextBox Host { get; private set; } = null!;
    public TextBox Port { get; private set; } = null!;
    public TextBox Username { get; private set; } = null!;
    public PasswordBox Password { get; private set; } = null!;
    public TextBox ProcessPath { get; private set; } = null!;
    public CheckBox ClearCredentials { get; private set; } = null!;
    public TextBlock Result { get; } = new() { TextWrapping = TextWrapping.Wrap };
    public Button Check { get; } = new() { Content = "Проверить прокси и TCP до VPN" };

    public FrontProxyEditor(EditorDialog dialog, FrontProxySettings settings, Func<Profile> profile,
        Func<AppSettings> appSettings, CancellationToken ct)
    {
        original = JsonSettings.Clone(settings); lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        this.dialog = dialog; closed = (_, _) => lifetime.Cancel(); dialog.Closed += closed;
        dialog.Advanced(() =>
        {
            Mode = dialog.Choice("Подключение к VPN-серверу", new[] { "Напрямую", "SOCKS5", "HTTP CONNECT","Встроенный Tor" },
                settings.IsBuiltInTor?"Встроенный Tor":settings.Mode == FrontProxyMode.Socks5 ? "SOCKS5" : settings.Mode == FrontProxyMode.HttpConnect ? "HTTP CONNECT" : "Напрямую");
            Host = dialog.Text("Адрес промежуточного прокси", settings.Host);
            Port = dialog.Text("Порт промежуточного прокси", settings.Port.ToString());
            Username = dialog.Text("Имя пользователя прокси (необязательно)", settings.Username);
            dialog.Insert(new TextBlock { Text = "Пароль прокси (пусто — сохранить прежний)" });
            Password = new PasswordBox(); dialog.Insert(Password);
            ClearCredentials = dialog.Check("Удалить сохранённые логин и пароль прокси", false);
            ProcessPath = dialog.Text("EXE локального прокси (пусто — определить по владельцу порта)", settings.ProcessPath);
            dialog.Note("Встроенный Tor запускается NetCat автоматически и не требует внешнего приложения. Для SOCKS5/HTTP CONNECT заранее запустите внешний прокси. Этот режим меняет подключение VPN-ядра к серверу. Для локального прокси его отдельная программа получает защищённый прямой выход, чтобы избежать рекурсии. Поддерживаются TCP-транспорты VLESS, VMess и Trojan; UDP-протоколы TUIC/Hysteria2 так не подключаются.");
            dialog.Note("HTTP CONNECT не шифрует соединение до самого прокси. Проверка TLS VPN-сервера сохраняется.");
            dialog.Insert(Check); dialog.Insert(Result);
        }, expanded: settings.Enabled);
        void Update()
        {
            bool enabled = Mode.SelectedIndex is 1 or 2;
            foreach (var control in new Control[] { Host, Port, Username, Password, ClearCredentials, ProcessPath, Check }) control.IsEnabled = enabled;
        }
        Mode.SelectionChanged += (_, _) => Update(); Update();
        Check.Click += async (_, _) =>
        {
            Check.IsEnabled = false; Result.Text = "Проверяется TCP-подключение через прокси…";
            try
            {
                var value = profile(); value.FrontProxy = Read(); var app = appSettings();
                FrontProxySettings.Validate(value, app.SocksPort);
                var physical = await Task.Run(() => PhysicalNetwork.Capture(app.PhysicalInterface), lifetime.Token);
                var result = await FrontProxyProbe.CheckAsync(value, physical, app.DirectDns, lifetime.Token, connectVpnEndpoint: true);
                Result.Text = result.Detail;
                if (result.Success && value.FrontProxy.IsLoopback)
                    ProcessPath.Text = FrontProxyRuntime.ResolveLocalProcessPath(value.FrontProxy, []);
            }
            catch (OperationCanceledException) { Result.Text = "Проверка отменена"; }
            catch (Exception error) { Result.Text = ProcessHost.Redact(error.Message); }
            finally { Check.IsEnabled = Mode.SelectedIndex is 1 or 2; }
        };
    }

    public FrontProxySettings Read()
    {
        if (Mode.SelectedIndex is < 0 or > 3) throw new FormatException("Выберите способ подключения к VPN-серверу.");
        var result = JsonSettings.Clone(original);
        if (Mode.SelectedIndex == 0) { result.Mode = FrontProxyMode.Direct; return result; }
        if(Mode.SelectedIndex==3){result.Mode=FrontProxyMode.BuiltInTor;return result;}
        if (!int.TryParse(Port.Text, out int port)) throw new FormatException("Некорректный порт промежуточного прокси.");
        result.Mode = (FrontProxyMode)Mode.SelectedIndex; result.Host = Host.Text.Trim(); result.Port = port;
        result.Username = Username.Text; result.ProcessPath = ProcessPath.Text.Trim();
        if (Password.Password.Length > 0) result.Password = Password.Password;
        if (ClearCredentials.IsChecked == true) result.Username = result.Password = "";
        return result;
    }
    public void Dispose() { if (disposed) return; disposed = true; dialog.Closed -= closed; lifetime.Cancel(); lifetime.Dispose(); }
}
