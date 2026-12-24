using System.Security.Cryptography;
using System.Text.Json;

namespace NetCat.Engine;

public sealed record TorBundleManifest(int Schema,string Version,string BundleVersion,string ArchiveSha256,
    string SigningPrimaryFingerprint,string Source,Dictionary<string,string> Files);

public static class TorBundleTrust
{
    private static readonly TorBundleManifest pinned = Load("NetCat.TrustedTor");
    private static readonly TorBundleManifest previous = Load("NetCat.PreviousTrustedTor");
    public static TorBundleManifest Manifest => pinned with { Files=new(pinned.Files,StringComparer.Ordinal) };
    private static TorBundleManifest Load(string resource)
    {
        using var stream=typeof(TorBundleTrust).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException("В сборке отсутствует проверенный inventory Tor.");
        var manifest=JsonSerializer.Deserialize<TorBundleManifest>(stream) ?? throw new InvalidDataException("Некорректный inventory Tor.");
        if(manifest.Schema!=1||manifest.SigningPrimaryFingerprint!="EF6E286DDA85EA2A4BA7DE684E2C6E8793298290"||manifest.Files.Count==0)
            throw new InvalidDataException("Неизвестная цепочка доверия Tor.");
        return manifest;
    }
    public static TorBundleManifest Describe(string folder)
    {
        var component=ComponentTrust.Read(folder,"tor");
        if (component == null)
        {
            // A portable update may preserve a pinned older bundle. Pick its exact
            // embedded inventory, then Acquire checks every file against that inventory.
            var executable = Path.Combine(folder, "tor.exe");
            ModuleIntegrity.CheckPath(executable);
            if (File.Exists(executable))
            {
                using var file = File.OpenRead(executable);
                var hash = Convert.ToHexString(SHA256.HashData(file));
                if (hash == previous.Files["tor.exe"])
                    return previous with { Files = new(previous.Files, StringComparer.Ordinal) };
            }
            return Manifest;
        }
        ComponentTrust.VerifyFiles(folder,component);
        var provenance=JsonSerializer.Deserialize<TorBundleManifest>(File.ReadAllText(Path.Combine(folder,"tor-official.json")))
            ??throw new InvalidDataException("Нет подтверждения официального источника Tor.");
        if(provenance.Schema!=1||provenance.Version!=component.Version||provenance.SigningPrimaryFingerprint!=pinned.SigningPrimaryFingerprint||
           !System.Text.RegularExpressions.Regex.IsMatch(provenance.ArchiveSha256??"","^[A-Fa-f0-9]{64}$")||
           !System.Text.RegularExpressions.Regex.IsMatch(provenance.BundleVersion??"",@"^[0-9]+(?:\.[0-9]+){1,3}$")||
           provenance.Source!=$"https://dist.torproject.org/torbrowser/{provenance.BundleVersion}/tor-expert-bundle-windows-x86_64-{provenance.BundleVersion}.tar.gz"||
           provenance.Files==null||!provenance.Files.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(component.Files.Keys.Where(k=>k!="tor-official.json"))||
           provenance.Files.Any(item=>!component.Files.TryGetValue(item.Key,out var hash)||!hash.Equals(item.Value,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Подтверждение официального пакета Tor не связано с подписью издателя.");
        return provenance;
    }
    public static IDisposable Acquire(string folder)
    {
        ModuleIntegrity.CheckPath(folder);
        var authorized=Describe(folder);
        var component=ComponentTrust.Read(folder,"tor");
        var expected=component?.Files??authorized.Files;
        var files=ModuleIntegrity.SafeFiles(folder).ToArray();
        var actual=files.Select(p=>Path.GetRelativePath(folder,p).Replace('\\','/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        actual.Remove("netcat-source.json");actual.Remove(ComponentTrust.ManifestName);actual.Remove(ComponentTrust.SignatureName);
        if(!actual.SetEquals(expected.Keys))throw new InvalidDataException("Состав автономного Tor изменён. Нужен проверенный пакет NetCat.");
        var handles=new List<FileStream>();
        try
        {
            foreach(var item in expected)
            {
                var path=Path.GetFullPath(Path.Combine(folder,item.Key));
                if(!path.StartsWith(Path.GetFullPath(folder)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Путь Tor вне пакета.");
                ModuleIntegrity.CheckPath(path);
                var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);handles.Add(file);
                if(!Convert.ToHexString(SHA256.HashData(file)).Equals(item.Value,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Не совпадает проверенный SHA-256 ресурса Tor.");
            }
            return new Lease(handles);
        }
        catch{foreach(var handle in handles)handle.Dispose();throw;}
    }
    private sealed class Lease(List<FileStream> handles):IDisposable
    {public void Dispose(){foreach(var handle in handles)handle.Dispose();}}
    public static string[] ProcessPaths(string modules)
    {
        var root=Path.Combine(modules,"tor");
        if(!Directory.Exists(root))return [];
        using var verified=Acquire(root);
        return new[]{"tor.exe","pluggable_transports/lyrebird.exe","pluggable_transports/conjure-client.exe","pluggable_transports/webtunnel-client.exe"}
            .Where(p=>File.Exists(Path.Combine(root,p))).Select(p=>Path.GetFullPath(Path.Combine(root,p))).ToArray();
    }
}
