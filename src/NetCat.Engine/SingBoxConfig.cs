using System.Text.Json.Nodes;
using NetCat.Core;

namespace NetCat.Engine;
public static class SingBoxConfig
{
    public static JsonArray Array(IEnumerable<string> values) => new(values.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray());
    private static JsonObject Route(JsonObject match, string target) { match["action"] = target == "block" ? "reject" : "route"; if (target != "block") match["outbound"] = target; return match; }
    private static JsonObject Dns(JsonObject match, string server, string? strategy = null)
    {
        match["action"] = server == "block" ? "reject" : "route";
        if (server != "block") match["server"] = server;
        if (server == "dns-openvpn") match["disable_cache"] = true;
        if (strategy == "ipv4_only") match["_ipv4_only"] = true;
        return match;
    }
    public static JsonObject Build(AppSettings s, NetworkSnapshot physical, Profile? main, OpenVpnLink? ovpn, bool tun, int? port = null, int? xrayPort = null, bool zapretRunning = true, int? latencyPort = null, int healthSourcePort = 0, string? geodataDirectory = null, OpenVpnGateway? openVpnGateway = null, string? tunStack = null, bool priorityEnabled = false, int bulkReturnPort = 0, int clashApiPort = 0, string? clashApiSecret = null, IReadOnlyList<PriorityBulkEndpoint>? bulkEndpoints = null, int bulkRelayPort = 0)
    {
        var outbound = new JsonArray(); var route = new JsonArray(); var dnsRules = new JsonArray();
        // The parameter or the saved setting enables the feature; OFF (both false) must stay a byte-identical no-op.
        bool priority = priorityEnabled || s.PriorityEnabled;
        void AddDns(JsonObject rule)
        {
            if (rule.Remove("_ipv4_only"))
            {
                var match = (JsonObject)rule.DeepClone(); match.Remove("action"); match.Remove("server"); match.Remove("disable_cache");
                dnsRules.Add(new JsonObject { ["type"] = "logical", ["mode"] = "and",
                    ["rules"] = new JsonArray(match, new JsonObject { ["query_type"] = Array(["AAAA"]) }),
                    ["action"] = "predefined", ["rcode"] = "NOERROR" });
            }
            dnsRules.Add(rule);
        }
        var directOutbound = new JsonObject { ["type"] = "direct", ["tag"] = "direct", ["domain_resolver"] = "dns-direct" };
        if (!string.IsNullOrWhiteSpace(physical.Name))
        {
            directOutbound["bind_interface"] = physical.Name;
            if (!string.IsNullOrWhiteSpace(physical.Address)) directOutbound["inet4_bind_address"] = physical.Address;
        }
        if (openVpnGateway?.GuardedDirectPort is {} guardedPort)
        {
            directOutbound["tag"] = "direct-user";
            if(openVpnGateway.GuardedDirectDnsPort != null)directOutbound["domain_resolver"]="dns-direct-origin";
            outbound.Add(directOutbound);
            outbound.Add(new JsonObject { ["type"] = "socks", ["tag"] = "direct", ["server"] = "127.0.0.1", ["server_port"] = guardedPort,
                ["username"] = openVpnGateway.GuardedDirectUsername, ["password"] = openVpnGateway.GuardedDirectPassword, ["domain_resolver"] = "dns-direct" });
        }
        else outbound.Add(directOutbound);
        if (main != null)
        {
            FrontProxySettings.Validate(main, s.SocksPort);
            var proxy = xrayPort.HasValue ? new JsonObject { ["type"] = "socks", ["server"] = "127.0.0.1", ["server_port"] = xrayPort.Value } : JsonNode.Parse(main.OutboundJson)!.AsObject();
            var localNames = RuleValidation.Domains(s.LocalDomains).Concat(physical.Suffixes).Concat(["local","lan","home.arpa"]);
            var localServer = !main.Host.Contains('.') || localNames.Any(d => main.Host.Equals(d,StringComparison.OrdinalIgnoreCase) || main.Host.EndsWith("."+d,StringComparison.OrdinalIgnoreCase));
            proxy["tag"] = openVpnGateway?.GuardedVpnPort != null ? "vpn-user" : "vpn"; if (!xrayPort.HasValue) { proxy["server"] = main.Host; proxy["server_port"] = main.Port; proxy["bind_interface"] = physical.Name; proxy["domain_resolver"] = localServer ? "dns-direct" : "dns-bootstrap"; }
            if (main.FrontProxy.Enabled && !xrayPort.HasValue)
            {
                outbound.Add(FrontProxyConfig.SingBox(main, physical));
                // Detour belongs to the remote VPN dial, never the user Direct
                // outbound or the local sing-box-to-Xray SOCKS bridge.
                proxy["detour"] = FrontProxyConfig.Tag;
                foreach (var key in new[] { "bind_interface", "inet4_bind_address", "inet6_bind_address", "domain_resolver", "domain_strategy" }) proxy.Remove(key);
            }
            outbound.Add(proxy);
            if(openVpnGateway?.GuardedVpnPort is {} vpnGuardPort)
                outbound.Add(new JsonObject{["type"]="socks",["tag"]="vpn",["server"]="127.0.0.1",["server_port"]=vpnGuardPort,
                    ["username"]=openVpnGateway.GuardedVpnUsername,["password"]=openVpnGateway.GuardedVpnPassword});
        }
        if (openVpnGateway?.TransportKey != null) outbound.Add(new JsonObject { ["type"] = "shadowsocks", ["tag"] = "openvpn", ["server"] = "127.0.0.1",
            ["server_port"] = openVpnGateway.SocksPort, ["method"] = "2022-blake3-aes-256-gcm", ["password"] = openVpnGateway.TransportKey + ":" + openVpnGateway.ExplicitRouteKey });
        else if (openVpnGateway != null) outbound.Add(new JsonObject { ["type"] = "socks", ["tag"] = "openvpn", ["server"] = "127.0.0.1",
            ["server_port"] = openVpnGateway.SocksPort, ["username"] = openVpnGateway.Username, ["password"] = openVpnGateway.Password });
        else if (ovpn != null) outbound.Add(new JsonObject { ["type"] = "direct", ["tag"] = "openvpn", ["bind_interface"] = ovpn.Name, ["inet4_bind_address"] = ovpn.Address, ["domain_resolver"] = "dns-openvpn" });
        if (openVpnGateway?.TransportKey != null) outbound.Add(new JsonObject { ["type"] = "shadowsocks", ["tag"] = "openvpn-owned", ["server"] = "127.0.0.1",
            ["server_port"] = openVpnGateway.SocksPort, ["method"] = "2022-blake3-aes-256-gcm", ["password"] = openVpnGateway.TransportKey + ":" + openVpnGateway.OwnedRouteKey });
        if (s.TelegramSocks) outbound.Add(new JsonObject { ["type"] = "socks", ["tag"] = "telegram", ["server"] = s.TelegramSocksHost, ["server_port"] = s.TelegramSocksPort, ["domain_resolver"] = "dns-direct", ["bind_interface"] = physical.Name });
        if (priority)
        {
            // Background traffic exits through the bulk relay's loopback port; the catch-all below is its only writer.
            // bulkRelayPort (T7 ruling 1): the BulkRelay's OWN bound port — the relay forwards shaped traffic
            // upstream to the bulk-return inbound (bulkReturnPort). 0 preserves the legacy single-port behavior
            // (T4 tests/callers that do not host the relay stay byte-identical).
            var bulk = new JsonObject { ["type"] = "socks", ["tag"] = "bulk", ["server"] = "127.0.0.1", ["server_port"] = bulkRelayPort > 0 ? bulkRelayPort : bulkReturnPort };
            // sing-box 1.14.3 SOCKS outbound schema: client credentials are top-level username/password
            // (verified with `sing-box check`; the inbound-side `users` array is rejected on outbounds).
            if (clashApiSecret != null) { bulk["username"] = "netcat-bulk"; bulk["password"] = clashApiSecret; }
            outbound.Add(bulk);
            // A capped entry detours through its own shaped relay; without a matching endpoint no outbound
            // is emitted and its rule falls back to the mode target.
            foreach (var item in s.PriorityItems.Where(i => i.LimitMbit.HasValue))
            {
                var endpoint = bulkEndpoints?.FirstOrDefault(e => e.ItemId == item.Id);
                if (endpoint == null) continue;
                var capped = (JsonObject)bulk.DeepClone();
                capped["tag"] = "bulk-cap-" + item.Id;
                capped["server_port"] = endpoint.Port;
                outbound.Add(capped);
            }
        }
        string Target(RouteTarget t) => t switch { RouteTarget.Vpn => main == null ? "block" : "vpn", RouteTarget.OpenVpn => ovpn == null && openVpnGateway == null ? "block" : "openvpn", RouteTarget.Block => "block", _ => "direct" };
        string Server(string target) => target switch { "vpn" => "dns-vpn", "openvpn" => "dns-openvpn", "block" => "block", _ => "dns-direct" };
        var dnsServers = new JsonArray(new JsonObject { ["type"] = "udp", ["tag"] = "dns-direct", ["server"] = string.IsNullOrWhiteSpace(s.DirectDns) ? physical.Dns : s.DirectDns, ["bind_interface"] = physical.Name });
        // Public VPN endpoint names must be resolvable before the VPN exists. LAN names keep adapter DNS.
        if (main != null) dnsServers.Add(new JsonObject { ["type"] = "https", ["tag"] = "dns-bootstrap", ["server"] = "1.1.1.1", ["path"] = "/dns-query", ["bind_interface"] = physical.Name });
        if (main != null) dnsServers.Add(new JsonObject { ["type"] = "https", ["tag"] = "dns-vpn", ["server"] = "1.1.1.1", ["path"] = "/dns-query", ["detour"] = "vpn" });
        if (openVpnGateway != null) dnsServers.Add(new JsonObject { ["type"] = "udp", ["tag"] = "dns-openvpn", ["server"] = "127.0.0.1", ["server_port"] = openVpnGateway.DnsPort });
        else if (ovpn != null) dnsServers.Add(new JsonObject { ["type"] = "udp", ["tag"] = "dns-openvpn", ["server"] = string.IsNullOrWhiteSpace(s.OpenVpnDns) ? ovpn.Dns : s.OpenVpnDns, ["bind_interface"] = ovpn.Name });
        if (openVpnGateway?.TransportKey != null) dnsServers.Last()!["detour"] = "openvpn";
        // A dedicated loopback inbound measures the active VPN even in selective/direct mode.
        // It precedes the NetCat process bypass and never changes routes for ordinary traffic.
        if (latencyPort.HasValue)
        {
            route.Add(Route(new JsonObject { ["inbound"] = Array(["latency"]) }, main == null ? "block" : "vpn"));
            if (main != null) dnsRules.Insert(0, Dns(new JsonObject { ["inbound"] = Array(["latency"]) }, "dns-vpn"));
        }
        if (tun && main != null && healthSourcePort > 0)
        {
            // The probe owns a fresh OS-assigned source socket. A previously
            // allocated port is not an identity: Windows can reuse it for user
            // traffic, which must keep its explicit route instead of being
            // forced into VPN before user rules are evaluated.
            route.Add(Route(new JsonObject { ["inbound"]=Array(["tun"]),["source_ip_cidr"]=Array(["172.29.255.1/32"]),
                ["ip_cidr"]=Array(["1.1.1.1/32"]),["port"]=443,["network"]="tcp",["process_name"]=Array(["NetCat.exe"]) }, "vpn"));
        }
        route.Add(new JsonObject { ["action"] = "sniff" });
        // A port number alone does not prove that a packet contains a DNS question.
        // Sniff first, then reject unrecognized port-53 payloads before the DNS parser.
        route.Add(new JsonObject { ["port"] = 53, ["protocol"] = "dns", ["action"] = "hijack-dns" });
        route.Add(new JsonObject { ["port"] = 53, ["action"] = "reject" });
        // TCP transport captured by TUN must not recurse. Public SOCKS traffic
        // is user traffic, even when its process lookup names a core. Windows
        // UDP owner lookup may select another wildcard socket on the same port;
        // that attribution cannot authorize bypassing rules/corporate guards.
        // UDP transports already use explicit physical interface/socket binding.
        var frontProcess = main?.FrontProxy is { Enabled: true,IsBuiltInTor:false } front ? front.EffectiveProcessPath : "";
        // These canonical binaries are verified from the embedded Tor inventory.
        // Install TCP egress protection before bootstrap, even while a previous
        // profile is active, so changing transport never depends on the VPN it
        // is trying to establish. The destination ownership guard stays active.
        string[] torProcesses=[];
        if(tun&&geodataDirectory!=null)
        {
            try{torProcesses=TorBundleTrust.ProcessPaths(geodataDirectory);}
            catch(Exception error)when(main?.FrontProxy.IsBuiltInTor!=true && error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                // A broken optional Tor module grants no egress exception and
                // must not take down a profile that does not use Tor.
            }
        }
        if(torProcesses.Length>0)
            route.Add(Route(new JsonObject{["inbound"]=Array(["tun"]),["network"]="tcp",["process_path"]=Array(torProcesses)},"direct"));
        if (tun && frontProcess.Length > 0)
            route.Add(Route(new JsonObject { ["inbound"] = Array(["tun"]),["network"]="tcp", ["process_path"] = Array([frontProcess]) }, "direct"));
        route.Add(Route(new JsonObject { ["inbound"] = Array(["tun"]), ["network"] = "tcp",
            ["process_name"] = Array(["NetCat.exe", "sing-box.exe", "xray.exe", "openvpn.exe"]) }, openVpnGateway?.GuardedDirectPort != null ? "direct-user" : "direct"));
        bool connectionSpecificRuleBefore = false;
        void AddDomains(IEnumerable<string> domains, string target)
        {
            var items = domains.Distinct().ToArray(); if (items.Length == 0) return;
            route.Add(Route(new JsonObject { ["domain_suffix"] = Array(items) }, target));
            if (!(target == "block" && connectionSpecificRuleBefore))
            {
                var dnsServer = Server(target);
                var domainStrategy = (!physical.HasIpv6DefaultRoute && dnsServer == "dns-direct") ? "ipv4_only" : null;
                AddDns(Dns(new JsonObject { ["domain_suffix"] = Array(items) }, dnsServer, domainStrategy));
            }
        }
        var databases = new Dictionary<RuleKind, Geodata>();
        JsonObject RuleMatch(RoutingRule r, bool dns = false)
        {
            if (r.Kind is not (RuleKind.GeoSite or RuleKind.GeoIp)) return Match(r, dns);
            if (geodataDirectory == null) throw new InvalidDataException("Не задана папка баз геоданных.");
            if (!databases.TryGetValue(r.Kind, out var database)) databases[r.Kind] = database = GeodataCache.Shared.Get(Geodata.FilePath(geodataDirectory, r.Kind), r.Kind == RuleKind.GeoIp);
            var match = database.Match(r.Value);
            if (!dns)
            {
                var filters = new JsonObject();
                if (r.Network.Length > 0) filters["network"] = r.Network;
                if (r.Port.Length > 0) filters["port"] = int.Parse(r.Port);
                if (filters.Count > 0 && match["invert"]?.GetValue<bool>() == true)
                    return new JsonObject { ["type"] = "logical", ["mode"] = "and", ["rules"] = new JsonArray(match, filters) };
                foreach (var filter in filters) match[filter.Key] = filter.Value?.DeepClone();
            }
            return match;
        }
        foreach (var r in s.Rules.Where(r => r.Enabled))
        {
            RuleValidation.Validate(r);
            var m = RuleMatch(r); route.Add(Route(m, r.Target == RouteTarget.Direct && openVpnGateway?.GuardedDirectPort != null ? "direct-user" :
                r.Target == RouteTarget.Vpn && main != null && openVpnGateway?.GuardedVpnPort != null ? "vpn-user" : Target(r.Target)));
            // A DNS lookup does not reliably identify the destination port/IP/application
            // of the later connection. Do not preempt an earlier exception by rejecting DNS.
            var connectionSpecific = r.Kind is RuleKind.Process or RuleKind.ExecutablePath or RuleKind.IpCidr or RuleKind.GeoIp || r.Network.Length > 0 || r.Port.Length > 0;
            if (r.Kind is RuleKind.Domain or RuleKind.ExactDomain or RuleKind.GeoSite && !connectionSpecific
                && !(Target(r.Target) == "block" && connectionSpecificRuleBefore))
            {
                var dnsServer = Server(Target(r.Target));
                var ruleStrategy = (!physical.HasIpv6DefaultRoute && dnsServer == "dns-direct") ? "ipv4_only" : null;
                // An explicit domain rule deliberately precedes corporate defaults.
                // Only these user rules bypass the automatic domain guard.
                if(openVpnGateway?.GuardedDirectDnsPort != null && dnsServer is "dns-direct" or "dns-vpn") dnsServer += "-origin";
                AddDns(Dns(RuleMatch(r, true), dnsServer, ruleStrategy));
            }
            connectionSpecificRuleBefore |= connectionSpecific;
        }
        // User rules precede service defaults, including the WS worker and corporate domains.
        if (tun && frontProcess.Length > 0)
            AddDns(Dns(new JsonObject { ["process_path"] = Array([frontProcess]),["network"]="tcp" }, "dns-direct"));
        // Tor/PT resolve bridge and relay hostnames before any circuit exists, so their
        // DNS must not detour through the Tor SOCKS resolver (dns-vpn) or bootstrap deadlocks.
        // This is the physical-DNS equivalent of the retired carrier ResolvePtHostAsync path.
        if(torProcesses.Length>0)
            AddDns(Dns(new JsonObject { ["process_path"] = Array(torProcesses) }, "dns-direct"));
        if (openVpnGateway?.TransportKey != null)
            route.Add(Route(new JsonObject { ["rule_set"] = Array(["openvpn-owned"]) }, "openvpn-owned"));
        route.Add(Route(new JsonObject { ["process_name"] = Array(["NetCat.Telegram.exe", "TgWsProxy_windows.exe"]) }, "direct"));
        if (openVpnGateway?.TransportKey != null)
        {
            route.Add(Route(new JsonObject { ["rule_set"] = Array(["openvpn-domains"]) }, "openvpn"));
            AddDns(Dns(new JsonObject { ["rule_set"] = Array(["openvpn-domains"]) }, "dns-openvpn", "ipv4_only"));
        }
        else if (openVpnGateway != null || ovpn != null) AddDomains(RuleValidation.Domains(s.OpenVpnDomains), Target(RouteTarget.OpenVpn));
        AddDomains(RuleValidation.Domains(s.LocalDomains).Concat(physical.Suffixes).Concat(["local", "lan", "localdomain", "home.arpa"]), "direct");
        route.Add(Route(new JsonObject { ["domain_regex"] = Array(["^[^.]+$"]) }, "direct"));
        AddDns(Dns(new JsonObject { ["domain_regex"] = Array(["^[^.]+$"]) }, "dns-direct", physical.HasIpv6DefaultRoute ? null : "ipv4_only"));
        // Explicit service choices apply in BOTH modes; Global only changes the fallback.
        AddDomains(ServiceDomains.YouTube, s.YouTube == ServiceRoute.Zapret ? "direct" : Target(RouteTarget.Vpn));
        AddDomains(ServiceDomains.Discord, s.Discord == ServiceRoute.Zapret ? "direct" : Target(RouteTarget.Vpn));
        var discordTarget = s.Discord == ServiceRoute.Zapret ? "direct" : Target(RouteTarget.Vpn);
        var discordProcesses = new[] { "Discord.exe", "DiscordCanary.exe", "DiscordPTB.exe", "DiscordDevelopment.exe" };
        route.Add(Route(new JsonObject { ["process_name"] = Array(discordProcesses) }, discordTarget));
        route.Add(Route(new JsonObject { ["process_name"] = Array(discordProcesses), ["network"] = "udp", ["port_range"] = Array(["19294:19344", "50000:50100"]) }, discordTarget));
        var telegram = s.TelegramSocks ? "telegram" : s.TelegramVpnDefault ? Target(RouteTarget.Vpn) : "direct";
        route.Add(Route(new JsonObject { ["process_name"] = Array(["Telegram.exe"]) }, telegram));
        route.Add(Route(new JsonObject { ["ip_cidr"] = Array(ServiceDomains.TelegramIps) }, telegram));
        AddDomains(ServiceDomains.Telegram, telegram);
        var explicitCidrs = new HashSet<string>(s.Rules.Where(r => r.Enabled && r.Kind == RuleKind.IpCidr).Select(r => r.Value), StringComparer.OrdinalIgnoreCase);
        var ovpnProfile = s.Profiles.FirstOrDefault(p => p.Id == s.OpenVpnProfileId && p.IsOpenVpn);
        var learnedRoutes = ovpnProfile?.LearnedRoutes ?? Enumerable.Empty<string>();
        var linkRoutes = ovpn?.PushedRoutes ?? Enumerable.Empty<string>();
        var openVpnOwnedCidrs = learnedRoutes
            .Concat(linkRoutes)
            .Where(c => !string.IsNullOrWhiteSpace(c) && !explicitCidrs.Contains(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (openVpnGateway is { TransportKey: null })
            route.Add(Route(new JsonObject { ["rule_set"] = Array(["openvpn-owned"]) }, "openvpn"));
        else if (openVpnGateway == null && ovpn != null && openVpnOwnedCidrs.Length > 0)
        {
            var target = ovpn != null ? "openvpn" : "block";
            route.Add(Route(new JsonObject { ["ip_cidr"] = Array(openVpnOwnedCidrs) }, target));
        }
        route.Add(Route(new JsonObject { ["ip_is_private"] = true }, "direct"));
        // Resolve direct domains through adapter DNS BEFORE remote default. No FakeIP for LAN.
        // Global is a main-VPN policy. Without that transport, the OpenVPN-only
        // carrier sends ordinary traffic directly; explicit VPN rules still reject.
        var fallback = main != null && s.Mode is RoutingMode.Global or RoutingMode.SelectiveDirect ? Target(RouteTarget.Vpn) : "direct";
        if (priority)
        {
            // Priority-list rules precede the catch-all: protected entries keep the mode's fallback route;
            // capped entries detour through their dedicated shaped outbound (a missing endpoint falls back
            // defensively). Match() supplies the same key mapping user rules use.
            foreach (var item in s.PriorityItems)
            {
                var target = fallback;
                if (item.LimitMbit.HasValue && bulkEndpoints?.FirstOrDefault(e => e.ItemId == item.Id) != null) target = "bulk-cap-" + item.Id;
                route.Add(Route(Match(new RoutingRule { Kind = item.Type == PriorityItemType.Domain ? RuleKind.Domain : RuleKind.Process, Value = PriorityListEditor.MatchValue(item) }), target));
            }
            // Catch-all: unmatched public traffic from user inbounds is background. The bulk-return tag is
            // neither tun nor local, so relayed traffic never re-matches this rule and falls to final.
            if (s.PriorityItems.Any(item => !item.LimitMbit.HasValue))
                route.Add(Route(new JsonObject { ["inbound"] = Array(["tun", "local"]) }, "bulk"));
        }
        if (fallback == "block") route.Add(new JsonObject { ["action"] = "reject" });
        var inbounds = new JsonArray(new JsonObject { ["type"] = "mixed", ["tag"] = "local", ["listen"] = "127.0.0.1", ["listen_port"] = port ?? s.SocksPort });
        if(main != null && openVpnGateway?.VpnReturnPort is {} vpnReturn)
        {
            inbounds.Add(new JsonObject{["type"]="socks",["tag"]="vpn-return",["listen"]="127.0.0.1",["listen_port"]=vpnReturn,
                ["users"]=new JsonArray(new JsonObject{["username"]=openVpnGateway.GuardedVpnUsername,["password"]=openVpnGateway.GuardedVpnPassword})});
            route.Insert(0,Route(new JsonObject{["inbound"]=Array(["vpn-return"])},"vpn-user"));
            // Ordinary DNS already passed the synchronous DNS guard (or an
            // intentional user-domain rule). Avoid recursively guarding DoH.
            dnsServers.First(n=>n?["tag"]?.ToString()=="dns-vpn")!["detour"]="vpn-user";
        }
        if (priority)
        {
            // Loop-breaker: bulk-return is authenticated like vpn-return, but its tag is neither tun nor
            // local, so relayed traffic skips the catch-all; the rule below sends it straight to final.
            var bulkReturn = new JsonObject { ["type"] = "socks", ["tag"] = "bulk-return", ["listen"] = "127.0.0.1", ["listen_port"] = bulkReturnPort };
            if (clashApiSecret != null) bulkReturn["users"] = new JsonArray(new JsonObject { ["username"] = "netcat-bulk", ["password"] = clashApiSecret });
            inbounds.Add(bulkReturn);
            route.Insert(0, Route(new JsonObject { ["inbound"] = Array(["bulk-return"]) }, fallback));
        }
        if (latencyPort.HasValue) inbounds.Add(new JsonObject { ["type"] = "mixed", ["tag"] = "latency", ["listen"] = "127.0.0.1", ["listen_port"] = latencyPort.Value });
        if(openVpnGateway?.GuardedDirectDnsPort is {} dnsGuardPort)
        {
            foreach(var item in new[]{("dns-direct",dnsGuardPort,openVpnGateway.DirectDnsReturnPort), ("dns-vpn",openVpnGateway.GuardedVpnDnsPort!.Value,openVpnGateway.VpnDnsReturnPort)})
            {
                var original=dnsServers.FirstOrDefault(n=>n?["tag"]?.ToString()==item.Item1);
                if(original==null)continue;
                original["tag"]=item.Item1+"-origin";
                dnsServers.Add(new JsonObject{["type"]="udp",["tag"]=item.Item1,["server"]="127.0.0.1",["server_port"]=item.Item2});
                string inbound=item.Item1+"-return";
                inbounds.Add(new JsonObject{["type"]="direct",["tag"]=inbound,["listen"]="127.0.0.1",["listen_port"]=item.Item3,["override_address"]="1.1.1.1",["override_port"]=53});
                dnsRules.Insert(0,Dns(new JsonObject{["inbound"]=Array([inbound])},item.Item1+"-origin"));
            }
        }
        var tunAddresses = physical.HasIpv6DefaultRoute
            ? new[] { "172.29.255.1/30", "fdfe:dcba:1984::1/126" }
            : new[] { "172.29.255.1/30" };
        if (tun) inbounds.Add(new JsonObject { ["type"] = "tun", ["tag"] = "tun", ["interface_name"] = "NetCat-TUN", ["address"] = Array(tunAddresses), ["auto_route"] = true, ["strict_route"] = false, ["stack"] = tunStack ?? "mixed", ["udp_mapping"] = "address_and_port_dependent", ["udp_timeout"] = "2m", ["udp_nat_max"] = 1024, ["mtu"] = 1400 });
        var dnsStrategy = physical.HasIpv6DefaultRoute ? "prefer_ipv4" : (fallback == "vpn" ? "prefer_ipv4" : "ipv4_only");
        var routeConfig = new JsonObject
        {
            ["rules"] = route,
            ["final"] = fallback == "block" ? "direct" : fallback,
            ["find_process"] = true,
            ["default_domain_resolver"] = "dns-direct"
        };
        if (openVpnGateway != null) routeConfig["rule_set"] = new JsonArray(new JsonObject
            { ["type"] = "local", ["tag"] = "openvpn-owned", ["format"] = "source", ["path"] = openVpnGateway.RulesPath });
        if (openVpnGateway?.TransportKey != null) routeConfig["rule_set"]!.AsArray().Add(new JsonObject
            { ["type"] = "local", ["tag"] = "openvpn-domains", ["format"] = "source", ["path"] = openVpnGateway.DomainsPath });
        if (!string.IsNullOrWhiteSpace(physical.Name)) routeConfig["default_interface"] = physical.Name;
        else routeConfig["auto_detect_interface"] = true;
        if(TorRoutingPolicy.IsTorOnly(main))
        {
            // Preserve ordered Direct/Block rules. Reject unsupported traffic
            // at each Proxy match instead of falling through to Direct.
            var tcpOnly=new JsonArray();
            foreach(var node in route)
            {
                var rule=node!.AsObject();
                if(rule["outbound"]?.ToString() is "vpn" or "vpn-user")
                {
                    var match=(JsonObject)rule.DeepClone();match.Remove("action");match.Remove("outbound");
                    var checks=new JsonArray();if(match.Count>0)checks.Add(match);
                    checks.Add(new JsonObject{["network"]="tcp",["invert"]=true});
                    tcpOnly.Add(new JsonObject{["type"]="logical",["mode"]="and",["rules"]=checks,["action"]="reject"});
                }
                tcpOnly.Add(rule.DeepClone());
            }
            if(fallback=="vpn")tcpOnly.Add(new JsonObject{["network"]="tcp",["invert"]=true,["action"]="reject"});
            routeConfig["rules"]=tcpOnly;
        }
        var config = new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = "warn", ["timestamp"] = true },
            ["dns"] = new JsonObject { ["servers"] = dnsServers, ["rules"] = dnsRules, ["final"] = fallback == "vpn" ? "dns-vpn" : "dns-direct", ["strategy"] = dnsStrategy, ["reverse_mapping"] = true, ["disable_cache"] = false },
            ["inbounds"] = inbounds, ["outbounds"] = outbound,
            ["route"] = routeConfig
        };
        if (priority)
        {
            // experimental.clash_api is the control loop's sensor; only the ON config carries it.
            var clashApi = new JsonObject { ["external_controller"] = $"127.0.0.1:{clashApiPort}" };
            if (clashApiSecret != null) clashApi["secret"] = clashApiSecret;
            config["experimental"] = new JsonObject { ["clash_api"] = clashApi };
        }
        return config;
    }
    private static JsonObject Match(RoutingRule r, bool dns = false)
    {
        var key = r.Kind switch { RuleKind.Domain => "domain_suffix", RuleKind.ExactDomain => "domain", RuleKind.Process => "process_name", RuleKind.ExecutablePath => "process_path", _ => "ip_cidr" };
        var result = new JsonObject { [key] = Array([r.Value]) };
        if (!dns) { if (r.Network.Length > 0) result["network"] = r.Network; if (r.Port.Length > 0) result["port"] = int.Parse(r.Port); }
        return result;
    }
}
