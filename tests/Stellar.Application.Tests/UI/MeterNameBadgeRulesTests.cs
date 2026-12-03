using System;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.Ui;

// MeterRowElement.ReserveNameBadge + MeterRowData.NameBadge (fw 2.39.0): opt-in, off by default (a row built without it
// is unchanged); a fixed slot edge per row size; a throwing poll = no slot; an empty uv = the whole texture.
public sealed class MeterNameBadgeRulesTests
{
    [Fact]
    public void Not_opted_in_by_default()
    {
        var el = new MeterRowElement(() => default(MeterRowData));
        Assert.Null(el.ReserveNameBadge);
        Assert.False(MeterNameBadgeRules.Reserved(el.ReserveNameBadge));
        var d = default(MeterRowData);
        Assert.Null(d.NameBadge);
        Assert.Equal(default, d.NameBadgeUv);
    }

    [Fact]
    public void Opt_in_is_an_init_property_and_keeps_the_positional_ctor()
    {
        Func<bool> on = () => true;
        var el = new MeterRowElement(() => default(MeterRowData), null) { ReserveNameBadge = on };
        Assert.Same(on, el.ReserveNameBadge);
        // The record's primary ctor is still exactly (Data, OnRightClick): plugins built before 2.39 keep binding to it.
        var ctors = typeof(MeterRowElement).GetConstructors();
        Assert.Contains(ctors, c => c.GetParameters().Length == 2
            && c.GetParameters()[0].ParameterType == typeof(Func<MeterRowData>)
            && c.GetParameters()[1].ParameterType == typeof(Action));
    }

    [Fact]
    public void Reserved_follows_the_poll()
    {
        bool flag = true;
        Func<bool> poll = () => flag;
        Assert.True(MeterNameBadgeRules.Reserved(poll));
        flag = false;
        Assert.False(MeterNameBadgeRules.Reserved(poll));
    }

    [Fact]
    public void A_throwing_poll_reserves_nothing()
        => Assert.False(MeterNameBadgeRules.Reserved(() => throw new InvalidOperationException()));

    [Theory]
    [InlineData(MeterRowStyle.Classic, MeterRowDensity.Normal, 18f)]
    [InlineData(MeterRowStyle.Classic, MeterRowDensity.Mini, 18f)]   // Classic ignores Density
    [InlineData(MeterRowStyle.Rounded, MeterRowDensity.Normal, 18f)]
    [InlineData(MeterRowStyle.Rounded, MeterRowDensity.Compact, 16f)]
    [InlineData(MeterRowStyle.Rounded, MeterRowDensity.Mini, 14f)]
    public void Slot_edge_per_row_size(MeterRowStyle style, MeterRowDensity density, float edge)
        => Assert.Equal(edge, MeterNameBadgeRules.SlotSize(style, density));

    [Fact]
    public void Slot_fits_inside_every_row_height()
    {
        Assert.True(MeterNameBadgeRules.SlotSize(MeterRowStyle.Rounded, MeterRowDensity.Mini) < MeterRowDensityRules.MiniRowH);
        Assert.True(MeterNameBadgeRules.SlotSize(MeterRowStyle.Rounded, MeterRowDensity.Compact) < MeterRowDensityRules.CompactRowH);
    }

    [Fact]
    public void Empty_uv_means_the_whole_texture()
    {
        Assert.Equal(new UvRect(0f, 0f, 1f, 1f), MeterNameBadgeRules.EffectiveUv(default));
        Assert.Equal(new UvRect(0f, 0f, 1f, 1f), MeterNameBadgeRules.EffectiveUv(new UvRect(0.5f, 0.5f, 0f, 0.25f)));
        var atlas = new UvRect(0.25f, 0.5f, 0.125f, 0.125f);
        Assert.Equal(atlas, MeterNameBadgeRules.EffectiveUv(atlas));
    }

    [Fact]
    public void Density_mask_leaves_the_badge_alone()
    {
        // Compact / Mini mask what they don't draw; the badge is drawn at every size, so the mask must not clear it.
        var tex = new object();
        var d = new MeterRowData { NameBadge = tex, NameBadgeUv = new UvRect(0f, 0f, 0.5f, 0.5f) };
        MeterRowDensityRules.Mask(ref d, MeterRowDensity.Mini);
        Assert.Same(tex, d.NameBadge);
        Assert.Equal(new UvRect(0f, 0f, 0.5f, 0.5f), d.NameBadgeUv);
    }
}
