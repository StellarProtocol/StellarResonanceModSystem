using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
namespace Stellar.Application.Abstractions;

/// <summary>
/// Who <c>IPersonVisibility</c> hides, as one immutable snapshot handed to the game side (a new one per change, never per
/// tick). While <see cref="ShowOnly"/> is true everyone NOT kept is hidden; otherwise only the listed people. The rule is
/// about PEOPLE: the backend asks it only for players (you included) and NPCs, never monsters or other entities. Pure —
/// unit-tested.
/// </summary>
internal sealed class PersonHideRequest
{
    /// <summary>Nobody hidden, show-only off.</summary>
    public static readonly PersonHideRequest None = new(Array.Empty<long>(), null);

    private readonly HashSet<long> _hidden;
    private readonly HashSet<long>? _keep;
    private readonly HashSet<long>? _forced;

    /// <param name="hidden">The listed people (copied).</param>
    /// <param name="keep">The people kept visible in show-only mode (copied); null = the mode is off.</param>
    /// <param name="forced">People hidden in EITHER mode, even when kept (copied; 2.38.0: the real players of
    /// <c>SummonOptions.HideReal</c> summons). They join <see cref="Listed"/>, so the hide-list pass reaches them too.</param>
    public PersonHideRequest(IEnumerable<long> hidden, IEnumerable<long>? keep, IEnumerable<long>? forced = null)
    {
        _hidden = new HashSet<long>(hidden);
        _keep = keep is null ? null : new HashSet<long>(keep);
        if (forced is null) return;
        _forced = new HashSet<long>(forced);
        if (_forced.Count == 0) _forced = null;
        else _hidden.UnionWith(_forced);
    }

    /// <summary>Show-only mode: everyone not kept is hidden.</summary>
    public bool ShowOnly => _keep is not null;

    /// <summary>True when this request can hide anyone at all.</summary>
    public bool Active => _keep is not null || _hidden.Count > 0;

    /// <summary>The listed people (the hide-mode list, forced people included; kept but unused while
    /// <see cref="ShowOnly"/>).</summary>
    public IReadOnlyCollection<long> Listed => _hidden;

    /// <summary>True when the person <paramref name="uuid"/> is hidden by this request.</summary>
    public bool Hides(long uuid) =>
        _forced is not null && _forced.Contains(uuid) || (_keep is not null ? !_keep.Contains(uuid) : _hidden.Contains(uuid));
}

/// <summary>The game side of <c>IPersonVisibility</c>: per-entity hides on the same private visibility source as the
/// per-character group hides, so the two never undo each other. Main thread.</summary>
internal interface IPersonHideBackend
{
    /// <summary>Moves everyone in range to <paramref name="request"/> now: hides who it hides, shows back only who this
    /// backend hid for an earlier request. People who come into view later are handled as they appear.</summary>
    void Apply(PersonHideRequest request);

    /// <summary>People this backend hides for the current request right now (present in the scene).</summary>
    int HiddenNow { get; }

    /// <summary>Raised (main thread) when <see cref="HiddenNow"/> changes.</summary>
    event Action? HiddenNowChanged;
}

/// <summary>
/// The <see cref="VisibilityLayers"/> that "show only these" sets aside while it is on (the list wins for players and NPCs):
/// Me, every player group, the other-players master switch and Non-players. The pet layers, Enemy, Weapon, Collectible,
/// the HUD, overlay, nameplate and effect layers stay as requested. Pure — unit-tested.
/// </summary>
internal static class ShowOnlyLayers
{
    /// <summary>The layers show-only overrides.</summary>
    public const VisibilityLayers Overridden = VisibilityLayers.SelfCharacter | VisibilityLayers.OtherPlayers |
                                               VisibilityLayers.KeepParty | VisibilityLayerSets.PlayerGroups |
                                               VisibilityLayers.NonPlayers;

    /// <summary>The request with the overridden layers removed. The legacy <see cref="VisibilityLayers.Self"/> (Me + my own
    /// Spirit Echo) keeps its Spirit Echo half.</summary>
    public static VisibilityLayers Mask(VisibilityLayers requested)
    {
        if ((requested & VisibilityLayers.Self) != 0)
            requested = (requested & ~VisibilityLayers.Self) | VisibilityLayers.OwnSpiritEcho;
        return requested & ~Overridden;
    }
}
