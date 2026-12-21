using System.Text;
using System.Text.RegularExpressions;
using NetCat.Core;

namespace NetCat.Updater;
public sealed partial class ModuleUpdater
{
    private async Task<ModuleRelease> CheckTorAsync(HttpClient client,CancellationToken ct)
    {
        // Discovery never authorizes unsigned upstream files. Installation
        // requires a NetCat Ed25519 component package attesting to official PGP.
        var bytes=await ReleaseTrust.DownloadAsync(client,"https://download.torproject.org/tor/",1024*1024,ct);
        var page=Encoding.UTF8.GetString(bytes);
        var core=Regex.Match(page,@"(?i)Tor\s+(0\.[0-9]+\.[0-9]+\.[0-9]+)");
        var bundle=Regex.Match(page,@"https://dist\.torproject\.org/torbrowser/([0-9.]+)/tor-expert-bundle-windows-x86_64-\1\.tar\.gz");
        if(!core.Success||!bundle.Success)throw new InvalidDataException("Не найден официальный стабильный Tor Expert Bundle Windows x64.");
        var release=new ModuleRelease("tor","torproject/tor",core.Groups[1].Value,
            $"tor-expert-bundle-windows-x86_64-{bundle.Groups[1].Value}.tar.gz",bundle.Value,"");
        return await AuthorizeComponentAsync(release,ct);
    }
}
