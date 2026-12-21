using System.Text.RegularExpressions;
using NetCat.Core;

namespace NetCat.Engine;
public static class ZapretArguments
{
    public static string ResolveExecutableName(string batch)
    {
        var text = File.ReadAllText(batch);
        var marker = Regex.Match(text, @"(?i)""%BIN%(winws2?\.exe)""");
        if (!marker.Success) throw new InvalidDataException("В стратегии не найден запуск winws.exe.");
        return marker.Groups[1].Value;
    }

    public static string ResolveExecutablePath(string zapretRoot, string? batch = null)
    {
        var binDir = Path.Combine(zapretRoot, "bin");
        if (!string.IsNullOrWhiteSpace(batch) && File.Exists(batch))
        {
            var exeName = ResolveExecutableName(batch);
            var resolved = Path.Combine(binDir, exeName);
            if (!File.Exists(resolved)) throw new FileNotFoundException("Не найден исполняемый файл Zapret.", resolved);
            return resolved;
        }
        var v2 = Path.Combine(binDir, "winws2.exe");
        var v1 = Path.Combine(binDir, "winws.exe");
        if (File.Exists(v2) && !File.Exists(v1)) return v2;
        if (File.Exists(v1)) return v1;
        if (File.Exists(v2)) return v2;
        throw new FileNotFoundException("Не найден исполняемый файл Zapret.", v1);
    }

