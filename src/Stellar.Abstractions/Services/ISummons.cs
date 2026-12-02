using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;

namespace Stellar.Abstractions.Services;

/// <summary>
/// Summon a player who is not nearby (framework 2.38.0): find them by name or UID the way the game's friend search does,
/// then make a LOCAL model of them — their own look, weapon hidden — standing where you choose. Only two read requests go
/// to the game server (the search and the player's look); nothing is sent to the player, nobody else sees the summon.
/// <para>A summon is a full posing target once <see cref="SummonState.Ready"/> (<see cref="IPosing.Select"/> returns null
/// while it loads): pass <see cref="ISummonedInfo.Id"/> to <see cref="IPosing.Select"/> for
/// actions, holds, expressions, look and facing (no copy is made — the summon IS the model), and
/// <see cref="IPosedModels.PosedModel"/> returns its model. <see cref="IPosing.NearbyPeople"/> never lists summons: list
/// them from <see cref="Summoned"/>.</para>
/// <para>Rules per call (<see cref="SummonOptions"/>): <c>Unique</c> (one summon of a player per plugin), <c>HideReal</c>
/// (the real player is hidden on your screen while it lives), <c>SceneBound</c> (it ends with the scene, like posing).
/// A zone change, leaving the area, logout / disconnect and the plugin unloading release every summon. At most
/// <see cref="SummonOptions.MaxSummons"/> summons exist at once across all plugins. Main thread only.</para>
/// </summary>
public interface ISummons
{
    /// <summary>True while the player is in the world and the scene has settled — the only time a search or a summon can
    /// start.</summary>
    bool IsAvailable { get; }

    /// <summary>Seconds until the game allows the next player search (0 = now). The game's own friend search shares the
    /// cooldown. No game read.</summary>
    float SearchCooldown { get; }

    /// <summary>Searches players by name or UID. A name goes to the game's friend search as typed. A UID (the trimmed text
    /// is 1–15 digits) is looked up directly and answers that ONE player; it ignores <see cref="SearchCooldown"/> and does
    /// not start it, and falls back to the name search when no player has that UID. Returns at once: the handle is
    /// <see cref="SummonSearchState.Searching"/> until the answer arrives (<see cref="ISummonSearch.Changed"/>), or already
    /// <see cref="SummonSearchState.Cooldown"/> while <see cref="SearchCooldown"/> runs or another search is still in
    /// flight (nothing sent). Null when not available or the text is blank.</summary>
    /// <param name="nameOrUid">A player name (several players may match) or a UID.</param>
    ISummonSearch? Search(string nameOrUid);

    /// <summary>Summons the player <paramref name="charId"/> (from <see cref="SummonMatch.CharId"/>, or one you saved). Returns
    /// at once in <see cref="SummonState.Loading"/>; <see cref="ISummoned.StateChanged"/> reports Ready or Failed. Null when
    /// not available, <paramref name="charId"/> is not positive, or <see cref="SummonOptions.MaxSummons"/> summons exist. With
    /// <see cref="SummonOptions.Unique"/> this plugin's live summon of the same player is returned instead of a new one.</summary>
    /// <param name="charId">The player's character id.</param>
    /// <param name="options">Rules and placement; null = all defaults.</param>
    ISummoned? Summon(long charId, SummonOptions? options = null);

    /// <summary>This plugin's summons that are loading or ready, oldest first. The same list instance until it changes
    /// (<see cref="Changed"/>): a panel can poll it without allocating.</summary>
    IReadOnlyList<ISummoned> Summoned { get; }

    /// <summary>This plugin's summon with <paramref name="id"/>, or null (not a summon id, another plugin's, or gone).</summary>
    /// <param name="id">A summon id (<see cref="SummonIds.IsSummon"/>).</param>
    ISummoned? Find(EntityId id);

    /// <summary>Releases every summon this plugin made, now.</summary>
    void ReleaseAll();

    /// <summary>Raised (main thread) when <see cref="Summoned"/> or a summon's state changed.</summary>
    event Action? Changed;
}

/// <summary>One player search (<see cref="ISummons.Search"/>). Polled by the framework while it waits; answers once.</summary>
public interface ISummonSearch
{
    /// <summary>The text searched for.</summary>
    string Text { get; }

    /// <summary>Where the search stands.</summary>
    SummonSearchState State { get; }

