using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NetCat.Core;
public class SettingsStore
{
    public string Root { get; }
    private readonly string path;
    private readonly string uiPath;
    private readonly string desiredPath;
    private readonly SemaphoreSlim gate = new(1);
    private readonly object stateLock = new();

    public SettingsStore(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetCat");
        Directory.CreateDirectory(Root);
        path = Path.Combine(Root, "settings.dpapi");
        uiPath = Path.Combine(Root, "ui-state.json");
        desiredPath = Path.Combine(Root, "desired-state.json");
    }
    public AppSettings Load()
    {
        if (!File.Exists(path)) return new();
        try { var settings=JsonSerializer.Deserialize<AppSettings>(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser), JsonSettings.Options) ?? new(); SettingsValidation.RepairSelections(settings); return settings; }
        catch (Exception e) { throw new InvalidDataException("Не удалось прочитать настройки. Исходный файл сохранён; автоматический сброс не выполняется.", e); }
    }
    public virtual async Task SaveAsync(AppSettings settings)
    {
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings, JsonSettings.Options)), null, DataProtectionScope.CurrentUser);
        await gate.WaitAsync();
        try { await File.WriteAllBytesAsync(path + ".new", bytes); File.Move(path + ".new", path, true); }
        finally { gate.Release(); }
    }

    public virtual WindowPresentationState LoadPresentationState(bool isAutostart = false)
    {
        if (!File.Exists(uiPath)) return isAutostart ? WindowPresentationState.HiddenToTray : WindowPresentationState.VisibleNormal;
        try
        {
            var text = File.ReadAllText(uiPath).Trim();
            if (Enum.TryParse<WindowPresentationState>(text, true, out var state))
                return (!isAutostart && state == WindowPresentationState.HiddenToTray) ? WindowPresentationState.VisibleNormal : state;
            return isAutostart ? WindowPresentationState.HiddenToTray : WindowPresentationState.VisibleNormal;
        }
        catch
        {
            return isAutostart ? WindowPresentationState.HiddenToTray : WindowPresentationState.VisibleNormal;
        }
    }

    public virtual void SavePresentationState(WindowPresentationState state)
    {
        lock (stateLock)
        {
            try
            {
                var temp = uiPath + ".new";
                File.WriteAllText(temp, state.ToString());
                File.Move(temp, uiPath, true);
            }
            catch { }
        }
    }

    public virtual DesiredRuntimeState LoadDesiredState()
    {
        if (!File.Exists(desiredPath)) return new();
        try
        {
            var text = File.ReadAllText(desiredPath);
            return JsonSerializer.Deserialize<DesiredRuntimeState>(text, JsonSettings.Options) ?? new();
        }
        catch
        {
            return new();
        }
    }

    public virtual void SaveDesiredState(DesiredRuntimeState state)
    {
        lock (stateLock)
        {
            var temp = desiredPath + ".new";
            var json = JsonSerializer.Serialize(state, JsonSettings.Options);
            File.WriteAllText(temp, json);
            File.Move(temp, desiredPath, true);
        }
    }
}
