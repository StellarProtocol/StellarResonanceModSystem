using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Application.Services;

/// <summary>
/// The summon registry behind <c>ISummons</c> (framework 2.38.0, docs/design/framework-2.38-summons.md): every live
/// summon (loading or ready) of every plugin, keyed by its synthetic id (<see cref="SummonIds"/>). Applies the per-call
/// rules — <c>Unique</c> (scoped to the calling plugin's owner key: a second Unique summon of the same player returns the
/// existing handle), <c>HideReal</c> (a refcount per character, <see cref="SummonHideCounts"/>, pushed to the per-person
/// hide backend on a flip), <c>SceneBound</c> (<see cref="SceneEnded"/>) — plus the global cap
/// (<see cref="SummonOptions.MaxSummons"/>). A failed build leaves the registry at once; a release tells posing first
/// (<see cref="Releasing"/>, so a posed summon is reset while its model still lives), then recycles. The tick
/// (<see cref="Tick"/>) polls only while a build or a search is pending, plus the 0.4 s visibility re-assert while a summon
/// is ready; with nothing summoned it is three count reads. The search / portrait half lives in SummonService.Search.cs.
/// Main thread.
/// </summary>
internal sealed partial class SummonService : ISummons, ISummonPoseSource
{
    // The framework's own owner key: the shared services bag's ISummons (plugins get a PluginSummons with their own key).
    private readonly object _frameworkOwner = new();

    /// <summary>How often a ready summon's visibility pass is re-asserted (the game resets render state on streaming).</summary>
    internal const long ReassertMs = 400;

    private readonly ISummonBackend _backend;
    private readonly Func<bool> _available;
    private readonly Action<string> _warn;
    private readonly Func<long> _now;
    private readonly Dictionary<long, Summoned> _live = new();
    private readonly List<Summoned> _loading = new();
    private readonly List<Summoned> _ready = new();
    private readonly SummonHideCounts _hides = new();
    private readonly Dictionary<object, OwnerView> _views = new();
    private long _serial;
    private long _nextReassert;

    /// <param name="backend">The game side.</param>
    /// <param name="available">In the world and the scene settled (posing's own availability).</param>
    /// <param name="warn">Warning sink.</param>
    /// <param name="nowMs">Monotonic clock (tests).</param>
    public SummonService(ISummonBackend backend, Func<bool> available, Action<string> warn, Func<long>? nowMs = null)
    {
        _backend = backend;
        _available = available;
        _warn = warn;
        _now = nowMs ?? (() => Environment.TickCount64);
    }

    /// <summary>A summon is about to be released (id): posing releases its target while the model still lives.</summary>
    internal event Action<long>? Releasing;

    /// <summary>The real players hidden for summons changed (<see cref="HiddenUuids"/>).</summary>
    internal event Action? HiddenChanged;

    /// <summary>Raised when any summon (of any plugin) was added, changed state or left.</summary>
    public event Action? Changed;

    /// <summary>The real players' uuids hidden for <c>HideReal</c> summons.</summary>
    internal IReadOnlyCollection<long> HiddenUuids => _hides.Uuids;

    /// <summary>Loading + ready summons of every plugin.</summary>
    internal int LiveCount => _live.Count;

    public bool IsAvailable
    {
        get
        {
            try { return _available() && _backend.Ready; }
            catch { return false; }
        }
    }

    /// <summary>A summon for <paramref name="owner"/> (see <c>ISummons.Summon</c>).</summary>
    internal ISummoned? Summon(object owner, long charId, SummonOptions? options)
    {
        if (charId <= 0 || !IsAvailable) return null;
        var o = options ?? new SummonOptions();
        if (o.Unique && FindLive(owner, charId) is { } existing) return existing;
        if (_live.Count >= SummonOptions.MaxSummons) return null;
        ISummonBuild? build;
        try { build = _backend.StartBuild(charId, new SummonPlace(o.At, o.Yaw, o.ShowWeapon)); }
        catch (Exception ex) { _warn("summons: could not start a summon: " + ex.Message); build = null; }
        var s = new Summoned(this, SummonIds.FromSerial(++_serial), new SummonRequest(owner, charId, o), build);
        if (build is null)
        {
            s.SetState(SummonState.Failed, "the game could not take the request (Lua not ready?)");
            return s;
        }
        _live[s.Id.Value] = s;
        _loading.Add(s);
        ViewOf(owner).Dirty = true;
        RaiseChanged();
        return s;
    }

    /// <summary><paramref name="owner"/>'s live summons, oldest first (a cached view, rebuilt on a change).</summary>
    internal IReadOnlyList<ISummoned> ListFor(object owner)
    {
        if (!_views.TryGetValue(owner, out var v)) return Array.Empty<ISummoned>();
        if (v.Dirty) v.Rebuild(_live.Values, owner);
        return v.Items;
    }

    /// <summary><paramref name="owner"/>'s live summon <paramref name="id"/>, or null.</summary>
    internal ISummoned? Find(object owner, EntityId id) =>
        _live.TryGetValue(id.Value, out var s) && ReferenceEquals(s.Owner, owner) ? s : null;

    public SummonPoseInfo? PoseInfo(long id)
    {
        if (_live.Count == 0 || !_live.TryGetValue(id, out var s) || s.State != SummonState.Ready) return null;
        return s.Build?.Model is { } model ? new SummonPoseInfo(model, s.Build.Gender) : null;
    }

