using System;
using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
using Stellar.Application.Services;
using UnityEngine;
namespace Stellar.Infrastructure.Game.Posing;

/// <summary>Action, moment, expression, look and facing on ONE model (recon § 1 table): the local player through the
/// no-model overloads and its live entity, a copy / generated model through the <c>ZModel</c> overloads. The game's own
/// emote check gates every action. A gone model makes every call a no-op. Main thread.</summary>
internal sealed class ModelPoser
{
    private readonly PoseCalls _c;
    private readonly PoseSubject _s;
    private int _actionId;
    private bool _adopted;   // _actionId is the model's own running action (held, never played by us)
    private float? _priorSpeed;
    private Vector3? _anchor;      // where the model stood when it first left its anchor; null while on it
    private PosePlacement _placed;  // the last placement written

    public ModelPoser(PoseCalls calls, PoseSubject subject)
    {
        _c = calls;
        _s = subject;
        Look = new LookDriver(calls.Models, calls.MainCamera, subject.Model);
    }

    public LookDriver Look { get; }
    public object Model => _s.Model;
    public bool Live => _c.Models.IsLive(_s.Model);

    /// <summary><paramref name="holdAt"/> ≥ 0: played already held there (the persist time goes in the play itself, so
    /// the game sets the state with fade 0 — the only way a new action shows at timeScale 0). Its length comes from the
    /// action table: the model's own readback still describes the action it is leaving.</summary>
    public bool PlayAction(int actionId, float holdAt = -1f)
    {
        if (!Live || !_c.Lua.Allowed(actionId)) return false;
        _actionId = actionId;
        _adopted = false;
        var persist = holdAt < 0f ? -1f : PoseMath.PersistTime(holdAt, _c.Actions.AnimTotal(actionId, _s.Gender));
        if (holdAt >= 0f) Thaw();   // a speed-0 layer takes no re-pose (in-game round 2: self worked, copies did not)
        var ok = _s.Self ? _c.Actions.PlaySelf(actionId, persist) : _c.Actions.PlayModel(_s.Model, actionId, persist);
        if (holdAt >= 0f && FrozenReposeProbe.Enabled) Probe.Start(actionId, persist);
        return ok;
    }

    private FrozenReposeProbe? _probe;
    private FrozenReposeProbe Probe => _probe ??= new FrozenReposeProbe(_c, _s.Model, _s.Self);

    // Undoes the drawn-speed-0 stage if it was applied (only with the frozen re-pose switched off, or a model frozen by an
    // older path): the clock pause alone already holds the model still.
    private void Thaw()
    {
        if (_s.Self || _priorSpeed is not float prior) return;
        _priorSpeed = null;
        _c.Models.SetDrawnSpeed(_s.Model, prior);
    }

    /// <summary>Holds (0–1) or releases (−1) the action. Nothing played by us yet and <paramref name="adopt"/> (an
    /// explicitly adopted intent only): holding takes over the action the model is already doing (the person's own emote,
    /// or the one a photo copy inherited) — it is never re-played. Without <paramref name="adopt"/> nothing is held.</summary>
    public void SetMoment(float fraction, bool adopt)
    {
        if (!Live) return;
        if (adopt && _actionId == 0 && fraction >= 0f && _c.Models.ReadAction(_s.Model) is { IsPlaying: true } running)
        {
            _actionId = running.ActionId;
            _adopted = true;
        }
        if (_actionId == 0) return;
        var time = PoseMath.PersistTime(fraction, Total());
        if (_s.Self) _c.Actions.PersistSelf(time);
        else _c.Actions.PersistModel(_s.Model, time);
        // While the clock is paused (scene freeze): the same bounded readout as a frozen pick, without its play line
        // (a slider drag calls this every frame; each call only restarts the ten-tick window).
        if (FrozenReposeProbe.Enabled && time >= 0f && UnityEngine.Time.timeScale == 0f) Probe.Start(_actionId, time, logPlay: false);
    }

    /// <summary>What the model is doing now, whoever started it (compiled reads, liveness-gated).</summary>
    public PoseActionReading ReadAction() => _c.Models.ReadAction(_s.Model);

    /// <summary>Held = <c>SetLuaAttrEmoteInfo(face, -1, true)</c> (run 5 (1): no expiry, no timer); not held = the game's
    /// own 5 s <c>PlayEmote</c>; null clears (<c>SetLuaAttrEmoteInfo(0)</c> + <c>ResetEmote</c>).</summary>
    public void SetExpression(ExpressionInfo? expression, bool hold)
    {
        if (!Live) return;
        if (expression is null) { ClearFace(); return; }
        var face = PoseMath.FaceId(expression, _s.Gender);
        if (hold) _c.Models.HoldFace(_s.Model, face);
        else if (_s.Self) _c.Actions.FaceSelf(face);
        else _c.Actions.FaceModel(_s.Model, face);
    }

    public void ClearFace()
    {
        if (!Live) return;
        _c.Models.ClearFace(_s.Model);
        if (_s.Self) _c.Actions.ResetFaceSelf();
        else _c.Actions.ResetFaceModel(_s.Model);
    }

    public void SetLook(LookPart part, LookMode mode, bool locked)
    {
        if (Live) Look.Apply(part, mode, locked);
    }

    public void Aim(LookPart part, float x, float y)
    {
        if (Live) Look.Aim(part, x, y);
    }

