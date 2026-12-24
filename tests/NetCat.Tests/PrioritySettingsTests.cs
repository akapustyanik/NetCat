using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;
public sealed class PrioritySettingsTests
{
    [Fact]
    public void NewPriorityFields_ParticipateInRoutingFingerprint()
    {
        var a = new AppSettings();
        var b = new AppSettings();
        b.PriorityEnabled = true;
        b.PriorityItems.Add(new PriorityItem(Guid.Empty, PriorityItemType.Domain, "youtube.com", 16));
        var desired = new DesiredRuntimeState(); // real Build signature: (AppSettings, DesiredRuntimeState, NetworkSnapshot?, …)

        var fa = EffectiveRuntimeConfigBuilder.Build(a, desired, null);
        var fb = EffectiveRuntimeConfigBuilder.Build(b, desired, null);

        Assert.NotEqual(fa.RoutingRulesFingerprint, fb.RoutingRulesFingerprint);
    }

    [Fact]
    public void Migration_DefaultsToggleOff_AndClampsGuaranteeAndLimit()
    {
        Assert.False(new AppSettings().PriorityEnabled); // GC: toggle defaults to OFF
        var s = new AppSettings { PriorityEnabled = true };
        s.PriorityItems.Add(new PriorityItem(Guid.Empty, PriorityItemType.Domain, "x.com", -5));
        s.PriorityItems.Add(new PriorityItem(Guid.Empty, PriorityItemType.Domain, "y.com", 8, -2));
        SettingsMigration.Apply(s);
        Assert.True(s.PriorityEnabled);                 // explicit user value preserved
        Assert.All(s.PriorityItems, i => Assert.True(i.GuaranteeMbit >= 1)); // clamped
        Assert.Equal(1.0, s.PriorityItems[1].LimitMbit); // invalid ceiling clamped to 1
        Assert.Null(s.PriorityItems[0].LimitMbit);       // unset stays unset
    }

    [Fact]
    public void PriorityEnabledOnly_ParticipateInRoutingFingerprint()
    {
        // T1 M1: the toggle ALONE must change the fingerprint — catches PriorityEnabled
        // being dropped from the fingerprint object (the bundled fact could mask it).
        var a = new AppSettings();
        var b = new AppSettings();
        b.PriorityEnabled = true;
        var desired = new DesiredRuntimeState();

        var fa = EffectiveRuntimeConfigBuilder.Build(a, desired, null);
        var fb = EffectiveRuntimeConfigBuilder.Build(b, desired, null);

        Assert.NotEqual(fa.RoutingRulesFingerprint, fb.RoutingRulesFingerprint);
    }

    [Fact]
    public void PriorityItemsOnly_ParticipateInRoutingFingerprint()
    {
        // T1 M2: the items list ALONE must change the fingerprint — catches PriorityItems
        // being dropped from the fingerprint object.
        var a = new AppSettings();
        var b = new AppSettings();
        b.PriorityItems.Add(new PriorityItem(Guid.Empty, PriorityItemType.Domain, "youtube.com", 16));
        var desired = new DesiredRuntimeState();

        var fa = EffectiveRuntimeConfigBuilder.Build(a, desired, null);
        var fb = EffectiveRuntimeConfigBuilder.Build(b, desired, null);

        Assert.NotEqual(fa.RoutingRulesFingerprint, fb.RoutingRulesFingerprint);
    }
}
