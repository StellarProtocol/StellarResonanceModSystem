using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
namespace Stellar.Application.Services;

/// <summary>The <see cref="IPersonVisibility"/> of a host without the game side (tests, a bare host): nobody can be
/// hidden — every call is a no-op and <see cref="Changed"/> never fires.</summary>
internal sealed class UnavailablePersonVisibility : IPersonVisibility
{
    /// <summary>Shared instance — this service holds no state.</summary>
    public static readonly UnavailablePersonVisibility Instance = new();

    public IReadOnlyCollection<EntityId> Hidden => Array.Empty<EntityId>();
    public bool SetHidden(EntityId person, bool hidden) => false;
    public IReadOnlyCollection<EntityId>? ShowOnly => null;
    public void SetShowOnly(IReadOnlyCollection<EntityId>? keep) { }
    public int HiddenNow => 0;
    public void ShowAll() { }
    public event Action? Changed { add { } remove { } }
}
