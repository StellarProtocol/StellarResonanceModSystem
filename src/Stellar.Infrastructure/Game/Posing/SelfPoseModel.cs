using System;
using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
namespace Stellar.Infrastructure.Game.Posing;

/// <summary>The local player, posed live (recon § 4 "Self"). Close undoes only what was touched, each step isolated so
/// one failing never skips the rest: action (persist −1 + ResetAction), expression (clear), head/eyes (the pre-pose
/// snapshot), facing (the yaw at first touch).
/// <para>2.38.0 placement: you are never moved. The first non-zero <see cref="Place"/> makes a COPY of you (the game's photo
/// copy of your own entity, real you hidden on this screen only — <c>GamePosingBackend.MakeSelfCopy</c>), undoes the touched
/// pose on the real you (who stays where you are for everyone else), and from then on every control drives the copy
/// (<see cref="PlaceOutcome.Copied"/>: the target replays its intent into it). The copy's facing base is YOUR base facing,
/// so a replayed yaw offset lands where it was. Close removes the copy and shows you; a keep-the-model reset resets the
/// copy and keeps it.</para></summary>
internal sealed class SelfPoseModel : IPoseModel, IVisibleModel
{
    private readonly ModelPoser _p;
    private readonly LookAtSnapshot? _pre;
    private readonly Action<string> _warn;
    private readonly Func<IPoseModel?>? _makeCopy;
    private IPoseModel? _copy;
    private bool _closed;
    private bool _frozen;   // the scene freeze's last word: a copy made while frozen freezes at once

    public SelfPoseModel(ModelPoser poser, LookAtSnapshot? pre, Action<string> warn, Func<IPoseModel?>? makeCopy = null)
    {
        _p = poser;
        _pre = pre;
        _warn = warn;
        _makeCopy = makeCopy;
    }

    // While a copy of you exists every control goes to it; the live you is not touched again until the close.
    private IPoseModel? Copy => _closed ? null : _copy;

    public bool PlayAction(int actionId, float holdAt = -1f) =>
        Copy is { } c ? c.PlayAction(actionId, holdAt) : !_closed && _p.PlayAction(actionId, holdAt);
    public void SetMoment(float fraction, bool adopt) { if (Copy is { } c) c.SetMoment(fraction, adopt); else if (!_closed) _p.SetMoment(fraction, adopt); }
    public PoseActionReading ReadAction() => Copy is { } c ? c.ReadAction() : _closed ? PoseActionReading.None : _p.ReadAction();
    public void SetExpression(ExpressionInfo? expression, bool hold) { if (Copy is { } c) c.SetExpression(expression, hold); else if (!_closed) _p.SetExpression(expression, hold); }
    public void SetLook(LookPart part, LookMode mode, bool locked) { if (Copy is { } c) c.SetLook(part, mode, locked); else if (!_closed) _p.SetLook(part, mode, locked); }
    public void Aim(LookPart part, float x, float y) { if (Copy is { } c) c.Aim(part, x, y); else if (!_closed) _p.Aim(part, x, y); }
    public void SetYaw(float offsetDegrees) { if (Copy is { } c) c.SetYaw(offsetDegrees); else if (!_closed) _p.SetYaw(offsetDegrees); }
    public Position3D? Position => Copy?.Position;      // live you: null (the camera follows your entity)
    public object? VisibleModel => Copy is IVisibleModel v ? v.VisibleModel : null;

    // Live you: never frozen (scene-stays spec § 3) — moving cancels your held emote, as in the game. The copy freezes
    // like any copy.
    public void SetFrozen(bool frozen)
    {
        _frozen = frozen;
        Copy?.SetFrozen(frozen);
    }

    public PlaceOutcome Place(PosePlacement offset, PoseTouches touched)
    {
        if (_closed) return PlaceOutcome.Failed;
        if (_copy is { } c) return c.Place(offset, touched);
        if (offset.IsZero) return PlaceOutcome.Applied;   // live you on the anchor: nothing to move
        return MakeCopy(offset, touched);
    }

    public void ResetPose(PoseTouches touched)
    {
        if (_closed) return;
        if (_copy is { } c) c.ResetPose(touched);
        else UndoLive(touched);
    }

    public void Close(PoseTouches touched)
    {
        if (_closed) return;
        _closed = true;
        if (_copy is { } c)
        {
            _copy = null;
            c.Close(touched);   // removes the copy and shows you; the live you was reset when the copy was made
            return;
        }
        UndoLive(touched);
    }

    // The copy first (a failure leaves the live pose untouched), then the touched pose comes off the real you.
    private PlaceOutcome MakeCopy(PosePlacement offset, PoseTouches touched)
    {
        IPoseModel? copy = null;
        try { copy = _makeCopy?.Invoke(); }
        catch (Exception ex) { _warn($"posing: making a copy of you failed: {(ex.InnerException ?? ex).Message}"); }
        if (copy is null) return PlaceOutcome.Failed;
        _copy = copy;
        if (_frozen) Step("copy freeze", () => copy.SetFrozen(true));
        UndoLive(touched & ~PoseTouches.Place);
        copy.Place(offset, touched);
        return PlaceOutcome.Copied;
    }

    private void UndoLive(PoseTouches touched) =>
        _p.Undo(touched, () => { if (_p.Live) _p.Look.Restore(_pre); }, Step);

    private void Step(string what, Action step)
    {
        try { step(); }
        catch (Exception ex) { _warn($"posing: restoring your {what} failed: {(ex.InnerException ?? ex).Message}"); }
    }
}