    /// <summary>Self: <c>SetEntityRotation</c> on the live entity (rides the next movement sync, as the panel does);
    /// others: <c>SetAttrGoRotation</c> on the model.</summary>
    public void SetYaw(float offset)
    {
        if (!Live) return;
        var yaw = _s.BaseYaw + offset;
        if (!_s.Self) _c.Models.SetYaw(_s.Model, yaw);
        else if (_s.Entity() is { } entity) _c.Spawn.RotateEntity(entity, yaw);
    }

    /// <summary>Persist −1 + <c>ResetAction</c> (self: one NewMove, the game's own photo behaviour). Skipped when nothing
    /// was playing. An adopted action (the person's own, only held) is just released (persist −1): it was theirs, so it
    /// carries on rather than being stopped.</summary>
    public void ResetAction()
    {
        if (!Live || _actionId == 0) return;
        if (_s.Self) { _c.Actions.PersistSelf(-1f); if (!_adopted) _c.Actions.ResetSelf(); }
        else { _c.Actions.PersistModel(_s.Model, -1f); if (!_adopted) _c.Actions.ResetModel(_s.Model); }
        _actionId = 0;
        _adopted = false;
    }

    /// <summary>Moves a copy / stand-in / summon to its anchor + <paramref name="offset"/> (2.38.0), axes along the facing it
    /// had when opened (<see cref="PoseSubject.BaseYaw"/>; <see cref="SetYaw"/> turns the model, not the axes). The anchor
    /// is read from the model the first time it leaves it, and forgotten once it is back on it, so a move made by its
    /// owner meanwhile (a summon's <c>MoveTo</c>) becomes the next anchor. Writes only on a change. The live player is never
    /// moved here (a copy of you is its own poser).</summary>
    public void Place(PosePlacement offset)
    {
        if (_s.Self || !Live || offset == _placed) return;
        if (_anchor is null)
        {
            if (offset.IsZero) { _placed = offset; return; }   // already on the anchor
            if (_c.Models.Position(_s.Model) is not Vector3 at) return;   // cold read, once per move off the anchor
            _anchor = at;
        }
        var a = _anchor.Value;
        var (dx, dz) = PoseMath.PlaceOffset(_s.BaseYaw, offset.Side, offset.Forward);
        _c.Models.SetPosition(_s.Model, new Vector3(a.x + dx, a.y + offset.Height, a.z + dz));
        _placed = offset;
        if (offset.IsZero) _anchor = null;
    }

    /// <summary>Back on the anchor (a reset).</summary>
    public void ResetPlace() => Place(PosePlacement.None);

    /// <summary>The photo panel's Default look recipe on the touched parts — the look reset for a copy / stand-in, which
    /// has no pre-pose snapshot of its own (you and a summon restore theirs).</summary>
    public void ResetLook(PoseTouches touched)
    {
        if ((touched & PoseTouches.Head) != 0) SetLook(LookPart.Head, LookMode.Default, false);
        if ((touched & PoseTouches.Eyes) != 0) SetLook(LookPart.Eyes, LookMode.Default, false);
    }

    /// <summary>Undoes <paramref name="touched"/> on this model and keeps it, each step isolated through
    /// <paramref name="step"/> so one failing never skips the rest: action (<see cref="ResetAction"/>), expression, look
    /// (<paramref name="restoreLook"/>), facing, placement. Shared by every keep-the-model reset and by the closes of
    /// you and a summon (which keep their model too).</summary>
    public void Undo(PoseTouches touched, Action restoreLook, Action<string, Action> step)
    {
        if ((touched & PoseTouches.Action) != 0) step("pose", ResetAction);
        if ((touched & PoseTouches.Expression) != 0) step("expression", ClearFace);
        if ((touched & (PoseTouches.Head | PoseTouches.Eyes)) != 0) step("look", restoreLook);
        if ((touched & PoseTouches.Yaw) != 0) step("facing", () => SetYaw(0f));
        if ((touched & PoseTouches.Place) != 0) step("place", ResetPlace);
    }

    /// <summary>Where a copy / generated model stands (the orbit centre, every frame); null for the live player.</summary>
    public Position3D? Position => _s.Self ? null : _c.Models.FastPosition(_s.Model);

    /// <summary>Freeze stage 2 on the model: a drawn speed above 0 becomes 0, the prior kept; false restores it. Self: a
    /// no-op — the scene freeze already freezes the live player as an entity.
    /// <para>With the frozen re-pose on (default) the stage is skipped: the scene freeze is a global <c>Time.timeScale = 0</c>
    /// since 2.15.0, which already stops this model's ECS animation clock, and a controller at speed 0
    /// (<c>ECSAnimController.set_Speed</c> → <c>SetAnimatorLayerData(uid, all layers, 0)</c>) took no new pose and no
    /// moment while frozen (in-game 2026-11-30: the same persist play worked on you, not on photo copies).</para></summary>
    public void SetFrozen(bool frozen)
    {
        if (_s.Self || !Live) return;
        if (frozen && FrozenRepose.Enabled) return;
        if (!frozen)
        {
            if (_priorSpeed is not float prior) return;
            _priorSpeed = null;
            _c.Models.SetDrawnSpeed(_s.Model, prior);
            return;
        }
        if (_priorSpeed is not null || _c.Models.DrawnSpeed(_s.Model) is not float speed || speed <= FreezeLedger.SpeedEpsilon) return;
        _priorSpeed = speed;
        _c.Models.SetDrawnSpeed(_s.Model, 0f);
    }

    private float Total() => PoseMath.Total(_c.Models.TotalTime(_s.Model), _c.Actions.AnimTotal(_actionId, _s.Gender));
}
