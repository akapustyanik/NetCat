using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using NetCat.Core;

namespace NetCat.Network;

public sealed record TorTransportRecord(
    string TransportType, // "direct" or "bridges"
    string BridgeMode,    // "None", "Custom", "BundledObfs4"
    string[] Bridges,
    string Origin,        // "custom_settings", "moat_discovery", "cached_confirmed", "verified_bundled", "direct"
    DateTimeOffset VerifiedAtUtc,
    TimeSpan Ttl,
    string NetworkSignature,
    bool HttpsVerified)
{
    public bool IsExpired => DateTimeOffset.UtcNow > VerifiedAtUtc + Ttl;
}

public static class TorTransportCache
{
    private static readonly byte[] Entropy = "NetCat.Tor.TransportCache.v1"u8.ToArray();
    private const string FileName = "last-transport.dpapi";
    private const string MoatCandidatesFileName = "moat-candidates.dpapi";

    public static string ComputeSignature(NetworkSnapshot? network)
    {
        if (network == null) return string.Empty;
        var raw = $"{network.Name}|{network.DefaultRoute}|{network.Dns}";
        var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    public static void Save(string root, TorTransportRecord record)
    {
        try
        {
            var dataFolder = Path.Combine(root, "data");
            PrivateFiles.ProtectDirectory(dataFolder);
            var json = JsonSerializer.SerializeToUtf8Bytes(record, JsonSettings.Options);
            byte[] payload;
            if (OperatingSystem.IsWindows())
            {
                payload = ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser);
            }
            else
            {
                payload = json;
            }

            var target = Path.Combine(dataFolder, FileName);
            var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, payload);
            File.Move(temp, target, overwrite: true);

            var legacy = Path.Combine(dataFolder, "last-successful-transport.txt");
            if (File.Exists(legacy))
            {
                try { File.Delete(legacy); } catch { }
            }
        }
        catch { }
    }

    public static TorTransportRecord? Load(string root, NetworkSnapshot? network = null)
    {
        try
        {
            var file = Path.Combine(root, "data", FileName);
            if (!File.Exists(file))
            {
                var legacy = Path.Combine(root, "data", "last-successful-transport.txt");
                if (File.Exists(legacy))
                {
                    var text = File.ReadAllText(legacy).Trim();
                    if (text == "direct")
                        return new TorTransportRecord("direct", "None", [], "legacy_direct", DateTimeOffset.UtcNow, TimeSpan.FromDays(1), "", true);
                }
                return null;
            }

            var bytes = File.ReadAllBytes(file);
            byte[] json;
            if (OperatingSystem.IsWindows())
            {
                json = ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
            }
            else
            {
                json = bytes;
            }

            var record = JsonSerializer.Deserialize<TorTransportRecord>(json, JsonSettings.Options);
            if (record == null || record.IsExpired)
            {
                Delete(root);
                return null;
            }

            if (!record.HttpsVerified)
            {
                Delete(root);
                return null;
            }

            if (network != null && !string.IsNullOrEmpty(record.NetworkSignature))
            {
                var expectedSig = ComputeSignature(network);
                if (!string.Equals(record.NetworkSignature, expectedSig, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
            }

            if (record.Bridges.Length > 0)
            {
                try
                {
                    _ = TorOptions.BridgeLines(new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = string.Join("\n", record.Bridges) });
                }
                catch
                {
                    Delete(root);
                    return null;
                }
            }

            return record;
        }
        catch
        {
            Delete(root);
            return null;
        }
    }

    public static void Delete(string root)
    {
        try
        {
            var file = Path.Combine(root, "data", FileName);
            if (File.Exists(file)) File.Delete(file);
            var moatFile = Path.Combine(root, "data", MoatCandidatesFileName);
            if (File.Exists(moatFile)) File.Delete(moatFile);
            var legacy = Path.Combine(root, "data", "last-successful-transport.txt");
            if (File.Exists(legacy)) File.Delete(legacy);
        }
        catch { }
    }

    public static void SaveMoatCandidates(string root, NetworkSnapshot? network, string[] bridges)
    {
        if (bridges.Length == 0) return;
        try
        {
            var validated = TorOptions.BridgeLines(new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = string.Join("\n", bridges) });
            if (validated.Length == 0) return;
            var dataFolder = Path.Combine(root, "data");
            PrivateFiles.ProtectDirectory(dataFolder);
            var record = new TorTransportRecord("bridges", "MoatObfs4", validated, "moat_over_tor", DateTimeOffset.UtcNow, TimeSpan.FromDays(1), ComputeSignature(network), false);
            var json = JsonSerializer.SerializeToUtf8Bytes(record, JsonSettings.Options);
            byte[] payload = OperatingSystem.IsWindows() ? ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser) : json;
            var target = Path.Combine(dataFolder, MoatCandidatesFileName);
            var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, payload);
            File.Move(temp, target, overwrite: true);
        }
        catch { }
    }

    public static string[] ConsumeMoatCandidates(string root, NetworkSnapshot? network)
    {
        var file = Path.Combine(root, "data", MoatCandidatesFileName);
        if (!File.Exists(file)) return [];
        try
        {
            var bytes = File.ReadAllBytes(file);
            try { File.Delete(file); } catch { }
            byte[] json = OperatingSystem.IsWindows() ? ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser) : bytes;
            var record = JsonSerializer.Deserialize<TorTransportRecord>(json, JsonSettings.Options);
            if (record == null || record.IsExpired || record.Bridges.Length == 0) return [];
            if (network != null && !string.IsNullOrEmpty(record.NetworkSignature) &&
                !string.Equals(record.NetworkSignature, ComputeSignature(network), StringComparison.OrdinalIgnoreCase))
                return [];
            return TorOptions.BridgeLines(new TorOptions { BridgeMode = TorBridgeMode.Custom, Bridges = string.Join("\n", record.Bridges) });
        }
        catch
        {
            try { if (File.Exists(file)) File.Delete(file); } catch { }
            return [];
        }
    }
}
