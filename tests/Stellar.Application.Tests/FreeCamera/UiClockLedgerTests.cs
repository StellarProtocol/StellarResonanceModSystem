using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.FreeCamera;

// The scene freeze's game-UI clock (GameUiClock / UiClockLedger; KB Freeze-TimeScale-UI-Animations.md): while
// Time.timeScale = 0 the game's UI tweens and ZUIAnim Animators run on real time, the world stays frozen. Pinned:
//  1. nothing is switched outside a pause; a new pause starts a fresh book;
//  2. the poll is due on the first paused frame, every PollEvery paused frames, and the frame after a container play
//     (coalesced), never outside a pause;
//  3. an Animator records the mode it had ONCE (a replay while it is already switched keeps the game's original value);
//     one already unscaled is left alone;
//  4. a tween is recorded once (New once, then Again: the adapter pins exactly the New ones); the cap refuses switches it
//     could not put back;
//  5. the restore puts back only what the freeze still owns (an Animator still unscaled; a tween still independent with
//     the same target — a recycled tween is not overwritten; a target-less tween, the game's own provider kind, IS restored).
// Do not weaken.
public sealed class UiClockLedgerTests
{
    private const int Normal = 0;
    private const int Unscaled = UiClockLedger<string>.UnscaledMode;

    [Fact]
    public void Nothing_is_switched_outside_a_pause()
    {
        var l = new UiClockLedger<string>();
        Assert.False(l.NoteAnimator("a", 1, Normal));
        Assert.Equal(TweenNote.Refused, l.NoteTween(2, 3));
        l.RequestSweep();
        Assert.False(l.TakeSweep());
        Assert.Equal(0, l.AnimatorsSwitched + l.TweensSwitched);
    }

    [Fact]
    public void A_new_pause_starts_a_fresh_book()
    {
        var l = new UiClockLedger<string>();
        l.Begin();
        l.NoteAnimator("a", 1, Normal);
        l.NoteTween(2, 3);
        Assert.True(l.TakeSweep());
        l.End();
        Assert.False(l.Active);
        Assert.Equal(1, l.AnimatorsSwitched);   // kept for the restore after End
        l.Begin();
        Assert.Equal(0, l.AnimatorsSwitched + l.TweensSwitched + l.Sweeps);
        Assert.True(l.NoteAnimator("a", 1, Normal));
        Assert.Equal(1, l.AnimatorsSwitched);
    }

    [Fact]
    public void The_poll_is_due_on_the_first_paused_frame_and_once_per_request()
    {
        var l = new UiClockLedger<string>();
        l.Begin();
        Assert.True(l.TakeSweep());
        Assert.False(l.TakeSweep());
        l.RequestSweep();
        l.RequestSweep();   // two plays in one frame = one poll
        Assert.True(l.TakeSweep());
        Assert.False(l.TakeSweep());
        Assert.Equal(2, l.Sweeps);
        l.End();
        l.RequestSweep();
        Assert.False(l.TakeSweep());
    }

    [Fact]
    public void The_poll_also_runs_every_PollEvery_paused_frames_without_any_play()
    {
        var l = new UiClockLedger<string>();
        l.Begin();
        Assert.True(l.TakeSweep());   // frame 1
        for (var round = 0; round < 3; round++)
        {
            for (var f = 1; f < UiClockLedger<string>.PollEvery; f++) Assert.False(l.TakeSweep());
            Assert.True(l.TakeSweep());
        }
        Assert.Equal(4, l.Sweeps);
        l.RequestSweep();             // a play restarts the cadence from its own poll
        Assert.True(l.TakeSweep());
        for (var f = 1; f < UiClockLedger<string>.PollEvery; f++) Assert.False(l.TakeSweep());
        Assert.True(l.TakeSweep());
    }

    [Fact]
    public void An_animator_keeps_the_mode_it_had_at_the_first_switch()
    {
        var l = new UiClockLedger<string>();
        l.Begin();
        Assert.True(l.NoteAnimator("a", 1, 1));          // AnimatePhysics
        Assert.False(l.NoteAnimator("a", 1, Unscaled));  // played again, already switched
        Assert.True(l.NoteAnimator("a", 1, Normal));     // the game put it back: switch again, do not re-record
        Assert.Equal(1, l.AnimatorsSwitched);
        Assert.Equal(("a", 1), l.Animators[0]);
    }

    [Fact]
    public void An_animator_already_unscaled_or_without_a_pointer_is_left_alone()
    {
        var l = new UiClockLedger<string>();
        l.Begin();
        Assert.False(l.NoteAnimator("a", 1, Unscaled));
        Assert.False(l.NoteAnimator("b", 0, Normal));
        Assert.Equal(0, l.AnimatorsSwitched);
    }

    [Fact]
    public void A_tween_is_recorded_once_with_its_target()
    {
        var l = new UiClockLedger<string>();
        l.Begin();
        Assert.Equal(TweenNote.New, l.NoteTween(7, 70));
        Assert.Equal(TweenNote.Again, l.NoteTween(7, 71));   // the game reset its flag: flip again, keep the first record
        Assert.Equal(TweenNote.Refused, l.NoteTween(0, 70));
        Assert.Equal(TweenNote.New, l.NoteTween(8, 0));      // no target (the game's provider tweens): still recorded
        Assert.Equal(2, l.TweensSwitched);
        Assert.Equal(((nint)7, (nint)70), l.Tweens[0]);
    }

    [Fact]
    public void The_cap_refuses_switches_it_could_not_put_back()
    {
        var l = new UiClockLedger<string>();
        l.Begin();
        for (var i = 1; i <= UiClockLedger<string>.Cap; i++)
        {
            Assert.Equal(TweenNote.New, l.NoteTween(i, 1));
            Assert.True(l.NoteAnimator("a", i, Normal));
        }
        Assert.Equal(TweenNote.Refused, l.NoteTween(100000, 1));
        Assert.False(l.NoteAnimator("a", 100000, Normal));
        Assert.Equal(TweenNote.Again, l.NoteTween(1, 1));   // an already-recorded one still flips
        Assert.Equal(2, l.Overflow);
        Assert.Equal(UiClockLedger<string>.Cap, l.TweensSwitched);
    }

    [Theory]
    [InlineData(Unscaled, true)]
    [InlineData(Normal, false)]
    [InlineData(1, false)]
    public void An_animator_is_restored_only_while_still_unscaled(int current, bool restores) =>
        Assert.Equal(restores, UiClockLedger<string>.RestoresAnimator(current));

    [Theory]
    [InlineData(true, 70, 70, true)]
    [InlineData(false, 70, 70, false)]   // the game reset it already
    [InlineData(true, 71, 70, false)]    // recycled to a new owner
    [InlineData(true, 0, 0, true)]       // target-less (a provider tween), still independent: restored
    [InlineData(true, 71, 0, false)]     // target-less when switched, now serving a new owner
    public void A_tween_is_restored_only_while_the_freeze_still_owns_it(bool independent, long target, long recorded, bool restores) =>
        Assert.Equal(restores, UiClockLedger<string>.RestoresTween(independent, (nint)target, (nint)recorded));
}
