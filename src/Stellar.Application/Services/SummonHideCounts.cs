using System.Collections.Generic;
namespace Stellar.Application.Services;

/// <summary>
/// The <c>SummonOptions.HideReal</c> rule: the real player is hidden while at least one ready summon of them asked for
/// it, and shown again when the last one ends. A refcount per character id; the hidden set is the players' entity uuids
/// (<c>charId &lt;&lt; 16 | 640</c>, the game's player uuid layout — <c>EntityId.IsPlayer</c>), rebuilt only on a 0 ↔ 1 flip
/// so the per-person hide backend gets a new snapshot per real change. Pure (unit-tested). Main thread.
/// </summary>
internal sealed class SummonHideCounts
{
    private const long PlayerType = 640;

    private readonly Dictionary<long, int> _counts = new();
    private long[] _uuids = System.Array.Empty<long>();

    /// <summary>The uuids of the real players hidden for summons. The same instance until it changes.</summary>
    public IReadOnlyCollection<long> Uuids => _uuids;

    /// <summary>The real player's entity uuid for <paramref name="charId"/>.</summary>
    public static long PlayerUuid(long charId) => (charId << 16) | PlayerType;

    /// <summary>One more summon hides <paramref name="charId"/>; true when the hidden set changed (the first one).</summary>
    public bool Add(long charId)
    {
        _counts.TryGetValue(charId, out var n);
        _counts[charId] = n + 1;
        if (n != 0) return false;
        Rebuild();
        return true;
    }

    /// <summary>One summon fewer hides <paramref name="charId"/>; true when the hidden set changed (the last one).</summary>
    public bool Remove(long charId)
    {
        if (!_counts.TryGetValue(charId, out var n)) return false;
        if (n > 1) { _counts[charId] = n - 1; return false; }
        _counts.Remove(charId);
        Rebuild();
        return true;
    }

    /// <summary>How many summons hide <paramref name="charId"/>.</summary>
    public int CountOf(long charId) => _counts.TryGetValue(charId, out var n) ? n : 0;

    private void Rebuild()
    {
        var next = new long[_counts.Count];
        var i = 0;
        foreach (var charId in _counts.Keys) next[i++] = PlayerUuid(charId);
        _uuids = next;
    }
}
