using System.Text.Json.Nodes;

namespace NetCat.Core;
public static class SettingsMigration
{
    public static void Apply(AppSettings settings)
    {
        settings.Tor??=new();
        settings.Mode = settings.Mode is RoutingMode.Global or RoutingMode.SelectiveDirect ? RoutingMode.Global : RoutingMode.Rules;
        settings.Fallback = settings.Mode == RoutingMode.Global ? RouteTarget.Vpn : RouteTarget.Direct;
        foreach (var profile in settings.Profiles)
        {
            profile.FrontProxy ??= new();
            profile.Name = ProfileDisplayNames.Normalize(profile.Name);
            NormalizeCore(profile);
        }
        settings.PriorityItems ??= [];
        settings.PriorityItems = settings.PriorityItems.Select(i => i with
        {
            GuaranteeMbit = Math.Max(1, i.GuaranteeMbit),
            LimitMbit = i.LimitMbit.HasValue ? Math.Max(1, i.LimitMbit.Value) : (double?)null
        }).ToList();
    }
    public static void NormalizeCore(Profile profile)
    {
        if (profile.IsOpenVpn) return;
        if (profile.Protocol.Equals("trojan", StringComparison.OrdinalIgnoreCase)) { profile.Core = "Xray"; return; }
        try
        {
            var config = JsonNode.Parse(profile.OutboundJson);
            if (config is JsonObject outbound &&
                (outbound["tls"] is JsonObject tls && tls["reality"] != null || outbound["protocol"] != null))
                profile.Core = "Xray";
        }
        catch (System.Text.Json.JsonException) { /* The editor/engine reports invalid profile JSON. */ }
    }
}
