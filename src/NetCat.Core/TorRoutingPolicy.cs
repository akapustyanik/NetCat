using System.Text.Json;

namespace NetCat.Core;

public enum TorRoutingMode { Direct,Vpn,VpnOverTor,TorOnly }
public static class TorRoutingPolicy
{
    public static readonly Guid TorOnlyProfileId=new("b68f5269-5bfd-4094-b441-a69dfc6eb223");
    public static TorRoutingMode Mode(bool vpn,bool tor)=>(vpn,tor) switch
    { (true,true)=>TorRoutingMode.VpnOverTor,(true,false)=>TorRoutingMode.Vpn,(false,true)=>TorRoutingMode.TorOnly,_=>TorRoutingMode.Direct };
    // Runtime clone only: never erase the stored advanced external proxy.
    // Global ON owns the VPN dial. OFF restores external overrides and disables
    // the legacy per-profile BuiltInTor flag; one switch remains authoritative.
    public static Profile VpnProfile(Profile source,bool globalTor)
    {
        var profile=JsonSettings.Clone(source);
        if(globalTor)profile.FrontProxy.Mode=FrontProxyMode.BuiltInTor;
        else if(profile.FrontProxy.IsBuiltInTor)profile.FrontProxy.Mode=FrontProxyMode.Direct;
        return profile;
    }
    public static bool IsTorOnly(Profile? profile)=>profile?.Id==TorOnlyProfileId&&profile.Protocol=="socks";
    public static Profile TorOnlyProfile(int port,string username,string password)=>new()
    {
        Id=TorOnlyProfileId,Name="Встроенный Tor",Protocol="socks",Core="sing-box",Host="127.0.0.1",Port=port,
        OutboundJson=JsonSerializer.Serialize(new{type="socks",server="127.0.0.1",server_port=port,username,password,version="5"},JsonSettings.Options)
    };
}
