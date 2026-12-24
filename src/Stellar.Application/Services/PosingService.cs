using System;
using System.Collections.Generic;
using System.Linq;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Application.Services;

/// <summary>
/// Posing by person (spec 2026-10-02, amended by the scene-stays spec 2026-10-02 § 5). People are targets while the
/// player is in the world and the scene has settled — with or without a free camera; leaving the free camera keeps every
/// pose. The scene's end (zone change, cutscene, disconnect, framework unload, via <see cref="FreeCameraReleaser"/>; the
/// game's camera mode ends the freeze but keeps the scene since 2026-12-17) resets every touched person; a despawning
/// person is released alone; a plugin's people are released by its facade on unload. Copies and NPC models are capped
/// at the game's own photo-member limit. The scene freeze also freezes posed models (they are not entities, so the
/// scene freeze never sees them) and, when it ends, unfreezes them and re-applies held pauses
/// so the unfreeze never resumes a pose (§ 4.5). Main thread.
/// </summary>
internal sealed class PosingService : IPosing
{
    /// <summary>The PC value of <c>PhotographTeamMemberLimit</c> in release_3.7's Global table (<c>{30, 10}</c>), used
    /// until the live value can be read.</summary>
    internal const int DefaultMemberLimit = 30;

    // A Lua-backed read (expressions, the member limit) that comes back empty/zero or throws is retried at most this
    // often — an empty answer IS an answer (no unlocked expressions, or the VM genuinely isn't ready yet); without a
    // latch the panel's 10 Hz poll re-runs the Lua query, and re-warns on a throw, on every single frame (review F1/F2).
    // Same pattern as GameVisibilityBackend's negative probes (docs/il2cpp-probing-safety.md § negative-cache races).
    private const long RetryTtlMs = 5_000;

    private readonly Func<bool> _inWorld;
    private readonly Action<string> _warn;
    private readonly Action<string>? _info;
    private readonly Dictionary<long, PoseTarget> _targets = new();
    private readonly List<PersonInfo> _people = new();
    private readonly ExpressionListRead _expressions, _allExpressions;
    private readonly NegativeProbeCache _memberLimitRetry;
    private int _memberLimit;
    private bool _frozen;

    /// <param name="backend">The game side.</param>
    /// <param name="inWorld">The client's in-world state (<c>IClientState.IsWorldActive</c> — event-driven, never polled).</param>
    /// <param name="freeze">The scene freeze; posed copies and models freeze with it.</param>
    /// <param name="warn">Warning sink.</param>
    /// <param name="nowMs">Monotonic clock for the retry latches (tests).</param>
    /// <param name="info">Info sink (one line per pose picked while the scene is frozen).</param>
    public PosingService(IPosingBackend backend, Func<bool> inWorld, ISceneFreeze freeze, Action<string> warn, Func<long>? nowMs = null,
        Action<string>? info = null)
    {
        Backend = backend;
        _inWorld = inWorld;
        _warn = warn;
        _info = info;
        _frozen = freeze.IsFrozen;
        var clock = nowMs ?? (() => Environment.TickCount64);
        _expressions = new ExpressionListRead(backend.ReadExpressions, clock, RetryTtlMs, ex => _warn("posing: could not read the expressions: " + ex.Message));
        _allExpressions = new ExpressionListRead(backend.ReadAllExpressions, clock, RetryTtlMs, ex => _warn("posing: could not read the expression table: " + ex.Message));
        _memberLimitRetry = new NegativeProbeCache(clock, RetryTtlMs);
        freeze.Changed += OnFreezeChanged;
        backend.PersonRemoved += OnPersonRemoved;
    }

    internal IPosingBackend Backend { get; }

    /// <summary>True while any person is selected (the diagnostics send tap logs only then).</summary>
    internal bool HasTargets => _targets.Count > 0;

    /// <summary>The scene freeze is on (posed models freeze with it).</summary>
    internal bool Frozen => _frozen;

    /// <summary>The game's photo-member limit: the live value once readable (then kept), <see cref="DefaultMemberLimit"/>
    /// until then.</summary>
    internal int MemberLimit
    {
        get
        {
            if (_memberLimit > 0) return _memberLimit;
            if (_memberLimitRetry.IsSuppressed) return DefaultMemberLimit;
            var read = 0;
            try { read = Backend.MemberLimit(); }
            catch (Exception ex)
            {
                if (_memberLimitRetry.MarkNegative()) _warn("posing: could not read the photo-member limit: " + ex.Message);
                return DefaultMemberLimit;
            }
            if (read <= 0)
            {
                _memberLimitRetry.MarkNegative();
                return DefaultMemberLimit;
            }
            _memberLimitRetry.MarkRecovered();
            _memberLimit = read;
            return read;
        }
    }

