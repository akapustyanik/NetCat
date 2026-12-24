using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace NetCat.Engine;

public static class PackageStagingValidator
{
    public const string TrustedCertifiCacertSha256 = "9CC2A774B5198DCFF14D9BE1E66091F538975D867CE029A96BCE15A55DFD730F";
    public const string TrustedCertifiRelativePath = "modules/tg-runtime/Lib/site-packages/certifi/cacert.pem";

    public static readonly HashSet<string> AllowedRootFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "NetCat.exe",
        "NetCat.dll",
        "NetCat-Publisher.cer",
        "README.md",
        "THIRD_PARTY_NOTICES.md",
        "RELEASE_NOTES.md",
        "modules.lock.json",
        "modules/modules.lock.json",
        "metadata/release-manifest.json",
        "metadata/release-manifest.sig",
        "metadata/installed.json"
    };

    private static readonly Lazy<HashSet<string>> _approvedComponentsLazy = new(LoadApprovedComponents);

    public static IReadOnlySet<string> ApprovedComponentFiles => _approvedComponentsLazy.Value;

    private static HashSet<string> LoadApprovedComponents()
    {
        using var stream = typeof(PackageStagingValidator).Assembly.GetManifestResourceStream("NetCat.PackageComponentAllowlist");
        if (stream != null)
        {
            var list = JsonSerializer.Deserialize<List<string>>(stream);
            if (list != null && list.Count > 0)
                return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
        }

        var probePaths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "PackageComponentAllowlist.json"),
            Path.Combine(AppContext.BaseDirectory, "../../../../../src/NetCat.Engine/PackageComponentAllowlist.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "src/NetCat.Engine/PackageComponentAllowlist.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "PackageComponentAllowlist.json")
        };

        foreach (var probePath in probePaths)
        {
            if (File.Exists(probePath))
            {
                var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(probePath));
                if (list != null && list.Count > 0)
                    return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
            }
        }

        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly string[] ForbiddenNameSubstrings =
    [
        "secret", "private", "NetCat-Key-Backup", "settings.dpapi",
        "desired-state.json", "profiles.json", "tor-bridges.txt",
        "resource-diagnostics", "credentials.json", "account.txt", "token", "password"
    ];

    private static readonly string[] ForbiddenExtensions =
    [
        ".key", ".pfx", ".dpapi", ".corrupt", ".restore", ".bak", ".pdb", ".trx", ".tmp"
    ];

    private static readonly HashSet<string> AllowedExtensionlessFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "LICENSE", "geoip", "geoip6", "torrc-defaults", "METADATA", "RECORD", "WHEEL"
    };

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".json", ".dat", ".cer", ".md", ".txt",
        ".pyd", ".py", ".pyc", ".zip", ".ico", ".png", ".pem", ".xml", ".config",
        ".sys", ".bat", ".ps1", ".vbs", ".reg", ".cat", "._pth", ".typed", ".h",
        ".pyi", ".apache", ".bsd", ".cfg", ".sig", ".bin", ".backup", ".enabled"
    };

    public static void Validate(string stagingPath, IReadOnlySet<string>? explicitAllowlist = null)
        => Validate(stagingPath, explicitAllowlist, ApprovedComponentFiles);

    internal static void Validate(string stagingPath, IReadOnlySet<string>? explicitAllowlist, IReadOnlySet<string> approved)
    {
        // SEC-2c: an empty inventory is a loader failure — fail closed, never silently degrade to root files only.
        if (approved.Count == 0)
            throw new InvalidDataException("Инвентарь одобренных файлов компонента пуст: проверка пакета не выполнялась бы.");

        if (!Directory.Exists(stagingPath))
            throw new DirectoryNotFoundException($"Staging directory does not exist: {stagingPath}");

        var dirInfo = new DirectoryInfo(stagingPath);
        if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Staging root directory must not be a reparse point (symlink/junction).");

        foreach (var subDir in Directory.GetDirectories(stagingPath, "*", SearchOption.AllDirectories))
        {
            var subInfo = new DirectoryInfo(subDir);
            if ((subInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Directory '{subDir}' rejected: reparse point / junction detected.");
        }

        var files = Directory.GetFiles(stagingPath, "*", SearchOption.AllDirectories);
        var seenRelative = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var fileInfo = new FileInfo(file);
            if ((fileInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"File '{file}' rejected: reparse point / symlink detected.");

            var relativePath = Path.GetRelativePath(stagingPath, file).Replace('\\', '/');

            if (relativePath.StartsWith('/') || relativePath.StartsWith("../") || relativePath.Contains("/../"))
                throw new InvalidDataException($"File '{file}' rejected: path traversal detected in relative path '{relativePath}'.");

            if (!seenRelative.Add(relativePath))
                throw new InvalidDataException($"Duplicate path detected: '{relativePath}'.");

            var fileName = Path.GetFileName(file);
            var ext = Path.GetExtension(file);

            // 1. Forbidden extension check
            foreach (var forbiddenExt in ForbiddenExtensions)
            {
                if (fileName.EndsWith(forbiddenExt, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Staged file '{relativePath}' rejected: forbidden extension '{forbiddenExt}'.");
            }

            // 2. Forbidden name pattern check
            foreach (var pattern in ForbiddenNameSubstrings)
            {
                if (fileName.Contains(pattern, StringComparison.OrdinalIgnoreCase) || relativePath.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Staged file '{relativePath}' rejected: contains forbidden pattern '{pattern}'.");
            }

            // 3. PEM certificate policy: only trusted certifi/cacert.pem with verified hash is permitted
            if (ext.Equals(".pem", StringComparison.OrdinalIgnoreCase))
            {
                if (!relativePath.EndsWith(TrustedCertifiRelativePath, StringComparison.OrdinalIgnoreCase) &&
                    !relativePath.EndsWith("certifi/cacert.pem", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Staged file '{relativePath}' rejected: unauthorized PEM certificate.");
                }

                var pemHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
                if (!pemHash.Equals(TrustedCertifiCacertSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Staged certificate '{relativePath}' hash '{pemHash}' does not match trusted certifi CA hash.");
                }
            }

            // 4. Staging allowlist check (extensions)
            if (!AllowedExtensions.Contains(ext) && !(string.IsNullOrEmpty(ext) && AllowedExtensionlessFiles.Contains(fileName)))
            {
                throw new InvalidDataException($"Staged file '{relativePath}' rejected: extension '{ext}' is not in package allowlist.");
            }

            // 5. Verification against independent approved inventory & explicit allowlist
            var isRootFile = AllowedRootFiles.Contains(relativePath);
            var isApprovedComponent = approved.Contains(relativePath);

            if (!isRootFile && !isApprovedComponent)
            {
                throw new InvalidDataException($"Staged file '{relativePath}' rejected: file is not in approved package inventory.");
            }

            if (explicitAllowlist != null && !explicitAllowlist.Contains(relativePath))
            {
                throw new InvalidDataException($"Staged file '{relativePath}' rejected: file is not declared in release manifest allowlist.");
            }

            // 6. Special validation for metadata/installed.json
            if (relativePath.Equals("metadata/installed.json", StringComparison.OrdinalIgnoreCase))
            {
                if (fileInfo.Length > 16384)
                    throw new InvalidDataException("metadata/installed.json exceeds maximum allowed size (16KB).");
                try
                {
                    using var installedDoc = JsonDocument.Parse(File.ReadAllBytes(file));
                    if (installedDoc.RootElement.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("metadata/installed.json must be a JSON object.");
                    if (!installedDoc.RootElement.TryGetProperty("netcat", out var netcatVer) || string.IsNullOrWhiteSpace(netcatVer.GetString()))
                        throw new InvalidDataException("metadata/installed.json must define a non-empty 'netcat' version.");
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException("metadata/installed.json is not valid JSON.", ex);
                }
            }

            // 7. Special validation for RELEASE_NOTES.md
            if (relativePath.Equals("RELEASE_NOTES.md", StringComparison.OrdinalIgnoreCase))
            {
                if (fileInfo.Length > 65536)
                    throw new InvalidDataException("RELEASE_NOTES.md exceeds maximum allowed size (64KB).");
            }
        }
    }

    public static HashSet<string> BuildTrustedAllowlist(string stagingPath)
        => BuildTrustedAllowlist(stagingPath, ApprovedComponentFiles);

    internal static HashSet<string> BuildTrustedAllowlist(string stagingPath, IReadOnlySet<string> approved)
    {
        if (approved.Count == 0)
            throw new InvalidDataException("Инвентарь одобренных файлов компонента пуст: манифест не проверен.");

        var manifestPath = Path.Combine(stagingPath, "metadata", "release-manifest.json");
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("release-manifest.json not found in staging metadata folder.", manifestPath);

        using var doc = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        var allowlist = new HashSet<string>(AllowedRootFiles, StringComparer.OrdinalIgnoreCase);

        if (doc.RootElement.TryGetProperty("Components", out var components) && components.ValueKind == JsonValueKind.Array)
        {
            foreach (var comp in components.EnumerateArray())
            {
                if (comp.TryGetProperty("Files", out var compFiles) && compFiles.ValueKind == JsonValueKind.Array)
                {
                    foreach (var f in compFiles.EnumerateArray())
                    {
                        if (f.TryGetProperty("Path", out var p))
                        {
                            var rel = p.GetString();
                            if (!string.IsNullOrWhiteSpace(rel))
                            {
                                var normalized = rel.Replace('\\', '/');
                                if (!approved.Contains(normalized) && !AllowedRootFiles.Contains(normalized))
                                    throw new InvalidDataException($"Manifest declares unapproved component file: '{normalized}'.");
                                allowlist.Add(normalized);
                            }
                        }
                    }
                }
            }
        }

        return allowlist;
    }
}
