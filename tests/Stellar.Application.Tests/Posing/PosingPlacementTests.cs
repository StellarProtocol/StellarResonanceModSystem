using System.Linq;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
using Stellar.Application.Services;
using Stellar.Infrastructure.Game.Posing;
using Xunit;

namespace Stellar.Application.Tests.Posing;

// 2.38.0 IPosePlacement: placement off the anchor (clamped ±50 m, replayed into a model that arrives later), the
// keep-the-copy pose reset (falls back to the full reset where there is no finished copy), and the copy of you made by
// the first non-zero placement (takes a player photo-member slot, replays the whole intent into the copy).
public sealed class PosingPlacementTests
{
    [Fact]
    public void Placement_is_clamped_to_50_m_and_a_non_number_reads_as_0()
    {
        Assert.Equal(new PosePlacement(50f, -50f, 1.5f), PoseTarget.ClampPlacement(52.5f, -50.01f, 1.5f));
        Assert.Equal(new PosePlacement(49.5f, -45f, 0f), PoseTarget.ClampPlacement(49.5f, -45f, 0f));   // within the limit: unchanged
        Assert.Equal(new PosePlacement(0f, 0f, 0f), PoseTarget.ClampPlacement(float.NaN, float.PositiveInfinity, float.NegativeInfinity));
        Assert.True(PosePlacement.None.IsZero);
    }

    [Fact]
    public void Place_offset_follows_the_anchor_facing()
    {
        var (x, z) = PoseMath.PlaceOffset(0f, 1f, 2f);       // facing +Z: side = +X, forward = +Z
        Assert.Equal(1.0, x, 4);
        Assert.Equal(2.0, z, 4);
        (x, z) = PoseMath.PlaceOffset(90f, 1f, 2f);          // facing +X: side = −Z, forward = +X
        Assert.Equal(2.0, x, 4);
        Assert.Equal(-1.0, z, 4);
    }

    [Fact]
    public void A_player_placement_opens_the_copy_once_and_moves_it()
    {
        var r = new PosingRig();
        var t = r.Target(2);
        Assert.Equal(PoseResult.Applied, t.SetPlacement(1f, 0f, 0f));
        Assert.Single(r.Backend.Opened);
        Assert.Equal(PoseResult.Applied, t.SetPlacement(1f, 2f, 0.5f));
        Assert.Equal(new[] { "place 1.00,0.00,0.00", "place 1.00,2.00,0.50" }, r.Backend.Model(2).Calls);
        Assert.Equal(new PosePlacement(1f, 2f, 0.5f), t.Placement);
        Assert.True(t.IsCopy);
    }

    [Fact]
    public void A_placement_while_an_npc_loads_is_applied_on_arrival()
    {
        var r = new PosingRig();
        var t = r.Target(3);
        Assert.Equal(PoseResult.Loading, t.SetPlacement(0f, 3f, 0f));
        Assert.False(t.IsCopy);
        r.Backend.PendingLoads.Single()(true);
        Assert.Contains("place 0.00,3.00,0.00", r.Backend.Model(3).Calls);
        Assert.True(t.IsCopy);
    }

    [Fact]
    public void ResetPose_keeps_a_ready_copy_and_undoes_every_touched_control()
    {
        var r = new PosingRig();
        var t = r.Target(2);
        t.PlayAction(9020);
        t.Yaw = 40f;
        t.SetPlacement(2f, 0f, 0f);
        t.ResetPose();
        var m = r.Backend.Model(2);
        Assert.Equal(PoseTouches.Action | PoseTouches.Yaw | PoseTouches.Place, m.KeptReset);
        Assert.Equal(0, m.CloseCount);                       // the copy stays
        Assert.Equal(PoseTargetState.Ready, t.State);
        Assert.Equal(PosePlacement.None, t.Placement);
        Assert.Equal(0f, t.Yaw);
        Assert.True(t.IsCopy);
        t.SetExpression(1003, true);                         // the next control reuses the same copy
        Assert.Single(r.Backend.Opened);
    }

    [Fact]
    public void ResetPose_without_a_finished_copy_is_the_full_reset()
    {
        var r = new PosingRig();
        var npc = r.Target(3);
        npc.PlayAction(9020);                                // still loading
        npc.ResetPose();
        Assert.Equal(PoseTargetState.Idle, npc.State);
        Assert.Equal(1, r.Backend.Model(3).CloseCount);

        var me = r.Target(1);                                // you, posed live: today's reset
        me.PlayAction(9020);
        me.ResetPose();
        Assert.Equal(PoseTargetState.Idle, me.State);
        Assert.Equal(1, r.Backend.Model(1).CloseCount);
        Assert.Null(r.Backend.Model(1).KeptReset);
    }

