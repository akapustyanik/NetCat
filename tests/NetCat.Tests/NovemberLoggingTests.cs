using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class NovemberLoggingTests
{
    [Theory]
    [InlineData("outbound/vless[vpn-user]: dial tcp 192.0.2.1:443: i/o timeout", SemanticLogCategory.VpnUpstreamTimeout)]
    [InlineData("outbound/vless[vpn-user]: lookup endpoint.example: context deadline exceeded", SemanticLogCategory.VpnEndpointDnsFailure)]
    [InlineData("outbound/socks[vpn]: EOF", SemanticLogCategory.VpnTransportClosed)]
    [InlineData("inbound/socks[vpn-return]: bind: system lacked sufficient buffer space or because a queue was full.", SemanticLogCategory.LocalSocketResources)]
    [InlineData("outbound/socks[vpn]: dial tcp 127.0.0.1:49313: target machine actively refused it", SemanticLogCategory.LocalProxyUnavailable)]
    public void NativeFailureStormRetainsExamplesAndAccurateCause(string sample, SemanticLogCategory category)
    {
        var log = new SemanticLogCoalescer();
        var now = DateTimeOffset.UtcNow; int ui = 0, raw = 0;
        for (int i = 0; i < 10000; i++)
        {
            log.Ingest(sample, now.AddTicks(i), out var visible, out var diagnostic, out _);
            if (visible != null) ui++;
            if (diagnostic != null) raw++;
        }
        Assert.Equal(category, SemanticLogCoalescer.Classify(sample));
        Assert.Equal(1, ui); Assert.Equal(5, raw);
        var summary = Assert.Single(log.FlushExpired(now.AddSeconds(11)));
        Assert.Contains("10000", summary);
        if (category != SemanticLogCategory.VpnUpstreamTimeout) Assert.DoesNotContain("таймаут вышестоящего", summary);
    }

    [Fact]
    public void RepeatedStructuralObservationsKeepTransitionsAndHeartbeat()
    {
        var log = new StateObservationLog(TimeSpan.FromSeconds(60));
        var now = DateTimeOffset.UtcNow;
        Assert.True(log.ShouldWrite("healthy-structure", now, out _));
        for (int i = 1; i <= 10000; i++) Assert.False(log.ShouldWrite("healthy-structure", now.AddTicks(i), out _));
        Assert.True(log.ShouldWrite("healthy-structure", now.AddSeconds(60), out var repeated));
        Assert.Equal(10000, repeated);
        Assert.True(log.ShouldWrite("missing", now.AddSeconds(60).AddTicks(1), out _));
        Assert.True(log.ShouldWrite("healthy-structure", now.AddSeconds(60).AddTicks(2), out _));
    }
}
