using System;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Application.Services;

/// <summary>
/// One posable person (spec 2026-10-02 §§ 4.1–4.2). The model is opened by the first control that changes something,
/// never by selection, and only while the game's photo-member limit has room (else <see cref="PoseTargetState.Full"/>;
/// the next control tries again). Every request is recorded in a <see cref="PoseIntent"/>, so an NPC model that is still
/// loading receives all of them, in order, when it arrives, and a reset knows exactly what to undo. A load that arrives
/// after a reset or a release is ignored (generation counter). While the scene freeze is on, the ready model is frozen
/// too, and unfrozen before it is closed. Main thread.
/// </summary>
internal sealed partial class PoseTarget : IPoseTarget
{
    private const float MaxYaw = 180f;

    /// <summary>Where (0–1 of its length) an action picked while the scene is frozen is shown. The freeze stops the game's
    /// clock (<c>Time.timeScale = 0</c>), and the game's play crossfades from the old pose, which never completes without
    /// animation time, so the person kept the old pose (in-game 2026-11-30). A play held at a point is set with fade 0 at
    /// that point instead. Mid-action, not the first frame: an emote's first frame is usually its lead-in from idle.</summary>
    internal const float FrozenPoseAt = 0.5f;

    private readonly PosingService _svc;
    private readonly PoseIntent _intent = new();
    private IPoseModel? _model;
    private int _generation;
    private bool _opening;
    private bool? _early;
    private bool _lastPlayOk = true;
    private bool _bodyFrozen;
    private bool _frozenHeld;   // the action was played held at FrozenPoseAt for the freeze: let go on unfreeze

    public PoseTarget(PosingService svc, long uuid, PersonKind kind, object? owner)
    {
        _svc = svc;
        Uuid = uuid;
        Kind = kind;
        Owner = owner;
    }

    public long Uuid { get; }
    public PersonKind Kind { get; }
    public object? Owner { get; }
    public PoseTargetState State { get; private set; } = PoseTargetState.Idle;
    internal PoseTouches Touched => _intent.Touched;

    /// <summary>Takes one of the photo-member slots: a copy or model exists, is on its way, or failed to finish
    /// opening while the backend still handed back a model (a half-made copy can still hold a hidden player, so it
    /// keeps the slot until <see cref="Reset"/> closes it). Not held when the open threw or was refused with
    /// <see cref="DeadPoseModel"/> (no model was ever made — see <c>IPosingBackend.Open</c>) or while
    /// merely <see cref="PoseTargetState.Full"/>.</summary>
    internal bool HoldsModel => _model is not null;

    // The scene freeze is on and the frozen re-pose is not switched off (FrozenRepose.EnvVar=0).
    private bool RePosesFrozen => _svc.Frozen && FrozenRepose.Enabled;

    private bool Usable =>_svc.IsAvailable && State is not (PoseTargetState.Failed or PoseTargetState.Released);

    public PoseResult PlayAction(int actionId)
    {
        if (!Usable || actionId <= 0) return PoseResult.Unavailable;
        var wasPaused = State == PoseTargetState.Ready && _intent.Paused;
        _intent.SetAction(actionId);
        if (!Prepare()) return Pending();
        // The game's own play-from-paused path always clears the held persist time before the next play
        // (recon docs/recon/photo-posing-recon.md "Pose play from paused": FreezeFrameCtrl(-1) then ExpressionSinglePlay).
        if (wasPaused) Run(m => { m.SetMoment(-1f, false); return true; });
        var frozenAt = RePosesFrozen ? FrozenPoseAt : -1f;
        _lastPlayOk = Run(m => m.PlayAction(actionId, frozenAt));
        if (frozenAt >= 0f) MarkFrozenHeld(_lastPlayOk);
        return _lastPlayOk ? PoseResult.Applied : PoseResult.Refused;
    }

    public float Moment
    {
        get => _intent.Paused ? _intent.Moment
            : State == PoseTargetState.Ready && _intent.ActionId != 0 ? ReadMoment() : -1f;
        set
        {
            if (!Usable) return;
            if (_intent.ActionId == 0 && !(value >= 0f && AdoptCurrentAction())) return;
            var wasHeld = State == PoseTargetState.Ready && (_intent.Paused || _frozenHeld);
            _intent.SetMoment(value < 0f ? -1f : Math.Clamp(value, 0f, 1f));
            // Let go while frozen: nothing can play on until the clock runs, and a persist −1 replays the action with a
            // crossfade (stuck at timeScale 0) — the model stays held where it is and the unfreeze lets it play.
            if (value < 0f && RePosesFrozen && wasHeld) { _frozenHeld = true; return; }
            _frozenHeld = false;   // a hold replaces the freeze's own (its persist time sets fade 0 too)
            if (Prepare()) Run(m => { m.SetMoment(_intent.Moment, _intent.Adopted); return true; });
        }
    }

