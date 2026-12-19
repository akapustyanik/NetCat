using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NetCat.Engine;
using Xunit;

namespace NetCat.Tests;

public sealed class ProcessHostStopAsyncTests
{
    [Fact]
    public async Task StopAsyncKillsHungProcessAndReportsTimeoutInsteadOfThrowing()
    {
        using var host = new ProcessHost();
        Exception? observed = null;
        host.ObserverError += error => observed = error;
        // Корневой powershell висит 25 секунд (Start-Sleep 25), а job-объект
        // заранее закрыт — TerminateJobObject пропускается, и единственный
        // способ остановить процесс — TerminateProcess по таймауту ожидания.
        // Старый код бросал TimeoutException наружу и терял процесс;
        // новый должен зафиксировать таймаут в ObserverError и доить дерево.
        host.Start(ProcessHost.PowerShellPath,
        [
            "-NoProfile", "-NonInteractive", "-Command", "Start-Sleep 25",
        ]);
        Assert.True(host.Running);

        var jobField = typeof(ProcessHost).GetField("job", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(jobField);
        // Обнуляем job-поле: старый StopAsync падает на job.IsClosed (NRE),
        // новый должен пройти дальше и поймать таймаут ожидания root-процесса.
        Assert.NotNull(jobField!.GetValue(host));
        jobField.SetValue(host, null);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        Exception? stopError = null;
        try { await host.StopAsync(); } catch (Exception ex) { stopError = ex; }
        sw.Stop();
        Assert.False(host.Running);
        Assert.Equal(0, host.Id);
        Assert.IsType<TimeoutException>(observed);
    }
}