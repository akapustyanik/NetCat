using System.Collections.Generic;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class PriorityClassifierTests
{
    [Fact]
    public void DomainItem_MatchesHostAndSubdomain()
    {
        var c = new PriorityClassifier(new List<PriorityItem>
        {
            new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "youtube.com", 8)
        });
        Assert.True(c.IsPriority("youtube.com", null));
        Assert.True(c.IsPriority("www.youtube.com", null));   // suffix
        Assert.False(c.IsPriority("notyoutube.com", null));
    }

    [Fact]
    public void EmptyList_MatchesNothing()
    {
        var c = new PriorityClassifier(new List<PriorityItem>());
        Assert.False(c.IsPriority("youtube.com", "youtube.exe"));
    }

    [Fact]
    public void CappedEntry_DoesNotMatch_OnlyProtectedDo()
    {
        var c = new PriorityClassifier(new List<PriorityItem>
        {
            new PriorityItem(System.Guid.Empty, PriorityItemType.Domain, "capped.com", 8, LimitMbit: 10)
        });
        Assert.False(c.IsPriority("capped.com", null)); // capped => own static bucket, excluded from PI
    }

    [Fact]
    public void ProcessItem_MatchesProcessCaseInsensitiveAndNoHostFire()
    {
        var c = new PriorityClassifier(new List<PriorityItem>
        {
            new PriorityItem(Guid.Empty, PriorityItemType.Process, "aria2c.exe", 8)
        });
        // Process match, case insensitive
        Assert.True(c.IsPriority(null, @"C:\Tools\ArIa2C.EXE")); // substring semantics: a full path must match the bare name (== regression fails here)
        // No host match when only host provided
        Assert.False(c.IsPriority("example.com", null));
        Assert.False(c.IsPriority("aria2c.exe", null)); // a Process item's value must not fire on host, even when host equals the value
    }
}