    // Scene-stays spec § 5: posing belongs to the scene, not the free camera — available in the world once the scene
    // settled (the backend's scene-change settle window, armed by the leave/enter events: a time compare, no poll).
    // The scene's end (zone change, cutscene, disconnect, framework unload) resets every person through
    // FreeCameraReleaser — the same call that ends the freeze — never a camera release. The game's camera mode goes
    // through it too but keeps every pose (FreeCameraReleaser.EndsScene, user decision 2026-12-17).
    public bool IsAvailable => _inWorld() && !Backend.Settling;

    public event Action? Changed;

    /// <summary>A person is about to be posed: raised (main thread) right before the backend makes their copy / stand-in,
    /// so the per-person hides can show them first (<c>PersonVisibilityService.OnPosing</c>, 2.37.0).</summary>
    internal event Action<long>? Opening;

    public IReadOnlyList<ExpressionInfo> Expressions => _expressions.Get();
    public IReadOnlyList<ExpressionInfo> AllExpressions => _allExpressions.Get();

    public IReadOnlyList<PersonInfo> NearbyPeople(float radius)
    {
        if (!IsAvailable) return Array.Empty<PersonInfo>();
        _people.Clear();
        try { Backend.People(radius, _people); }
        catch (Exception ex)
        {
            _warn("posing: could not list the people nearby: " + ex.Message);
            _people.Clear();
        }
        return _people.ToArray();
    }

    public IPoseTarget? Select(EntityId person) => Select(person, owner: null);

    internal IPoseTarget? Select(EntityId person, object? owner)
    {
        if (!IsAvailable || person.IsNone) return null;
        if (_targets.TryGetValue(person.Value, out var known)) return Equals(known.Owner, owner) ? known : null;
        PersonKind? kind;
        try { kind = Backend.KindOf(person.Value); }
        catch (Exception ex)
        {
            _warn("posing: could not read a person: " + ex.Message);
            return null;
        }
        if (kind is not PersonKind k) return null;
        var target = new PoseTarget(this, person.Value, k, owner);
        _targets[person.Value] = target;
        return target;
    }

    public bool TryGetVisiblePosition(EntityId person, out Position3D position)
    {
        position = default;
        return _targets.Count > 0 && _targets.TryGetValue(person.Value, out var t) && t.TryGetVisiblePosition(out position);
    }

    // Only a selected person (like TryGetVisiblePosition): the backend's own map answers for every posed copy, but a
    // person nobody selected has no copy, and the dictionary probe keeps the no-target case to one Count read.
    public object? PosedModel(EntityId person)
    {
        if (_targets.Count == 0 || !IsAvailable || !_targets.ContainsKey(person.Value)) return null;
        try { return Backend.PosedModel(person.Value); }
        catch { return null; }   // a plugin-facing read: a failure reads as "no model", never a warning per call
    }

    public bool TryGetCurrentAction(EntityId person, out int actionId, out float moment)
    {
        var r = PoseActionReading.None;
        if (IsAvailable && !person.IsNone)
            r = _targets.TryGetValue(person.Value, out var t) ? t.CurrentAction() : ReadLive(person.Value);
        actionId = r.IsPlaying ? r.ActionId : 0;
        moment = r.IsPlaying ? Math.Clamp(r.Moment, 0f, 1f) : -1f;
        return r.IsPlaying;
    }

    public void ResetAll() => CloseWhere(_ => true);

    /// <summary>The live person's action (no copy). A throwing backend reads as nothing — this is polled, so it never
    /// warns.</summary>
    internal PoseActionReading ReadLive(long uuid)
    {
        try { return Backend.ReadAction(uuid); }
        catch { return PoseActionReading.None; }
    }

    internal void ReleaseOwner(object owner) => CloseWhere(t => Equals(t.Owner, owner));

    internal void ResetTarget(PoseTarget target)
    {
        if (!_targets.TryGetValue(target.Uuid, out var known) || !ReferenceEquals(known, target)) return;
        target.Close(PoseTargetState.Idle);
        RaiseChanged();
    }

