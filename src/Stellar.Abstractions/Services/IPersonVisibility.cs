using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
namespace Stellar.Abstractions.Services;

/// <summary>
/// Hide specific people on this screen only (players, you included, and NPCs, by <see cref="EntityId"/>), or show only
/// the people you choose. Local: nobody else sees a change, and nothing is sent. Main thread only. Since framework 2.37.0.
/// <para><b>Two modes.</b> While <see cref="ShowOnly"/> is null, a person is hidden when they are in <see cref="Hidden"/>
/// (on top of the <see cref="ISceneVisibility"/> people layers: a person is hidden if their group is hidden OR they are
/// listed). While <see cref="ShowOnly"/> is set it wins for players and NPCs: everyone in range who is not on it is hidden,
/// including people who appear later, and the kept people stay visible even if their group layer
/// (<see cref="VisibilityLayers.SelfCharacter"/>, <see cref="VisibilityLayers.Strangers"/>, <see cref="VisibilityLayers.Friends"/>,
/// <see cref="VisibilityLayers.Party"/>, <see cref="VisibilityLayers.Guild"/>, <see cref="VisibilityLayers.OtherPlayers"/>,
/// <see cref="VisibilityLayers.NonPlayers"/>) is hidden — those layers are set aside meanwhile and come back when it ends.
/// <see cref="Hidden"/> is kept, unused, while <see cref="ShowOnly"/> is set.</para>
/// <para>Monsters are never touched (<see cref="VisibilityLayers.Enemies"/> still applies). A hidden person's summons and
/// Spirit Echo are hidden with them; the Spirit Echo layers still apply on their own. Nameplates follow
/// <see cref="VisibilityLayers.Nameplates"/>, as for everyone else. Photos leave hidden people out.</para>
/// <para><b>Lifetime.</b> Someone out of range stays listed and is hidden again when they come back. Everything is cleared
/// when the scene ends (zone change, leaving the area, a cutscene, disconnect — not the game's own camera mode), like posing,
/// and when the plugin that changed it unloads. Posing a hidden person shows them: they come off <see cref="Hidden"/>, or
/// are added to <see cref="ShowOnly"/>. <see cref="Changed"/> reports every change, including those.</para>
/// </summary>
public interface IPersonVisibility
{
    /// <summary>The people listed as hidden (ignored while <see cref="ShowOnly"/> is set). The same instance until it
    /// changes.</summary>
    IReadOnlyCollection<EntityId> Hidden { get; }

    /// <summary>Hides (<paramref name="hidden"/> true) or shows one person. False when nothing changed (already in that
    /// state, or <see cref="EntityId.IsNone"/>).</summary>
    bool SetHidden(EntityId person, bool hidden);

    /// <summary>The people kept visible in "show only these" mode; <c>null</c> = the mode is off. The same instance until it
    /// changes.</summary>
    IReadOnlyCollection<EntityId>? ShowOnly { get; }

    /// <summary>Turns "show only these" on with <paramref name="keep"/> (copied; it may include the local player, and may be
    /// empty = hide everyone), changes the kept set, or turns the mode off (<c>null</c>).</summary>
    void SetShowOnly(IReadOnlyCollection<EntityId>? keep);

    /// <summary>How many people this service hides on screen right now (people out of range are not counted).</summary>
    int HiddenNow { get; }

    /// <summary>Clears <see cref="Hidden"/> and turns <see cref="ShowOnly"/> off: everyone shows again.</summary>
    void ShowAll();

    /// <summary>Raised when <see cref="Hidden"/>, <see cref="ShowOnly"/> or <see cref="HiddenNow"/> changes.</summary>
    event Action? Changed;
}
