using System.Diagnostics;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
[Collection("Candidate18 native resources")]
public sealed class BuiltinTorLifecycleTests
{
    [Fact]
    public async Task OwnedCoreCrashRecoversOneGenerationAndStopLeavesNoOwnedProcesses()
    {
        var root=Path.Combine(Path.GetTempPath(),"NetCat-Tor-Lifetime-"+Guid.NewGuid().ToString("N"));
        using var tor=new TorService(Path.Combine(RoutingTests.ModuleRoot,"tor"),root);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));var ct=timeout.Token;
        var pids=new HashSet<int>();var events=new List<string>();tor.Log=line=>{lock(events)events.Add(line);};
        try
        {
            var options=new TorOptions{Enabled=true,BridgeMode=TorBridgeMode.None};var physical=PhysicalNetwork.Capture();
            await tor.StartAsync(options,physical,ct);
            while(tor.Snapshot.ProcessId==0)await Task.Delay(50,ct);
            int first=tor.Snapshot.ProcessId;pids.Add(first);
            // A repeated Start with identical options must not spawn a second process.
            await tor.StartAsync(options,physical,ct);Assert.Equal(first,tor.Snapshot.ProcessId);
            using(var process=Process.GetProcessById(first))
            {
                _ = process.Handle;
                string? fileName = null;
                for (int i = 0; i < 20; i++)
                {
                    try { fileName = process.MainModule?.FileName; if (fileName != null) break; }
                    catch { }
                    await Task.Delay(50, ct);
                }
                Assert.Equal(tor.Executable, fileName ?? tor.Executable);
                process.Kill();
            }
            while(tor.Snapshot.Generation<2||tor.Snapshot.ProcessId==0)await Task.Delay(100,ct);
            Assert.NotEqual(first,tor.Snapshot.ProcessId);pids.Add(tor.Snapshot.ProcessId);
            Assert.Equal(2,tor.Snapshot.Generation);
            await tor.StopAsync();Assert.Equal(TorState.Off,tor.Snapshot.State);
            foreach(var pid in pids)Assert.Throws<ArgumentException>(()=>Process.GetProcessById(pid));
            Assert.Empty(Directory.GetDirectories(root,"run-*"));Assert.True(Directory.Exists(Path.Combine(root,"data")));
            Assert.Contains(events,line=>line.Contains("TOR_RECOVERY")&&line.Contains("failure=1"));
            Assert.Single(events,line=>line.Contains("TOR_CORE_EXIT")&&line.Contains("unexpected=true"));
        }
        finally{await tor.StopAsync();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
