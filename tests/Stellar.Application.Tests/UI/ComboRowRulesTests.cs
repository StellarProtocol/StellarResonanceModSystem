using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.Ui;

/// <summary>ComboRow extras (fw 2.38.0): picture slot / size / radius, the centred-square crop, the loading pulse, the
/// drawn ✕ coverage and the scroll kept across a re-read.</summary>
public sealed class ComboRowRulesTests
{
    [Theory]
    [InlineData(false, false, 0, 0f)]    // 2.36: nothing → no slot
    [InlineData(false, true, 0, 8f)]     // 2.36: dots only
    [InlineData(true, true, 0, 16f)]     // 2.36: an icon wins
    [InlineData(false, false, 20, 20f)]  // 2.38: a picture
    [InlineData(true, false, 12, 16f)]   // a small picture never narrows an icon slot
    [InlineData(true, true, 24, 24f)]
    public void The_slot_is_the_widest_marker_and_unchanged_without_pictures(bool icon, bool dot, int picture, float expected)
        => Assert.Equal(expected, ComboRowRules.Slot(icon, dot, picture));

    [Theory]
    [InlineData(20, 20, 5)]
    [InlineData(4, 12, 3)]
    [InlineData(40, 24, 6)]
    public void Picture_size_is_clamped_to_the_row_and_its_radius_is_a_quarter(int asked, int size, int radius)
    {
        Assert.Equal(size, ComboRowRules.PictureSize(asked));
        Assert.Equal(radius, ComboRowRules.PictureRadius(asked));
    }

    [Fact]
    public void Defaults_of_a_plain_row_add_nothing()
    {
        var row = new ComboRow("Qeno");
        Assert.Null(row.Picture);
        Assert.Null(row.Tag);
        Assert.Null(row.OnAction);
        Assert.Equal(20, row.PictureSize);
        Assert.False(row.PictureLoading);
    }

    [Fact]
    public void A_wide_region_is_cropped_to_its_centred_square()
    {
        var uv = ComboRowRules.CoverSquare(new UvRect(0f, 0f, 1f, 1f), 200, 100);
        Assert.Equal(0.25f, uv.X, 4);
        Assert.Equal(0.5f, uv.W, 4);
        Assert.Equal(0f, uv.Y, 4);
        Assert.Equal(1f, uv.H, 4);
    }

    [Fact]
    public void A_tall_atlas_region_is_cropped_inside_itself_and_a_square_is_untouched()
    {
        var uv = ComboRowRules.CoverSquare(new UvRect(0.5f, 0f, 0.25f, 1f), 400, 200);   // 100 × 200 px
        Assert.Equal(0.5f, uv.X, 4);
        Assert.Equal(0.25f, uv.W, 4);
        Assert.Equal(0.25f, uv.Y, 4);
        Assert.Equal(0.5f, uv.H, 4);
        var sq = new UvRect(0.1f, 0.2f, 0.5f, 0.5f);
        Assert.Equal(sq, ComboRowRules.CoverSquare(sq, 64, 64));
        Assert.Equal(sq, ComboRowRules.CoverSquare(sq, 0, 0));   // unknown size → unchanged
    }

    [Fact]
    public void The_loading_pulse_breathes_between_its_bounds()
    {
        for (var t = 0f; t < 3f; t += 0.05f)
        {
            var a = ComboRowRules.PulseAlpha(t);
            Assert.InRange(a, 0.349f, 1.001f);
        }
        Assert.Equal(1f, ComboRowRules.PulseAlpha(ComboRowRules.PulsePeriod / 4f), 3);
    }

    [Fact]
    public void The_cross_covers_its_centre_and_strokes_but_not_its_corners_or_edges()
    {
        const float size = 20f, thick = 3f;
        Assert.Equal(1f, ComboRowRules.CrossCoverage(10f, 10f, size, thick));    // centre
        Assert.Equal(1f, ComboRowRules.CrossCoverage(6f, 6f, size, thick));      // on a stroke
        Assert.Equal(1f, ComboRowRules.CrossCoverage(14f, 6f, size, thick));     // on the other stroke
        Assert.Equal(0f, ComboRowRules.CrossCoverage(0.5f, 0.5f, size, thick));  // corner (inset)
        Assert.Equal(0f, ComboRowRules.CrossCoverage(10f, 0.5f, size, thick));   // middle of an edge
        var edge = ComboRowRules.CrossCoverage(10f + 2.1f, 10f, size, thick);   // just off a stroke: partial (AA)
        Assert.InRange(edge, 0.01f, 0.99f);
    }

    [Theory]
    [InlineData(120f, 300f, 208f, 92f)]   // the list got shorter: clamped to the new bottom
    [InlineData(40f, 300f, 208f, 40f)]    // still fits: kept
    [InlineData(80f, 150f, 208f, 0f)]     // no longer scrolls
    public void The_scroll_is_kept_within_the_new_content(float old, float content, float viewport, float expected)
        => Assert.Equal(expected, ComboRowRules.KeepScroll(old, content, viewport));
}
