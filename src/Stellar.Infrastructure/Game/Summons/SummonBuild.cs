using System;
using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
using Stellar.Infrastructure.Game.Posing;
using UnityEngine;
namespace Stellar.Infrastructure.Game.Summons;

/// <summary>Everything a build calls, in one record (keeps the constructor small).</summary>
internal sealed record SummonGame(SummonLuaBridge Lua, SummonModelCalls Models, PoseModelCalls Pose, SummonVisibility Visibility,
    SummonIdleClips Idle, Func<long> NowMs, Action<string> Info, Action<long> Drain)
{
    /// <summary>Portrait textures (2.38.0 <c>ISummoned.Portrait</c>); null = no portraits.</summary>
    public SummonPortraits? Portraits { get; init; }
}

/// <summary>
/// One summon, from request to recycle — the chain Photo Studio's Motion Studio "Clone player" validated in-game
/// (MotionStudio.Clone.cs, 2026-11-18): (1) Fetch: <c>AsyncGetSocialData</c> + <c>GenModelByLuaSocialData</c> → the
/// classic helper model (layer 30, never drawn), placed at the summon's spot; (2) Helper: wait for <c>Loaded</c>
/// (<c>LoadErr</c> = fail); (3) Clone: <c>CloneModel(helper, …, ECS)</c> → the ECS twin, placed; wait for uid + mesh +
/// Hip_J; (4) Ready: the helper is recycled at once (never left alive — the twin keeps drawing without it, validated), the
/// visibility pass runs, the base idles start loading for <c>PlayIdle</c>. Each wait times out after
/// <see cref="StepTimeoutMs"/>; a failure recycles whatever exists. A release while the look is still in flight hands the
/// fetch key to the backend's drain (its model is recycled in Lua when it lands). Polled only while pending. Main thread.
/// </summary>
internal sealed class SummonBuild : ISummonBuild
{
    internal const long StepTimeoutMs = 15_000;

    private enum Step { Fetch, Helper, Clone, Ready, Gone }

    private readonly SummonGame _g;
    private readonly long _charId;
    private readonly Vector3 _pos;
    private readonly Quaternion _rot;
    private Step _step = Step.Fetch;
    private long _fetchKey, _until, _started, _fetchedAt, _madeAt;
    private object? _helper, _clone;
    private SummonPortraitSlot? _portrait;
    private readonly bool _showWeapon;   // SummonOptions.ShowWeapon (2.40.0): fixed for the summon's life
    private uint _uid;

    public SummonBuild(SummonGame game, long charId, Vector3 pos, Quaternion rot, bool showWeapon = false)
    {
        _g = game;
        _charId = charId;
        _pos = pos;
        _rot = rot;
        _showWeapon = showWeapon;
    }

    public string Name { get; private set; } = "";
    public string? FailReason { get; private set; }
    public int Gender { get; private set; } = 1;
    public object? Model => _step == Step.Ready ? _clone : null;

    /// <summary>Starts the look fetch; false when Lua could not take it.</summary>
    public bool Start()
    {
        _fetchKey = _g.Lua.Fetch(_charId);
        if (_fetchKey == 0) return false;
        _started = _g.NowMs();
        _until = _started + StepTimeoutMs;
        return true;
    }

    public SummonBuildStatus Poll()
    {
        try
        {
            return _step switch
            {
                Step.Fetch => PollFetch(),
                Step.Helper => PollHelper(),
                Step.Clone => PollClone(),
                Step.Ready => SummonBuildStatus.Ready,
                _ => SummonBuildStatus.Failed,
            };
        }
        catch (Exception ex) { return Fail(_step + " threw " + (ex.InnerException ?? ex).Message); }
    }

    public void Reassert()
    {
        if (_step == Step.Ready && _clone is { } m && _g.Pose.IsLive(m)) _g.Visibility.Apply(m, _uid, _showWeapon);
    }

    public bool PlayIdle() => _step == Step.Ready && _g.Idle.Play(_uid, Gender);