    public static string[] Build(string batch, string root, string scenarioHosts, bool youtube, bool discord, int? physicalInterface = null)
    {
        if (!youtube && !discord) throw new InvalidOperationException("Нет сервисов, направленных через Zapret.");
        var text = File.ReadAllText(batch);
        var marker = Regex.Match(text, @"(?i)""%BIN%(winws2?\.exe)""");
        if (!marker.Success) throw new InvalidDataException("В стратегии не найден запуск winws.exe.");
        bool isWinws2 = marker.Groups[1].Value.Equals("winws2.exe", StringComparison.OrdinalIgnoreCase);

        // Upstream zapret 2.0 batch files place blank lines after trailing ^ continuations.
        text = Regex.Replace(text[(marker.Index + marker.Length)..], @"\^[ \t]*\r?\n(?:[ \t]*\r?\n)*", " ").Split('\n')[0];
        var binDir = Path.Combine(root, "bin") + Path.DirectorySeparatorChar;
        var listsDir = Path.Combine(root, "lists") + Path.DirectorySeparatorChar;
        var luaDir = Path.Combine(root, "lua") + Path.DirectorySeparatorChar;

        text = text
            .Replace("%BIN%", binDir, StringComparison.OrdinalIgnoreCase)
            .Replace("%LISTS%", listsDir, StringComparison.OrdinalIgnoreCase)
            .Replace("%LUA%", luaDir, StringComparison.OrdinalIgnoreCase);

        if (isWinws2)
        {
            text = ExpandYoutubeWsVariables(text, root, luaDir, youtube);
        }

        var args = new List<string>();
        if (isWinws2)
        {
            args.Add("--wf-tcp-out=80,443,2053,2083,2087,2096,8443");
            args.Add("--wf-udp-out=" + (discord ? "443,19294-19344,50000-50100" : "443"));
        }
        else
        {
            args.Add("--wf-tcp=80,443,2053,2083,2087,2096,8443");
            args.Add("--wf-udp=" + (discord ? "443,19294-19344,50000-50100" : "443"));
        }
        // Intercept the physical leg only. Desynchronizing ClientHello on the TUN leg
        // can prevent sing-box from sniffing/routing it, including traffic destined for VPN.
        if (physicalInterface.HasValue)
        {
            if (physicalInterface.Value <= 0) throw new ArgumentOutOfRangeException(nameof(physicalInterface));
            args.Add("--wf-iface=" + physicalInterface.Value);
        }
        var selected = (youtube ? ServiceDomains.YouTube : []).Concat(discord ? ServiceDomains.Discord : []).ToArray();
        var groups = Regex.Split(text, @"\s+--new\s+");
        var templates = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var pendingProfiles = new List<(string? TemplateName, List<string> Tokens)>();
        bool addedGlobalHeader = false;
        int activeCount = 0;

        for (int gIndex = 0; gIndex < groups.Length; gIndex++)
        {
            var group = groups[gIndex];
            if (group.Contains("--filter-tcp=%GameFilter") || group.Contains("--filter-udp=%GameFilter")) continue;
            bool voice = group.Contains("--filter-l7=discord,stun");
            if (voice && !discord) continue;
            // Batch escapes ! as ^!; native argv must receive ! (the built-in TLS payload), not a filename ^!.
            var tokens = Regex.Matches(group, "(?:[^\\s\"]+|\"[^\"]*\")+")
                .Select(m => m.Value.Replace("\"", "").Replace("^!", "!", StringComparison.Ordinal))
                .ToList();

            bool keepWfExtra = isWinws2;
            tokens.RemoveAll(t => t.StartsWith("--wf-", StringComparison.OrdinalIgnoreCase) &&
                (!keepWfExtra || t.StartsWith("--wf-tcp-in", StringComparison.OrdinalIgnoreCase) ||
                 t.StartsWith("--wf-tcp-out", StringComparison.OrdinalIgnoreCase) ||
                 t.StartsWith("--wf-tcp=", StringComparison.OrdinalIgnoreCase) ||
                 t.StartsWith("--wf-udp-in", StringComparison.OrdinalIgnoreCase) ||
                 t.StartsWith("--wf-udp-out", StringComparison.OrdinalIgnoreCase) ||
                 t.StartsWith("--wf-udp=", StringComparison.OrdinalIgnoreCase) ||
                 t.StartsWith("--wf-iface", StringComparison.OrdinalIgnoreCase) ||
                 t.StartsWith("--wf-l3", StringComparison.OrdinalIgnoreCase) ||
                 t.StartsWith("--wf-raw", StringComparison.OrdinalIgnoreCase)));

            // Remove unexpanded game filter filter args if left in group.
            if (tokens.Count == 0) continue;
            if (tokens.Any(t => t.Contains('%'))) throw new InvalidDataException("Неизвестная переменная в стратегии; автоматическое выполнение BAT запрещено.");

            // Upstream service.bat creates optional user lists on first launch. NetCat never runs that batch.
            tokens.RemoveAll(t => (t.StartsWith("--hostlist-exclude=") || t.StartsWith("--ipset-exclude=")) && t.EndsWith("-user.txt", StringComparison.OrdinalIgnoreCase) && !File.Exists(t[(t.IndexOf('=') + 1)..]));

            if (isWinws2 && gIndex == 0 && !tokens.Any(t =>
                t.StartsWith("--filter-", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("--template=", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("--hostlist", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("--ipset", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("--name=", StringComparison.OrdinalIgnoreCase)))
            {
                args.AddRange(tokens);
                addedGlobalHeader = true;
                continue;
            }

            // In winws2 batches, --lua-init=.../--blob=... in Group 0 may appear immediately before the first --template= without an intervening --new.
            if (isWinws2 && gIndex == 0 && !addedGlobalHeader)
            {
                var templateStart = tokens.FindIndex(t =>
                    t.StartsWith("--template=", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("--name=", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith("--filter-", StringComparison.OrdinalIgnoreCase));
                if (templateStart > 0)
                {
                    args.AddRange(tokens.Take(templateStart));
                    tokens.RemoveRange(0, templateStart);
                    addedGlobalHeader = true;
                }
            }

            if (tokens.Count == 0) continue;

            var templateToken = tokens.FirstOrDefault(t => t.StartsWith("--template=", StringComparison.OrdinalIgnoreCase));
            if (templateToken != null)
            {
                var name = templateToken[(templateToken.IndexOf('=') + 1)..];
                templates[name] = tokens;
                pendingProfiles.Add((name, tokens));
                continue;
            }

            // Positive host lists in winws are ORed, not ANDed. Replacing all of them
            // with the scenario list makes the earlier Google profile steal Discord.
            // Intersect each original profile separately, keeping profile order and IP filters.
            var includes = tokens.Where(t => t.StartsWith("--hostlist=") || t.StartsWith("--hostlist-domains=")).ToArray();
            if (includes.Length > 0)
            {
                var original = new List<string>();
                foreach (var include in includes)
                {
                    var value = include[(include.IndexOf('=') + 1)..];
                    if (include.StartsWith("--hostlist-domains=")) original.AddRange(value.Split(','));
                    else if (File.Exists(value)) original.AddRange(File.ReadLines(value));
                    else if (!value.EndsWith("-user.txt", StringComparison.OrdinalIgnoreCase))
                        throw new FileNotFoundException("Не найден список доменов стратегии Zapret.", value);
                }
                var hosts = IntersectHosts(original, selected);
                if (hosts.Length == 0) continue; // An empty winws hostlist would match everything.
                tokens.RemoveAll(t => t.StartsWith("--hostlist=") || t.StartsWith("--hostlist-domains="));
                tokens.Add("--hostlist-domains=" + string.Join(',', hosts));
            }
            else if (!voice) tokens.Add("--hostlist=" + scenarioHosts);

            activeCount++;
            pendingProfiles.Add((null, tokens));
        }

        if (activeCount == 0) throw new InvalidDataException("В стратегии нет фильтров для выбранного сценария.");

        var requiredTemplates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (templates.Count > 0)
        {
            var queue = new Queue<string>();
            foreach (var profile in pendingProfiles.Where(p => p.TemplateName == null))
            {
                foreach (var import in profile.Tokens.Where(t => t.StartsWith("--import=", StringComparison.OrdinalIgnoreCase)))
                    queue.Enqueue(import[(import.IndexOf('=') + 1)..]);
            }
            while (queue.Count > 0)
            {
                var name = queue.Dequeue();
                if (!requiredTemplates.Add(name)) continue;
                if (templates.TryGetValue(name, out var templateTokens))
                {
                    foreach (var import in templateTokens.Where(t => t.StartsWith("--import=", StringComparison.OrdinalIgnoreCase)))
                        queue.Enqueue(import[(import.IndexOf('=') + 1)..]);
                }
            }
        }

        int emittedProfiles = 0;
        foreach (var profile in pendingProfiles)
        {
            if (profile.TemplateName != null && !requiredTemplates.Contains(profile.TemplateName)) continue;
            if (emittedProfiles++ > 0) args.Add("--new");
            args.AddRange(profile.Tokens);
        }

        return args.ToArray();
    }

    private static string ExpandYoutubeWsVariables(string text, string root, string luaDir, bool youtube)
    {
        var hasOptions = text.Contains("%YoutubeWSOptions%", StringComparison.OrdinalIgnoreCase);
        var hasProfile = text.Contains("%YoutubeWSProfile%", StringComparison.OrdinalIgnoreCase);
        if (!hasOptions && !hasProfile) return text;

        var compensate = Path.Combine(luaDir, "wssize-compensate.lua");
        var retry = Path.Combine(luaDir, "wssize-retry.lua");
        string options = "";
        string profile = "";

        if (youtube && File.Exists(compensate) && File.Exists(retry))
        {
            var requestedMode = "ws-disorder";
            var flagFile = Path.Combine(root, "utils", "youtube_ws.enabled");
            if (File.Exists(flagFile))
            {
                foreach (var line in File.ReadLines(flagFile))
                {
                    var m = Regex.Match(line.Trim(), @"^mode=([a-zA-Z0-9-]+)$");
                    if (m.Success) { requestedMode = m.Groups[1].Value; break; }
                }
            }

            (string Actions, string Extra)? modeSpec = requestedMode.ToLowerInvariant() switch
            {
                "disabled" => null,
                "ws-fake" => ("--lua-desync=fake:blob=gz:tcp_seq=-10000:tcp_ack=-66000:ip_id=zero:repeats=5 --lua-desync=multidisorder:pos=1,midsld:ip_id=zero", "--blob=gz:0x00000000"),
                "ws-disorder2" => ("--lua-desync=multidisorder:pos=1,sld+2,midsld+2,endhost-3:ip_id=zero", ""),
                _ => ("--lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero", "")
            };

            if (modeSpec is { } spec)
            {
                options = $"--wf-tcp-empty=1 --ipcache-hostname=1 --lua-init=@\"{compensate}\" --lua-init=@\"{retry}\"" +
                    (string.IsNullOrEmpty(spec.Extra) ? "" : " " + spec.Extra);
                profile = $"--name=GooglevideoWS --filter-tcp=443 --hostlist-domains=googlevideo.com --payload=all --in-range=-s1 --lua-desync=wssize_first_retry --lua-desync=wssize_compensate --in-range=x --lua-desync=wssize:wsize=1:scale=1 --payload=tls_client_hello {spec.Actions} --new";
            }
        }

        return text
            .Replace("%YoutubeWSOptions%", options, StringComparison.OrdinalIgnoreCase)
            .Replace("%YoutubeWSProfile%", profile, StringComparison.OrdinalIgnoreCase);
    }

    private static string[] IntersectHosts(IEnumerable<string> original, IEnumerable<string> selected)
    {
        static bool Within(string host, string suffix) => host.Equals(suffix, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in original)
        {
            var entry = line.Trim();
            if (entry.Length == 0 || entry.StartsWith('#')) continue;
            var exact = entry.StartsWith('^'); var host = entry.TrimStart('^');
            foreach (var domain in selected)
            {
                if (Within(host, domain)) result.Add(entry);
                else if (!exact && Within(domain, host)) result.Add(domain);
            }
        }
        return result.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
