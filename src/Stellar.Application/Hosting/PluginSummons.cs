using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Services;
namespace Stellar.Application.Hosting;

/// <summary>A plugin's view of <see cref="SummonService"/>: its summons are owned by its key, so <c>Unique</c>,
/// <see cref="Summoned"/>, <see cref="Find"/> and <see cref="ReleaseAll"/> see only them, and the unload
/// (<see cref="Unload"/>) releases them and drops its <see cref="Changed"/> handlers.</summary>
internal sealed class PluginSummons : ISummons
{
    private readonly SummonService _inner;
    private readonly object _owner;
    private readonly HandlerList<Action> _changed = new();

    public PluginSummons(SummonService inner, object owner)
    {
        _inner = inner;
        _owner = owner;
    }

    public bool IsAvailable => _inner.IsAvailable;
    public float SearchCooldown => _inner.SearchCooldown;
    public ISummonSearch? Search(string nameOrUid) => _inner.Search(nameOrUid);
    public ISummoned? Summon(long charId, SummonOptions? options = null) => _inner.Summon(_owner, charId, options);
    public IReadOnlyList<ISummoned> Summoned => _inner.ListFor(_owner);
    public ISummoned? Find(EntityId id) => _inner.Find(_owner, id);
    public void ReleaseAll() => _inner.ReleaseOwner(_owner);

    public event Action? Changed
    {
        add => _changed.Add(value, h => _inner.Changed += h);
        remove => _changed.Remove(value, h => _inner.Changed -= h);
    }

    /// <summary>The plugin unloads: its handlers go, then its summons (released, real players shown again).</summary>
    public void Unload()
    {
        _changed.Clear(h => _inner.Changed -= h);
        _inner.ReleaseOwner(_owner);
    }
}