    public void SetExpression(int expressionId, bool hold)
    {
        if (!Usable) return;
        var expression = expressionId == 0 ? null : _svc.FindExpression(expressionId);
        if (expressionId != 0 && expression is null) return;
        _intent.SetExpression(expression, hold);
        if (Prepare()) Run(m => { m.SetExpression(expression, hold); return true; });
    }

    public void SetLook(LookPart part, LookMode mode, bool locked)
    {
        if (!Usable) return;
        _intent.SetLook(part, mode, locked);
        if (!Prepare()) return;
        Run(m =>
        {
            m.SetLook(part, mode, locked);
            if (mode == LookMode.Free) m.Aim(part, _intent.AimX(part), _intent.AimY(part));
            return true;
        });
        ReapplyPause();
    }

    public void Aim(LookPart part, float x, float y)
    {
        if (!Usable) return;
        _intent.SetAim(part, Math.Clamp(x, -1f, 1f), Math.Clamp(y, -1f, 1f));
        if (_intent.ModeOf(part) != LookMode.Free || !Prepare()) return;
        Run(m => { m.Aim(part, _intent.AimX(part), _intent.AimY(part)); return true; });
        ReapplyPause();
    }

    public float Yaw
    {
        get => _intent.Yaw;
        set
        {
            if (!Usable) return;
            _intent.SetYaw(Math.Clamp(value, -MaxYaw, MaxYaw));
            if (Prepare()) Run(m => { m.SetYaw(_intent.Yaw); return true; });
        }
    }

    public void Reset() => _svc.ResetTarget(this);

    /// <summary>The visible copy / stand-in's position (the orbit centre); false for you, before Ready and once gone.
    /// Called every frame while orbiting this person: no allocation, failures read as "no position".</summary>
    internal bool TryGetVisiblePosition(out Position3D position)
    {
        position = default;
        // You posed live have no position: only a copy of you made by a placement has one (2.38.0).
        if (State != PoseTargetState.Ready || (Kind == PersonKind.Self && !_selfCopy) || _model is not { } m) return false;
        try
        {
            if (m.Position is not Position3D p) return false;
            position = p;
            return true;
        }
        catch { return false; }
    }

    /// <summary>What this person is doing now — GAME TRUTH whenever a posed model exists (its own action / passed / total,
    /// paused or not; a copy inherits the person's action); the held point of a held action only while no model is ready
    /// yet (an NPC still loading); else the live person's. <see cref="PoseActionReading.None"/> once released. Polled by
    /// panels: no closure, failures read as None (never warned).</summary>
    internal PoseActionReading CurrentAction()
    {
        if (State == PoseTargetState.Released) return PoseActionReading.None;
        if (State == PoseTargetState.Ready && _model is not null) return ReadModel();
        if (_intent.Paused) return new PoseActionReading(_intent.ActionId, _intent.Moment);
        return _svc.ReadLive(Uuid);
    }

    /// <summary>Applies or undoes the model freeze (scene freeze on/off). Idempotent; only a ready model.</summary>
    internal void SetFrozen(bool frozen)
    {
        if (State != PoseTargetState.Ready || _bodyFrozen == frozen) return;
        _bodyFrozen = frozen;
        Run(m => { m.SetFrozen(frozen); return true; });
    }

    /// <summary>Re-applies a held pause (after a look change, or after the scene freeze ends).</summary>
    internal void ReapplyPause()
    {
        if (State == PoseTargetState.Ready && _intent.Paused) Run(m => { m.SetMoment(_intent.Moment, _intent.Adopted); return true; });
    }

    /// <summary>The scene freeze ended: an action that was played held only because of the freeze plays on from there
    /// (persist −1), as an action picked unfrozen would. A pause the user set is <see cref="ReapplyPause"/>'s.</summary>
    internal void ReleaseFrozenHold()
    {
        if (!_frozenHeld) return;
        _frozenHeld = false;
        if (State == PoseTargetState.Ready && !_intent.Paused) Run(m => { m.SetMoment(-1f, false); return true; });
    }

    /// <summary>Unfreezes and closes the model with what was touched, and forgets every request. A pending NPC load is
    /// ignored. Each step is isolated.</summary>
    internal void Close(PoseTargetState next)
    {
        var model = _model;
        var touched = _intent.Touched;
        var unfreeze = _bodyFrozen;
        _model = null;
        _bodyFrozen = false;
        _frozenHeld = false;
        _selfCopy = false;   // the close removes the copy of you and shows you
        _generation++;
        _intent.Clear();
        State = next;
        if (model is null) return;
        if (unfreeze) Isolated("unfreezing", () => model.SetFrozen(false));
        Isolated("resetting", () => model.Close(touched));
    }

