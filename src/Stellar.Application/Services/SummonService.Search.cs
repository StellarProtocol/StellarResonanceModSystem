using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Application.Services;

/// <summary>
/// Player search (<c>ISummons.Search</c>). The game allows one friend search per <c>Chat_RECFriendsListRefreshCD</c>
/// seconds (10 s in release_4.7) and the game side honours AND sets that cooldown, so the friend window and every plugin
/// share it. The service mirrors it in C# (<see cref="SearchCooldown"/>, a clock compare — no game read): a search inside
/// it is answered at once as <see cref="SummonSearchState.Cooldown"/> without asking the game, so at most one search is in
/// flight framework-wide. The game's own answer re-anchors the mirror (its length, or the time left when the friend window
/// searched first). Pending searches are polled on the tick until they answer.
/// </summary>
internal sealed partial class SummonService
{
    /// <summary>The cooldown assumed between a search's start and its answer (the release_4.7 value; the answer then
    /// says the real one).</summary>
    internal const float DefaultSearchCooldown = 10f;

    private readonly List<(SummonSearch Search, long StartedMs)> _searches = new();
    private long _nextSearchAtMs;

    /// <summary>Seconds until a search is allowed (0 = now).</summary>
    public float SearchCooldown => Math.Max(0f, (_nextSearchAtMs - _now()) / 1000f);

    /// <summary>A search (see <c>ISummons.Search</c>); null when not available or the text is blank.</summary>
    public ISummonSearch? Search(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !IsAvailable) return null;
        // A UID is looked up by social data, not the friend search (SummonLua: SearchFriend is name-only on the server),
        // and does not use the game's search cooldown — but the game side has ONE answer slot, so it still waits for a
        // search in flight. A UID that matches nobody falls back to the name search in Lua, which then answers with (and
        // re-anchors) the cooldown as before.
        var uid = IsUid(text);
        var left = Math.Max(uid ? 0f : SearchCooldown, _searches.Count > 0 ? 1f : 0f);
        if (left > 0f) return new SummonSearch(text, null, SummonSearchState.Cooldown, left, _warn);
        ISummonSearchJob? job;
        try { job = _backend.StartSearch(text); }
        catch (Exception ex) { _warn("summons: could not start a search: " + ex.Message); job = null; }
        if (job is null) return new SummonSearch(text, null, SummonSearchState.Failed, 0f, _warn);
        var now = _now();
        if (!uid) _nextSearchAtMs = now + (long)(DefaultSearchCooldown * 1000f);
        var search = new SummonSearch(text, job, SummonSearchState.Searching, 0f, _warn);
        _searches.Add((search, now));
        return search;
    }

    /// <summary>A UID search: the trimmed text is 1–15 digits, a positive number below 2^53 (Lua's exact integer range for
    /// the game's int64 ids). Pure; the Lua side applies the same rule.</summary>
    internal static bool IsUid(string text)
    {
        var t = text.Trim();
        if (t.Length is 0 or > 15) return false;
        foreach (var c in t)
            if (c is < '0' or > '9') return false;
        return long.Parse(t, System.Globalization.CultureInfo.InvariantCulture) is > 0 and < 1L << 53;
    }

    private void PollSearches()
    {
        for (var i = _searches.Count - 1; i >= 0; i--)
        {
            var (search, started) = _searches[i];
            if (!search.Poll()) continue;
            _searches.RemoveAt(i);
            Reanchor(search, started);
        }
    }

    // The game's answer is the truth: an answered search started the game's cooldown at its start; a cooldown refusal
    // (the friend window searched first) says how long is left from now.
    private void Reanchor(SummonSearch search, long startedMs)
    {
        var cd = search.CooldownSeconds;
        if (search.State is SummonSearchState.Found or SummonSearchState.NoneFound && cd > 0f)
            _nextSearchAtMs = startedMs + (long)(cd * 1000f);
        else if (search.State == SummonSearchState.Cooldown)
            _nextSearchAtMs = _now() + (long)(cd * 1000f);
    }
}
