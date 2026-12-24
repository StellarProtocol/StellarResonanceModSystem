using Stellar.Abstractions.Domain;

namespace Stellar.Abstractions.Services;

/// <summary>
/// Identity of the running game: which regional server it belongs to and the installed game version. The region is
/// read from the game itself, so it is <see cref="GameRegion.Unknown"/> until the player has logged in (always known
/// by the first in-world scene) and then never changes during a session. No setting overrides it.
/// </summary>
public interface IGameEnvironment
{
    /// <summary>The region, or <see cref="GameRegion.Unknown"/> while it is not known yet or when the server is not supported.</summary>
    GameRegion Region { get; }

    /// <summary>Lowercase wire form of <see cref="Region"/>: <c>"sea"</c>, <c>"jp"</c> or <c>"unknown"</c>.</summary>
    string RegionCode { get; }

    /// <summary>
    /// The game's own publish-channel number, or null while it is not known yet. Non-null with
    /// <see cref="Region"/> = <see cref="GameRegion.Unknown"/> means a server Stellar does not support yet.
    /// Send it with uploads: it lets a service verify the region label.
    /// </summary>
    int? PublishChannel { get; }

    /// <summary>Installed game version (e.g. <c>"2.11"</c>), or <c>"unknown"</c> when not parseable from the install.</summary>
    string GameVersion { get; }
}