    /// <summary>Releases one summon: posing first, then the hide count, then the model. Idempotent.</summary>
    internal void Release(Summoned s)
    {
        if (!_live.Remove(s.Id.Value)) return;
        try { Releasing?.Invoke(s.Id.Value); }
        catch (Exception ex) { _warn("summons: releasing the posed summon threw: " + ex.Message); }
        _loading.Remove(s);
        _ready.Remove(s);
        DropHide(s);
        RecycleBuild(s);
        ViewOf(s.Owner).Dirty = true;
        s.SetState(SummonState.Released);
        s.ClearHandlers();
        RaiseChanged();
    }

    /// <summary>Every summon of <paramref name="owner"/> (its <c>ReleaseAll</c> and the plugin unload).</summary>
    internal void ReleaseOwner(object owner)
    {
        ReleaseWhere(s => ReferenceEquals(s.Owner, owner));
        _views.Remove(owner);   // an unloaded plugin's key never comes back; a live one re-creates its view on the next summon
    }

    /// <summary>The scene ended (the free-camera release funnel): scene-bound summons end with it; a zone change / scene
    /// leave, disconnect and framework unload end every summon (the game rebuilds every model there). The game's camera
    /// mode does not end the scene (<see cref="FreeCameraReleaser.EndsScene"/>, user decision 2026-12-17: it recycles only
    /// its own member models), so it ends no summon, scene-bound or not.</summary>
    internal void SceneEnded(CameraReleaseReason reason)
    {
        if (_live.Count == 0 || !FreeCameraReleaser.EndsScene(reason)) return;
        var all = reason is CameraReleaseReason.SceneChanged or CameraReleaseReason.Disconnected or CameraReleaseReason.PluginUnloaded;
        ReleaseWhere(s => all || s.Options.SceneBound);
    }

    /// <summary>The framework tick: polls pending builds and searches, re-asserts ready summons' visibility every
    /// <see cref="ReassertMs"/>. Nothing pending or ready = three count reads.</summary>
    internal void Tick()
    {
        if (_loading.Count == 0 && _searches.Count == 0 && _ready.Count == 0) return;
        if (_searches.Count > 0) PollSearches();
        for (var i = _loading.Count - 1; i >= 0; i--)
            if (i < _loading.Count) PollBuild(_loading[i]);
        if (_ready.Count == 0) return;
        var now = _now();
        if (now < _nextReassert) return;
        _nextReassert = now + ReassertMs;
        foreach (var s in _ready) Reassert(s);
    }

    internal void Warn(string message) => _warn(message);

    private void PollBuild(Summoned s)
    {
        SummonBuildStatus status;
        try { status = s.Build!.Poll(); }
        catch (Exception ex) { status = SummonBuildStatus.Failed; _warn("summons: a summon build threw: " + ex.Message); }
        if (status == SummonBuildStatus.Pending) return;
        _loading.Remove(s);
        if (status == SummonBuildStatus.Failed) { Fail(s, s.Build!.FailReason); return; }
        _ready.Add(s);
        if (s.Options.HideReal)
        {
            s.HidesReal = true;
            if (_hides.Add(s.CharId)) RaiseHidden();
        }
        Reassert(s);
        s.SetState(SummonState.Ready);
        RaiseChanged();
    }

    private void Fail(Summoned s, string? why)
    {
        _live.Remove(s.Id.Value);
        RecycleBuild(s);
        ViewOf(s.Owner).Dirty = true;
        s.SetState(SummonState.Failed, why);
        s.ClearHandlers();
        RaiseChanged();
    }

    private void Reassert(Summoned s)
    {
        try { s.Build?.Reassert(); }
        catch (Exception ex) { _warn("summons: the visibility pass threw: " + ex.Message); }
    }

    private void DropHide(Summoned s)
    {
        if (!s.HidesReal) return;
        s.HidesReal = false;
        if (_hides.Remove(s.CharId)) RaiseHidden();
    }

    private void RecycleBuild(Summoned s)
    {
        try { s.Build?.Recycle(); }
        catch (Exception ex) { _warn("summons: recycling a summon threw: " + ex.Message); }
    }

    private Summoned? FindLive(object owner, long charId)
    {
        foreach (var s in _live.Values)
            if (s.CharId == charId && ReferenceEquals(s.Owner, owner)) return s;
        return null;
    }

    // Snapshot first: Release raises events whose handlers may summon or release again.
    private void ReleaseWhere(Func<Summoned, bool> match)
    {
        if (_live.Count == 0) return;
        var gone = new List<Summoned>();
        foreach (var s in _live.Values)
            if (match(s)) gone.Add(s);
        foreach (var s in gone) Release(s);
    }

    private OwnerView ViewOf(object owner)
    {
        if (!_views.TryGetValue(owner, out var v)) _views[owner] = v = new OwnerView();
        return v;
    }

    private void RaiseHidden()
    {
        try { HiddenChanged?.Invoke(); }
        catch (Exception ex) { _warn("summons: applying the real-player hides threw: " + ex.Message); }
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { _warn("summons: a Changed handler threw: " + ex.Message); }
    }

    /// <summary>One plugin's list view: rebuilt on read after a change, so polling it allocates nothing.</summary>
    private sealed class OwnerView
    {
        public bool Dirty;
        public ISummoned[] Items = Array.Empty<ISummoned>();

        public void Rebuild(IEnumerable<Summoned> live, object owner)
        {
            var list = new List<ISummoned>();
            foreach (var s in live)
                if (ReferenceEquals(s.Owner, owner)) list.Add(s);
            list.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
            Items = list.ToArray();
            Dirty = false;
        }
    }
}
