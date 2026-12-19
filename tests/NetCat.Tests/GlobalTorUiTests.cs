using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NetCat.Core;
using NetCat.UI;
using NetCat.Updater;
using Xunit;

namespace NetCat.Tests;
public sealed partial class Candidate32UiAuditTests
{
    [Fact]
    public Task ProjectionCoalescesBurstAndDispatcherLatencyIsMeasured()=>Sta.Run(async()=>
    {
        var errors=new List<Exception>();using var projection=new UiProjection(errors.Add);int value=0;
        using var monitor=new UiResponsivenessMonitor(Dispatcher.CurrentDispatcher,_=>{});
        await Task.Run(()=>{for(int i=1;i<=10000;i++){int latest=i;projection.PostCoalesced("runtime",()=>value=latest);}});
        await Task.Delay(180);Assert.Equal(10000,value);Assert.True(projection.Coalesced>=9900);Assert.True(projection.Executed<100);
        await Dispatcher.CurrentDispatcher.InvokeAsync(()=>Thread.Sleep(180),DispatcherPriority.Send);
        await Task.Delay(150);var metrics=monitor.Capture();Assert.True(metrics.MaximumLatencyMilliseconds>=70);Assert.Empty(errors);
        var evidence=new{Metrics=metrics,projection.Posted,projection.Executed,projection.Coalesced,projection.MaximumQueueMilliseconds};
        await File.WriteAllTextAsync(Path.Combine(RoutingTests.FindRoot(),"artifacts","global-ui-responsiveness.json"),JsonSerializer.Serialize(evidence));
    });
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task ModuleCardFillIsClippedAndRendersRealProgressWithoutHidingSelection(bool light)=>Sta.Run(async()=>
    {
        using var vm=new MainViewModel(new SettingsStore(root),new());Theme.Apply(light?"#f4f6f8":"#141414","#e000c1");
        var window=new MainWindow(vm);try
        {
            vm.ApplyModuleChecks([ModuleUpdateAvailabilityTests.Supported()]);((TabControl)window.FindName("Pages")).SelectedIndex=4;
            window.Width=1180;window.Height=840;window.Show();window.UpdateLayout();
            var list=(ListBox)window.FindName("ModulesGrid");list.SelectedIndex=0;list.ScrollIntoView(vm.Modules[0]);window.UpdateLayout();
            var item=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);var fill=Assert.Single(VisualChildren<ModuleProgressFill>(item));
            var target=Path.Combine(RoutingTests.FindRoot(),"artifacts","global-tor-ui");Directory.CreateDirectory(target);
            long sequence=0;
            foreach(var step in new[]{(0d,UpdateProgressPhase.Downloading),(25d,UpdateProgressPhase.Downloading),(50d,UpdateProgressPhase.Downloading),(75d,UpdateProgressPhase.Downloading),(80d,UpdateProgressPhase.Verifying),(94d,UpdateProgressPhase.Installing),(100d,UpdateProgressPhase.Completed),(79d,UpdateProgressPhase.Failed),(79d,UpdateProgressPhase.Cancelled)})
            {
                sequence++;vm.ReportUpdateProgress(new(vm.Modules[0].Key,200+sequence,sequence,step.Item2,step.Item1,false));
                await Task.Delay(180);window.UpdateLayout();
                Assert.Equal(step.Item1,fill.Percent);Assert.Equal(vm.Modules[0].ShowProgress?Visibility.Visible:Visibility.Collapsed,fill.Visibility);
                Assert.True(item.IsSelected);Assert.Empty(VisualChildren<ProgressBar>(item));
                var content=(FrameworkElement)window.Content;var image=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(content);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(Path.Combine(target,$"module-fill-{(light?"light":"dark")}-{step.Item2}-{step.Item1}.png"));encoder.Save(file);
                list.SelectedIndex=-1;window.UpdateLayout();Assert.False(item.IsSelected);Assert.Equal(step.Item1,fill.Percent);
                var unselected=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);unselected.Render(content);
                var alternate=new PngBitmapEncoder();alternate.Frames.Add(BitmapFrame.Create(unselected));using var other=File.Create(Path.Combine(target,$"module-fill-{(light?"light":"dark")}-{step.Item2}-{step.Item1}-unselected.png"));alternate.Save(other);list.SelectedIndex=0;
            }
        }
        finally{window.CloseTestWindow();Theme.Apply(new());}
    });
}
