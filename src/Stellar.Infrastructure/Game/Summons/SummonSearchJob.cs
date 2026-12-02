using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Infrastructure.Game.Summons;

/// <summary>
/// One player search on the game side: polls the parked answer (<see cref="SummonLua.FindResult"/>, 15 s timeout) and
/// resolves match portraits (Photo Studio MotionStudio.CloneAvatar.cs, user-approved 2026-11-18). Portrait recipe, picked
/// in the search Lua: a custom photo → <c>AsyncGetHttpPortraitIdByAvatarInfo</c> (a CDN download; started on the first
/// call for that match, its parked native texture id read back at ≤ 10 Hz across all matches); else the snapshot cache's
/// native texture id, else the built-in image path through <see cref="IGameAssets.LoadByPath"/>. A native id resolves
/// through <c>NativeTextureManager.Get(id).MainTexture</c> (IL2CPP fields = properties). A resolved texture is cached per
/// match; an empty match retries ~4×/s, so the per-frame call is an array read. Only the last search's matches can fetch
/// a photo (Lua keeps one match list): an older search's custom photo falls back to the default portrait. Main thread.
/// </summary>
internal sealed class SummonSearchJob : ISummonSearchJob
{
    private const long TimeoutMs = 15_000, RetryMs = 250, PhotoPollMs = 100;

    private readonly SummonPortraits _portraits;
    private readonly SummonLuaBridge _lua;
    private readonly Func<long> _now;
    private readonly long _serial, _until;
    private IReadOnlyList<SummonMatch> _matches = Array.Empty<SummonMatch>();
    private IReadOnlyList<SummonPortraitPick> _picks = Array.Empty<SummonPortraitPick>();
    private object?[] _tex = Array.Empty<object?>();
    private UvRect[] _uv = Array.Empty<UvRect>();
    private long[] _next = Array.Empty<long>();
    private int[] _photo = Array.Empty<int>();   // 0 not started · 1 waiting · 2 answered (id in _photoId)
    private int[] _photoId = Array.Empty<int>();
    private long _photoPollAt;

    public SummonSearchJob(SummonPortraits portraits, SummonLuaBridge lua, Func<long> now, long serial)
    {
        _portraits = portraits;
        _lua = lua;
        _now = now;
        _serial = serial;
        _until = now() + TimeoutMs;
    }

    public IReadOnlyList<SummonMatch> Matches => _matches;
    public float Cooldown { get; private set; }

    /// <summary>True when this is the newest search (only it can start a photo download).</summary>
    public Func<long, bool> IsLatest { get; init; } = _ => true;

    public SummonSearchState Poll()
    {
        var answer = _lua.Take(SummonLua.FindResult);
        if (answer is null) return _now() > _until ? SummonSearchState.Failed : SummonSearchState.Searching;
        var parsed = SummonAnswers.ParseFind(answer);
        Cooldown = parsed.Cooldown;
        _matches = parsed.Matches;
        _picks = parsed.Portraits;
        var n = _matches.Count;
        _tex = new object?[n];
        _uv = new UvRect[n];
        _next = new long[n];
        _photo = new int[n];
        _photoId = new int[n];
        return parsed.State;
    }

    public object? Portrait(int index, out UvRect uv)
    {
        uv = new UvRect(0f, 0f, 1f, 1f);
        if ((uint)index >= (uint)_tex.Length) return null;
        if (_tex[index] is { } have) { uv = _uv[index]; return have; }
        var now = _now();
        if (now < _next[index]) return null;
        _next[index] = now + RetryMs;
        _tex[index] = Resolve(index, now, out _uv[index]);
        uv = _uv[index];
        return _tex[index];
    }

    private object? Resolve(int i, long now, out UvRect uv)
    {
        uv = new UvRect(0f, 0f, 1f, 1f);
        var pick = _picks[i];
        if (pick.Custom && IsLatest(_serial) && PhotoId(i, pick, now) is int id && id > 0 && _portraits.Native(id) is { } photo) return photo;
        if (pick.Custom && _photo[i] == 1) return null;   // still downloading: the default would flash in first
        if (pick.TextureId > 0 && _portraits.Native(pick.TextureId) is { } def) return def;
        return pick.ImagePath.Length > 0 ? _portraits.ByPath(pick.ImagePath, out uv) : null;
    }

    // 0 = start the download; 1 = poll its parked id (≤ 10 Hz for all matches); 2 = answered.
    private int? PhotoId(int i, SummonPortraitPick pick, long now)
    {
        var key = SummonLua.PortraitResult(_serial, pick.Index);
        if (_photo[i] == 0) { _lua.Portrait(pick.Index, key); _photo[i] = 1; return null; }
        if (_photo[i] == 1)
        {
            if (now < _photoPollAt) return null;
            _photoPollAt = now + PhotoPollMs;
            if (_lua.Take(key) is not { } got) return null;
            _photoId[i] = int.TryParse(got, out var v) ? v : 0;
            _photo[i] = 2;
        }
        return _photoId[i];
    }
}

/// <summary>Portrait textures: a native snapshot-cache id (<c>NativeTextureManager</c>, a <c>ZSingleton</c> — so
/// <see cref="SingletonAccess"/>) or a game asset path (<see cref="IGameAssets.LoadByPath"/>, null while loading). Reflection
/// bound once; cold (a few calls a second while portraits load). Main thread.</summary>
internal sealed class SummonPortraits
{
    private readonly IGameTypeRegistry _types;
    private readonly Func<IGameAssets?> _assets;   // built after the summons (the plugin-services aggregator): read lazily
    private readonly SingletonAccess _textures = new();
    private System.Reflection.MethodInfo? _get;
    private System.Reflection.PropertyInfo? _main;
    private bool _tried;

    public SummonPortraits(IGameTypeRegistry types, Func<IGameAssets?> assets)
    {
        _types = types;
        _assets = assets;
    }

    public object? ByPath(string path, out UvRect uv)
    {
        uv = new UvRect(0f, 0f, 1f, 1f);
        return _assets() is { } assets ? assets.LoadByPath(path, out uv) : null;
    }

    public object? Native(int id)
    {
        if (!Resolve() || _textures.Get() is not { } mgr) return null;
        var nt = _get!.Invoke(mgr, new object[] { id });
        if (nt is null) return null;
        _main ??= StellarInterop.FindPropertyUp(nt.GetType(), "MainTexture");
        var tex = _main?.GetValue(nt);
        return tex is UnityEngine.Object uo && uo == null ? null : tex;   // a destroyed Unity object reads as == null
    }

    private bool Resolve()
    {
        if (_get is not null) return true;
        if (_tried) return false;
        var t = _types.FindType("Panda.Utility.Native.NativeTextureManager");
        if (t is null) return false;   // not loaded yet: retried
        _tried = true;
        if (!_textures.Resolve(t)) return false;
        for (var c = t; c is not null && _get is null; c = c.BaseType)
            foreach (var m in c.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                if (m.Name == "Get" && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(int)) { _get = m; break; }
        return _get is not null;
    }
}
