using System.Net;
using NetCat.UI;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;
public sealed class UpdateDownloadProgressTests
{
    [Fact]
    public void MeterCoalescesSamplesAndUsesMonotonicRate()
    {
        double now=0; var samples=new List<DownloadProgress>();
        var meter=new DownloadMeter(samples.Add,10000,()=>now);
        meter.Sample(0,true);
        for(int i=1;i<250;i++){now=i/1000d;meter.Sample(i);}
        Assert.Single(samples);
        now=.25;meter.Sample(1024);
        Assert.Equal(4096,samples[^1].BytesPerSecond);
        now=.5;meter.Sample(2048,true);
        Assert.Equal(3,samples.Count);Assert.Equal(2048,samples[^1].Bytes);
    }
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task BoundedCopyReportsExactBytesAndOptionalLength(bool known)
    {
        var samples=new List<DownloadProgress>();var bytes=new byte[150001];
        using var input=new MemoryStream(bytes);using var output=new MemoryStream();
        await PackageLimits.CopyAsync(input,output,bytes.Length,CancellationToken.None,samples.Add,known?bytes.Length:null);
        Assert.Equal(bytes.Length,output.Length);Assert.Equal(0,samples[0].Bytes);
        Assert.Equal(bytes.Length,samples[^1].Bytes);Assert.Equal(known?(long?)bytes.Length:null,samples[^1].TotalBytes);
        Assert.True(samples.Count<=3);
    }
    [Fact]
    public async Task ProgressDoesNotRelaxBoundsOrAcceptTruncatedDownloads()
    {
        using var input=new MemoryStream(new byte[100]);using var output=new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(()=>PackageLimits.CopyAsync(input,output,99,CancellationToken.None,_=>{},100));
        using var shortInput=new MemoryStream(new byte[10]);using var shortOutput=new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(()=>PackageLimits.CopyAsync(shortInput,shortOutput,100,CancellationToken.None,_=>{},100));
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>PackageLimits.CopyAsync(new MemoryStream(new byte[1]),new MemoryStream(),10,cancelled.Token,_=>{}));
    }
    [Fact]
    public void StageProgressNeverReportsInstallationBeforeVerificationAndClearsRate()
    {
        var samples=new List<UpdateProgress>();var session=new UpdateProgressSession("xray",samples.Add);
        session.Stage(UpdateProgressPhase.Preparing,0,true);session.Download(new(512,1024,4096));
        Assert.Equal(40,samples[^1].Percent);Assert.Equal(4096,samples[^1].BytesPerSecond);
        session.Stage(UpdateProgressPhase.Verifying,80,true);Assert.Equal(0,samples[^1].BytesPerSecond);
        session.Stage(UpdateProgressPhase.Prepared,85);Assert.Equal(85,samples[^1].Percent);
        session.Stage(UpdateProgressPhase.Installing,94);session.Stage(UpdateProgressPhase.Failed,0);
        Assert.Equal(94,samples[^1].Percent);Assert.False(samples[^1].Active);
        Assert.DoesNotContain(samples,p=>p.Percent==100);
        Assert.Equal(samples.Count,samples.Select(p=>p.Sequence).Distinct().Count());
    }
    [Fact]
    public void UnknownLengthIsIndeterminateAndObserverCannotBreakUpdate()
    {
        UpdateProgress? value=null;Action<UpdateProgress> observers=_=>throw new Exception("broken UI");observers+=p=>value=p;
        var session=new UpdateProgressSession("netcat",observers);session.Download(new(400,null,100));
        Assert.True(value!.Indeterminate);Assert.Equal(0,value.Percent);
        session.Stage(UpdateProgressPhase.Verifying,80,true);Assert.Equal(0,value.BytesPerSecond);
    }
    [Fact]
    public void RowRejectsStaleCallbacksAndResetsSpeedOnEveryNonDownloadStage()
    {
        var row=new ModuleRow(new ModuleCheck("xray","1",null),false);
        row.ApplyProgress(new("xray",10,1,UpdateProgressPhase.Downloading,40,false,512,1024,1048576));
        Assert.Equal(40,row.UpdatePercent);Assert.Contains("МБ/с",row.DownloadSpeed);Assert.True(row.ShowProgress);
        row.ApplyProgress(new("xray",11,1,UpdateProgressPhase.Installing,85));
        row.ApplyProgress(new("xray",10,99,UpdateProgressPhase.Downloading,80,false,1024,1024,100));
        row.ApplyProgress(new("xray",11,1,UpdateProgressPhase.Completed,100));
        row.ApplyProgress(new("netcat",99,1,UpdateProgressPhase.Completed,100));
        Assert.Equal(85,row.UpdatePercent);Assert.Empty(row.DownloadSpeed);
        row.ApplyProgress(new("xray",11,2,UpdateProgressPhase.Cancelled,85));Assert.False(row.ShowProgress);
    }

    [Fact]
    public async Task SelectedVersionAndRollbackUseTheCardEvenWhenLatestIsDifferent()
    {
        var row = new ModuleRow(ModuleUpdateAvailabilityTests.Unapproved(), false);
        var selection = new UpdateProgressSession("sing-box", row.ApplyProgress, "v1.14.2", ModuleUpdateKind.SelectedVersion);
        selection.Download(new(256, 1024, 2048));
        Assert.True(row.ShowProgress && row.UpdateActive);
        Assert.Equal(20, row.UpdatePercent);
        Assert.NotEmpty(row.DownloadSpeed);

        using var updater = new ModuleUpdater(Path.Combine(Path.GetTempPath(), "NetCat-Rollback-Progress", "modules"));
        updater.Progress += row.ApplyProgress;
        await updater.RunRollbackWithProgressAsync("sing-box", checking =>
        {
            Assert.Equal("Откат…", row.Status);
            Assert.Empty(row.DownloadSpeed);
            checking();
            Assert.Equal(90, row.UpdatePercent);
            Assert.True(row.UpdateActive);
            return Task.CompletedTask;
        });
        Assert.Equal("Откат выполнен", row.Status);
        Assert.Equal(100, row.UpdatePercent);
        Assert.False(row.UpdateActive);
    }
}
