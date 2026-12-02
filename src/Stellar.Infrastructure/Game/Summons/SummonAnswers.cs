using System;
using System.Collections.Generic;
using System.Globalization;
using Stellar.Abstractions.Domain;
namespace Stellar.Infrastructure.Game.Summons;

/// <summary>How the game shows a match's portrait (common_player_portrait_item_mgr.lua setHeadImageBySocialData, run in
/// the search Lua): a built-in image path, a native texture id from the snapshot cache, and whether the player has a
/// custom photo to download. Index = the 1-based match number Lua keeps.</summary>
internal sealed record SummonPortraitPick(int Index, string ImagePath, int TextureId, bool Custom);

/// <summary>A parsed search answer.</summary>
internal sealed record SummonFindAnswer(SummonSearchState State, float Cooldown, IReadOnlyList<SummonMatch> Matches,
    IReadOnlyList<SummonPortraitPick> Portraits);

/// <summary>A parsed look-fetch answer: ok + gender (1 male / 2 female) + name + the portrait pick (null when the answer
/// carried none), or the error text.</summary>
internal readonly record struct SummonFetchAnswer(bool Ok, int Gender, string Name, string Error)
{
    /// <summary>How to show the player's portrait (<see cref="SummonPortraitPick.Index"/> is 0: a fetch has no match list —
    /// its custom photo download is already started, parked under <c>SummonLua.FetchPortrait</c>).</summary>
    public SummonPortraitPick? Portrait { get; init; }
}

/// <summary>Parses the parked Lua answers (<see cref="SummonLua"/>). Pure — unit-tested.</summary>
internal static class SummonAnswers
{
    private const int MatchFields = 14;

    /// <summary><c>OK &lt;n&gt; &lt;cd&gt;</c> + one tab-separated line per match, <c>CD &lt;left&gt;</c>, or <c>ERR …</c>.</summary>
    public static SummonFindAnswer ParseFind(string answer)
    {
        var none = Array.Empty<SummonMatch>();
        var noPicks = Array.Empty<SummonPortraitPick>();
        if (answer.StartsWith("CD ", StringComparison.Ordinal))
            return new SummonFindAnswer(SummonSearchState.Cooldown, Float(answer.Substring(3)), none, noPicks);
        if (!answer.StartsWith("OK", StringComparison.Ordinal)) return new SummonFindAnswer(SummonSearchState.Failed, 0f, none, noPicks);
        var lines = answer.Split('\n');
        var head = lines[0].Split(' ');
        var cd = head.Length > 2 ? Float(head[2]) : 0f;
        var matches = new List<SummonMatch>();
        var picks = new List<SummonPortraitPick>();
        for (var i = 1; i < lines.Length; i++)
        {
            var f = lines[i].Split('\t');
            if (f.Length < MatchFields) continue;
            matches.Add(Match(f));
            picks.Add(new SummonPortraitPick(Int(f[0]), f[11] == "nil" ? "" : f[11], Int(f[12]), f[13] == "1"));
        }
        var state = matches.Count > 0 ? SummonSearchState.Found : SummonSearchState.NoneFound;
        return new SummonFindAnswer(state, cd, matches, picks);
    }

    /// <summary><c>OK\t&lt;gender&gt;\t&lt;name&gt;[\t&lt;image path&gt;\t&lt;texture id&gt;\t&lt;custom 1|0&gt;]</c> or
    /// <c>ERR …</c>.</summary>
    public static SummonFetchAnswer ParseFetch(string answer)
    {
        if (!answer.StartsWith("OK\t", StringComparison.Ordinal)) return new SummonFetchAnswer(false, 1, "", answer);
        var f = answer.Split('\t');
        var gender = f.Length > 1 && f[1] == "2" ? 2 : 1;
        var name = f.Length > 2 && f[2] != "nil" ? f[2] : "";
        var pick = f.Length > 5 ? new SummonPortraitPick(0, f[3] == "nil" ? "" : f[3], Int(f[4]), f[5] == "1") : null;
        return new SummonFetchAnswer(true, gender, name, "") { Portrait = pick };
    }

    private static SummonMatch Match(string[] f)
    {
        var prof = Int(f[4]);
        var cls = f[5].Length > 0 ? f[5] : "Class " + (prof > 0 ? prof.ToString(CultureInfo.InvariantCulture) : "?");
        var charId = Long(f[2]);
        var showId = f[3] == "nil" ? charId : Long(f[3]);
        return new SummonMatch(charId, showId, f[1] == "nil" ? "?" : f[1], prof, cls, Int(f[6]));
    }

    private static float Float(string s) =>
        float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f;

    private static int Int(string s) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v
        : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (int)d : 0;

    // tolua prints an int64 as plain digits; a Lua number past 1e15 may print as 1.2e+16 — parsed as a double then.
    private static long Long(string s) =>
        long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v
        : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (long)d : 0L;
}
