using System;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Application.Services;

/// <summary>
/// Framework 2.38.0 posing additions (<see cref="IPosePlacement"/>): placement off the anchor, the keep-the-copy pose reset
/// and the copy of you. You are posed live (no copy) until the first non-zero placement: the live model then makes a copy
/// of you (<see cref="PlaceOutcome.Copied"/>) and the whole intent is replayed into it — the copy holds a player
/// photo-member slot from then on (<see cref="CopySlot"/>) and only a full reset / release removes it. Main thread.
/// </summary>
internal sealed partial class PoseTarget
{
    /// <summary>Metres a placement may move a person off their anchor on each axis (Motion Studio's copy range;
    /// raised 30 → 50 m, user 2026-12-02).</summary>
    internal const float MaxPlacement = 50f;

    private bool _selfCopy;   // you are seen as a copy of you (made by a placement) until a full reset / release

    public PosePlacement Placement => _intent.Placement;

    public bool IsCopy => State == PoseTargetState.Ready && Kind switch
    {
        PersonKind.Self => _selfCopy,
        PersonKind.Player or PersonKind.Npc => true,
        _ => false,   // a summon is posed on its own model: ISummoned.Release removes it, not a reset
    };

    /// <summary>The photo-member slot kind this target uses now: a player's copy and the copy of you count as players,
    /// an NPC stand-in as an NPC; null = none (you live, a summon, nothing made yet, a refused open).</summary>
    internal PersonKind? CopySlot => Kind switch
    {
        PersonKind.Self => _selfCopy && HoldsModel ? PersonKind.Player : null,
        PersonKind.Player or PersonKind.Npc => HoldsModel ? Kind : null,
        _ => null,
    };

    public PoseResult SetPlacement(float side, float forward, float height)
    {
        if (!Usable) return PoseResult.Unavailable;
        var p = ClampPlacement(side, forward, height);
        var makesCopy = Kind == PersonKind.Self && !_selfCopy && !p.IsZero;
        if (makesCopy) return PlaceAsCopy(p);
        if (Kind == PersonKind.Self && !_selfCopy) return PoseResult.Applied;   // you live, on the anchor: nothing moves
        _intent.SetPlacement(p);
        if (!Prepare()) return Opened();   // a model that opened now got the placement through the replay
        return Run(m => m.Place(p, _intent.Touched) != PlaceOutcome.Failed) ? PoseResult.Applied : PoseResult.Unavailable;
    }

    public void ResetPose() => _svc.ResetTargetPose(this);

    /// <summary>Clamps each axis to ±<see cref="MaxPlacement"/>; a non-number reads as 0. Pure.</summary>
    internal static PosePlacement ClampPlacement(float side, float forward, float height) =>
        new(Axis(side), Axis(forward), Axis(height));

    /// <summary>Undoes the pose and keeps the model. Falls back to the full reset (<see cref="Close"/>) whenever there is
    /// no finished copy to keep: you posed live (today's reset), a copy still loading / failed / over the limit, or posing
    /// not available.</summary>
    internal void KeepModelReset()
    {
        var keep = State == PoseTargetState.Ready && _model is not null && _svc.IsAvailable &&
                   (Kind != PersonKind.Self || _selfCopy);
        if (!keep) { Close(PoseTargetState.Idle); return; }
        var touched = _intent.Touched;
        _frozenHeld = false;
        _intent.Clear();
        Run(m => { m.ResetPose(touched); return true; });
    }

    // You, live → a copy of you. Live first (synchronous open), then the room check (the copy takes a player slot), then
    // the model makes the copy and undoes the touched pose on the real you; the intent (placement included) is replayed
    // into the copy. Shown first if a per-person hide holds you (the Opening contract), like any copy.
    private PoseResult PlaceAsCopy(PosePlacement p)
    {
        if (State != PoseTargetState.Ready) Prepare();   // you open synchronously
        if (State != PoseTargetState.Ready) return PoseResult.Unavailable;
        if (!_svc.HasRoomFor(this, selfCopy: true)) return PoseResult.Full;
        _svc.NotifyOpening(Uuid);
        var touched = _intent.Touched;
        if (!Run(m => m.Place(p, touched) == PlaceOutcome.Copied)) return PoseResult.Unavailable;
        _selfCopy = true;
        _intent.SetPlacement(p);
        ReplayAll();
        _svc.Info($"posing: copy of you made (placement {p.Side:0.00}/{p.Forward:0.00}/{p.Height:0.00} m)");
        _svc.RaiseChanged();
        return PoseResult.Applied;
    }

    private PoseResult Opened() => State switch
    {
        PoseTargetState.Ready => PoseResult.Applied,
        PoseTargetState.Loading => PoseResult.Loading,
        PoseTargetState.Full => PoseResult.Full,
        _ => PoseResult.Unavailable,
    };

    private static float Axis(float v) => float.IsFinite(v) ? Math.Clamp(v, -MaxPlacement, MaxPlacement) : 0f;
}
