using NetCat.Network;
using Xunit;
namespace NetCat.Tests;
public sealed class StuckDialWatchdogTests
{
    private const int Port=54152;
    private static string BindForbidden(int port=Port)=>$"dial tcp 127.0.0.1:{port}: bind: An attempt was made to access a socket in a way forbidden by its access permissions.";
    private sealed class ManualTime : TimeProvider
    {private long ticks;public override long TimestampFrequency=>TimeSpan.TicksPerSecond;public override long GetTimestamp()=>ticks;public void Advance(TimeSpan elapsed)=>ticks+=elapsed.Ticks;}
    [Fact] public void BurstOf40Within60SecondsReachesThreshold()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<40;i++){d.Observe(BindForbidden());time.Advance(TimeSpan.FromSeconds(1));}//each gap <60 s
        Assert.Equal(40,d.CountInWindow);
    }
    [Fact] public void ThirtyNineMatchingLinesStayBelowThreshold()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<39;i++)d.Observe(BindForbidden());
        Assert.Equal(39,d.CountInWindow);
    }
    [Fact] public void BackgroundRateNeverReachesThreshold()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<60;i++){d.Observe(BindForbidden());time.Advance(TimeSpan.FromSeconds(5));}//12 lines/min × 5 min
        Assert.True(d.CountInWindow<=12);
    }
    [Fact] public void WindowPrunesOlderThan60Seconds()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<40;i++)d.Observe(BindForbidden());
        time.Advance(TimeSpan.FromSeconds(61));d.Observe(BindForbidden());
        Assert.Equal(1,d.CountInWindow);
    }
    [Fact] public void MatchesIsCaseInsensitiveAndToleratesVariations()
    {
        Assert.True(StuckDialDetector.Matches(BindForbidden(),Port));
        Assert.True(StuckDialDetector.Matches($"dial tcp 127.0.0.1:{Port}: bind forbidden",Port));
        Assert.True(StuckDialDetector.Matches($"DIAL TCP 127.0.0.1:{Port}: BIND: An Attempt Was Made To Access A Socket In A Way Forbidden By Its Access Permissions.",Port));
        Assert.False(StuckDialDetector.Matches(BindForbidden(59627),Port));
        Assert.False(StuckDialDetector.Matches($"dial tcp 127.0.0.1:{Port}: access forbidden by policy",Port));//no bind
        Assert.False(StuckDialDetector.Matches($"dial tcp 127.0.0.1:{Port}: bind: allowed",Port));//no forbidden
    }
    [Fact] public void SetPortClearsBufferAndRetargets()
    {
        var time=new ManualTime();var d=new StuckDialDetector(Port,time);
        for(int i=0;i<40;i++)d.Observe(BindForbidden());
        Assert.Equal(40,d.CountInWindow);
        d.SetPort(59627);
        Assert.Equal(0,d.CountInWindow);Assert.Equal(59627,d.Port);
        d.Observe(BindForbidden(59627));
        Assert.Equal(1,d.CountInWindow);
    }
}
