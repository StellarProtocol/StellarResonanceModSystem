using System;
using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
namespace Stellar.Infrastructure.Game.Posing;

/// <summary>
/// A summoned player (<c>ISummons</c>, 2.38.0), posed directly on the summon's own model: no copy, nothing hidden, no
/// photo-member slot — the summon service owns the model and recycles it; posing only drives it. Close therefore removes
/// nothing: like <see cref="SelfPoseModel"/> it undoes only what was touched (action, expression, look, facing), each step
/// isolated, so a summon reset by posing goes back to standing as it landed. A summon released while posed is closed
/// FIRST (<c>SummonService.Releasing</c> → <c>PosingService.ReleasePerson</c>), while its model still lives. Main thread.
/// </summary>
internal sealed class SummonPoseModel : IPoseModel, IVisibleModel
{
    private readonly ModelPoser _p;
    private readonly LookAtSnapshot? _pre;
    private readonly Action<string> _warn;
    private bool _closed;

    public SummonPoseModel(ModelPoser poser, LookAtSnapshot? pre, Action<string> warn)
    {
        _p = poser;
        _pre = pre;
        _warn = warn;
    }

    public bool PlayAction(int actionId, float holdAt = -1f) => !_closed && _p.PlayAction(actionId, holdAt);
    public void SetMoment(float fraction, bool adopt) { if (!_closed) _p.SetMoment(fraction, adopt); }
    public PoseActionReading ReadAction() => _closed ? PoseActionReading.None : _p.ReadAction();
    public void SetExpression(ExpressionInfo? expression, bool hold) { if (!_closed) _p.SetExpression(expression, hold); }
    public void SetLook(LookPart part, LookMode mode, bool locked) { if (!_closed) _p.SetLook(part, mode, locked); }
    public void Aim(LookPart part, float x, float y) { if (!_closed) _p.Aim(part, x, y); }
    public void SetYaw(float offsetDegrees) { if (!_closed) _p.SetYaw(offsetDegrees); }
    public Position3D? Position => _closed ? null : _p.Position;
    public object? VisibleModel => !_closed && _p.Live ? _p.Model : null;
    public void SetFrozen(bool frozen) { if (!_closed) _p.SetFrozen(frozen); }

    public PlaceOutcome Place(PosePlacement offset, PoseTouches touched)
    {
        if (_closed || !_p.Live) return PlaceOutcome.Failed;
        _p.Place(offset);
        return PlaceOutcome.Applied;
    }

    /// <summary>The keep-the-model reset (2.38.0) = what <see cref="Close"/> undoes, without closing.</summary>
    public void ResetPose(PoseTouches touched)
    {
        if (!_closed && _p.Live) Undo(touched);
    }

    public void Close(PoseTouches touched)
    {
        if (_closed) return;
        _closed = true;
        if (_p.Live) Undo(touched);   // not live = already recycled (the summon left first): nothing to undo
    }

    // Placement too (2.38.0): a reset summon stands where it landed (or where its owner last moved it).
    private void Undo(PoseTouches touched) => _p.Undo(touched, () => _p.Look.Restore(_pre), Step);

    private void Step(string what, Action step)
    {
        try { step(); }
        catch (Exception ex) { _warn($"posing: restoring a summon's {what} failed: {(ex.InnerException ?? ex).Message}"); }
    }
}
