using System;
using Stellar.Abstractions.Domain;
namespace Stellar.Infrastructure.Game.Summons;

/// <summary>
/// One summoned player's portrait (<c>ISummoned.Portrait</c>, 2.38.0) — the same recipe as a search match
/// (<see cref="SummonSearchJob"/>), but for a single pick taken from the look fetch: a custom photo whose download the fetch
/// Lua already started (its native texture id parked under <see cref="SummonLua.FetchPortrait"/>, read back at ≤ 10 Hz),
/// else the snapshot cache's native texture id, else the built-in image path. While the custom photo downloads it returns
/// null (the default portrait would flash in first). A resolved texture is cached and re-resolved only if Unity destroyed
/// it; an empty answer retries ~4×/s, so the per-frame call is a field read. Main thread.
/// </summary>
internal sealed class SummonPortraitSlot
{
    private const long RetryMs = 250, PhotoPollMs = 100, PhotoWaitMs = 15_000;

    private readonly SummonPortraits _portraits;
    private readonly SummonLuaBridge _lua;
    private readonly Func<long> _now;
    private readonly SummonPortraitPick _pick;
    private readonly string _photoKey;
    private object? _tex;
    private UvRect _uv = new(0f, 0f, 1f, 1f);
    private long _next, _photoPollAt, _photoUntil;
    private int _photo;   // 0 waiting · 1 answered (id in _photoId)
    private int _photoId;

    public SummonPortraitSlot(SummonPortraits portraits, SummonLuaBridge lua, Func<long> now, (SummonPortraitPick Pick, long FetchKey) source)
    {
        _portraits = portraits;
        _lua = lua;
        _now = now;
        _pick = source.Pick;
        _photoKey = SummonLua.FetchPortrait(source.FetchKey);
    }

    public object? Get(out UvRect uv)
    {
        if (_tex is UnityEngine.Object uo && uo == null) _tex = null;   // the game freed it: resolve again
        if (_tex is { } have) { uv = _uv; return have; }
        uv = new UvRect(0f, 0f, 1f, 1f);
        var now = _now();
        if (now < _next) return null;
        _next = now + RetryMs;
        _tex = Resolve(now, out _uv);
        uv = _uv;
        return _tex;
    }

    private object? Resolve(long now, out UvRect uv)
    {
        uv = new UvRect(0f, 0f, 1f, 1f);
        if (_pick.Custom)
        {
            if (PhotoId(now) is not int id) return null;   // still downloading
            if (id > 0 && _portraits.Native(id) is { } photo) return photo;
        }
        if (_pick.TextureId > 0 && _portraits.Native(_pick.TextureId) is { } def) return def;
        return _pick.ImagePath.Length > 0 ? _portraits.ByPath(_pick.ImagePath, out uv) : null;
    }

    // Null while the download runs (polled ≤ 10 Hz); then the parked id (0 = none / failed). A download that never answers
    // falls back to the default portrait after PhotoWaitMs (the CDN callback may never come).
    private int? PhotoId(long now)
    {
        if (_photo == 1) return _photoId;
        if (_photoUntil == 0) _photoUntil = now + PhotoWaitMs;
        if (now < _photoPollAt) return null;
        _photoPollAt = now + PhotoPollMs;
        if (_lua.Take(_photoKey) is { } got) _photoId = int.TryParse(got, out var v) ? v : 0;
        else if (now <= _photoUntil) return null;
        _photo = 1;
        return _photoId;
    }
}
