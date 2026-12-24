using System.Windows;
using NetCat.Core;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;
public sealed partial class Candidate32UiAuditTests
{
    [Fact]
    public async Task FrontProxyEditorPreservesPasswordAndDirectModeIgnoresInactivePort() => await Sta.Run(() =>
    {
        var owner=new Window();new System.Windows.Interop.WindowInteropHelper(owner).EnsureHandle();var dialog=new EditorDialog(owner,"synthetic test");
        var p=NovemberFrontProxyTests.Profile();p.FrontProxy.Username="synthetic-user";p.FrontProxy.Password="synthetic-password";
        using var editor=new FrontProxyEditor(dialog,p.FrontProxy,()=>p,()=>new(),CancellationToken.None);
        Assert.Equal("",editor.Password.Password);Assert.Equal("synthetic-password",editor.Read().Password);
        editor.Mode.SelectedIndex=0;editor.Port.Text="invalid inactive value";Assert.Equal(FrontProxyMode.Direct,editor.Read().Mode);
        editor.Mode.SelectedIndex=1;editor.Port.Text="9050";editor.ClearCredentials.IsChecked=true;
        Assert.Equal("",editor.Read().Password);Assert.Equal("",editor.Read().Username);
        editor.Dispose();dialog.Close();owner.Close();return Task.CompletedTask;
    });
}
