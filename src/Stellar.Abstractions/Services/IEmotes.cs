using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Stellar.Abstractions.Domain;

namespace Stellar.Abstractions.Services;

/// <summary>
/// The local player's unlocked emotes (the same set as the game's emote wheel) and playing one through the game's own
/// emote action — the game's checks and refusal messages apply; no packet is ever built. <see cref="All"/> also lists
/// every body pose in the game's tables, for local posing (<c>IPoseTarget.PlayAction</c>). Main thread only.
/// </summary>
public interface IEmotes
{
    /// <summary>Unlocked emotes, in the game's wheel order. Empty until the player is in the world.</summary>
    IReadOnlyList<EmoteInfo> Unlocked { get; }

    /// <summary>Every body pose in the game's emote table, unlocked or not, in id order (2.36.0): the player's
    /// single-person actions and held poses (<see cref="EmoteKind.Player"/>), then the photo partners' body actions
    /// (<see cref="EmoteKind.Npc"/>). Hidden rows, faces, two-person and prop actions and pets are left out. Names are the
    /// game's display names in the client's language. Read once per world entry (with <see cref="Unlocked"/>), never per
    /// call. Empty until the player is in the world. A pose not in <see cref="Unlocked"/> can only be played locally,
    /// through <c>IPoseTarget.PlayAction</c>; <see cref="PlayAsync"/> stays wheel-only.</summary>
    IReadOnlyList<EmoteInfo> All { get; }

    /// <summary>Asks the game to play emote <paramref name="id"/> on the local player.</summary>
    /// <param name="id">An id from <see cref="Unlocked"/>.</param>
    Task<EmoteResult> PlayAsync(int id);

    /// <summary>Raised when <see cref="Unlocked"/> changes (re-read on login and zone changes).</summary>
    event Action? UnlockedChanged;

    /// <summary>Raised when <see cref="All"/> changes (2.36.0; re-read with <see cref="Unlocked"/>, so in practice on the
    /// first world entry and after a client language change). Raised before <see cref="UnlockedChanged"/> when both
    /// change in the same refresh.</summary>
    event Action? AllChanged;
}
