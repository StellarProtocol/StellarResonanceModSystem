using Stellar.Abstractions.Services;
using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.Ui;

/// <summary>LiveBoxElement (fw 2.38.0): a fixed-size layout + batch boundary for hot content (Motion Studio's 5 Hz time
/// label + seek slider re-laid-out the whole window on every change, canvasRebuild max 12-16 ms). These pin the box's
/// layout sizes (never content-derived), where a structural change inside a box is re-laid-out, and that a bubble around
/// a box never re-measures for the box's content.</summary>
public sealed class LiveBoxRulesTests
{
    [Fact]
    public void A_positive_size_is_fixed_min_equals_preferred_and_never_grows()
    {
        var a = LiveBoxRules.Axis(120f);
        Assert.Equal(120f, a.Min);
        Assert.Equal(120f, a.Preferred);
        Assert.Equal(0f, a.Flexible);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-5f)]
    public void Zero_or_less_hands_the_axis_to_the_parent_not_the_content(float size)
    {
        var a = LiveBoxRules.Axis(size);
        Assert.Equal(0f, a.Min);
        Assert.Equal(0f, a.Preferred);
        Assert.Equal(1f, a.Flexible);
    }

    [Fact]
    public void Structural_change_in_a_box_stays_in_the_box_even_inside_a_warming_branch()
    {
        Assert.Equal(StructuralScope.Box, LiveBoxRules.Route(inBox: true, inBackground: false));
        Assert.Equal(StructuralScope.Box, LiveBoxRules.Route(inBox: true, inBackground: true));
    }

    [Fact]
    public void Outside_a_box_the_routing_is_unchanged()
    {
        Assert.Equal(StructuralScope.Window, LiveBoxRules.Route(inBox: false, inBackground: false));
        Assert.Equal(StructuralScope.Background, LiveBoxRules.Route(inBox: false, inBackground: true));
    }

    [Fact]
    public void A_bubble_claims_content_of_its_own_box_or_none_but_not_of_a_box_nested_inside_it()
    {
        var outer = new LiveBoxGate();
        var inner = new LiveBoxGate();
        Assert.True(LiveBoxRules.BubbleMayClaim(bindingBox: null, ownerBox: null));    // no boxes at all
        Assert.True(LiveBoxRules.BubbleMayClaim(bindingBox: null, ownerBox: outer));   // box > bubble > text (text tagged later)
        Assert.True(LiveBoxRules.BubbleMayClaim(bindingBox: outer, ownerBox: outer));  // box > bubble > cond (lazy, tagged first)
        Assert.False(LiveBoxRules.BubbleMayClaim(bindingBox: inner, ownerBox: null));  // bubble > box > text
        Assert.False(LiveBoxRules.BubbleMayClaim(bindingBox: inner, ownerBox: outer)); // box > bubble > box > text
    }

    [Fact]
    public void Label_names_the_box_for_the_queue_diagnostics()
    {
        Assert.Equal("LiveBox:ps.time", LiveBoxRules.Label("photostudio.motionstudio", "ps.time", 0));
        Assert.Equal("LiveBox:photostudio.motionstudio.box2", LiveBoxRules.Label("photostudio.motionstudio", null, 2));
        Assert.Equal("LiveBox:w.box0", LiveBoxRules.Label("w", "", 0));
    }

    [Fact]
    public void Element_clips_by_default_and_keeps_its_build_time_size()
    {
        var box = new LiveBoxElement(new TextElement(() => "0:00"), 48f, 20f);
        Assert.True(box.Clip);
        Assert.Null(box.Name);
        Assert.Equal(48f, box.Width);
        Assert.Equal(20f, box.Height);
    }
}
