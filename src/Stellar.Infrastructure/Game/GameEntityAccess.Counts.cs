using System;
using System.Reflection;
using Stellar.Abstractions.Services;
namespace Stellar.Infrastructure.Game;

/// <summary>Cheap reads for the per-person hides' newcomer check (2.37.0): how many entities and characters the game
/// lists (two counts, no enumeration — the key walk in <see cref="EntityUuids"/> allocates per step) and a compiled entity
/// kind read for the entity-added hook, which fires for every bullet and monster.</summary>
internal sealed partial class GameEntityAccess
{
    private PropertyInfo? _dictCount;
    private Func<object, int>? _fastEntType;
    private bool _fastEntTypeTried;

    /// <summary><c>EntityDict.Count</c>, or −1 when it cannot be read.</summary>
    public int EntityCount()
    {
        if (Manager() is not { } m) return -1;
        try
        {
            var dict = _entityDict!.GetValue(m);
            if (dict is null) return -1;
            _dictCount ??= dict.GetType().GetProperty("Count");
            return _dictCount?.GetValue(dict) is { } n ? Convert.ToInt32(n) : -1;
        }
        catch { return -1; }
    }

    /// <summary><c>CharIdList.Count</c>, or −1 when it cannot be read.</summary>
    public int CharCount()
    {
        if (Manager() is not { } m) return -1;
        try { return StellarInterop.Count(_charIds!.GetValue(m)); }
        catch { return -1; }
    }

    /// <summary><see cref="EntType"/> through a compiled getter (falls back to the reflection read).</summary>
    public int FastEntType(object entity)
    {
        if (!_fastEntTypeTried && Resolve())
        {
            _fastEntTypeTried = true;
            _fastEntType = FastAccess.Getter<int>(_entType);
        }
        if (_fastEntType is null) return EntType(entity);
        try { return _fastEntType(entity); }
        catch { return EntType(entity); }
    }
}