    /// <summary>From the moment the look arrived (the model may still be loading) until recycled.</summary>
    public object? Portrait(out UvRect uv)
    {
        if (_step == Step.Gone || _portrait is null) { uv = new UvRect(0f, 0f, 1f, 1f); return null; }
        return _portrait.Get(out uv);
    }

    public void MoveTo(Position3D at, float yaw)
    {
        if (_step == Step.Ready && _clone is { } m) _g.Pose.Place(m, new Vector3(at.X, at.Y, at.Z), Quaternion.Euler(0f, yaw, 0f));
    }

    public void Recycle()
    {
        if (_step == Step.Fetch && _fetchKey != 0) _g.Drain(_fetchKey);   // the look may still land: recycled on arrival
        _step = Step.Gone;
        Drop(ref _clone, byLua: false);
        Drop(ref _helper, byLua: true);
    }

    private SummonBuildStatus PollFetch()
    {
        var answer = _g.Lua.Take(SummonLua.FetchResult(_fetchKey));
        if (answer is null) return _g.NowMs() > _until ? Fail("no answer for the look after 15 s") : SummonBuildStatus.Pending;
        var key = _fetchKey;
        _fetchKey = 0;   // answered: nothing left to drain whatever happens next
        var parsed = SummonAnswers.ParseFetch(answer);
        if (!parsed.Ok) return Fail("look: " + parsed.Error);
        Name = parsed.Name;
        Gender = parsed.Gender;
        if (parsed.Portrait is { } pick && _g.Portraits is { } portraits)
            _portrait = new SummonPortraitSlot(portraits, _g.Lua, _g.NowMs, (pick, key));
        _helper = _g.Models.AsModel(_g.Lua.TakeModel(key));
        if (_helper is null) return Fail("the parked model is not a ZModel");
        _g.Pose.Place(_helper, _pos, _rot);
        _fetchedAt = _g.NowMs();
        return Next(Step.Helper);
    }

    private SummonBuildStatus PollHelper()
    {
        var state = _g.Models.HelperState(_helper!);
        if (state == HelperLoad.Error) return Fail("the look model reports LoadErr");
        if (state == HelperLoad.Pending) return _g.NowMs() > _until ? Fail("the look model isn't loaded after 15 s") : SummonBuildStatus.Pending;
        _clone = _g.Models.Clone(_helper!);
        if (_clone is null) return Fail("CloneModel returned nothing");
        _g.Pose.Place(_clone, _pos, _rot);
        _madeAt = _g.NowMs();
        return Next(Step.Clone);
    }

    private SummonBuildStatus PollClone()
    {
        _uid = _g.Models.ReadyUid(_clone!);
        if (_uid == 0) return _g.NowMs() > _until ? Fail("the ECS clone isn't ready after 15 s (uid / mesh / Hip_J)") : SummonBuildStatus.Pending;
        Drop(ref _helper, byLua: true);   // never left alive behind the clone
        _g.Pose.Place(_clone!, _pos, _rot);
        _step = Step.Ready;
        _g.Visibility.Apply(_clone!, _uid, _showWeapon);
        _g.Idle.Ensure(_g.NowMs());
        var now = _g.NowMs();
        _g.Info($"summon {Name} ({_charId}) ready: uid {_uid} · look {_fetchedAt - _started} ms · model {_madeAt - _fetchedAt} ms · " +
                $"clone {now - _madeAt} ms · total {now - _started} ms");
        return SummonBuildStatus.Ready;
    }

    private SummonBuildStatus Next(Step step)
    {
        _step = step;
        _until = _g.NowMs() + StepTimeoutMs;
        return SummonBuildStatus.Pending;
    }

    private SummonBuildStatus Fail(string why)
    {
        FailReason = why;
        _g.Info($"summon {_charId} failed at {_step}: {why}");
        Recycle();
        return SummonBuildStatus.Failed;
    }

    private void Drop(ref object? model, bool byLua)
    {
        if (model is not { } m) return;
        model = null;   // forgotten before the recycle: nothing reads it after this line
        try { _g.Models.Recycle(m, byLua); }
        catch (Exception ex) { _g.Info("summon: recycling a model failed: " + (ex.InnerException ?? ex).Message); }
    }
}
