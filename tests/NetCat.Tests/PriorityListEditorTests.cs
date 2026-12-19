using System.Linq;
using NetCat.Core;
using Xunit;

namespace NetCat.Tests;

public sealed class PriorityListEditorTests
{
    [Fact]
    public void MoveUp_PromotesItem_InOrderIsRank()
    {
        var editor = new PriorityListEditor();
        var a = new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "a.com", 8);
        var b = new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "b.com", 8);
        editor.Add(a); editor.Add(b);
        editor.MoveUp(1); // b moves above a
        Assert.Equal("b.com", editor.Items[0].Value);
        Assert.Equal("a.com", editor.Items[1].Value);
    }

    [Fact]
    public void ApplyPreset_SetsGuarantee()
    {
        var editor = new PriorityListEditor();
        var item = new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "yt.com", 8);
        editor.Add(item);
        editor.ApplyPreset(item, 16); // 1080p
        Assert.Equal(16, editor.Items[0].GuaranteeMbit, 3);
    }

    [Fact]
    public void SetLimit_ReplacesCeiling_ByImmutableRecord()
    {
        var editor = new PriorityListEditor();
        var item = new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "yt.com", 8);
        editor.Add(item);
        editor.SetLimit(item, 12);
        Assert.Equal(12, editor.Items[0].LimitMbit!.Value, 3);
        editor.SetLimit(item, null);
        Assert.Null(editor.Items[0].LimitMbit); // empty field = back to protected class
    }
}