    /// <summary>The players found, in the server's order; empty until <see cref="SummonSearchState.Found"/>.</summary>
    IReadOnlyList<SummonMatch> Matches { get; }

    /// <summary>On <see cref="SummonSearchState.Cooldown"/>: seconds left before a search is allowed. Once answered: the
    /// game's search cooldown that started with this search. 0 otherwise.</summary>
    float CooldownSeconds { get; }

    /// <summary>The portrait of match <paramref name="index"/> as the game shows it on name cards — the player's custom photo
    /// when they set one (downloaded once on the first call for that match), else their chosen or default portrait — as a
    /// texture for <c>GameTextureElement</c>, with its atlas <paramref name="uv"/>. Null while loading (call again later) or
    /// when there is none. Cheap enough to call every frame: the game is asked at most ~10 times a second.</summary>
    /// <param name="index">Index into <see cref="Matches"/>.</param>
    /// <param name="uv">The texture region to draw (whole texture when null is returned).</param>
    object? Portrait(int index, out UvRect uv);

    /// <summary>Raised (main thread) once, when the answer arrives.</summary>
    event Action? Changed;
}

/// <summary>Who a summon is and where it stands — the read side of <see cref="ISummoned"/>.</summary>
public interface ISummonedInfo
{
    /// <summary>The summon's synthetic id (<see cref="SummonIds"/>): a posing target for <see cref="IPosing.Select"/>.</summary>
    EntityId Id { get; }

    /// <summary>The summoned player's character id.</summary>
    long CharId { get; }

    /// <summary>The player's name; empty until their look arrives.</summary>
    string Name { get; }

    /// <summary>Where the summon stands.</summary>
    SummonState State { get; }

    /// <summary>Why it failed (English, for logs); null unless <see cref="SummonState.Failed"/>.</summary>
    string? FailReason { get; }
}

/// <summary>One summoned player. Calls on a released or failed summon do nothing.</summary>
public interface ISummoned : ISummonedInfo
{
    /// <summary>The summon's game model (the game's <c>ZModel</c>, as the interop object) while
    /// <see cref="SummonState.Ready"/>, for a plugin that drives it itself (e.g. lays its own animation clip on it). It
    /// belongs to the framework: never destroy or recycle it, and drop it on <see cref="StateChanged"/>. Null otherwise.
    /// The object is the game's own type and may change between game builds.</summary>
    object? Model { get; }

    /// <summary>Hands the body back to the game's standing idle — for a plugin that laid its own animation clip on the body
    /// (a summon has no game entity behind it, so the game never re-plays its idle by itself). Plays the game's base idle
    /// of the summon's body type on the body layer. False when not ready or the idle clip is not loaded yet (it loads when
    /// the first summon lands; try again a moment later).</summary>
    bool PlayIdle();

    /// <summary>Moves the summon to <paramref name="at"/>, facing <paramref name="yaw"/> degrees. Posing's facing
    /// (<see cref="IPoseTarget.Yaw"/>) is relative to where it faced when first posed.</summary>
    /// <param name="at">World position.</param>
    /// <param name="yaw">Facing in degrees (0 = +Z, 90 = +X).</param>
    void MoveTo(Position3D at, float yaw);

    /// <summary>Removes the summon now (its posing target is released first). Idempotent.</summary>
    void Release();

    /// <summary>The summoned player's portrait as the game shows it on name cards — the same picture and rules as
    /// <see cref="ISummonSearch.Portrait"/> (their custom photo when they set one, downloaded once; else their chosen or
    /// default portrait) — as a texture for <c>GameTextureElement</c> or <c>ComboRow.Picture</c> (the method group fits
    /// <c>ComboPictureSource</c>: <c>Picture = summoned.Portrait</c>), with its atlas <paramref name="uv"/>. Available
    /// once the player's look arrived (still <see cref="SummonState.Loading"/> at first); null before that, while it
    /// loads, when there is none, or once released / failed. Cheap enough to call every frame. Since framework 2.38.0.</summary>
    /// <param name="uv">The texture region to draw (whole texture when null is returned).</param>
    object? Portrait(out UvRect uv);

    /// <summary>Raised (main thread) when <see cref="ISummonedInfo.State"/> changed.</summary>
    event Action? StateChanged;
}
