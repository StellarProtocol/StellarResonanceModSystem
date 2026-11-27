using System.Collections.Generic;
using Stellar.Abstractions.Services;
using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.Ui;

/// <summary>ComboBoxElement (fw 2.36.0): the Unity-free rules — tag stripping, filtering, highlight movement, Enter and
/// focus-loss resolution, the accent match markup and keep-in-view scrolling.</summary>
public sealed class ComboBoxRulesTests
{
    private const string Open = "[", Close = "]";

    // ── StripTags ────────────────────────────────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData("Player A", "Player A")]
    [InlineData("Player A <color=#8fa4a8>· player</color>", "Player A · player")]
    [InlineData("<b>Bold</b> and <#ff0000>red</color>", "Bold and red")]
    [InlineData("a <3 b", "a <3 b")]                       // not a tag: '<' then a digit
    [InlineData("x < y > z", "x < y > z")]                 // not a tag: '<' then a space
    [InlineData("<noparse><b>raw</b></noparse> ok", "<b>raw</b> ok")]
    [InlineData("", "")]
    public void StripTagsShowsWhatTheUserSees(string raw, string plain) =>
        Assert.Equal(plain, ComboBoxRules.StripTags(raw));

    [Fact]
    public void StripTagsToleratesNull() => Assert.Equal("", ComboBoxRules.StripTags(null));

    // ── Filter ───────────────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void FilterIsCaseInsensitiveContainsInPluginOrder()
    {
        var keys = new List<string> { "You", "Player A", "Guide", "Player B", "Archiver Bell" };
        var into = new List<int>();
        ComboBoxRules.Filter(keys, "ER B", into);
        Assert.Equal(new[] { 3, 4 }, into);
    }

    [Fact]
    public void EmptyQueryKeepsEveryRow()
    {
        var into = new List<int> { 99 };
        ComboBoxRules.Filter(new List<string> { "a", "b" }, "", into);
        Assert.Equal(new[] { 0, 1 }, into);
    }

    [Fact]
    public void NoMatchClearsTheResult()
    {
        var into = new List<int> { 1 };
        ComboBoxRules.Filter(new List<string> { "a" }, "zzz", into);
        Assert.Empty(into);
    }

    // ── Highlight movement ───────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void PickStartsOnTheTopMatchTypeOrPickOnNothing()
    {
        Assert.Equal(0, ComboBoxRules.InitialHighlight(ComboBoxMode.Pick, 3));
        Assert.Equal(-1, ComboBoxRules.InitialHighlight(ComboBoxMode.Pick, 0));
        Assert.Equal(-1, ComboBoxRules.InitialHighlight(ComboBoxMode.TypeOrPick, 3));
    }

    [Theory]
    [InlineData(ComboBoxMode.Pick, 0, 1, 3, 1)]
    [InlineData(ComboBoxMode.Pick, 2, 1, 3, 2)]         // clamp at the bottom
    [InlineData(ComboBoxMode.Pick, 0, -1, 3, 0)]        // clamp at the top
    [InlineData(ComboBoxMode.TypeOrPick, -1, 1, 3, 0)]  // ↓ from nothing → first
    [InlineData(ComboBoxMode.TypeOrPick, -1, -1, 3, 2)] // ↑ from nothing → last
    [InlineData(ComboBoxMode.TypeOrPick, 0, -1, 3, -1)] // ↑ on the first clears ("Enter keeps what you typed")
    [InlineData(ComboBoxMode.TypeOrPick, 1, -1, 3, 0)]
    [InlineData(ComboBoxMode.Pick, 0, 1, 0, -1)]        // no rows
    [InlineData(ComboBoxMode.Pick, 5, 0, 3, 2)]         // delta 0 re-clamps after a shrink
    public void MoveHighlightClamps(ComboBoxMode mode, int current, int delta, int count, int expected) =>
        Assert.Equal(expected, ComboBoxRules.MoveHighlight(mode, current, delta, count));

