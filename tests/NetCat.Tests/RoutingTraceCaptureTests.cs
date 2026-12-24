using System.Text.Json.Nodes;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class RoutingTraceCaptureTests : IDisposable
{
    private readonly string folder=Path.Combine(Path.GetTempPath(),"NetCat-Trace-"+Guid.NewGuid().ToString("N"));
    [Fact]
    public void DefaultConfigurationDoesNotEnableVerboseLogging()
    {
        var config=SingBoxConfig.Build(new(),new("",1,"192.0.2.2","192.0.2.1",[]),null,null,false);
        Assert.Equal("warn",config["log"]!["level"]!.ToString());
    }
    [Fact]
    public void CaptureExpiresAndNewCoreReturnsToWarningLevel()
    {
        var now=DateTimeOffset.UtcNow;
        using var trace=new RoutingTraceCapture(folder,()=>now);
        var config=new JsonObject{["log"]=new JsonObject{["level"]="warn"}};
        trace.Configure(config);Assert.Equal("info",config["log"]!["level"]!.ToString());
        Assert.True(trace.Capture("INFO [7] outbound/direct[direct-user]: connection to site.example:443"));
        var size=new FileInfo(trace.Path).Length;
        now=now.AddSeconds(61);
        Assert.True(trace.Capture("INFO [8] connection after expiry"));
        Assert.Equal(size,new FileInfo(trace.Path).Length);
        config["log"]!["level"]="warn";trace.Configure(config);
        Assert.Equal("warn",config["log"]!["level"]!.ToString());
        using var reopened=new FileStream(trace.Path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
    }
    [Fact]
    public void FileIsCappedWithoutBlockingWarningsAndErrors()
    {
        using var trace=new RoutingTraceCapture(folder);
        var line="INFO "+new string('x',10000);
        for(var i=0;i<1000;i++)Assert.True(trace.Capture(line));
        Assert.True(new FileInfo(trace.Path).Length<=RoutingTraceCapture.MaximumBytes);
        Assert.False(trace.Capture("WARN native warning"));
        Assert.False(trace.Capture("ERROR native failure"));
    }
    [Theory]
    [InlineData("INFO [1] outbound/direct[direct-user]",true)]
    [InlineData("\u001b[36mINFO\u001b[0m [2] outbound/vless[vpn-user]",true)]
    [InlineData("WARN [3] peer mentioned INFO",false)]
    [InlineData("ERROR [4] peer mentioned INFO",false)]
    public void InformationalLinesAreKeptOutOfTheOrdinaryUiLog(string line,bool suppress)
    {
        using var trace=new RoutingTraceCapture(folder);
        Assert.Equal(suppress,trace.Capture(line));
    }
    [Fact]
    public void RedactsCredentialsAndClosesItsFileOnDisposal()
    {
        var trace=new RoutingTraceCapture(folder);
        try
        {
            Assert.True(trace.Capture("INFO password=synthetic-only"));
            using var reader=new StreamReader(new FileStream(trace.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite));
            var text=reader.ReadToEnd();
            Assert.DoesNotContain("synthetic-only",text);
        }
        finally{trace.Dispose();}
        using var reopened=new FileStream(trace.Path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        trace.Dispose();
    }
    public void Dispose(){if(Directory.Exists(folder))Directory.Delete(folder,true);}
}
