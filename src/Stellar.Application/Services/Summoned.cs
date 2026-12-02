using System;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Application.Services;

/// <summary>Who asked for which player, with which rules.</summary>
internal readonly record struct SummonRequest(object Owner, long CharId, SummonOptions Options);

/// <summary>One summon's handle (<see cref="ISummoned"/>): who made it (the plugin's owner key), its rules, its build and
/// its state. Every state change goes through <see cref="SummonService"/>, which keeps the registry, the hide counts and
/// posing in step. Main thread.</summary>
internal sealed class Summoned : ISummoned
{
    private readonly SummonService _svc;
    private readonly ISummonBuild? _build;

    public Summoned(SummonService svc, EntityId id, SummonRequest request, ISummonBuild? build)
    {
        _svc = svc;
        Id = id;
        CharId = request.CharId;
        Owner = request.Owner;
        Options = request.Options;
        _build = build;
    }

    public EntityId Id { get; }
    public long CharId { get; }
    public object Owner { get; }
    public SummonOptions Options { get; }
    public SummonState State { get; private set; } = SummonState.Loading;
    public string? FailReason { get; private set; }
    public string Name => _build?.Name ?? "";
    public object? Model => State == SummonState.Ready ? _build?.Model : null;

    /// <summary>True while this summon holds a HideReal count (ready with the option on).</summary>
    internal bool HidesReal { get; set; }

    internal ISummonBuild? Build => _build;

    public event Action? StateChanged;

    public bool PlayIdle()
    {
        if (State != SummonState.Ready || _build is null) return false;
        try { return _build.PlayIdle(); }
        catch (Exception ex) { _svc.Warn("summons: the idle hand-back threw: " + ex.Message); return false; }
    }

    public void MoveTo(Position3D at, float yaw)
    {
        if (State != SummonState.Ready || _build is null) return;
        try { _build.MoveTo(at, yaw); }
        catch (Exception ex) { _svc.Warn("summons: moving a summon threw: " + ex.Message); }
    }

    public void Release() => _svc.Release(this);

    public object? Portrait(out UvRect uv)
    {
        uv = new UvRect(0f, 0f, 1f, 1f);
        if (State is SummonState.Released or SummonState.Failed || _build is null) return null;
        try { return _build.Portrait(out uv); }
        catch { uv = new UvRect(0f, 0f, 1f, 1f); return null; }   // polled per frame: a failure reads as "no portrait"
    }

    /// <summary>Moves to <paramref name="next"/> and raises <see cref="StateChanged"/>; false when already there.</summary>
    internal bool SetState(SummonState next, string? failReason = null)
    {
        if (State == next) return false;
        State = next;
        FailReason = next == SummonState.Failed ? failReason ?? "unknown" : null;
        try { StateChanged?.Invoke(); }
        catch (Exception ex) { _svc.Warn("summons: a StateChanged handler threw: " + ex.Message); }
        return true;
    }

    /// <summary>Drops every handler (released / failed: nothing will change again).</summary>
    internal void ClearHandlers() => StateChanged = null;
}

/// <summary>One search's handle (<see cref="ISummonSearch"/>): answered from its game job on the service tick, or born
/// answered (a cooldown refusal, no job). Main thread.</summary>
internal sealed class SummonSearch : ISummonSearch
{
    private readonly ISummonSearchJob? _job;
    private readonly Action<string> _warn;

    public SummonSearch(string text, ISummonSearchJob? job, SummonSearchState state, float cooldown, Action<string> warn)
    {
        Text = text;
        _job = job;
        State = state;
        CooldownSeconds = cooldown;
        _warn = warn;
    }

    public string Text { get; }
    public SummonSearchState State { get; private set; }
    public float CooldownSeconds { get; private set; }
    public System.Collections.Generic.IReadOnlyList<SummonMatch> Matches =>
        State == SummonSearchState.Found && _job is not null ? _job.Matches : Array.Empty<SummonMatch>();

    public event Action? Changed;

    public object? Portrait(int index, out UvRect uv)
    {
        uv = new UvRect(0f, 0f, 1f, 1f);
        if (State != SummonSearchState.Found || _job is null || (uint)index >= (uint)_job.Matches.Count) return null;
        try { return _job.Portrait(index, out uv); }
        catch { uv = new UvRect(0f, 0f, 1f, 1f); return null; }   // polled per frame: a failure reads as "no portrait"
    }

    /// <summary>Polls the job once; true when it answered now (the caller stops polling).</summary>
    internal bool Poll()
    {
        if (State != SummonSearchState.Searching || _job is null) return true;
        SummonSearchState next;
        try { next = _job.Poll(); }
        catch (Exception ex) { _warn("summons: reading a search answer threw: " + ex.Message); next = SummonSearchState.Failed; }
        if (next == SummonSearchState.Searching) return false;
        State = next;
        CooldownSeconds = _job.Cooldown;
        try { Changed?.Invoke(); }
        catch (Exception ex) { _warn("summons: a search Changed handler threw: " + ex.Message); }
        return true;
    }
}
