using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
namespace Stellar.Application.Services;

/// <summary>The shared services bag's <see cref="ISummons"/>: the framework's own owner key. Plugins never see this view —
/// each gets a <c>PluginSummons</c> with its own key (Hosting/PluginSummons.cs), so Unique, the list and ReleaseAll are
/// scoped to the plugin.</summary>
internal sealed partial class SummonService
{
    ISummoned? ISummons.Summon(long charId, SummonOptions? options) => Summon(_frameworkOwner, charId, options);
    IReadOnlyList<ISummoned> ISummons.Summoned => ListFor(_frameworkOwner);
    ISummoned? ISummons.Find(EntityId id) => Find(_frameworkOwner, id);
    void ISummons.ReleaseAll() => ReleaseOwner(_frameworkOwner);
}

/// <summary>The <see cref="ISummons"/> of a host without the game side (tests, a bare host): nothing can be summoned.</summary>
internal sealed class UnavailableSummons : ISummons
{
    /// <summary>Shared instance — this service holds no state.</summary>
    public static readonly UnavailableSummons Instance = new();

    public bool IsAvailable => false;
    public float SearchCooldown => 0f;
    public ISummonSearch? Search(string nameOrUid) => null;
    public ISummoned? Summon(long charId, SummonOptions? options = null) => null;
    public IReadOnlyList<ISummoned> Summoned => System.Array.Empty<ISummoned>();
    public ISummoned? Find(EntityId id) => null;
    public void ReleaseAll() { }
    public event System.Action? Changed { add { } remove { } }
}
