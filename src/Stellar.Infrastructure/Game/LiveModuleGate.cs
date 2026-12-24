namespace Stellar.Infrastructure.Game;

/// <summary>
/// Pure, main-thread-only decision logic for the live module read (<see cref="PandaLiveModuleReader"/>).
/// Two gates sit in front of the expensive full walk of the module package (~1600 items):
/// <list type="number">
///   <item><b>Check gate</b> — a cheap Lua revision read runs only after the network thread signalled
///         "a delta touched <c>itemPackage</c>" (or a full sync landed). A signal opens a short TAIL
///         of <see cref="TailChecks"/> polls (one per 1 Hz poll), not just one: the signal is raised
///         when the delta ARRIVES on the network thread, but the game merges it into its Lua mirror
///         later on the main thread, so the first check can run before the package watcher fired.
///         Each poll in the tail costs one tiny Lua call.</item>
///   <item><b>Walk gate</b> — the full walk runs only when the revision counter the package watcher
///         bumps moved since the last SUCCESSFUL walk. General item churn (potions, loot) touches
///         <c>itemPackage</c> but not package 5, so it never reaches the walk.</item>
/// </list>
/// No game or Lua access here, so the whole policy is unit-testable.
/// </summary>
internal sealed class LiveModuleGate
{
    /// <summary>Polls (≈ seconds at the 1 Hz module poll) a signal keeps the revision check open.</summary>
    internal const int TailChecks = 3;

    private int _checksLeft;

    // Revision of the last successful walk. NaN = "never walked / invalidated": any valid revision
    // then walks, even an unchanged one (a full sync can leave the same package object in place).
    private double _lastWalkedRev = double.NaN;

    /// <summary>True when the walked revision was invalidated or never set.</summary>
    internal bool NeedsWalk => double.IsNaN(_lastWalkedRev);

    /// <summary>Call once per poll with whether a signal was consumed this poll. Returns true when the
    /// cheap revision check should run now.</summary>
    internal bool ShouldCheckRev(bool signalled)
    {
        if (signalled) _checksLeft = TailChecks;
        if (_checksLeft <= 0) return false;
        _checksLeft--;
        return true;
    }

    /// <summary>True when <paramref name="rev"/> is a valid revision (≥ 0; the Lua side returns
    /// −1 for "mirror unreadable" and −2 for "no module package yet") that has not been walked.</summary>
    internal bool ShouldWalk(double rev) => rev >= 0 && (NeedsWalk || rev != _lastWalkedRev);

    /// <summary>Records a SUCCESSFUL walk at <paramref name="rev"/>. A failed walk must not call this,
    /// so the next check in the tail retries it.</summary>
    internal void OnWalked(double rev) => _lastWalkedRev = rev;

    /// <summary>Forgets the walked revision (full sync / logout) so the next valid check walks.</summary>
    internal void Invalidate() => _lastWalkedRev = double.NaN;
}