    [Fact]
    public void A_summon_placement_moves_its_own_model_and_is_never_a_copy()
    {
        var r = new PosingRig();
        r.Backend.Kinds[8] = PersonKind.Summoned;
        var t = r.Target(8);
        Assert.Equal(PoseResult.Applied, t.SetPlacement(0f, 0f, 1f));
        Assert.False(t.IsCopy);
        t.ResetPose();
        Assert.Equal(PoseTouches.Place, r.Backend.Model(8).KeptReset);
        Assert.Equal(0, r.Backend.Model(8).CloseCount);
    }

    [Fact]
    public void You_on_the_anchor_stay_live()
    {
        var r = new PosingRig();
        var me = r.Target(1);
        Assert.Equal(PoseResult.Applied, me.SetPlacement(0f, 0f, 0f));
        Assert.Empty(r.Backend.Opened);                      // nothing moves, nothing opens
        Assert.False(me.IsCopy);
        Assert.False(r.Svc.TryGetVisiblePosition(new EntityId(1), out _));
    }

    [Fact]
    public void The_first_placement_on_you_makes_a_copy_and_replays_the_pose_into_it()
    {
        var r = new PosingRig();
        var changes = 0;
        r.Svc.Changed += () => changes++;
        var me = r.Target(1);
        me.PlayAction(9020);
        me.Yaw = 30f;
        changes = 0;
        Assert.Equal(PoseResult.Applied, me.SetPlacement(1f, 0f, 0f));
        var m = r.Backend.Model(1);
        Assert.Single(r.Backend.Opened);                     // the live model makes the copy itself
        Assert.Equal(new[] { "play 9020", "yaw 30", "place 1.00,0.00,0.00", "copy undo Action, Yaw",
            "play 9020", "yaw 30", "place 1.00,0.00,0.00" }, m.Calls);
        Assert.True(me.IsCopy);
        Assert.True(r.Svc.TryGetVisiblePosition(new EntityId(1), out _));
        Assert.Equal(1, changes);
        Assert.Equal(PoseResult.Applied, me.SetPlacement(0f, 0f, 0f));   // back on the anchor: the copy stays
        Assert.True(me.IsCopy);
    }

    [Fact]
    public void The_copy_of_you_survives_ResetPose_and_goes_with_Reset()
    {
        var r = new PosingRig();
        var me = r.Target(1);
        me.SetPlacement(0f, 2f, 0f);
        me.ResetPose();
        Assert.True(me.IsCopy);
        Assert.Equal(PoseTargetState.Ready, me.State);
        Assert.Equal(PoseTouches.Place, r.Backend.Model(1).KeptReset);
        me.Reset();
        Assert.False(me.IsCopy);
        Assert.Equal(PoseTargetState.Idle, me.State);
        Assert.Equal(1, r.Backend.Model(1).CloseCount);
    }

    [Fact]
    public void A_failed_copy_of_you_leaves_you_live_and_unplaced()
    {
        var r = new PosingRig();
        r.Backend.FailSelfCopy = true;
        var me = r.Target(1);
        Assert.Equal(PoseResult.Unavailable, me.SetPlacement(1f, 0f, 0f));
        Assert.False(me.IsCopy);
        Assert.Equal(PosePlacement.None, me.Placement);
        Assert.Equal(PoseTargetState.Ready, me.State);
    }

    [Fact]
    public void The_copy_of_you_takes_a_player_slot()
    {
        var r = new PosingRig();
        r.Backend.Limit = 3;                                 // you + 2 other players
        r.Target(2).PlayAction(9020);
        r.Target(4).PlayAction(9020);
        var me = r.Target(1);
        Assert.Equal(PoseResult.Full, me.SetPlacement(1f, 0f, 0f));
        Assert.False(me.IsCopy);
        r.Target(4).Reset();                                 // frees a slot
        Assert.Equal(PoseResult.Applied, me.SetPlacement(1f, 0f, 0f));
        Assert.True(me.IsCopy);
        Assert.Equal(PoseResult.Full, r.Target(5).PlayAction(9020));   // and holds it against other players
    }
}