    /// <summary>Undoes <paramref name="target"/>'s pose and keeps its copy / stand-in / summon (2.38.0
    /// <c>IPosePlacement.ResetPose</c>; the full reset where there is no finished copy to keep).</summary>
    internal void ResetTargetPose(PoseTarget target)
    {
        if (!_targets.TryGetValue(target.Uuid, out var known) || !ReferenceEquals(known, target)) return;
        target.KeepModelReset();
        RaiseChanged();
    }

    /// <summary>The game's own cap (camera_member_vm AddMemberToList / UpdateMemberListData): the member list holds you
    /// plus at most limit − 1 other players; NPC partners have their own list of limit. You posed live are always
    /// posable; a copy of you (<paramref name="selfCopy"/>, 2.38.0 placement) takes a player slot like another player's
    /// copy (conservative: it is one more <c>CloneModelForPhoto</c> model).</summary>
    internal bool HasRoomFor(PoseTarget target, bool selfCopy = false)
    {
        var slot = selfCopy ? PersonKind.Player : target.Kind;
        if (slot is PersonKind.Self or PersonKind.Summoned) return true;   // a summon is posed on its own model: no copy
        var cap = slot == PersonKind.Player ? MemberLimit - 1 : MemberLimit;
        var used = 0;
        foreach (var t in _targets.Values)
            if (!ReferenceEquals(t, target) && t.CopySlot == slot) used++;
        return used < cap;
    }

    /// <summary>The expression <paramref name="id"/> names, unlocked or not (2.42.0: any row of <see cref="AllExpressions"/>);
    /// null for an unknown one. The unlocked list first, so a player's own faces never wait for the table read.</summary>
    internal ExpressionInfo? FindExpression(int id) => Find(Expressions, id) ?? Find(AllExpressions, id);

    private static ExpressionInfo? Find(IReadOnlyList<ExpressionInfo> list, int id)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i].Id == id) return list[i];
        return null;
    }

    internal void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { _warn("posing: a Changed handler threw: " + ex.Message); }
    }

    internal void Warn(string message) => _warn(message);

    internal void NotifyOpening(long uuid)
    {
        try { Opening?.Invoke(uuid); }
        catch (Exception ex) { _warn("posing: an Opening handler threw: " + ex.Message); }
    }

    internal void Info(string message) => _info?.Invoke(message);

    private void CloseWhere(Func<PoseTarget, bool> match)
    {
        var gone = _targets.Values.Where(match).ToList();
        if (gone.Count == 0) return;
        foreach (var t in gone)
        {
            _targets.Remove(t.Uuid);
            t.Close(PoseTargetState.Released);
        }
        RaiseChanged();
    }

    /// <summary>A summon is about to be released (<c>SummonService.Releasing</c>, 2.38.0): its target is reset while the
    /// summon's model still lives, then released like a person who left.</summary>
    internal void ReleasePerson(long uuid) => OnPersonRemoved(uuid);

    // Runs on EVERY entity removal (the RemoveEntity prefix): nothing selected = return at once.
    private void OnPersonRemoved(long uuid)
    {
        if (_targets.Count == 0 || !_targets.TryGetValue(uuid, out var t)) return;
        _targets.Remove(uuid);
        t.Close(PoseTargetState.Released);
        RaiseChanged();
    }

    // ISceneFreeze.Changed also fires when only HoldsPositions flips (argument = IsFrozen): act on real flips only.
    private void OnFreezeChanged(bool frozen)
    {
        if (frozen == _frozen) return;
        _frozen = frozen;
        // Snapshot (like CloseWhere): SetFrozen runs backend code and can RaiseChanged (PersonRemoved, a load
        // completing); a Changed subscriber reacting by Select()-ing a new person would otherwise insert into
        // _targets mid-enumeration (Dictionary<,> throws on the next MoveNext after an insert during a foreach).
        foreach (var t in _targets.Values.ToList()) t.SetFrozen(frozen);
        if (!frozen) ReapplyPauses();
    }

    // Review F3 (verified, not stripped): ReapplyPause() runs the same shape of backend call as SetFrozen above
    // (PoseTarget.Run -> IPoseModel.SetMoment) — opaque game/model code that can itself raise RaiseChanged
    // (PersonRemoved, a load completing) and so can just as well drive a reentrant Select() insert into _targets.
    // Kept as a snapshot for the same reason as OnFreezeChanged; do not drop it without re-proving no call in the
    // loop can mutate _targets.
    private void ReapplyPauses()
    {
        foreach (var t in _targets.Values.ToList())
        {
            t.ReleaseFrozenHold();   // a pose picked while frozen plays on (exclusive with a held pause)
            t.ReapplyPause();
        }
    }
}