    /// <summary>True when the model was already ready (apply the change now). Otherwise opens it if needed and there is
    /// room; a model that opens synchronously receives every request — this one included — through the replay.</summary>
    private bool Prepare()
    {
        if (State == PoseTargetState.Ready) return true;
        if (State is PoseTargetState.Idle or PoseTargetState.Full) TryOpen();
        return false;
    }

    private void TryOpen()
    {
        if (_svc.HasRoomFor(this)) { Open(); return; }
        if (State == PoseTargetState.Full) return;
        State = PoseTargetState.Full;
        _svc.RaiseChanged();   // the panel shows "photo limit reached"
    }

    private void Open()
    {
        State = PoseTargetState.Loading;
        var generation = ++_generation;
        _early = null;
        _opening = true;
        _svc.NotifyOpening(Uuid);   // a hidden person is shown before their copy is made (IPersonVisibility)
        try
        {
            var opened = _svc.Backend.Open(Uuid, Kind, ok => OnLoaded(generation, ok));
            _model = opened is DeadPoseModel ? null : opened;   // a refusal made nothing: no model, no member slot
        }
        catch (Exception ex)
        {
            _svc.Warn($"posing: could not prepare {Kind} {Uuid}: {ex.Message}");
            _early = false;
        }
        finally { _opening = false; }
        if (_early is bool ok) Complete(ok);
        else _svc.RaiseChanged();   // the panel shows "loading"
    }

    private void OnLoaded(int generation, bool ok)
    {
        if (generation != _generation || State != PoseTargetState.Loading) return;
        if (_opening) { _early = ok; return; }
        Complete(ok);
    }

    private void Complete(bool ok)
    {
        State = ok && _model is not null ? PoseTargetState.Ready : PoseTargetState.Failed;
        if (State == PoseTargetState.Ready)
        {
            ReplayAll();
            if (_svc.Frozen) SetFrozen(true);   // posed during a freeze: freeze with the rest of the scene
        }
        _svc.RaiseChanged();
    }

    // Everything asked for so far, into a model that has none of it (a copy / NPC model just ready, a copy of you just
    // made). Opened during a freeze (a copy / NPC model made by this very pick): its action is played held too.
    private void ReplayAll()
    {
        var frozenAt = RePosesFrozen ? FrozenPoseAt : -1f;
        _lastPlayOk = Run(m => _intent.ReplayInto(m, frozenAt));
        if (frozenAt >= 0f && _intent.ActionId != 0 && !_intent.Paused && !_intent.Adopted) MarkFrozenHeld(_lastPlayOk);
    }

    private PoseResult Pending() => State switch
    {
        PoseTargetState.Loading => PoseResult.Loading,
        PoseTargetState.Ready => _lastPlayOk ? PoseResult.Applied : PoseResult.Refused,
        PoseTargetState.Full => PoseResult.Full,
        _ => PoseResult.Unavailable,
    };

    // One Info line per frozen pick (user-driven, never per frame): the in-game check that the frozen path ran.
    private void MarkFrozenHeld(bool played)
    {
        _frozenHeld = played;
        _svc.Info($"frozen re-pose: target={Kind} {Uuid} action={_intent.ActionId} at={FrozenPoseAt:0.00} " +
                  $"(persist play, fade 0) played={played}");
    }

    private float ReadMoment() => ReadModel() is { IsPlaying: true } r ? r.Moment : -1f;

    // The poll path: a direct call, no closure; a throwing read is "nothing" (it would warn ten times a second).
    private PoseActionReading ReadModel()
    {
        if (_model is not { } m) return PoseActionReading.None;
        try { return m.ReadAction(); }
        catch { return PoseActionReading.None; }
    }

    // Holding before anything was played: take over what the person is already doing (spec: the Person panel shows the
    // running emote and its pause holds it where it is — never restarted). False when they do nothing.
    private bool AdoptCurrentAction()
    {
        var current = CurrentAction();
        if (!current.IsPlaying) return false;
        _intent.AdoptAction(current.ActionId);
        return true;
    }

    private bool Run(Func<IPoseModel, bool> op)
    {
        if (_model is not { } m) return false;
        try { return op(m); }
        catch (Exception ex)
        {
            _svc.Warn($"posing: {Kind} {Uuid}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private void Isolated(string what, Action step)
    {
        try { step(); }
        catch (Exception ex) { _svc.Warn($"posing: {what} {Kind} {Uuid} failed: {ex.Message}"); }
    }
}