    // ── Enter ────────────────────────────────────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData(ComboBoxMode.Pick, 0, 2, (int)ComboEnter.PickRow)]
    [InlineData(ComboBoxMode.Pick, -1, 0, (int)ComboEnter.None)]          // no match: Enter does nothing
    [InlineData(ComboBoxMode.TypeOrPick, -1, 2, (int)ComboEnter.CommitText)]
    [InlineData(ComboBoxMode.TypeOrPick, -1, 0, (int)ComboEnter.CommitText)]
    [InlineData(ComboBoxMode.TypeOrPick, 1, 2, (int)ComboEnter.CommitRow)]
    [InlineData(ComboBoxMode.TypeOrPick, 4, 2, (int)ComboEnter.CommitText)] // stale highlight past the list = none
    public void EnterResolvesPerMode(ComboBoxMode mode, int highlight, int count, int expected) =>
        Assert.Equal((ComboEnter)expected, ComboBoxRules.ResolveEnter(mode, highlight, count));

    // ── Focus loss ───────────────────────────────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData(true, true, true, (int)ComboFocusLoss.Cancel)]        // Esc wins over everything
    [InlineData(false, true, false, (int)ComboFocusLoss.AwaitRelease)] // press on a row / the scrollbar / the ▾
    [InlineData(false, false, true, (int)ComboFocusLoss.Keep)]         // Enter found nothing, focus is coming back
    [InlineData(false, false, false, (int)ComboFocusLoss.ClickAway)]
    public void FocusLossIsClassified(bool esc, bool heldOverList, bool enterRefocus, int expected) =>
        Assert.Equal((ComboFocusLoss)expected, ComboBoxRules.ClassifyFocusLoss(esc, heldOverList, enterRefocus));

    [Fact]
    public void ClickAwayCommitsOnlyTypeOrPick()
    {
        Assert.True(ComboBoxRules.ClickAwayCommits(ComboBoxMode.TypeOrPick));
        Assert.False(ComboBoxRules.ClickAwayCommits(ComboBoxMode.Pick));
    }

    [Fact]
    public void IndexOfValueIgnoresCase()
    {
        var values = new List<string> { "Pictures/Photo Studio", "D:/Shots" };
        Assert.Equal(0, ComboBoxRules.IndexOfValue(values, "pictures/photo studio"));
        Assert.Equal(-1, ComboBoxRules.IndexOfValue(values, "other"));
        Assert.Equal(-1, ComboBoxRules.IndexOfValue(values, ""));
    }

    // ── Match markup ─────────────────────────────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData("Player B", "er b", "Play[er B]")]
    [InlineData("Archiver Bell", "ER B", "Archiv[er B]ell")]
    [InlineData("Player B", "", "Player B")]
    [InlineData("Player B", "zzz", "Player B")]
    [InlineData("Player B <color=#m>· player</color>", "er b", "Play[er B] <color=#m>· player</color>")]
    // A match crossing a tag closes before it and re-opens after it, so the label's own span stays balanced.
    [InlineData("Player <color=#m>A</color> x", "r a", "Playe[r ]<color=#m>[A]</color> x")]
    // Markup inside a noparse region steps out of it (it would otherwise show literally).
    [InlineData("<noparse>a<b>c</noparse>", "<b>", "<noparse>a</noparse>[<noparse><b></noparse>]<noparse>c</noparse>")]
    public void HighlightWrapsTheFirstVisibleMatch(string raw, string query, string expected) =>
        Assert.Equal(expected, ComboBoxRules.Highlight(raw, query, Open, Close));

    [Fact]
    public void HighlightMatchesOnlyTheFirstOccurrence() =>
        Assert.Equal("[ab]-ab", ComboBoxRules.Highlight("ab-ab", "AB", Open, Close));

    // ── Keep in view ─────────────────────────────────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData(0, 0f, 0f)]        // already visible
    [InlineData(7, 0f, 0f)]        // last fully visible row of 8 (7·28 + 26 = 222 ≤ 222)
    [InlineData(8, 0f, 28f)]       // one below → scroll by one pitch
    [InlineData(2, 100f, 56f)]     // above the view → its top
    [InlineData(-1, 40f, 40f)]     // no highlight → unchanged
    public void ScrollToKeepMovesTheLeast(int index, float offset, float expected) =>
        Assert.Equal(expected, ComboBoxRules.ScrollToKeep(index, 26f, 2f, 8 * 26f + 7 * 2f, offset), 3);
}
