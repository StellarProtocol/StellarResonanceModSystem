using Stellar.Abstractions.Diagnostics;
using Stellar.Abstractions.Domain;

namespace Stellar.Infrastructure.Game;

/// <summary>
/// Opt-in diagnostics for <see cref="EntityVitalsService"/> — recon §6 grammar line 4, "the acceptance
/// test for the tap": a native read side-by-side with the wire-derived vitals
/// (<see cref="Stellar.Abstractions.Services.ICombatLookup.GetVitals"/>) so a raid proves the native
/// tap is immune to the wire mirror's AOI-eviction starvation (L1). Gated behind
/// <c>STELLAR_DIAGNOSTICS=1</c> — zero cost in normal play.
/// </summary>
internal sealed partial class EntityVitalsService
{
    // Last percent LOGGED per eid (0 = the SUPPRESSED line) — both [BossHp] native lines log only when
    // this changes. TryGetBlood runs for every sampled entity every tick: the ungated version wrote 13k
    // identical SUPPRESSED lines for one eid in one dungeon run (2026-12-25 log). Guarded by _cacheLock,
    // cleared by Reset, trimmed by Untrack, so it stays bounded like _cache.
    private readonly System.Collections.Generic.Dictionary<long, int> _diagLastPct = new();

    private bool DiagChanged(long uuid, int pct)
    {
        lock (_cacheLock)
        {
            if (_diagLastPct.TryGetValue(uuid, out var last) && last == pct) return false;
            _diagLastPct[uuid] = pct;
            return true;
        }
    }

    private void DiagNativeRead(EntityId id, int pct, long hp, long maxHp)
    {
        if (!StellarDiagnostics.IsEnabled || !DiagChanged(id.Value, pct)) return;

        var wire = _combatLookup.GetVitals(id);
        string wirePct = "na";
        string delta = "na";
        if (wire.IsKnown && wire.HasHpObservation && wire.MaxHp > 0)
        {
            var wp = (int)System.Math.Round(100.0 * wire.Hp / wire.MaxHp);
            wirePct = wp.ToString();
            var d = pct - wp;
            delta = d >= 0 ? $"+{d}" : d.ToString();
        }
        _log.Info($"[BossHp] native eid={id.Value} pct={pct} hp={hp} maxHp={maxHp} | wire pct={wirePct} delta={delta}");
    }

    // I3 review fix: the liveness gate (IsEntityExist/IsEntityActive) is now mandatory — if either
    // handle never resolves, the whole native tap stays inert. Ungated (not StellarDiagnostics-gated,
    // like the boot one-shots elsewhere in this codebase) so the degraded state is visible in a plain
    // log even without STELLAR_DIAGNOSTICS=1.
    private bool _livenessGateMissingLogged;

    private void DiagLivenessGateMissing()
    {
        if (_livenessGateMissingLogged) return;
        _livenessGateMissingLogged = true;
        _log.Warning("[BossHp] IsEntityExist/IsEntityActive never resolved on ZEntityMgr — " +
                      "native boss-vitals tap disabled (liveness gate is mandatory, I3 review fix)");
    }

    // Point 3 fix (sea/WwLG5Bq4ni): a native read that came back 0% is treated as a non-observation in
    // TryGetBlood (not cached, no watcher started) — logs the decision (once per transition into 0) so
    // the acceptance raid can see it, distinct from a failed live read (which never reaches here).
    private void DiagNativeZeroSuppressed(EntityId id, long hp, long maxHp)
    {
        if (!StellarDiagnostics.IsEnabled || !DiagChanged(id.Value, 0)) return;
        _log.Info($"[BossHp] native eid={id.Value} pct=0 hp={hp} maxHp={maxHp} SUPPRESSED (treated as non-observation, falling back to cache)");
    }
}
