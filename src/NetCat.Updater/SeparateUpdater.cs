using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace NetCat.Updater;

public sealed record UpdaterAsset(int Protocol, string Version, string Name, string Sha256, long Size);

public static class SeparateUpdater
{
    public const int Protocol = 1;
    internal const string StagedName = "NetCat.Update.exe";
    private const long MaximumBytes = 160L * 1024 * 1024;
    private const string HistoryPath = "metadata/last-approved-updater.json";

    public static void ValidateAsset(UpdaterAsset asset, string? minimum)
    {
        if (asset.Protocol != Protocol || !ReleaseTrust.IsReleaseVersion(asset.Version) ||
            asset.Name != $"NetCat.Updater-v{asset.Version}-win-x64.exe" ||
            !Regex.IsMatch(asset.Sha256 ?? "", @"\A[0-9a-fA-F]{64}\z") ||
            asset.Size is <= 0 or > MaximumBytes ||
            minimum is not null && ModuleUpdater.IsNewer(minimum, asset.Version))
            throw new InvalidDataException("Недопустимый пакет отдельного обновлятора NetCat.");
    }

    internal static async Task StageAsync(HttpClient client, string stage, string packageUrl, UpdaterAsset asset, CancellationToken ct)
    {
        var path = PortableUpdate.SafePath(stage, StagedName);
        using var response = await client.GetAsync(new Uri(new Uri(packageUrl), asset.Name), HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != asset.Size)
            throw new InvalidDataException("Размер обновлятора не соответствует манифесту.");
        await using (var input = await response.Content.ReadAsStreamAsync(ct))
        await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await PackageLimits.CopyAsync(input, output, asset.Size, ct, expected: asset.Size);
            output.Flush(true);
        }
        using var lease = Acquire(Environment.ProcessPath!, path, asset);
    }

    internal static FileStream Acquire(string original, string executable, UpdaterAsset asset)
    {
        NetCat.Engine.ModuleIntegrity.CheckPath(executable);
        var lease = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (lease.Length != asset.Size || !Convert.ToHexString(SHA256.HashData(lease)).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase) ||
                FileVersionInfo.GetVersionInfo(executable).ProductVersion?.Split('+')[0] != asset.Version)
                throw new InvalidDataException("Обновлятор не соответствует подписанному манифесту.");
            PublisherTrust.RequireSamePublisher(original, executable);
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }

    internal static void RequireMonotonicVersion(string root, UpdaterAsset asset)
    {
        var path = PortableUpdate.SafePath(root, HistoryPath);
        if (!File.Exists(path)) return;
        var last = JsonSerializer.Deserialize<UpdaterAsset>(File.ReadAllText(path)) ?? throw new InvalidDataException("Пустая история обновлятора.");
        ValidateAsset(last, null);
        if (ModuleUpdater.IsNewer(last.Version, asset.Version) ||
            last.Version == asset.Version && !last.Sha256.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Версия обновлятора понижена или повторно подписана с другим содержимым.");
    }

    internal static void RememberApprovedVersion(string root, UpdaterAsset asset)
    {
        RequireMonotonicVersion(root, asset);
        var path = PortableUpdate.SafePath(root, HistoryPath);
        var next = PortableUpdate.SafePath(root, HistoryPath + ".netcat-new");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, asset);
            stream.Flush(true);
        }
        File.Move(next, path, true);
    }
}
