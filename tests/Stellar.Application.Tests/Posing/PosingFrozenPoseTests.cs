using System.Collections.Generic;
using Stellar.Application.Services;
using Xunit;

namespace Stellar.Application.Tests.Posing;

// In-game 2026-11-30: a pose picked while the scene freeze is on (Time.timeScale = 0) never showed — the game's play
// crossfades and the fade needs animation time. While frozen an action is played already held at FrozenPoseAt (a persist
// time makes the game set it with fade 0); the unfreeze lets it play on, as a pick made unfrozen would.
public sealed class PosingFrozenPoseTests
{
    [Fact]
    public void An_action_picked_while_frozen_is_played_held_and_plays_on_after_the_unfreeze()
    {
        var r = new PosingRig();
        var copy = r.Target(2);
        copy.Yaw = 1f;   // opens the copy before the freeze
        r.Freeze.Raise(true);
        r.Backend.Model(2).Calls.Clear();
        copy.PlayAction(9020);
        Assert.Equal(new[] { "play 9020 at 0.50" }, r.Backend.Model(2).Calls);
        r.Freeze.Raise(false);
        Assert.Equal(new[] { "play 9020 at 0.50", "frozen False", "moment -1.00" }, r.Backend.Model(2).Calls);
    }

    [Fact]
    public void Unfrozen_plays_are_unchanged()
    {
        var r = new PosingRig();
        var self = r.Target(1);
        self.PlayAction(9020);
        r.Freeze.Raise(true);
        r.Freeze.Raise(false);
        Assert.Equal(new[] { "play 9020", "frozen True", "frozen False" }, r.Backend.Model(1).Calls);
    }

    [Fact]
    public void A_copy_opened_by_a_frozen_pick_is_played_held_too()
    {
        var r = new PosingRig();
        r.Freeze.Raise(true);
        r.Target(2).PlayAction(9020);
        Assert.Equal(new[] { "play 9020 at 0.50", "frozen True" }, r.Backend.Model(2).Calls);
        var npc = r.Target(3);
        npc.PlayAction(9021);
        r.Backend.PendingLoads[0](true);   // the NPC model arrives while still frozen
        Assert.Equal(new[] { "play 9021 at 0.50", "frozen True" }, r.Backend.Model(3).Calls);
    }

    [Fact]
    public void A_held_moment_wins_over_the_freeze_hold_and_is_reapplied_on_unfreeze()
    {
        var r = new PosingRig();
        var t = r.Target(2);
        t.Yaw = 1f;
        r.Freeze.Raise(true);
        t.PlayAction(9020);
        t.Moment = 0.8f;
        r.Backend.Model(2).Calls.Clear();
        r.Freeze.Raise(false);
        Assert.Equal(new[] { "frozen False", "moment 0.80" }, r.Backend.Model(2).Calls);
    }

    [Fact]
    public void Letting_go_of_a_hold_while_frozen_keeps_the_pose_until_the_unfreeze()
    {
        var r = new PosingRig();
        var t = r.Target(2);
        t.PlayAction(9020);
        t.Moment = 0.3f;
        r.Freeze.Raise(true);
        r.Backend.Model(2).Calls.Clear();
        t.Moment = -1f;
        Assert.Empty(r.Backend.Model(2).Calls);   // a release now would crossfade, stuck at timeScale 0
        r.Freeze.Raise(false);
        Assert.Equal(new[] { "frozen False", "moment -1.00" }, r.Backend.Model(2).Calls);
    }

    [Fact]
    public void A_frozen_pick_logs_one_info_line()
    {
        var lines = new List<string>();
        var backend = new FakePosingBackend();
        var freeze = new FakeFreezeSignal();
        var svc = new PosingService(backend, () => true, freeze, _ => { }, () => 0, lines.Add);
        freeze.Raise(true);
        svc.Select(new Stellar.Abstractions.Domain.EntityId(1))!.PlayAction(9020);
        Assert.Single(lines);
        Assert.Contains("frozen re-pose: target=Self 1 action=9020 at=0.50", lines[0]);
    }
}
